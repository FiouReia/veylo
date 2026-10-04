namespace Veylo.Core;

/// <summary>Publish borrows immutable processed bytes; implementations must bound retained copies and never wait for encoding.</summary>
public interface IProcessedFrameConsumer
{
    void Publish(VideoFrame frame);
    Task CompleteAsync(string reason);
}

/// <summary>One pooled latest snapshot, independent from preview ownership, and one optional recording consumer.</summary>
public sealed class ProcessedFrameHub : IAsyncDisposable
{
    private readonly object _gate = new();
    private VideoFrame? _latest;
    private IProcessedFrameConsumer? _consumer;
    private bool _active;
    public bool HasFrame(bool requireAlpha = false)
    { lock (_gate) return _active && _latest is not null && (!requireAlpha || _latest.HasAlpha); }
    public void Begin()
    {
        lock (_gate)
        {
            if (_consumer is not null) throw new InvalidOperationException("Previous recording must finish before starting capture.");
            _latest?.Dispose(); _latest = null; _active = true;
        }
    }
    public void Publish(VideoFrame frame)
    {
        lock (_gate)
        {
            if (!_active) return;
            var copy = frame.Clone();
            _latest?.Dispose(); _latest = copy;
            _consumer?.Publish(frame);
        }
    }
    public VideoFrame Snapshot(bool requireAlpha = false)
    {
        lock (_gate)
        {
            if (!_active || _latest is null || requireAlpha && !_latest.HasAlpha)
                throw new InvalidOperationException("Wait for a processed frame with the selected effect before capturing.");
            return _latest.Clone();
        }
    }
    public void Attach(IProcessedFrameConsumer consumer)
    {
        lock (_gate)
        {
            if (!_active || _latest is null) throw new InvalidOperationException("Start the camera and wait for a processed frame first.");
            if (_consumer is not null) throw new InvalidOperationException("A recording is already attached.");
            _consumer = consumer;
        }
    }
    public void Detach(IProcessedFrameConsumer consumer)
    { lock (_gate) { if (ReferenceEquals(_consumer, consumer)) _consumer = null; } }
    public Task EndAsync(string reason = "Camera stopped")
    {
        IProcessedFrameConsumer? consumer;
        lock (_gate)
        {
            _active = false; _latest?.Dispose(); _latest = null;
            consumer = _consumer; _consumer = null;
        }
        return consumer?.CompleteAsync(reason) ?? Task.CompletedTask;
    }
    public ValueTask DisposeAsync() => new(EndAsync("Application closed"));
}
