using Veylo.AI;
using Veylo.Core;
using Xunit;

namespace Veylo.Tests;

public sealed class CompositionEquivalenceTests
{
    [Theory]
    [InlineData(5, 3, 11, 7)]
    [InlineData(11, 7, 5, 3)]
    [InlineData(1, 1, 9, 5)]
    [InlineData(9, 5, 1, 1)]
    public void CachedSimdCompositionMatchesScalarReferenceAcrossFramesAndResizes(int width, int height, int targetWidth, int targetHeight)
    {
        var random = new Random(123);
        var compositor = new MattingCompositor();
        for (var pass = 0; pass < 3; pass++)
        {
            var count = width * height;
            var alpha = Enumerable.Range(0, count).Select(_ => random.NextSingle()).ToArray();
            var color = Enumerable.Range(0, count * 3).Select(_ => random.NextSingle()).ToArray();
            using var frame = new VideoFrame(targetWidth + pass, targetHeight + pass, 0);
            compositor.Compose(frame, color, alpha, width, height);
            // Independent scalar reference: compose four source corners then interpolate each channel.
            for (var y = 0; y < frame.Height; y++)
            for (var x = 0; x < frame.Width; x++)
            {
                var sx = Math.Clamp((x + .5f) * width / frame.Width - .5f, 0, width - 1);
                var sy = Math.Clamp((y + .5f) * height / frame.Height - .5f, 0, height - 1);
                var x0 = (int)sx; var x1 = Math.Min(x0 + 1, width - 1);
                var y0 = (int)sy; var y1 = Math.Min(y0 + 1, height - 1);
                var fx = sx - x0; var fy = sy - y0;
                for (var c = 0; c < 3; c++)
                {
                    float At(int xx, int yy)
                    {
                        var index = yy * width + xx;
                        return 255 * color[c * count + index] * alpha[index] + 32 * (1 - alpha[index]);
                    }
                    var upper = At(x0, y0) * (1 - fx) + At(x1, y0) * fx;
                    var lower = At(x0, y1) * (1 - fx) + At(x1, y1) * fx;
                    var expected = (int)MathF.Round(upper * (1 - fy) + lower * fy);
                    Assert.InRange(Math.Abs(frame.Buffer[y * frame.Stride + x * 4 + 2 - c] - expected), 0, 1);
                }
                Assert.Equal(255, frame.Buffer[y * frame.Stride + x * 4 + 3]);
            }
        }
    }

    [Fact]
    [Trait("Category", "ModelIntegration")]
    public void UnavailableAdapterFallsBackToWorkingCpuWithReportedReason()
    {
        Exception? reported = null;
        var settings = new InferenceSettings(InferenceBackend.Automatic, int.MaxValue, FallbackReporter: error => reported = error);
        using var model = new PPHumanSegModel(Path.Combine(AppContext.BaseDirectory, "Models", PPHumanSegModel.FileName), settings);
        model.Initialize(default);
        Assert.StartsWith("CPU fallback", model.Provider);
        Assert.NotNull(reported);
        using var frame = new VideoFrame(1, 1, 0);
        frame.Buffer.AsSpan(0, frame.Length).Clear();
        var mask = new float[model.Width * model.Height];
        model.Predict(frame, mask, default);
        Assert.All(mask, value => Assert.InRange(value, 0, 1));
    }
}
