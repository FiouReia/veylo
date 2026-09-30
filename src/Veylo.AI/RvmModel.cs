using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using Veylo.Core;

namespace Veylo.AI;

/// <summary>Worker-confined recurrent matting. Output spans expire at next Predict/Reset/Dispose.</summary>
public sealed class RvmModel(string path, InferenceSettings? settings = null) : IDisposable
{
    public const string FileName = "rvm_mobilenetv3_fp32.onnx";
    public const string Sha256 = "88D4531297118F595BF2FD60F6F566AEC2E559393802D1F436C380F0CBBD2828";
    private static readonly string[] InputNames = ["src", "r1i", "r2i", "r3i", "r4i", "downsample_ratio"];
    private static readonly string[] OutputNames = ["fgr", "pha", "r1o", "r2o", "r3o", "r4o"];
    private InferenceSession? _session;
    private RunOptions? _run;
    private OrtIoBinding? _binding;
    private OrtMemoryInfo? _gpuMemory;
    private OrtValue? _source, _ratio, _zero;
    private readonly OrtValue[] _inputs = new OrtValue[6];
    private IDisposableReadOnlyCollection<OrtValue>? _results;
    private OrtValue[] _values = [];
    private float[] _pixels = [];
    private int _sourceWidth, _sourceHeight;
    private long _lastTimestamp;
    private bool _disposed;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public string Provider { get; private set; } = "Not initialized";
    public string? EndProfiling() => _session?.EndProfiling();
    public string[] OutputMemoryLocations => _values.Select(value =>
    {
        using var info = value.GetTensorMemoryInfo();
        return info.Name;
    }).ToArray();
    public ReadOnlySpan<float> Foreground => _values.Length == 0 ? throw new InvalidOperationException("Predict first.") : _values[0].GetTensorDataAsSpan<float>();
    public ReadOnlySpan<float> Alpha => _values.Length == 0 ? throw new InvalidOperationException("Predict first.") : _values[1].GetTensorDataAsSpan<float>();

