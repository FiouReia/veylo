using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Veylo.App;
using Veylo.Core;
using Xunit;

namespace Veylo.WindowsTests;

public sealed class CaptureTests
{
    [Fact]
    public async Task SnapshotSurvivesReplacementAndStopAndPngPreservesSmoothAlpha()
    {
        await using var hub = new ProcessedFrameHub();
        hub.Begin();
        using var frame = new VideoFrame(3, 1, Stopwatch.GetTimestamp()) { HasAlpha = true };
        byte[] pixels = [10,20,30,0, 40,50,60,128, 70,80,90,255];
        pixels.CopyTo(frame.Buffer, 0);
        hub.Publish(frame);
        using var snapshot = hub.Snapshot(true);
        var directory = Path.Combine(Path.GetTempPath(), "Veylo-capture-" + Guid.NewGuid());
        try
        {
            var path = await new PhotoCaptureService(hub).TakeAsync(directory, true);
            using var stream = File.OpenRead(path);
            var decoded = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            var converted = new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0);
            var actual = new byte[12]; converted.CopyPixels(actual, 12, 0);
            Assert.Equal(3, decoded.PixelWidth);
            Assert.Equal(pixels, actual);
            frame.Buffer[0] = 200; hub.Publish(frame);
            await hub.EndAsync();
            Assert.Equal(10, snapshot.Buffer[0]);
            Assert.False(hub.HasFrame());
            Assert.Throws<InvalidOperationException>(() => hub.Snapshot());
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task CameraEndFinalizesRecordingAndFlattensOnlyOwnedCopies()
    {
        await using var hub = new ProcessedFrameHub();
        await using var recorder = new VideoRecordingService(hub);
        hub.Begin();
        using var frame = new VideoFrame(2, 2, Stopwatch.GetTimestamp()) { HasAlpha = true };
        frame.Buffer.AsSpan(0, frame.Length).Clear();
        hub.Publish(frame);
        var encoder = new InspectEncoder();
        await recorder.StartAsync(Path.GetTempPath(), 30, true, true, (_, _, _, _, _) => encoder);
        for (var i = 0; i < 100; i++) hub.Publish(frame);
        await Task.Delay(120);
        await hub.EndAsync("Camera changed");
        Assert.True(encoder.Finished);
        Assert.False(recorder.IsRecording);
        Assert.Null(recorder.Failure);
        Assert.True(recorder.Metrics!.Dropped > 0);
        Assert.Equal(0, recorder.Metrics.QueueDepth);
        Assert.True(encoder.Writes > 0);
        Assert.Equal(0, frame.Buffer[0]);
        Assert.True(frame.HasAlpha);
    }

    [Fact]
    public async Task EncoderFailureDoesNotStopFramePublication()
    {
        await using var hub = new ProcessedFrameHub();
        await using var recorder = new VideoRecordingService(hub);
        hub.Begin();
        using var frame = new VideoFrame(2, 2, Stopwatch.GetTimestamp());
        hub.Publish(frame);
        await Assert.ThrowsAsync<IOException>(() => recorder.StartAsync(Path.GetTempPath(), 30, true,
            encoderFactory: (_, _, _, _, _) => throw new IOException("Disk unavailable")));
        hub.Publish(frame);
        Assert.True(hub.HasFrame());
        Assert.Contains("Disk unavailable", recorder.Failure);
    }

    [Fact]
    public async Task RealEncoderProducesDecodableSilentMp4WithOddDimensions()
    {
        var directory = Path.Combine(Path.GetTempPath(), "Veylo-codec-" + Guid.NewGuid());
        var path = Path.Combine(directory, "test.mp4");
        try
        {
            using var frame = new VideoFrame(65, 49, Stopwatch.GetTimestamp());
            frame.Buffer.AsSpan(0, frame.Length).Fill(128);
            frame.Flatten();
            await using (var encoder = new FfmpegRecordingEncoder(65, 49, 30, true, path))
            {
                for (var i = 0; i < 60; i++) await encoder.WriteAsync(frame);
                await encoder.FinishAsync();
            }
            Assert.True(new FileInfo(path).Length > 1000);
            Assert.False(File.Exists(path + ".partial.mp4"));
            var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "FFmpeg", "ffmpeg.exe"))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var arg in new[] { "-hide_banner", "-i", path, "-f", "null", "-" }) info.ArgumentList.Add(arg);
            using var process = Process.Start(info)!;
            var detail = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.Equal(0, process.ExitCode);
            Assert.Contains("66x50", detail);
            Assert.Contains("00:00:02.00", detail);
            Assert.DoesNotContain("Audio:", detail);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task RapidPhotosAreBoundedAndSuccessfulPathsAreUnique()
    {
        await using var hub = new ProcessedFrameHub();
        hub.Begin();
        using var frame = new VideoFrame(640, 480, Stopwatch.GetTimestamp());
        frame.Buffer.AsSpan(0, frame.Length).Clear();
        hub.Publish(frame);
        var directory = Path.Combine(Path.GetTempPath(), "Veylo-burst-" + Guid.NewGuid());
        try
        {
            var photos = new PhotoCaptureService(hub);
            var attempts = Enumerable.Range(0, 20).Select(async _ =>
            {
                try { return await photos.TakeAsync(directory); }
                catch (InvalidOperationException) { return null; }
            });
            var saved = (await Task.WhenAll(attempts)).Where(path => path is not null).ToArray();
            Assert.NotEmpty(saved);
            Assert.Equal(saved.Length, saved.Distinct().Count());
            Assert.Equal(saved.Length, Directory.GetFiles(directory, "*.png").Length);
            using var stream = File.OpenRead(saved[0]!);
            var decoded = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            var converted = new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0);
            var actual = new byte[640 * 480 * 4]; converted.CopyPixels(actual, 640 * 4, 0);
            Assert.Equal(255, actual[3]); // Raw camera alpha is ignored.
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
    private sealed class InspectEncoder : IRecordingEncoder
    {
        public int Writes;
        public bool Finished;
        public Task WriteAsync(VideoFrame frame)
        {
            Assert.False(frame.HasAlpha);
            Assert.Equal(32, frame.Buffer[0]);
            Assert.Equal(255, frame.Buffer[3]);
            Writes++;
            return Task.CompletedTask;
        }
        public Task FinishAsync() { Finished = true; return Task.CompletedTask; }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
