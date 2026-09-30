using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using Veylo.Core;

namespace Veylo.AI;

public sealed class PPHumanSegModel(string path, InferenceSettings? settings = null) : IBackgroundRemovalModel
{
    public const string FileName = "human_segmentation_pphumanseg_2023mar.onnx";
    public const string Sha256 = "552D8A984054E59B5D773D24B9B12022B22046CEB2BBC4C9AAEACEB36A9DDF24";
    private readonly float[] _input = new float[3 * 192 * 192], _output = new float[2 * 192 * 192];
    private InferenceSession? _session;
    private bool _disposed;
    private OrtValue[]? _inputs, _outputs;
    private RunOptions? _run;
    private string[] _inputNames = [], _outputNames = [];
    public int Width => 192;
    public int Height => 192;
    public string Provider { get; private set; } = "Not initialized";
    public string? EndProfiling() => _session?.EndProfiling();

    public void Initialize(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        token.ThrowIfCancellationRequested();
        if (_session is not null) return;
        if (!File.Exists(path)) throw new FileNotFoundException("AI model missing. Run scripts/Setup-Model.ps1, then rebuild the application.", path);
        if (new FileInfo(path).Length != 6163938) throw new InvalidDataException("AI model size mismatch. Run scripts/Setup-Model.ps1 and rebuild.");
        var bytes = File.ReadAllBytes(path);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != Sha256) throw new InvalidDataException("AI model checksum mismatch. Run scripts/Setup-Model.ps1 and rebuild.");
        token.ThrowIfCancellationRequested();
        var session = (settings ?? new InferenceSettings()).CreateSession(bytes, out var provider);
        Provider = provider;
        try
        {
            if (session.InputMetadata.Count != 1 || session.OutputMetadata.Count != 1) throw new InvalidDataException("Unexpected model inputs/outputs.");
            var input = session.InputMetadata.Single();
            var output = session.OutputMetadata.Single();
            if (input.Value.ElementType != typeof(float) || !input.Value.Dimensions.SequenceEqual(new[] { 1, 3, 192, 192 }) ||
                output.Value.ElementType != typeof(float) || !output.Value.Dimensions.SequenceEqual(new[] { 1, 2, 192, 192 }))
                throw new InvalidDataException("Unexpected PP-HumanSeg tensor contract.");
            _inputNames = [input.Key]; _outputNames = [output.Key];
            _inputs = [OrtValue.CreateTensorValueFromMemory(_input, [1, 3, 192, 192])];
            _outputs = [OrtValue.CreateTensorValueFromMemory(_output, [1, 2, 192, 192])];
            _run = new RunOptions();
            _session = session;
        }
        catch { session.Dispose(); Dispose(); throw; }
        token.ThrowIfCancellationRequested();
    }

    public ModelTiming Predict(VideoFrame frame, Span<float> mask, CancellationToken token)
    {
        if (_session is null) throw new InvalidOperationException("Initialize the model first.");
        token.ThrowIfCancellationRequested();
        var start = Stopwatch.GetTimestamp();
        PrepareInput(frame, _input, token);
        var prepared = Stopwatch.GetTimestamp();
        _run!.Terminate = false;
        using (token.Register(static state => ((RunOptions)state!).Terminate = true, _run))
        {
            try { _session.Run(_run, _inputNames, _inputs!, _outputNames, _outputs!); }
            catch (OnnxRuntimeException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
            catch (OnnxRuntimeException error) when (Provider.StartsWith("DirectML", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("DirectML inference failed. Select AI background removal (CPU) and restart capture. Relaunch the app before retrying GPU processing.", error);
            }
        }
        token.ThrowIfCancellationRequested();
        _output.AsSpan(192 * 192, 192 * 192).CopyTo(mask);
        return new(Stopwatch.GetElapsedTime(start, prepared).TotalMilliseconds, Stopwatch.GetElapsedTime(prepared).TotalMilliseconds);
    }

    public static void PrepareInput(VideoFrame frame, Span<float> destination, CancellationToken token = default)
    {
        if (destination.Length != 3 * 192 * 192) throw new ArgumentException("Expected a 1x3x192x192 tensor.", nameof(destination));
        var pixels = frame.Buffer;
        for (var y = 0; y < 192; y++)
        {
            token.ThrowIfCancellationRequested();
            var sy = Math.Clamp((y + .5f) * frame.Height / 192 - .5f, 0, frame.Height - 1);
            var y0 = (int)sy; var y1 = Math.Min(y0 + 1, frame.Height - 1); var fy = sy - y0;
            for (var x = 0; x < 192; x++)
            {
                var sx = Math.Clamp((x + .5f) * frame.Width / 192 - .5f, 0, frame.Width - 1);
                var x0 = (int)sx; var x1 = Math.Min(x0 + 1, frame.Width - 1); var fx = sx - x0;
                for (var c = 0; c < 3; c++)
                {
                    var offset = 2 - c;
                    var a = pixels[y0 * frame.Stride + x0 * 4 + offset];
                    var b = pixels[y0 * frame.Stride + x1 * 4 + offset];
                    var d = pixels[y1 * frame.Stride + x0 * 4 + offset];
                    var e = pixels[y1 * frame.Stride + x1 * 4 + offset];
                    destination[c * 192 * 192 + y * 192 + x] = ((a + (b - a) * fx) * (1 - fy) + (d + (e - d) * fx) * fy) / 127.5f - 1;
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_inputs is not null) foreach (var value in _inputs) value.Dispose();
        if (_outputs is not null) foreach (var value in _outputs) value.Dispose();
        _inputs = null; _outputs = null;
        _session?.Dispose(); _session = null;
        _run?.Dispose();
    }
}
