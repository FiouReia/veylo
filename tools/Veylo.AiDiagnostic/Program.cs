using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Veylo.AI;
using Veylo.Core;
using Microsoft.ML.OnnxRuntime;

// Explicit file diagnostic only: the camera application never writes images.
if (args is ["--metadata"])
{
    using var session = new InferenceSession(Path.Combine(AppContext.BaseDirectory, "Models", RvmModel.FileName));
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        inputs = session.InputMetadata.ToDictionary(pair => pair.Key, pair => new { pair.Value.Dimensions, pair.Value.SymbolicDimensions }),
        outputs = session.OutputMetadata.ToDictionary(pair => pair.Key, pair => new { pair.Value.Dimensions, pair.Value.SymbolicDimensions })
    }, new JsonSerializerOptions { WriteIndented = true }));
    return;
}
if (args.Length is < 2 or > 5 || (args.Length >= 3 && args[2] is not ("rvm" or "pphumanseg")) ||
    (args.Length >= 4 && args[3] is not ("cpu" or "directml")) || (args.Length == 5 && args[4] != "profile"))
    throw new ArgumentException("Usage: Veylo.AiDiagnostic <input-image> <output-directory> [rvm|pphumanseg] [cpu|directml] [profile]");
var useRvm = args.Length >= 3 && args[2] == "rvm";
var backend = args.Length >= 4 && args[3] == "directml" ? InferenceBackend.DirectML : InferenceBackend.Cpu;
var profiling = args.Length == 5;
var iterations = profiling ? 5 : 100;
var directory = Path.GetFullPath(args[1]);
Directory.CreateDirectory(directory);
var settings = new InferenceSettings(backend, ProfilePrefix: profiling ? Path.Combine(directory, "ort-profile") : null);
using var stream = File.OpenRead(args[0]);
var decoded = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
var bitmap = new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0);
using var frame = new VideoFrame(bitmap.PixelWidth, bitmap.PixelHeight, Stopwatch.GetTimestamp());
bitmap.CopyPixels(frame.Buffer, frame.Stride, 0);
using var model = useRvm ? null : new PPHumanSegModel(Path.Combine(AppContext.BaseDirectory, "Models", PPHumanSegModel.FileName), settings);
using var rvm = useRvm ? new RvmModel(Path.Combine(AppContext.BaseDirectory, "Models", RvmModel.FileName), settings) : null;
var loading = Stopwatch.StartNew();
if (useRvm) rvm!.Initialize(default); else model!.Initialize(default);
loading.Stop();
float[] mask;
int maskWidth, maskHeight;
if (useRvm)
{
    rvm!.Predict(frame, default);
    mask = rvm.Alpha.ToArray(); maskWidth = rvm.Width; maskHeight = rvm.Height;
}
else
{
    mask = new float[model!.Width * model.Height];
    model.Predict(frame, mask, default); maskWidth = model.Width; maskHeight = model.Height;
}
if (mask.Any(value => !float.IsFinite(value) || value < 0 || value > 1)) throw new InvalidDataException("Invalid probabilities.");
var foregroundFraction = mask.Count(value => value > .5f) / (double)mask.Length;
var comparisons = new Dictionary<string, object>();
if (backend == InferenceBackend.DirectML)
{
    if (useRvm)
    {
        using var reference = new RvmModel(Path.Combine(AppContext.BaseDirectory, "Models", RvmModel.FileName));
        reference.Initialize(default);
        for (var index = 0; index < 3; index++)
        {
            reference.Predict(frame, default);
            if (index > 0) rvm!.Predict(frame, default);
            comparisons[$"alpha{index}"] = Compare(reference.Alpha, rvm!.Alpha);
            comparisons[$"foreground{index}"] = Compare(reference.Foreground, rvm.Foreground);
        }
        rvm!.Reset(); rvm.Predict(frame, default);
        comparisons["resetAlpha"] = Compare(mask, rvm.Alpha);
        using var changed = new VideoFrame(frame.Width, frame.Height, frame.ArrivalTimestamp);
        changed.Buffer.AsSpan(0, changed.Length).Fill(96);
        reference.Reset(); rvm.Reset();
        reference.Predict(changed, default); rvm.Predict(changed, default);
        comparisons["changedFrameAlpha"] = Compare(reference.Alpha, rvm.Alpha);
        comparisons["changedFrameForeground"] = Compare(reference.Foreground, rvm.Foreground);
        using var differentSize = new VideoFrame(96, 64, frame.ArrivalTimestamp);
        differentSize.Buffer.AsSpan(0, differentSize.Length).Fill(128);
        reference.Predict(differentSize, default); rvm.Predict(differentSize, default);
        comparisons["changedSizeAlpha"] = Compare(reference.Alpha, rvm.Alpha);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { rvm.Predict(frame, cancelled.Token); throw new InvalidOperationException("Cancelled inference unexpectedly succeeded."); }
        catch (OperationCanceledException) { }
        rvm.Predict(frame, default);
        comparisons["afterCancellationAlpha"] = Compare(mask, rvm.Alpha);
    }
    else
    {
        using var reference = new PPHumanSegModel(Path.Combine(AppContext.BaseDirectory, "Models", PPHumanSegModel.FileName));
        reference.Initialize(default);
        var expected = new float[mask.Length]; reference.Predict(frame, expected, default);
        comparisons["alpha"] = Compare(expected, mask);
    }
}
if (foregroundFraction < .01 || foregroundFraction > .95) throw new InvalidDataException("Expected a person image with both foreground and background.");
var gray = mask.Select(value => (byte)MathF.Round(value * 255)).ToArray();
Save("mask.png", BitmapSource.Create(maskWidth, maskHeight, 96, 96, PixelFormats.Gray8, null, gray, maskWidth));
IVideoProcessor processor = useRvm ? new RvmProcessor(rvm!) : new BackgroundRemovalProcessor(model!);
using var processorLifetime = (IDisposable)processor;
processor.Reset();
processor.Process(frame, default);
Save("composite.png", BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, frame.Buffer, frame.Stride));

