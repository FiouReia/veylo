using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Veylo.Core;

namespace Veylo.App;

/// <summary>Encoder boundary allows another codec/container (including alpha or future audio) without changing capture.</summary>
public interface IRecordingEncoder : IAsyncDisposable
{
    Task WriteAsync(VideoFrame frame);
    Task FinishAsync();
}

public sealed class FfmpegRecordingEncoder : IRecordingEncoder
{
    private readonly Process _process;
    private readonly Task<string> _errors;
    private readonly string _partial, _final;
    public FfmpegRecordingEncoder(int width, int height, int fps, bool highQuality, string path, string? executable = null)
    {
        executable ??= Path.Combine(AppContext.BaseDirectory, "FFmpeg", "ffmpeg.exe");
        if (!File.Exists(executable)) throw new FileNotFoundException("Install FFmpeg with scripts/Setup-FFmpeg.ps1 and rebuild to enable recording.");
        _final = path; _partial = path + ".partial.mp4";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (new FileStream(_partial, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        _process = new Process { StartInfo = new ProcessStartInfo(executable)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true } };
        // H.264/yuv420p cannot retain alpha. The recorder flattens its owned copy to #202020.
        foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-filter_threads", "1",
            "-f", "rawvideo", "-pixel_format", "bgra", "-video_size", $"{width}x{height}", "-framerate", fps.ToString(CultureInfo.InvariantCulture),
            "-i", "pipe:0", "-an", "-c:v", "libx264", "-preset", "ultrafast", "-crf", highQuality ? "18" : "23", "-threads", "2",
            "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2:color=0x202020", "-pix_fmt", "yuv420p", "-movflags", "+faststart", "-f", "mp4", _partial })
            _process.StartInfo.ArgumentList.Add(argument);
        try { _process.Start(); _errors = DrainAsync(_process.StandardError); }
        catch { _process.Dispose(); File.Delete(_partial); throw; }
    }
    public async Task WriteAsync(VideoFrame frame)
    {
        if (_process.HasExited) throw new IOException("Video encoder exited: " + await _errors);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await _process.StandardInput.BaseStream.WriteAsync(frame.Buffer.AsMemory(0, frame.Length), timeout.Token);
    }
    public async Task FinishAsync()
    {
        _process.StandardInput.Close(); // EOF flushes encoder and writes the MP4 index.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await _process.WaitForExitAsync(timeout.Token);
        var detail = await _errors;
        if (_process.ExitCode != 0) throw new IOException("Video finalization failed: " + detail);
        if (new FileInfo(_partial).Length == 0) throw new IOException("Encoder produced an empty video.");
        File.Move(_partial, _final); // Never overwrite a pre-existing file.
    }
    private static async Task<string> DrainAsync(StreamReader reader)
    {
        var tail = new StringBuilder(); var buffer = new char[1024]; int count;
        while ((count = await reader.ReadAsync(buffer)) > 0)
        { tail.Append(buffer, 0, count); if (tail.Length > 4096) tail.Remove(0, tail.Length - 4096); }
        return tail.ToString().Trim();
    }
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync();
            await _errors;
        }
        finally { _process.Dispose(); }
    }
}
