using System.Diagnostics;
using Veylo.AI;
using Veylo.Core;
using Xunit;

namespace Veylo.Tests;

public sealed class BackgroundRemovalTests
{
    [Fact]
    public void PreprocessingConvertsBgraToNormalizedRgbPlanes()
    {
        using var frame = new VideoFrame(1, 1, 0);
        new byte[] { 0, 127, 255, 19 }.CopyTo(frame.Buffer, 0);
        var tensor = new float[3 * 192 * 192];
        PPHumanSegModel.PrepareInput(frame, tensor);
        Assert.All(tensor[..(192 * 192)], value => Assert.Equal(1, value));
        Assert.All(tensor[(192 * 192)..(2 * 192 * 192)], value => Assert.Equal(127 / 127.5f - 1, value));
        Assert.All(tensor[(2 * 192 * 192)..], value => Assert.Equal(-1, value));
    }

    [Fact]
    public void PreprocessingInterpolatesAndClampsEdges()
    {
        using var frame = new VideoFrame(2, 1, 0);
        new byte[] { 0, 0, 0, 255, 255, 255, 255, 255 }.CopyTo(frame.Buffer, 0);
        var tensor = new float[3 * 192 * 192];
        PPHumanSegModel.PrepareInput(frame, tensor);
        Assert.Equal(-1, tensor[0]);
        Assert.Equal(1, tensor[191]);
        Assert.InRange(tensor[95], -.011f, -.010f);
        Assert.InRange(tensor[96], .010f, .011f);
    }

    [Theory]
    [InlineData(0, 32)]
    [InlineData(.5f, 116)]
    [InlineData(1, 200)]
    public void CompositionUsesForegroundProbabilityAndOpaqueOutput(float probability, byte expected)
    {
        using var processor = new BackgroundRemovalProcessor(new ConstantModel { Probability = probability });
        using var frame = MakeFrame();
        processor.Process(frame, default);
        Assert.Equal(expected, frame.Buffer[0]);
        Assert.Equal(expected, frame.Buffer[1]);
        Assert.Equal(expected, frame.Buffer[2]);
        Assert.Equal(255, frame.Buffer[3]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(.5f, 128)]
    [InlineData(1, 255)]
    public void TransparentOutputPreservesForegroundAndContinuousAlpha(float probability, byte alpha)
    {
        var state = new BackgroundState { Current = new(BackgroundKind.Transparent) };
        using var processor = new BackgroundRemovalProcessor(new ConstantModel { Probability = probability }, backgrounds: state);
        using var frame = MakeFrame();
        processor.Process(frame, default);
        Assert.True(frame.HasAlpha);
        Assert.Equal(200, frame.Buffer[0]);
        Assert.InRange(frame.Buffer[3], (byte)Math.Max(0, alpha - 1), alpha);
    }

    [Fact]
    public void ResetRemovesTemporalHistory()
    {
        var model = new ConstantModel { Probability = 1 };
        using var processor = new BackgroundRemovalProcessor(model);
        using var first = MakeFrame(); processor.Process(first, default);
        model.Probability = .4f;
        using var second = MakeFrame(); processor.Process(second, default);
        Assert.True(second.Buffer[0] > 100);
        processor.Reset();
        using var third = MakeFrame(); processor.Process(third, default);
        Assert.InRange(third.Buffer[0], (byte)43, (byte)46);
        Assert.Equal(1, model.Resets);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(-1)]
    [InlineData(2)]
    public void InvalidMasksFailInsteadOfProducingCorruptPixels(float probability)
    {
        using var processor = new BackgroundRemovalProcessor(new ConstantModel { Probability = probability });
        using var frame = MakeFrame();
        Assert.Throws<InvalidDataException>(() => processor.Process(frame, default));
    }

    [Fact]
    public void MissingAndCorruptModelsAreActionable()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".onnx");
        try
        {
            using var missing = new PPHumanSegModel(path);
            Assert.Contains("Setup-Model.ps1", Assert.Throws<FileNotFoundException>(() => missing.Initialize(default)).Message);
            File.WriteAllBytes(path, new byte[6163938]);
            using var corrupt = new PPHumanSegModel(path);
            Assert.Contains("checksum", Assert.Throws<InvalidDataException>(() => corrupt.Initialize(default)).Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    [Trait("Category", "ModelIntegration")]
    public void VerifiedModelProducesRealFiniteProbabilitiesAndCanRunAfterCancellation()
    {
        using var model = new PPHumanSegModel(Path.Combine(AppContext.BaseDirectory, "Models", PPHumanSegModel.FileName));
        model.Initialize(default);
        using var frame = MakeFrame();
        var mask = new float[model.Width * model.Height];
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => model.Predict(frame, mask, cancelled.Token));
        var timing = model.Predict(frame, mask, default);
        Assert.All(mask, value => Assert.InRange(value, 0, 1));
        Assert.True(timing.InferenceMs > 0);
        Assert.True(mask.Average() < .1f, "A flat image should be predominantly background.");
    }

    private static VideoFrame MakeFrame()
    {
        var frame = new VideoFrame(2, 2, Stopwatch.GetTimestamp());
        frame.Buffer.AsSpan(0, frame.Length).Fill(200);
        return frame;
    }

    private sealed class ConstantModel : IBackgroundRemovalModel
    {
        public int Width => 1;
        public int Height => 1;
        public float Probability { get; set; }
        public int Resets { get; private set; }
        public void Initialize(CancellationToken token) => token.ThrowIfCancellationRequested();
        public ModelTiming Predict(VideoFrame frame, Span<float> mask, CancellationToken token) { mask.Fill(Probability); return default; }
        public void Reset() => Resets++;
        public void Dispose() { }
    }
}
