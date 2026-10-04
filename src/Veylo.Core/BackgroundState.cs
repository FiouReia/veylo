namespace Veylo.Core;

public enum BackgroundKind { Solid, Blur, Image, Video, Transparent }

public sealed record BackgroundSelection(BackgroundKind Kind = BackgroundKind.Solid,
    uint Color = 0xff202020, int BlurRadius = 8, BackgroundFrames? Frames = null);

public sealed class BackgroundState
{
    private BackgroundSelection _current = new();
    public BackgroundSelection Current
    {
        get => Volatile.Read(ref _current);
        set => Volatile.Write(ref _current, value ?? throw new ArgumentNullException(nameof(value)));
    }
}

/// <summary>Capacity-one media storage. Publish transfers ownership, Copy never lends pooled memory.</summary>
public sealed class BackgroundFrames(int width, int height) : IDisposable
{
    private readonly object _gate = new();
    private VideoFrame? _frame;
    private bool _disposed;
    private long _version;
    public long Version => Interlocked.Read(ref _version);
    public int Width { get; } = width;
    public int Height { get; } = height;
    public void Publish(VideoFrame frame)
    {
        if (frame.Width != Width || frame.Height != Height)
        { frame.Dispose(); throw new ArgumentException("Background dimensions changed."); }
        lock (_gate)
        {
            if (_disposed) { frame.Dispose(); return; }
            _frame?.Dispose(); _frame = frame; Interlocked.Increment(ref _version);
        }
    }
    public bool Copy(Span<byte> target)
    {
        lock (_gate)
        {
            if (_frame is null) return false;
            _frame.Buffer.AsSpan(0, _frame.Length).CopyTo(target);
            return true;
        }
    }
    public void Dispose()
    {
        lock (_gate) { _disposed = true; _frame?.Dispose(); _frame = null; Interlocked.Increment(ref _version); }
    }
}
