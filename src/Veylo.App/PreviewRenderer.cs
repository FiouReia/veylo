using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Veylo.Core;

namespace Veylo.App;

public sealed class PreviewRenderer
{
    public WriteableBitmap? Bitmap { get; private set; }
    public bool Present(LatestFrameBuffer frames)
    {
        using var frame = frames.Take();
        if (frame is null) return false;
        var changed = Bitmap is null || Bitmap.PixelWidth != frame.Width || Bitmap.PixelHeight != frame.Height;
        if (changed) Bitmap = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null);
        Bitmap!.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Buffer, frame.Stride, 0);
        frames.Presented(frame);
        return changed;
    }
    public void Clear() => Bitmap = null;
}