    public void Initialize(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        token.ThrowIfCancellationRequested();
        if (_session is not null) return;
        if (!File.Exists(path)) throw new FileNotFoundException("RVM model missing. Run scripts/Setup-RvmModel.ps1, rebuild and relaunch.", path);
        if (new FileInfo(path).Length != 14975696) throw new InvalidDataException("RVM model size mismatch. Run scripts/Setup-RvmModel.ps1 and rebuild.");
        var bytes = File.ReadAllBytes(path);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != Sha256) throw new InvalidDataException("RVM model checksum mismatch. Run scripts/Setup-RvmModel.ps1 and rebuild.");
        token.ThrowIfCancellationRequested();
        var session = (settings ?? new InferenceSettings()).CreateSession(bytes, out var provider);
        Provider = provider;
        try
        {
            ValidateMetadata(session.InputMetadata, InputNames);
            ValidateMetadata(session.OutputMetadata, OutputNames);
            _run = new RunOptions();
            _ratio = OrtValue.CreateTensorValueFromMemory(new float[] { 1 }, [1]);
            _zero = OrtValue.CreateTensorValueFromMemory(new float[] { 0 }, [1, 1, 1, 1]);
            if (Provider.StartsWith("DirectML", StringComparison.Ordinal))
            {
                _binding = session.CreateIoBinding();
                _gpuMemory = new OrtMemoryInfo("DML", OrtAllocatorType.DeviceAllocator, 0, OrtMemType.Default);
            }
            _session = session;
        }
        catch { session.Dispose(); Dispose(); throw; }
        token.ThrowIfCancellationRequested();
    }

    private static void ValidateMetadata(IReadOnlyDictionary<string, NodeMetadata> metadata, string[] names)
    {
        if (metadata.Count != names.Length) throw new InvalidDataException("Unexpected RVM tensor count.");
        foreach (var name in names)
        {
            if (!metadata.TryGetValue(name, out var value) || value.ElementType != typeof(float) ||
                value.Dimensions.Length != (name == "downsample_ratio" ? 1 : 4))
                throw new InvalidDataException($"Unexpected RVM tensor contract: {name}.");
        }
    }

    public ModelTiming Predict(VideoFrame frame, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_session is null) throw new InvalidOperationException("Initialize the model first.");
        try
        {
            token.ThrowIfCancellationRequested();
            if (_sourceWidth != frame.Width || _sourceHeight != frame.Height)
            {
                Reset();
                _sourceWidth = frame.Width; _sourceHeight = frame.Height;
                var scale = Math.Min(1.0, 512.0 / Math.Max(frame.Width, frame.Height));
                Width = Math.Max(32, (int)Math.Round(frame.Width * scale));
                Height = Math.Max(32, (int)Math.Round(frame.Height * scale));
                _source?.Dispose(); _source = null;
                _pixels = new float[3 * Width * Height];
                _source = OrtValue.CreateTensorValueFromMemory(_pixels, [1, 3, Height, Width]);
            }
            if (_lastTimestamp != 0 && (frame.ArrivalTimestamp < _lastTimestamp ||
                Stopwatch.GetElapsedTime(_lastTimestamp, frame.ArrivalTimestamp).TotalMilliseconds > 500)) Reset();
            var started = Stopwatch.GetTimestamp();
            PrepareInput(frame, _pixels, Width, Height, token);
            var prepared = Stopwatch.GetTimestamp();
            _inputs[0] = _source!; _inputs[5] = _ratio!;
            for (var i = 0; i < 4; i++) _inputs[i + 1] = _values.Length == 0 ? _zero! : _values[i + 2];
            _run!.Terminate = false;
            IDisposableReadOnlyCollection<OrtValue> next;
            using (token.Register(static state => ((RunOptions)state!).Terminate = true, _run))
            {
                try
                {
                    if (_binding is null) next = _session.Run(_run, InputNames, _inputs, OutputNames);
                    else
                    {
                        _binding.ClearBoundInputs(); _binding.ClearBoundOutputs();
                        // Rebind CPU src each frame: binding can copy CPU data, so cached binding would be stale.
                        for (var i = 0; i < InputNames.Length; i++) _binding.BindInput(InputNames[i], _inputs[i]);
                        for (var i = 0; i < OutputNames.Length; i++)
                            _binding.BindOutputToDevice(OutputNames[i], i < 2 ? OrtMemoryInfo.DefaultInstance : _gpuMemory!);
                        _binding.SynchronizeBoundInputs();
                        _session.RunWithBinding(_run, _binding);
                        _binding.SynchronizeBoundOutputs();
                        next = _binding.GetOutputValues();
                    }
                }
                catch (OnnxRuntimeException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
            }
            _results?.Dispose();
            _results = next;
            _values = next.ToArray();
            token.ThrowIfCancellationRequested();
            ValidateOutput(_values[0], 3);
            ValidateOutput(_values[1], 1);
            _lastTimestamp = frame.ArrivalTimestamp;
            return new(Stopwatch.GetElapsedTime(started, prepared).TotalMilliseconds, Stopwatch.GetElapsedTime(prepared).TotalMilliseconds);
        }
        catch (Exception error)
        {
            Reset();
            if (error is OnnxRuntimeException && _binding is not null)
                throw new InvalidOperationException("DirectML inference failed. Select RVM MobileNetV3 (CPU) and restart capture. Relaunch the app before retrying GPU processing.", error);
            throw;
        }
    }

    private void ValidateOutput(OrtValue value, int channels)
    {
        using var memory = value.GetTensorMemoryInfo();
        if (!memory.Name.Equals("Cpu", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Matting output must be CPU-readable before composition.");
        var info = value.GetTensorTypeAndShape();
        if (!info.Shape.SequenceEqual(new long[] { 1, channels, Height, Width }))
            throw new InvalidDataException("Unexpected RVM output shape.");
        foreach (var sample in value.GetTensorDataAsSpan<float>())
            if (!float.IsFinite(sample) || sample < -.001f || sample > 1.001f)
                throw new InvalidDataException("RVM produced invalid foreground/alpha values.");
    }

    public static void PrepareInput(VideoFrame frame, Span<float> destination, int width, int height, CancellationToken token = default)
    {
        if (width < 1 || height < 1 || destination.Length != checked(3 * width * height)) throw new ArgumentException("Invalid RGB tensor dimensions.");
        var bytes = frame.Buffer;
        for (var y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            var sy = Math.Clamp((y + .5f) * frame.Height / height - .5f, 0, frame.Height - 1);
            var y0 = (int)sy; var y1 = Math.Min(y0 + 1, frame.Height - 1); var fy = sy - y0;
            for (var x = 0; x < width; x++)
            {
                var sx = Math.Clamp((x + .5f) * frame.Width / width - .5f, 0, frame.Width - 1);
                var x0 = (int)sx; var x1 = Math.Min(x0 + 1, frame.Width - 1); var fx = sx - x0;
                for (var c = 0; c < 3; c++)
                {
                    var offset = 2 - c;
                    var a = bytes[y0 * frame.Stride + x0 * 4 + offset]; var b = bytes[y0 * frame.Stride + x1 * 4 + offset];
                    var d = bytes[y1 * frame.Stride + x0 * 4 + offset]; var e = bytes[y1 * frame.Stride + x1 * 4 + offset];
                    destination[c * width * height + y * width + x] = ((a + (b - a) * fx) * (1 - fy) + (d + (e - d) * fx) * fy) / 255f;
                }
            }
        }
    }

    public void Reset()
    {
        _binding?.ClearBoundInputs(); _binding?.ClearBoundOutputs();
        _results?.Dispose(); _results = null; _values = [];
        Array.Clear(_inputs);
        _lastTimestamp = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Reset(); _binding?.Dispose(); _gpuMemory?.Dispose(); _source?.Dispose(); _zero?.Dispose(); _ratio?.Dispose(); _run?.Dispose(); _session?.Dispose();
    }
}
