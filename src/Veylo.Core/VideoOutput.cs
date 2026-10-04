using System.Diagnostics;

namespace Veylo.Core;

/// <summary>A worker-owned output. Write borrows a frame; it must not retain or dispose it.</summary>
public interface IVideoSink : IDisposable
{
    void Write(VideoFrame frame, CancellationToken token);
}

public sealed record VideoOutputMetrics(long Published, long Written, long Dropped, int QueueDepth, double WriteMs);

/// <summary>Independent capacity-one output. Sink failures are captured here, never sent to capture.</summary>
public sealed class VideoOutput : IAsyncDisposable
{
    private readonly SemaphoreSlim _operations = new(1, 1);
    private OutputRun? _run;
    private Exception? _failure;
    private bool _disposed;
    public bool IsRunning => Volatile.Read(ref _run) is { Accepting: true };
    public Exception? Failure => Volatile.Read(ref _failure) ?? Volatile.Read(ref _run)?.Failure;
    public VideoOutputMetrics? Metrics => Volatile.Read(ref _run)?.Metrics;

    public async Task StartAsync(Func<IVideoSink> createSink)
    {
        await _operations.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsRunning) throw new InvalidOperationException("Virtual output is already running.");
            if (_run is not null) await _run.StopAsync().ConfigureAwait(false);
            Volatile.Write(ref _failure, null);
            var run = new OutputRun(createSink);
            Volatile.Write(ref _run, run);
            try { await run.Ready.ConfigureAwait(false); }
            catch (Exception error)
            {
                Volatile.Write(ref _failure, error);
                await run.StopAsync().ConfigureAwait(false);
                Volatile.Write(ref _run, null);
                throw;
            }
        }
        finally { _operations.Release(); }
    }

    /// <summary>Borrows the immutable processed frame only long enough to copy it.</summary>
    public void Publish(VideoFrame frame) => Volatile.Read(ref _run)?.Publish(frame);

    public async Task StopAsync()
    {
        await _operations.WaitAsync().ConfigureAwait(false);
        try
        {
            var run = Interlocked.Exchange(ref _run, null);
            if (run is not null)
            {
                await run.StopAsync().ConfigureAwait(false);
                if (run.Failure is { } error) Volatile.Write(ref _failure, error);
            }
        }
        finally { _operations.Release(); }
    }
    public async ValueTask DisposeAsync()
    {
        await _operations.WaitAsync().ConfigureAwait(false);
        try { _disposed = true; }
        finally { _operations.Release(); }
        await StopAsync().ConfigureAwait(false);
    }

    private sealed class OutputRun
    {
        private readonly object _gate = new();
        private readonly LatestFrameBuffer _frames = new();
        private readonly AutoResetEvent _signal = new(false);
        private readonly CancellationTokenSource _cancel = new();
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task _worker;
        private bool _accepting = true;
        private Task? _stop;
        private Exception? _failure;
        private long _written, _ticks, _failedFrames;
        public bool Accepting { get { lock (_gate) return _accepting; } }
        public Exception? Failure => Volatile.Read(ref _failure);
        public Task Ready => _ready.Task;
        public VideoOutputMetrics Metrics
        {
            get
            {
                var sample = _frames.Sample(); var written = Interlocked.Read(ref _written);
                return new(sample.Captured, written, sample.Dropped + Interlocked.Read(ref _failedFrames), sample.QueueDepth,
                    written == 0 ? 0 : Interlocked.Read(ref _ticks) * 1000d / Stopwatch.Frequency / written);
            }
        }
        public OutputRun(Func<IVideoSink> createSink) => _worker = Task.Factory.StartNew(() => Run(createSink),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        public void Publish(VideoFrame frame)
        {
            lock (_gate)
            {
                if (!_accepting) return;
                VideoFrame? copy = null;
                try
                {
                    copy = new(frame.Width, frame.Height, frame.ArrivalTimestamp) { HasAlpha = frame.HasAlpha };
                    frame.Buffer.AsSpan(0, frame.Length).CopyTo(copy.Buffer);
                    _frames.Publish(copy); copy = null; _signal.Set();
                }
                catch (Exception error)
                {
                    copy?.Dispose(); Volatile.Write(ref _failure, error);
                    _accepting = false; _cancel.Cancel(); _signal.Set();
                }
            }
        }
        private void Run(Func<IVideoSink> createSink)
        {
            try
            {
                using var sink = createSink();
                _ready.TrySetResult();
                while (true)
                {
                    _signal.WaitOne(); _cancel.Token.ThrowIfCancellationRequested();
                    using var frame = _frames.Take();
                    if (frame is null) continue;
                    var start = Stopwatch.GetTimestamp();
                    try { sink.Write(frame, _cancel.Token); }
                    catch { Interlocked.Increment(ref _failedFrames); throw; }
                    Interlocked.Add(ref _ticks, Stopwatch.GetTimestamp() - start);
                    Interlocked.Increment(ref _written);
                }
            }
            catch (OperationCanceledException) when (_cancel.IsCancellationRequested) { _ready.TrySetCanceled(); }
            catch (Exception error) { Volatile.Write(ref _failure, error); _ready.TrySetException(error); }
            finally { lock (_gate) { _accepting = false; _frames.Dispose(); } }
        }
        public Task StopAsync()
        {
            lock (_gate)
            {
                if (_stop is not null) return _stop;
                _accepting = false; _frames.Dispose(); _cancel.Cancel(); _signal.Set();
                return _stop = JoinAsync();
            }
        }
        private async Task JoinAsync()
        {
            await _worker.ConfigureAwait(false);
            lock (_gate) { _cancel.Dispose(); _signal.Dispose(); }
        }
    }
}
