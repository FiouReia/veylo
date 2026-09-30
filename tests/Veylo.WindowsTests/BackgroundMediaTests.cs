using System.Diagnostics;
using System.IO;
using Veylo.App;
using Xunit;

namespace Veylo.WindowsTests;

public sealed class BackgroundMediaTests
{
    [Fact]
    public void ImageLoadRejectsCorruptDataAndReleasesFile()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "invalid image");
            Assert.ThrowsAny<Exception>(() => BackgroundControls.LoadImage(path));
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MissingVideoAndExecutableAreActionable()
    {
        Assert.Throws<FileNotFoundException>(() => new VideoBackgroundDecoder(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mp4")));
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mp4");
        try { File.WriteAllText(path, "invalid"); Assert.Throws<FileNotFoundException>(() => new VideoBackgroundDecoder(path, "missing-ffmpeg.exe")); }
        finally { File.Delete(path); }
    }

    [Fact]
    [Trait("Category", "MediaIntegration")]
    public async Task VideoAdvancesLoopsAndStopsAndCorruptInputFails()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "FFmpeg", "ffmpeg.exe");
        Assert.True(File.Exists(exe), "Run Setup-FFmpeg.ps1 and rebuild for media integration tests.");
        var directory = Path.Combine(Path.GetTempPath(), "Veylo media " + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "loop with spaces.mp4");
        try
        {
            using var generator = new Process { StartInfo = new(exe) { UseShellExecute = false, CreateNoWindow = true } };
            foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=size=160x90:rate=15", "-t", "0.4", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-y", path }) generator.StartInfo.ArgumentList.Add(arg);
            generator.Start(); await generator.WaitForExitAsync(); Assert.Equal(0, generator.ExitCode);
            var decoder = new VideoBackgroundDecoder(path, exe);
            try
            {
                await decoder.Ready.WaitAsync(TimeSpan.FromSeconds(20));
                var first = new byte[640 * 360 * 4]; Assert.True(decoder.Frames.Copy(first));
                var version = decoder.Frames.Version;
                var next = new byte[first.Length]; var changed = false;
                for (var i = 0; i < 5 && !changed; i++)
                { await Task.Delay(90); decoder.Frames.Copy(next); changed = !first.AsSpan().SequenceEqual(next); }
                Assert.True(changed, "Decoded content must advance, not just repeat a frozen frame.");
                await Task.Delay(1200);
                Assert.True(decoder.Frames.Version > version + 6, "Video must continue beyond the short clip's end.");
                Assert.Null(decoder.Error);
            }
            finally { await decoder.DisposeAsync(); }
            Assert.False(decoder.Frames.Copy(new byte[640 * 360 * 4]));
            var cancelled = new VideoBackgroundDecoder(path, exe);
            await cancelled.DisposeAsync();
            try { await cancelled.Ready; } catch (OperationCanceledException) { }
            File.WriteAllText(path, "corrupt video");
            await using var corrupt = new VideoBackgroundDecoder(path, exe);
            await Assert.ThrowsAsync<InvalidDataException>(() => corrupt.Ready.WaitAsync(TimeSpan.FromSeconds(20)));
        }
        finally { File.Delete(path); Directory.Delete(directory); }
    }
}
