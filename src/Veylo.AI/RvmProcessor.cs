using System.Diagnostics;
using Veylo.Core;

namespace Veylo.AI;

/// <summary>Owns RVM state and uses native alpha without segmentation thresholding.</summary>
public sealed class RvmProcessor(RvmModel model, string name = "RVM MobileNetV3", BackgroundState? backgrounds = null) : IVideoProcessor, IProcessorDiagnostics, IDisposable
{
    private readonly BackgroundRenderer _backgroundRenderer = new();
    private readonly MattingCompositor _compositor = new();
    private readonly object _metrics = new();
    private bool _initialized;
    private long _count;
    private double _load, _prepare, _infer, _compose;
    private string _status = "RVM MobileNetV3 / CPU: waiting for first frame";
    public string Name => name;
    public override string ToString() => Name;
    public void Reset()
    {
        model.Reset();
        lock (_metrics) { _count = 0; _prepare = _infer = _compose = 0; }
    }
    public void Process(VideoFrame frame, CancellationToken token)
    {
        var selection = backgrounds?.Current ?? new BackgroundSelection();
        if (!_initialized)
        {
            lock (_metrics) _status = "Loading RVM MobileNetV3";
            var start = Stopwatch.GetTimestamp();
            model.Initialize(token);
            lock (_metrics) _load = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            _initialized = true;
        }
        var timing = model.Predict(frame, token);
        var predicted = Stopwatch.GetTimestamp();
        _compositor.Compose(frame, model.Foreground, model.Alpha, model.Width, model.Height, token, _backgroundRenderer.Render(frame, selection, token), selection.Kind == BackgroundKind.Transparent);
        var composition = Stopwatch.GetElapsedTime(predicted).TotalMilliseconds;
        lock (_metrics)
        {
            _status = $"RVM MobileNetV3 / {model.Provider} ({model.Width}x{model.Height})";
            _count++; _prepare += timing.PreprocessingMs; _infer += timing.InferenceMs; _compose += composition;
        }
    }
    public string SampleDiagnostics()
    {
        lock (_metrics)
        {
            var count = Math.Max(1, _count);
            var result = $"{_status} | Load: {_load:0} ms   Prepare: {_prepare / count:0.00} ms   Inference: {_infer / count:0.00} ms   Composite: {_compose / count:0.00} ms";
            _count = 0; _prepare = _infer = _compose = 0;
            return result;
        }
    }
    public void Dispose() => model.Dispose();
}
