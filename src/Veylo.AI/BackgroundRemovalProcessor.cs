using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Veylo.Core;

namespace Veylo.AI;

/// <summary>Owns its model; dispose only after the processing worker has joined.</summary>
public sealed class BackgroundRemovalProcessor(IBackgroundRemovalModel model, string name = "AI background removal", BackgroundState? backgrounds = null) : IVideoProcessor, IProcessorDiagnostics, IDisposable
{
    private readonly float[] _mask = new float[checked(model.Width * model.Height)];
    private readonly float[] _history = new float[checked(model.Width * model.Height)];
    private readonly BackgroundRenderer _backgroundRenderer = new();
    private readonly object _metrics = new();
    private bool _hasHistory;
    private bool _initialized;
    private double _loadMs;
    private int _width, _height;
    private long _lastTimestamp, _count;
    private double _preprocessing, _inference, _refinement, _composition;
    private string _status = "Waiting for first frame";
    private int[] _x0 = [], _x1 = [];
    private float[] _fx = [];
    public string Name => name;
    public override string ToString() => Name;

    public void Reset()
    {
        _hasHistory = false;
        _lastTimestamp = 0;
        model.Reset();
        lock (_metrics) { _count = 0; _preprocessing = _inference = _refinement = _composition = 0; }
    }

    public void Process(VideoFrame frame, CancellationToken cancellationToken)
    {
        var selection = backgrounds?.Current ?? new BackgroundSelection();
        if (!_initialized)
        {
            lock (_metrics) _status = "Loading PP-HumanSeg";
            var loading = Stopwatch.GetTimestamp();
            model.Initialize(cancellationToken);
            lock (_metrics)
            {
                _loadMs = Stopwatch.GetElapsedTime(loading).TotalMilliseconds;
                _status = $"PP-HumanSeg / {model.Provider}";
            }
            _initialized = true;
        }
        if (_width != frame.Width || _height != frame.Height)
        {
            _width = frame.Width; _height = frame.Height; _hasHistory = false;
            _x0 = new int[_width]; _x1 = new int[_width]; _fx = new float[_width];
            for (var x = 0; x < _width; x++)
            {
                var sx = Math.Clamp((x + .5f) * model.Width / _width - .5f, 0, model.Width - 1);
                _x0[x] = (int)sx; _x1[x] = Math.Min((int)sx + 1, model.Width - 1); _fx[x] = sx - (int)sx;
            }
        }
        if (_lastTimestamp != 0 && Stopwatch.GetElapsedTime(_lastTimestamp, frame.ArrivalTimestamp).TotalMilliseconds > 500) _hasHistory = false;
        var timing = model.Predict(frame, _mask, cancellationToken);
        var predicted = Stopwatch.GetTimestamp();
        for (var i = 0; i < _mask.Length; i++)
        {
            if (!float.IsFinite(_mask[i]) || _mask[i] < -.001f || _mask[i] > 1.001f)
                throw new InvalidDataException("The segmentation model returned an invalid foreground probability.");
            var probability = Math.Clamp(_mask[i], 0, 1);
            if (_hasHistory) probability = .8f * probability + .2f * _history[i];
            _history[i] = probability;
            var t = Math.Clamp((probability - .35f) / .3f, 0, 1);
            _mask[i] = t * t * (3 - 2 * t);
        }
        _hasHistory = true; _lastTimestamp = frame.ArrivalTimestamp;
        var refined = Stopwatch.GetTimestamp();
        frame.HasAlpha = selection.Kind == BackgroundKind.Transparent;
        var background = _backgroundRenderer.Render(frame, selection, cancellationToken);
        var pixels = MemoryMarshal.Cast<byte, uint>(frame.Buffer.AsSpan(0, frame.Length));
        for (var y = 0; y < frame.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sy = Math.Clamp((y + .5f) * model.Height / frame.Height - .5f, 0, model.Height - 1);
            var y0 = (int)sy * model.Width;
            var y1 = Math.Min((int)sy + 1, model.Height - 1) * model.Width;
            var fy = sy - (int)sy;
            for (var x = 0; x < frame.Width; x++)
            {
                var a = _mask[y0 + _x0[x]]; var b = _mask[y0 + _x1[x]];
                var c = _mask[y1 + _x0[x]]; var d = _mask[y1 + _x1[x]];
                var alpha = (a + (b - a) * _fx[x]) * (1 - fy) + (c + (d - c) * _fx[x]) * fy;
                var offset = y * frame.Width + x;
                var pixel = pixels[offset];
                var color = new Vector4(pixel & 255, (pixel >> 8) & 255, (pixel >> 16) & 255, 255);
                var backdrop = background.At(offset);
                pixels[offset] = frame.HasAlpha
                    ? (pixel & 0x00ffffff) | ((uint)Math.Clamp((int)MathF.Round(alpha * 255), 0, 255) << 24)
                    : BgraPacking.Pack(backdrop + (color - backdrop) * alpha);
            }
        }
        var finished = Stopwatch.GetTimestamp();
        lock (_metrics)
        {
            _count++; _preprocessing += timing.PreprocessingMs; _inference += timing.InferenceMs;
            _refinement += Stopwatch.GetElapsedTime(predicted, refined).TotalMilliseconds;
            _composition += Stopwatch.GetElapsedTime(refined, finished).TotalMilliseconds;
        }
    }

    public string SampleDiagnostics()
    {
        lock (_metrics)
        {
            var count = Math.Max(1, _count);
            var result = $"{_status} | Load: {_loadMs:0} ms   Prepare: {_preprocessing / count:0.00} ms   Inference: {_inference / count:0.00} ms   Mask: {_refinement / count:0.00} ms   Composite: {_composition / count:0.00} ms";
            _count = 0; _preprocessing = _inference = _refinement = _composition = 0;
            return result;
        }
    }

    public void Dispose() => model.Dispose();
}
