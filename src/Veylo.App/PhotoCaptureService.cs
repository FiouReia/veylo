using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Veylo.Core;

namespace Veylo.App;

public sealed class PhotoCaptureService(ProcessedFrameHub frames)
{
    private readonly SemaphoreSlim _saving = new(1, 1);
    public async Task<string> TakeAsync(string directory, bool requireAlpha = false)
    {
        if (!await _saving.WaitAsync(0)) throw new InvalidOperationException("A photo is still being saved.");
        try
        {
            using var frame = frames.Snapshot(requireAlpha);
            return await Task.Run(() => Save(frame, directory));
        }
        finally { _saving.Release(); }
    }
    private static string Save(VideoFrame frame, string directory)
    {
        Directory.CreateDirectory(Path.GetFullPath(directory));
        var path = CapturePaths.NewPath(directory, "Photo", ".png");
        // Bgr32 deliberately ignores uninitialized camera alpha; Bgra32 preserves the canonical matte.
        var bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96,
            frame.HasAlpha ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, frame.Buffer, frame.Stride);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try { encoder.Save(stream); stream.Flush(true); }
        catch { stream.Dispose(); File.Delete(path); throw; }
        return path;
    }
}

public static class CapturePaths
{
    public static string Photos => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Veylo");
    public static string Videos => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Veylo");
    public static string NewPath(string directory, string kind, string extension) =>
        Path.Combine(Path.GetFullPath(directory), $"Veylo_{kind}_{DateTime.Now:yyyy-MM-dd_HHmmss}_{Guid.NewGuid():N}{extension}");
}
