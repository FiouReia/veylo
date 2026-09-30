using System.Runtime.InteropServices;

namespace Veylo.Core;

public static class VideoProcessors
{
    public static IVideoProcessor Original { get; } = new OriginalProcessor();
    public static IVideoProcessor HorizontalFlip { get; } = new HorizontalFlipProcessor();
    public static IVideoProcessor Grayscale { get; } = new GrayscaleProcessor();
    public static IReadOnlyList<IVideoProcessor> All { get; } =
        Array.AsReadOnly(new[] { Original, HorizontalFlip, Grayscale });

    private sealed class OriginalProcessor : IVideoProcessor
    {
        public string Name => "Original";
        public override string ToString() => Name;
        public void Process(VideoFrame frame, CancellationToken cancellationToken) => cancellationToken.ThrowIfCancellationRequested();
    }

    private sealed class HorizontalFlipProcessor : IVideoProcessor
    {
        public string Name => "Horizontal Flip";
        public override string ToString() => Name;
        public void Process(VideoFrame frame, CancellationToken cancellationToken)
        {
            var pixels = MemoryMarshal.Cast<byte, uint>(frame.Buffer.AsSpan(0, frame.Length));
            for (var y = 0; y < frame.Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = pixels.Slice(y * frame.Width, frame.Width);
                for (var left = 0; left < row.Length / 2; left++)
                {
                    var right = row.Length - left - 1;
                    (row[left], row[right]) = (row[right], row[left]);
                }
            }
        }
    }

    private sealed class GrayscaleProcessor : IVideoProcessor
    {
        public string Name => "Grayscale";
        public override string ToString() => Name;
        public void Process(VideoFrame frame, CancellationToken cancellationToken)
        {
            var pixels = frame.Buffer.AsSpan(0, frame.Length);
            for (var y = 0; y < frame.Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = pixels.Slice(y * frame.Stride, frame.Stride);
                for (var x = 0; x < row.Length; x += 4)
                {
                    // Integer BT.601-style luma approximation; retain each pixel's alpha.
                    var value = (byte)((29 * row[x] + 150 * row[x + 1] + 77 * row[x + 2] + 128) >> 8);
                    row[x] = row[x + 1] = row[x + 2] = value;
                }
            }
        }
    }
}
