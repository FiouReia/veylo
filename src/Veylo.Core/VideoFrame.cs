using System.Buffers;

namespace Veylo.Core;

/// <summary>Exclusive ownership of pooled, top-down, tightly packed BGRA bytes.</summary>
public sealed class VideoFrame : IDisposable
{
    private byte[]? _buffer;
    private readonly ArrayPool<byte> _pool;
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public int Length { get; }
    public long ArrivalTimestamp { get; }
    public long ProcessingStartedTimestamp { get; internal set; }
    public long ProcessingFinishedTimestamp { get; internal set; }
    public byte[] Buffer => _buffer ?? throw new ObjectDisposedException(nameof(VideoFrame));

    public VideoFrame(int width, int height, long arrivalTimestamp, ArrayPool<byte>? pool = null)
    {
        if (width <= 0 || height <= 0 || width > 8192 || height > 8192)
            throw new ArgumentOutOfRangeException(nameof(width), "Frame dimensions must be 1..8192.");
        Width = width;
        Height = height;
        Stride = checked(width * 4);
        Length = checked(Stride * height);
        ArrivalTimestamp = arrivalTimestamp;
        _pool = pool ?? ArrayPool<byte>.Shared;
        _buffer = _pool.Rent(Length);
    }

    public void Dispose()
    {
        var buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is not null) _pool.Return(buffer);
    }
}
