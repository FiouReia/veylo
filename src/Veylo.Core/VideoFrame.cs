using System.Buffers;

namespace Veylo.Core;

/// <summary>Exclusive ownership of pooled, top-down, tightly packed BGRA bytes.</summary>
public sealed class VideoFrame : IDisposable
{
    private byte[]? _buffer;
    private readonly ArrayPool<byte> _pool;
    /// <summary>True means straight (not premultiplied) BGRA alpha is meaningful.</summary>
    public bool HasAlpha { get; set; }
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

    public VideoFrame Clone()
    {
        var copy = new VideoFrame(Width, Height, ArrivalTimestamp, _pool) { HasAlpha = HasAlpha,
            ProcessingStartedTimestamp = ProcessingStartedTimestamp, ProcessingFinishedTimestamp = ProcessingFinishedTimestamp };
        Buffer.AsSpan(0, Length).CopyTo(copy.Buffer);
        return copy;
    }
    /// <summary>Opaque consumers use the same #202020 backing as preview; mutate only an owned frame.</summary>
    public void Flatten(byte backing = 32)
    {
        var bytes = Buffer;
        for (var i = 0; i < Length; i += 4)
        {
            if (HasAlpha)
            {
                var alpha = bytes[i + 3];
                for (var c = 0; c < 3; c++) bytes[i + c] = (byte)((bytes[i + c] * alpha + backing * (255 - alpha) + 127) / 255);
            }
            bytes[i + 3] = 255;
        }
        HasAlpha = false;
    }
    public void Dispose()
    {
        var buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is not null) _pool.Return(buffer);
    }
}
