using System.Diagnostics;

namespace Veylo.Core;

public sealed record PipelineMetrics(long Captured, long Processed, long Presented,
    long InputDropped, long PreviewDropped, long ProcessingDropped,
    int CaptureQueueDepth, int PreviewQueueDepth, double CaptureFps, double ProcessingFps,
    double PreviewFps, double MeanProcessingMs, double MeanLatencyMs)
{
    public long Dropped => InputDropped + PreviewDropped + ProcessingDropped;
}

/// <summary>One worker and two capacity-one owning buffers per capture session.</summary>
public sealed class FrameProcessingPipeline : IAsyncDisposable
{
    private readonly LatestFrameBuffer _input = new();
    private readonly AutoResetEvent _available = new(false);
    private readonly CancellationTokenSource _cancellation = new();
    private readonly object _lifetime = new(), _metrics = new();
    private readonly Func<IVideoProcessor> _selectProcessor;
    private readonly Action<Exception> _failed;
    private readonly VideoOutput? _secondaryOutput;
    private readonly ProcessedFrameHub? _processedFrames;
    private readonly Task _worker;
    private Task? _stop;
    private bool _stopping;
    private long _processed, _previousProcessed, _processingDropped, _processingTicks;
    private long _sampleTimestamp = Stopwatch.GetTimestamp();
    public LatestFrameBuffer Output { get; } = new();
    public Task Completion => _worker;

    public FrameProcessingPipeline(Func<IVideoProcessor> selectProcessor, Action<Exception> failed, VideoOutput? secondaryOutput = null, ProcessedFrameHub? processedFrames = null)
    {
        _selectProcessor = selectProcessor;
        _failed = failed;
        _secondaryOutput = secondaryOutput; _processedFrames = processedFrames;
        _worker = Task.Factory.StartNew(ProcessFrames, CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Takes ownership even after stop. Publishing never waits for processing.</summary>
    public void Publish(VideoFrame frame)
    {
        lock (_lifetime)
        {
            _input.Publish(frame);
            if (!_stopping) _available.Set();
        }
    }

    private void ProcessFrames()
    {
        IVideoProcessor? previousProcessor = null;
        try
        {
            while (true)
            {
                _available.WaitOne();
                _cancellation.Token.ThrowIfCancellationRequested();
                VideoFrame? frame = _input.Take();
                if (frame is null) continue;
                try
                {
                    var processor = _selectProcessor(); // Snapshot once, never switch mid-frame.
                    frame.ProcessingStartedTimestamp = Stopwatch.GetTimestamp();
                    try
                    {
                        if (!ReferenceEquals(previousProcessor, processor)) processor.Reset();
                        previousProcessor = processor;
                        processor.Process(frame, _cancellation.Token);
                    }
                    catch (OperationCanceledException) when (_cancellation.IsCancellationRequested) { throw; }
                    catch (Exception error) { throw new VideoProcessingException(processor.Name, error); }
                    frame.ProcessingFinishedTimestamp = Stopwatch.GetTimestamp();
                    _cancellation.Token.ThrowIfCancellationRequested();
                    lock (_metrics)
                    {
                        _processed++;
                        _processingTicks += frame.ProcessingFinishedTimestamp - frame.ProcessingStartedTimestamp;
                    }
                    _processedFrames?.Publish(frame);
                    _secondaryOutput?.Publish(frame);
                    Output.Publish(frame);
                    frame = null; // Ownership transferred; the worker must no longer access bytes.
                }
                finally
                {
                    if (frame is not null)
                    {
                        lock (_metrics) _processingDropped++;
                        frame.Dispose();
                    }
                }
            }
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested) { /* Expected stop. */ }
        catch (Exception error) { _failed(error); }
        finally
        {
            lock (_lifetime)
            {
                _stopping = true;
                _input.Dispose();
                Output.Dispose();
            }
        }
    }

    /// <summary>Interval rates/means and cumulative counters; call from one diagnostics consumer.</summary>
    public PipelineMetrics Sample()
    {
        var input = _input.Sample();
        var output = Output.Sample();
        lock (_metrics)
        {
            var now = Stopwatch.GetTimestamp();
            var elapsed = Stopwatch.GetElapsedTime(_sampleTimestamp, now).TotalSeconds;
            var count = _processed - _previousProcessed;
            var result = new PipelineMetrics(input.Captured, _processed, output.Presented,
                input.Dropped, output.Dropped, _processingDropped, input.QueueDepth, output.QueueDepth,
                input.CaptureFps, elapsed > 0 ? count / elapsed : 0, output.PreviewFps,
                count > 0 ? _processingTicks * 1000.0 / Stopwatch.Frequency / count : 0, output.MeanLatencyMs);
            _previousProcessed = _processed;
            _sampleTimestamp = now;
            _processingTicks = 0;
            return result;
        }
    }

    public Task StopAsync()
    {
        lock (_lifetime)
        {
            if (_stop is not null) return _stop;
            _stopping = true;
            _input.Dispose();
            Output.Dispose();
            _cancellation.Cancel();
            _available.Set();
            return _stop = FinishStopAsync();
        }
    }

    private async Task FinishStopAsync()
    {
        try { await _worker.ConfigureAwait(false); }
        finally
        {
            // Producer checks _stopping under the same lifetime lock before touching this signal.
            lock (_lifetime) { _available.Dispose(); _cancellation.Dispose(); }
        }
    }

    public ValueTask DisposeAsync() => new(StopAsync());
}
