using System.Numerics;
using System.Runtime.InteropServices;
using Veylo.AI;
using Veylo.Core;
using Xunit;

namespace Veylo.Tests;

public sealed class BackgroundEffectsTests
{
    [Theory]
    [InlineData(0, 10, 20, 30)]
    [InlineData(.5f, 132, 10, 15)]
    [InlineData(1, 255, 0, 0)]
    public void RvmBlendsSoftAlphaWithSelectedColor(float alpha, int b, int g, int r)
    {
        using var frame = new VideoFrame(1, 1, 0);
        new MattingCompositor().Compose(frame, [0, 0, 1], [alpha], 1, 1, default, new BackgroundSurface([], 0xff1e140a));
        Assert.InRange((int)frame.Buffer[0], b - 1, b + 1);
        Assert.Equal(g, frame.Buffer[1]); Assert.Equal(r, frame.Buffer[2]); Assert.Equal(255, frame.Buffer[3]);
    }

    [Fact]
    public void TransparentRvmRetainsFullResolutionBackgroundDetail()
    {
        using var frame = new VideoFrame(2, 1, 0);
        uint[] pixels = [0xff0000ff, 0xffff0000];
        new MattingCompositor().Compose(frame, [1, 1, 1], [0], 1, 1, default, new BackgroundSurface(pixels));
        Assert.Equal(pixels, MemoryMarshal.Cast<byte, uint>(frame.Buffer.AsSpan(0, frame.Length)).ToArray());
    }

    [Fact]
    public void ImageUsesCenterCropAndInvalidatesAfterBlurAndReplacement()
    {
        using var source = new BackgroundFrames(3, 1);
        var image = new VideoFrame(3, 1, 0);
        new uint[] { 0xff0000ff, 0xff00ff00, 0xffff0000 }.AsSpan().CopyTo(MemoryMarshal.Cast<byte, uint>(image.Buffer.AsSpan(0, image.Length)));
        source.Publish(image);
        using var target = new VideoFrame(1, 1, 0);
        var renderer = new BackgroundRenderer();
        var selection = new BackgroundSelection(BackgroundKind.Image, Frames: source);
        Assert.Equal(new Vector4(0, 255, 0, 255), renderer.Render(target, selection, default).At(0));
        target.Buffer.AsSpan(0, 4).Fill(100);
        renderer.Render(target, new(BackgroundKind.Blur), default);
        Assert.Equal(new Vector4(0, 255, 0, 255), renderer.Render(target, selection, default).At(0));
        source.Dispose();
        Assert.Equal(new Vector4(32, 32, 32, 255), renderer.Render(target, selection, default).At(0));
        var late = new VideoFrame(3, 1, 0); source.Publish(late);
        Assert.Throws<ObjectDisposedException>(() => late.Buffer);
    }

    [Fact]
    public void BlurPreservesUniformColorAndObservesCancellation()
    {
        using var frame = new VideoFrame(80, 40, 0);
        MemoryMarshal.Cast<byte, uint>(frame.Buffer.AsSpan(0, frame.Length)).Fill(0xff123456);
        var renderer = new BackgroundRenderer();
        var surface = renderer.Render(frame, new(BackgroundKind.Blur), default);
        for (var i = 0; i < 3200; i++) Assert.Equal(new Vector4(86, 52, 18, 255), surface.At(i));
        Assert.Throws<OperationCanceledException>(() => { renderer.Render(frame, new(BackgroundKind.Blur), new CancellationToken(true)); });
    }

    [Fact]
    public void ImageResizeMatchesScalarCenterCropAcrossAspectRatios()
    {
        using var source = new BackgroundFrames(13, 7);
        var image = new VideoFrame(13, 7, 0);
        new Random(51).NextBytes(image.Buffer.AsSpan(0, image.Length));
        var original = image.Buffer.AsSpan(0, image.Length).ToArray(); source.Publish(image);
        var renderer = new BackgroundRenderer();
        foreach (var (width, height) in new[] { (31, 19), (4, 11), (1, 1), (37, 3), (31, 19) })
        {
            using var target = new VideoFrame(width, height, 0);
            var result = renderer.Render(target, new(BackgroundKind.Image, Frames: source), default);
            var scale = Math.Max(width / 13d, height / 7d);
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var sx = Math.Clamp((13 - width / scale) / 2 + (x + .5) / scale - .5, 0, 12);
                var sy = Math.Clamp((7 - height / scale) / 2 + (y + .5) / scale - .5, 0, 6);
                var ix = (int)sx; var iy = (int)sy; var fx = sx - ix; var fy = sy - iy;
                var actual = result.At(y * width + x);
                for (var c = 0; c < 3; c++)
                {
                    double Pixel(int px, int py) => original[(py * 13 + px) * 4 + c];
                    var top = Pixel(ix, iy) * (1 - fx) + Pixel(Math.Min(ix + 1, 12), iy) * fx;
                    var bottom = Pixel(ix, Math.Min(iy + 1, 6)) * (1 - fx) + Pixel(Math.Min(ix + 1, 12), Math.Min(iy + 1, 6)) * fx;
                    Assert.InRange(Math.Abs(actual[c] - Math.Round(top * (1 - fy) + bottom * fy)), 0, 1);
                }
            }
        }
    }

    [Fact]
    public void BlurSpreadsAnImpulseOnlyWithinItsRadius()
    {
        using var frame = new VideoFrame(9, 1, 0);
        frame.Buffer.AsSpan(0, frame.Length).Clear(); frame.Buffer[4 * 4] = 255;
        var surface = new BackgroundRenderer().Render(frame, new(BackgroundKind.Blur, BlurRadius: 1), default);
        for (var x = 0; x < 9; x++) Assert.Equal(x is >= 3 and <= 5 ? 85f : 0f, surface.At(x).X);
    }

    [Fact]
    public void BackgroundSwitchDoesNotResetOrReloadSegmentationModel()
    {
        var model = new FakeModel(); var state = new BackgroundState();
        using var processor = new BackgroundRemovalProcessor(model, backgrounds: state);
        using var frame = new VideoFrame(1, 1, 1);
        processor.Process(frame, default);
        state.Current = new(Color: 0xffff0000);
        processor.Process(frame, default);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, frame.Buffer[..4]);
        Assert.Equal(1, model.Loads); Assert.Equal(0, model.Resets);
    }
    private sealed class FakeModel : IBackgroundRemovalModel
    {
        public int Width => 1; public int Height => 1; public string Provider => "test";
        public int Loads, Resets;
        public void Initialize(CancellationToken token) => Loads++;
        public ModelTiming Predict(VideoFrame frame, Span<float> mask, CancellationToken token) { mask.Clear(); return new(0, 0); }
        public void Reset() => Resets++;
        public void Dispose() { }
    }
}
