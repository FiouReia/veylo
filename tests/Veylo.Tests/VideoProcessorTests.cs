using System.Runtime.InteropServices;
using Veylo.Core;
using Xunit;

namespace Veylo.Tests;

public sealed class VideoProcessorTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void FlipReversesEachRowIncludingAlphaWithoutCrossingRows(int width)
    {
        using var frame = new VideoFrame(width, 2, 123);
        var original = Enumerable.Range(0, frame.Length).Select(i => (byte)i).ToArray();
        original.CopyTo(frame.Buffer, 0);
        VideoProcessors.HorizontalFlip.Process(frame, default);
        for (var y = 0; y < frame.Height; y++)
            for (var x = 0; x < width; x++)
                Assert.Equal(original.AsSpan(y * frame.Stride + x * 4, 4).ToArray(),
                    frame.Buffer.AsSpan(y * frame.Stride + (width - x - 1) * 4, 4).ToArray());
        VideoProcessors.HorizontalFlip.Process(frame, default);
        Assert.Equal(original, frame.Buffer.Take(frame.Length));
        Assert.Equal(123, frame.ArrivalTimestamp);
    }

    [Fact]
    public void GrayscaleUsesBgraOrderAndPreservesAlpha()
    {
        using var frame = new VideoFrame(4, 1, 0);
        byte[] pixels = [0, 0, 255, 1, 0, 255, 0, 2, 255, 0, 0, 3, 255, 255, 255, 4];
        pixels.CopyTo(frame.Buffer, 0);
        VideoProcessors.Grayscale.Process(frame, default);
        byte[] expected = [77, 77, 77, 1, 149, 149, 149, 2, 29, 29, 29, 3, 255, 255, 255, 4];
        Assert.Equal(expected, frame.Buffer.Take(frame.Length));
    }

    [Fact]
    public void OriginalDoesNotAlterBytesAndAllProcessorsHonorCancellation()
    {
        using var frame = new VideoFrame(3, 2, 0);
        frame.Buffer.AsSpan(0, frame.Length).Fill(73);
        var array = frame.Buffer;
        VideoProcessors.Original.Process(frame, default);
        Assert.Same(array, frame.Buffer);
        Assert.All(frame.Buffer.Take(frame.Length), value => Assert.Equal(73, value));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        foreach (var processor in VideoProcessors.All)
            Assert.ThrowsAny<OperationCanceledException>(() => processor.Process(frame, cancelled.Token));
        Assert.All(frame.Buffer.Take(frame.Length), value => Assert.Equal(73, value));
    }
}
