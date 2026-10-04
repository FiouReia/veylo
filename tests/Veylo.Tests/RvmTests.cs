using System.Diagnostics;
using Veylo.AI;
using Veylo.Core;
using Xunit;

namespace Veylo.Tests;

public sealed class RvmTests
{
    [Fact]
    public void TransparentUpsamplingPreservesSoftAlphaWithoutColorFringes()
    {
        using var frame = new VideoFrame(3, 1, 0);
        new MattingCompositor().Compose(frame, [1, 0, 0, 0, 0, 1], [1, 0], 2, 1, transparent: true);
        Assert.True(frame.HasAlpha);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 0, 255, 128, 0, 0, 0, 0 },
            frame.Buffer.AsSpan(0, frame.Length).ToArray());
    }
    [Fact]
    public void PreprocessingUsesRgbZeroToOneAndBilinearCoordinates()
    {
        using var frame = new VideoFrame(2, 1, 0);
        new byte[] { 0, 0, 255, 0, 255, 0, 0, 0 }.CopyTo(frame.Buffer, 0);
        var tensor = new float[9];
        RvmModel.PrepareInput(frame, tensor, 3, 1);
        Assert.Equal(new float[] { 1, .5f, 0, 0, 0, 0, 0, .5f, 1 }, tensor);
    }

    [Theory]
    [InlineData(0, 32, 32, 32)]
    [InlineData(.2f, 26, 26, 77)]
    [InlineData(.5f, 16, 16, 144)]
    [InlineData(1, 0, 0, 255)]
    public void CompositionPreservesSoftAlphaAndUsesPredictedForeground(float alpha, byte blue, byte green, byte red)
    {
        using var frame = new VideoFrame(2, 2, 0);
        frame.Buffer.AsSpan(0, frame.Length).Fill(123);
        new MattingCompositor().Compose(frame, new float[] { 1, 0, 0 }, new float[] { alpha }, 1, 1);
        for (var i = 0; i < frame.Length; i += 4)
            Assert.Equal(new byte[] { blue, green, red, 255 }, frame.Buffer.AsSpan(i, 4).ToArray());
    }

    [Fact]
    public void UpsamplingPremultipliedColorAvoidsTransparentForegroundBleed()
    {
        using var frame = new VideoFrame(3, 1, 0);
        new MattingCompositor().Compose(frame, new float[] { 1, 0, 0, 0, 0, 1 }, new float[] { 1, 0 }, 2, 1);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 16, 16, 144, 255, 32, 32, 32, 255 }, frame.Buffer.AsSpan(0, frame.Length).ToArray());
    }

    [Fact]
    public void InvalidAlphaAndCancellationDoNotPublishPixels()
    {
        using var frame = new VideoFrame(1, 1, 0);
        var compositor = new MattingCompositor();
        Assert.Throws<InvalidDataException>(() => compositor.Compose(frame, new float[] { 1, 1, 1 }, new float[] { float.NaN }, 1, 1));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => compositor.Compose(frame, new float[] { 1, 1, 1 }, new float[] { 1 }, 1, 1, cancellation.Token));
    }

    [Fact]
    public void MissingAndCorruptRvmModelsGiveSetupInstructions()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".onnx");
        try
        {
            using var model = new RvmModel(path);
            Assert.Contains("Setup-RvmModel.ps1", Assert.Throws<FileNotFoundException>(() => model.Initialize(default)).Message);
            File.WriteAllBytes(path, new byte[14975696]);
            Assert.Contains("checksum", Assert.Throws<InvalidDataException>(() => model.Initialize(default)).Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    [Trait("Category", "ModelIntegration")]
    public void RealRvmRunsRecurrentlyAndResetsAfterGapFormatChangeAndCancellation()
    {
        using var model = new RvmModel(Path.Combine(AppContext.BaseDirectory, "Models", RvmModel.FileName));
        model.Initialize(default);
        var timestamp = Stopwatch.GetTimestamp();
        using var frame = MakeFrame(64, 64, timestamp);
        model.Predict(frame, default);
        var first = model.Alpha.ToArray();
        Assert.Equal(64 * 64, first.Length);
        Assert.Equal(3 * first.Length, model.Foreground.Length);
        Assert.All(first, value => Assert.InRange(value, 0, 1));
        model.Predict(frame, default); // Feeds four actual recurrent outputs back into the graph.
        model.Reset();
        model.Predict(frame, default);
        AssertClose(first, model.Alpha.ToArray());
        using var gap = MakeFrame(64, 64, timestamp + Stopwatch.Frequency * 2);
        model.Predict(gap, default);
        AssertClose(first, model.Alpha.ToArray());
        using var different = MakeFrame(96, 64, timestamp + Stopwatch.Frequency * 2);
        model.Predict(different, default);
        Assert.Equal(96 * 64, model.Alpha.Length);
        model.Predict(frame, default);
        AssertClose(first, model.Alpha.ToArray());
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => model.Predict(frame, cancelled.Token));
        model.Predict(frame, default);
        AssertClose(first, model.Alpha.ToArray());
    }

    private static VideoFrame MakeFrame(int width, int height, long timestamp)
    {
        var frame = new VideoFrame(width, height, timestamp);
        for (var i = 0; i < frame.Length; i++) frame.Buffer[i] = (byte)(i % 251);
        return frame;
    }
    private static void AssertClose(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++) Assert.InRange(Math.Abs(expected[i] - actual[i]), 0, .00001f);
    }
}