// Measure the full processor at 1080p on the same person image, without camera/WPF presentation.
var scaled = new TransformedBitmap(bitmap, new ScaleTransform(1920.0 / bitmap.PixelWidth, 1080.0 / bitmap.PixelHeight));
var original = new byte[1920 * 1080 * 4];
scaled.CopyPixels(original, 1920 * 4, 0);
using var full = new VideoFrame(1920, 1080, Stopwatch.GetTimestamp());
for (var i = 0; i < 5; i++) { original.CopyTo(full.Buffer, 0); processor.Process(full, default); }
((IProcessorDiagnostics)processor).SampleDiagnostics();
var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
var watch = Stopwatch.StartNew();
for (var i = 0; i < iterations; i++) { original.CopyTo(full.Buffer, 0); processor.Process(full, default); }
watch.Stop();
var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
string? profilePath = profiling ? (useRvm ? rvm!.EndProfiling() : model!.EndProfiling()) : null;
var providerEvents = new Dictionary<string, int>();
if (profilePath is not null)
{
    using var profile = JsonDocument.Parse(File.ReadAllText(profilePath));
    foreach (var item in profile.RootElement.EnumerateArray())
        if (item.TryGetProperty("args", out var attributes) && attributes.TryGetProperty("provider", out var provider))
        {
            var name = provider.GetString()!;
            providerEvents[name] = providerEvents.GetValueOrDefault(name) + 1;
        }
    if (backend == InferenceBackend.DirectML && !providerEvents.Keys.Any(name => name.Contains("Dml", StringComparison.OrdinalIgnoreCase)))
        throw new InvalidOperationException("Profile did not demonstrate DirectML node execution.");
}
var result = JsonSerializer.Serialize(new
{
    model = useRvm ? RvmModel.FileName : PPHumanSegModel.FileName,
    provider = useRvm ? rvm!.Provider : model!.Provider, intraOpThreads = 2, iterations, profiling,
    source = "Static person image; headless 1920x1080, includes source restoration copy",
    loadMs = loading.Elapsed.TotalMilliseconds, foregroundFraction,
    meanFrameMs = watch.Elapsed.TotalMilliseconds / iterations,
    framesPerSecond = iterations / watch.Elapsed.TotalSeconds,
    managedBytesPerFrame = allocated / (double)iterations,
    comparisons, profilePath, providerEvents,
    outputMemoryLocations = useRvm ? rvm!.OutputMemoryLocations : null,
    stages = ((IProcessorDiagnostics)processor).SampleDiagnostics()
}, new JsonSerializerOptions { WriteIndented = true });
File.WriteAllText(Path.Combine(directory, "result.json"), result);
Console.WriteLine(result);

void Save(string name, BitmapSource source)
{
    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(source));
    using var output = File.Create(Path.Combine(directory, name)); encoder.Save(output);
}

static object Compare(ReadOnlySpan<float> expected, ReadOnlySpan<float> actual)
{
    if (expected.Length != actual.Length) throw new InvalidDataException("CPU/GPU output sizes differ.");
    double sum = 0, max = 0;
    for (var i = 0; i < expected.Length; i++)
    {
        var difference = Math.Abs(expected[i] - actual[i]);
        sum += difference; max = Math.Max(max, difference);
    }
    var mean = sum / expected.Length;
    if (!double.IsFinite(max) || max > .02 || mean > .001)
        throw new InvalidDataException($"CPU/GPU output mismatch: maximum {max}, mean {mean}.");
    return new { maximumAbsoluteError = max, meanAbsoluteError = mean };
}
