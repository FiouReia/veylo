using Microsoft.Extensions.Logging;

namespace Veylo.Core;

/// <summary>Owns serialized device operations and session buffers; independent of presentation.</summary>
public sealed class CameraSession(IVideoSource source, ILogger<CameraSession> logger, VideoOutput? output = null, ProcessedFrameHub? processedFrames = null) : IAsyncDisposable
{
    private readonly SemaphoreSlim _operations = new(1, 1);
    private FrameProcessingPipeline? _active;
    private IVideoProcessor _processor = VideoProcessors.Original;
    private Exception? _failure;
    private bool _disposed;
    public LatestFrameBuffer? Frames => Volatile.Read(ref _active)?.Output;
    public IVideoProcessor Processor => Volatile.Read(ref _processor);
    public PipelineMetrics? SampleMetrics() => Volatile.Read(ref _active)?.Sample();
    public void SelectProcessor(IVideoProcessor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        Volatile.Write(ref _processor, processor);
        logger.LogInformation("Processor selected: {Processor}", processor.Name);
    }
    public Exception? Failure => Volatile.Read(ref _failure);
    public bool IsRunning => Frames is not null;

    public async Task<IReadOnlyList<CameraDevice>> GetDevicesAsync(CancellationToken token)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return await source.GetDevicesAsync(token).ConfigureAwait(false);
        }
        finally { _operations.Release(); }
    }

    public async Task<IReadOnlyList<CameraMode>> GetModesAsync(CameraDevice device, CancellationToken token)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsRunning) throw new InvalidOperationException("Stop the camera before changing its mode.");
            return await source.GetModesAsync(device, token).ConfigureAwait(false);
        }
        finally { _operations.Release(); }
    }

    public async Task StartAsync(CameraDevice device, CameraMode mode, CancellationToken token)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsRunning) throw new InvalidOperationException("Camera is already running.");
            Volatile.Write(ref _failure, null);
            processedFrames?.Begin();
            FrameProcessingPipeline? pipeline = null;
            pipeline = new FrameProcessingPipeline(() => Processor,
                error => _ = Task.Run(() => HandleFailureAsync(pipeline!, error)), output, processedFrames);
            Volatile.Write(ref _active, pipeline);
            try
            {
                await source.StartAsync(device, mode, pipeline.Publish,
                    error => _ = Task.Run(() => HandleFailureAsync(pipeline,
                        new CameraCaptureException(error.Message, error))), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                logger.LogInformation("Capture started: {Width}x{Height} {Numerator}/{Denominator} FPS {Subtype}",
                    mode.Width, mode.Height, mode.Numerator, mode.Denominator, mode.Subtype);
            }
            catch (Exception error)
            {
                Volatile.Write(ref _failure, error);
                try { await StopCoreAsync().ConfigureAwait(false); }
                catch (Exception cleanup) { logger.LogError(cleanup, "Startup rollback failed"); }
                throw;
            }
        }
        finally { _operations.Release(); }
    }

    private async Task HandleFailureAsync(FrameProcessingPipeline expected, Exception error)
    {
        await _operations.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(Volatile.Read(ref _active), expected)) return;
            Volatile.Write(ref _failure, error);
            logger.LogError(error, "Video pipeline failed; stopping session");
            await StopCoreAsync().ConfigureAwait(false);
        }
        catch (Exception cleanup) { logger.LogError(cleanup, "Capture failure cleanup failed"); }
        finally { _operations.Release(); }
    }

    public async Task StopAsync()
    {
        await _operations.WaitAsync().ConfigureAwait(false);
        try { await StopCoreAsync().ConfigureAwait(false); }
        finally { _operations.Release(); }
    }

    private async Task StopCoreAsync()
    {
        var captureFinished = processedFrames?.EndAsync(Failure is null ? "Camera stopped" : "Camera interrupted: " + Failure.Message) ?? Task.CompletedTask;
        var pipeline = Interlocked.Exchange(ref _active, null);
        if (pipeline is null) { await captureFinished.ConfigureAwait(false); if (output is not null) await output.StopAsync().ConfigureAwait(false); return; }
        // Close both handoffs and cancel processing before stopping the native source.
        var processingStopped = pipeline.StopAsync();
        try
        {
            // Callback draining may wait for a frame copy; never do that wait on the UI thread.
            await Task.Run(source.StopAsync).ConfigureAwait(false);
        }
        finally
        {
            await processingStopped.ConfigureAwait(false);
            await captureFinished.ConfigureAwait(false);
            if (output is not null) await output.StopAsync().ConfigureAwait(false);
        }
        var metrics = pipeline.Sample();
        logger.LogInformation("Capture stopped: {Captured} captured, {Processed} processed, {Presented} presented, {Dropped} application drops",
            metrics.Captured, metrics.Processed, metrics.Presented, metrics.Dropped);
    }

    public async ValueTask DisposeAsync()
    {
        await _operations.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally { _operations.Release(); }
    }
}
