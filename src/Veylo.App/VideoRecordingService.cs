using System.Diagnostics;
using Veylo.Core;

namespace Veylo.App;

public sealed record RecordingMetrics(long Received, long Written, long Dropped, long Repeated, int QueueDepth, TimeSpan Elapsed);

public sealed class VideoRecordingService(ProcessedFrameHub frames) : IAsyncDisposable
{
    private readonly SemaphoreSlim _operations = new(1, 1);
    private RecordingRun? _run;
    private bool _disposed;
    public bool IsRecording => Volatile.Read(ref _run)?.Accepting == true;
    public bool IsFinalizing => Volatile.Read(ref _run) is { Accepting: false, Finished: false };
    public RecordingMetrics? Metrics => Volatile.Read(ref _run)?.Metrics;
    public string? SavedPath => Volatile.Read(ref _run)?.SavedPath;
    public string? Failure => Volatile.Read(ref _run)?.Failure;
    public string? CompletionReason => Volatile.Read(ref _run)?.Reason;
    public async Task StartAsync(string directory, int fps, bool highQuality, bool requireAlpha = false,
        Func<int, int, int, bool, string, IRecordingEncoder>? encoderFactory = null)
    {
        if (fps is not (15 or 30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
        await _operations.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsRecording || IsFinalizing) throw new InvalidOperationException("Finish the current recording first.");
            if (_run is not null) { frames.Detach(_run); await _run.CompleteAsync("Recording stopped"); }
            var path = CapturePaths.NewPath(directory, "Video", ".mp4");
            var snapshot = frames.Snapshot(requireAlpha);
            var run = new RecordingRun(snapshot, fps, highQuality, path, encoderFactory ?? ((w, h, rate, quality, file) => new FfmpegRecordingEncoder(w, h, rate, quality, file)));
            Volatile.Write(ref _run, run);
            try { frames.Attach(run); await run.Ready; }
            catch { frames.Detach(run); await run.CompleteAsync("Recording startup failed"); throw; }
        }
        finally { _operations.Release(); }
    }
    public async Task StopAsync()
    {
        await _operations.WaitAsync();
        try { if (_run is { } run) { frames.Detach(run); await run.CompleteAsync("Recording stopped"); } }
        finally { _operations.Release(); }
    }
    public async ValueTask DisposeAsync()
    {
        await _operations.WaitAsync();
        try { _disposed = true; }
        finally { _operations.Release(); }
        await StopAsync();
    }

    private sealed class RecordingRun : IProcessedFrameConsumer
    {
        private readonly object _gate = new();
        private readonly LatestFrameBuffer _queue = new();
        private readonly CancellationTokenSource _wake = new();
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task _worker;
        private readonly int _width, _height, _fps;
        private readonly long _start = Stopwatch.GetTimestamp();
        private long _stop, _written, _repeated;
        private bool _accepting = true, _finished;
        private string? _failure, _savedPath, _reason;
        public Task Ready => _ready.Task;
        public bool Accepting { get { lock (_gate) return _accepting; } }
        public bool Finished { get { lock (_gate) return _finished; } }
        public string? Failure => Volatile.Read(ref _failure);
        public string? SavedPath => Volatile.Read(ref _savedPath);
        public string? Reason => Volatile.Read(ref _reason);
        public RecordingMetrics Metrics
        {
            get
            {
                var queued = _queue.Sample(); var stop = Interlocked.Read(ref _stop);
                return new(queued.Captured, Interlocked.Read(ref _written), queued.Dropped,
                    Interlocked.Read(ref _repeated), queued.QueueDepth, Stopwatch.GetElapsedTime(_start, stop == 0 ? Stopwatch.GetTimestamp() : stop));
            }
        }
        public RecordingRun(VideoFrame first, int fps, bool quality, string path,
            Func<int, int, int, bool, string, IRecordingEncoder> factory)
        {
            _width = first.Width; _height = first.Height; _fps = fps;
            _worker = Task.Run(() => EncodeAsync(first, quality, path, factory));
        }
        public void Publish(VideoFrame frame)
        {
            lock (_gate)
            {
                if (!_accepting) return;
                try
                {
                    if (frame.Width != _width || frame.Height != _height) throw new InvalidOperationException("Frame dimensions changed during recording.");
                    _queue.Publish(frame.Clone());
                }
                catch (Exception error) { _failure = error.Message; StopLocked("Recording interrupted"); }
            }
        }
        private void StopLocked(string reason)
        {
            if (!_accepting) return;
            _accepting = false; _stop = Stopwatch.GetTimestamp(); _reason = reason; _wake.Cancel();
        }
        public Task CompleteAsync(string reason)
        { lock (_gate) { StopLocked(reason); return _worker; } }
        private async Task EncodeAsync(VideoFrame first, bool quality, string path,
            Func<int, int, int, bool, string, IRecordingEncoder> factory)
        {
            VideoFrame current = first;
            try
            {
                await using var encoder = factory(_width, _height, _fps, quality, path);
                current.Flatten();
                while (true)
                {
                    if (Failure is { } failure) throw new InvalidOperationException(failure);
                    var fresh = _queue.Take();
                    if (fresh is not null) { current.Dispose(); current = fresh; current.Flatten(); }
                    var stop = Interlocked.Read(ref _stop);
                    var elapsed = Stopwatch.GetElapsedTime(_start, stop == 0 ? Stopwatch.GetTimestamp() : stop).TotalSeconds;
                    var target = Math.Max(1L, (long)Math.Ceiling(elapsed * _fps));
                    // A raw-video pipe has no per-frame timestamps: bound catch-up rather than silently compressing time.
                    if (target - _written > _fps * 2) throw new TimeoutException("Encoder fell more than two seconds behind. Lower recording frame rate or resolution.");
                    while (_written < target)
                    {
                        await encoder.WriteAsync(current);
                        if (fresh is null && _written > 0) Interlocked.Increment(ref _repeated);
                        fresh = null; Interlocked.Increment(ref _written); _ready.TrySetResult();
                    }
                    if (stop != 0) break;
                    var wait = Math.Max(1, (int)((_written / (double)_fps - Stopwatch.GetElapsedTime(_start).TotalSeconds) * 1000));
                    try { await Task.Delay(wait, _wake.Token); }
                    catch (OperationCanceledException) { }
                }
                await encoder.FinishAsync();
                Volatile.Write(ref _savedPath, path);
            }
            catch (Exception error)
            {
                Volatile.Write(ref _failure, error.Message + " Incomplete output, if created: " + path + ".partial.mp4");
                _ready.TrySetException(error);
            }
            finally
            {
                current.Dispose();
                lock (_gate)
                {
                    if (_stop == 0) _stop = Stopwatch.GetTimestamp();
                    _accepting = false; _finished = true; _queue.Dispose(); _wake.Dispose();
                }
            }
        }
    }
}
