using System.Diagnostics;
using System.IO;
using System.Text;
using Veylo.Core;

namespace Veylo.App;

/// <summary>One cancellable process and one latest decoded frame; no audio or unbounded frame queues.</summary>
public sealed class VideoBackgroundDecoder : IAsyncDisposable
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly Task _task;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _error;
    public BackgroundFrames Frames { get; } = new(640, 360);
    public string? Error => Volatile.Read(ref _error);
    public Task Ready => _ready.Task;
    public VideoBackgroundDecoder(string path, string? executable = null)
    {
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath)) throw new FileNotFoundException("Background video does not exist.", fullPath);
        if (!new[] { ".mp4", ".mov", ".mkv", ".webm", ".avi" }.Contains(Path.GetExtension(fullPath).ToLowerInvariant()))
            throw new ArgumentException("Choose an MP4, MOV, MKV, WebM or AVI video.");
        executable ??= Path.Combine(AppContext.BaseDirectory, "FFmpeg", "ffmpeg.exe");
        if (!File.Exists(executable)) throw new FileNotFoundException("Run scripts/Setup-FFmpeg.ps1 and rebuild to enable video backgrounds.");
        _task = Task.Run(() => DecodeAsync(executable, fullPath, _cancel.Token));
    }
    private async Task DecodeAsync(string executable, string path, CancellationToken token)
    {
        using var process = new Process { StartInfo = new ProcessStartInfo(executable)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
        foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-stream_loop", "-1", "-re",
            "-protocol_whitelist", "file,pipe", "-format_whitelist", "mov,matroska,webm,avi", "-threads", "2", "-filter_threads", "1",
            "-max_pixels", "16777216", "-i", path, "-map", "0:v:0", "-an", "-sn", "-dn", "-vf",
            "fps=15,scale=640:360:force_original_aspect_ratio=increase,crop=640:360,setsar=1", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1" })
            process.StartInfo.ArgumentList.Add(argument);
        Task<string>? errors = null;
        try
        {
            process.Start();
            errors = DrainAsync(process.StandardError);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                VideoFrame? frame = new(640, 360, Stopwatch.GetTimestamp());
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(15));
                    await process.StandardOutput.BaseStream.ReadExactlyAsync(frame.Buffer.AsMemory(0, frame.Length), timeout.Token);
                    Frames.Publish(frame); frame = null;
                    _ready.TrySetResult();
                }
                finally { frame?.Dispose(); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { _ready.TrySetCanceled(token); }
        catch (Exception error)
        {
            Volatile.Write(ref _error, "Video background failed: " + error.Message);
            _ready.TrySetException(new InvalidDataException(Error, error));
        }
        finally
        {
            try { if (process.Id != 0 && !process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            try { await process.WaitForExitAsync(); } catch (InvalidOperationException) { }
            if (errors is not null)
            {
                var detail = await errors;
                if (Error is not null && detail.Length > 0) Volatile.Write(ref _error, Error + " " + detail);
            }
        }
    }
    private static async Task<string> DrainAsync(StreamReader reader)
    {
        var tail = new StringBuilder(); var buffer = new char[1024]; int count;
        while ((count = await reader.ReadAsync(buffer)) > 0)
        { tail.Append(buffer, 0, count); if (tail.Length > 4096) tail.Remove(0, tail.Length - 4096); }
        return tail.ToString().Trim();
    }
    public void RequestStop() => _cancel.Cancel();
    public async ValueTask DisposeAsync()
    { await _cancel.CancelAsync(); await _task; Frames.Dispose(); _cancel.Dispose(); }
}
