using System.Buffers;
using System.Diagnostics;
using Veylo.Core;
using Xunit;

namespace Veylo.Tests;

public sealed class FrameOwnershipTests
{
    [Fact]
    public void SlowConsumerGetsLatestAndEveryBufferIsReturnedExactlyOnce()
    {
        var pool = new TrackingPool();
        using var slot = new LatestFrameBuffer();
        for (var i = 0; i < 100; i++)
        {
            var frame = new VideoFrame(2, 2, Stopwatch.GetTimestamp(), pool);
            frame.Buffer[0] = (byte)i;
            slot.Publish(frame);
        }
        Assert.Equal(99, pool.Returned);
        using (var latest = slot.Take())
        {
            Assert.NotNull(latest);
            Assert.Equal(99, latest.Buffer[0]);
            slot.Presented(latest);
        }
        var metrics = slot.Sample();
        Assert.Equal(100, metrics.Captured);
        Assert.Equal(99, metrics.Dropped);
        Assert.Equal(1, metrics.Presented);
        Assert.Equal(0, metrics.QueueDepth);
        Assert.Equal(100, pool.Returned);
    }

    [Fact]
    public void ClosedSlotRejectsLateFramesAndDisposeIsIdempotent()
    {
        var pool = new TrackingPool();
        var slot = new LatestFrameBuffer();
        slot.Publish(new VideoFrame(1, 1, 0, pool));
        slot.Dispose();
        var late = new VideoFrame(1, 1, 0, pool);
        slot.Publish(late);
        late.Dispose();
        slot.Dispose();
        Assert.Null(slot.Take());
        Assert.Equal(2, pool.Returned);
        Assert.Equal(2, slot.Sample().Dropped);
    }

    [Fact]
    public void ClosingRacingWithPublicationDoesNotLeakOrRepopulate()
    {
        var pool = new TrackingPool();
        var slot = new LatestFrameBuffer();
        Parallel.For(0, 1000, i =>
        {
            slot.Publish(new VideoFrame(1, 1, 0, pool));
            if (i % 7 == 0) slot.Dispose();
        });
        slot.Dispose();
        Assert.Null(slot.Take());
        Assert.Equal(1000, pool.Returned);
        Assert.Equal(1000, slot.Sample().Dropped);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, -1)]
    [InlineData(int.MaxValue, 1080)]
    public void InvalidDimensionsAreRejectedBeforeRenting(int width, int height)
    {
        var pool = new TrackingPool();
        Assert.Throws<ArgumentOutOfRangeException>(() => new VideoFrame(width, height, 0, pool));
        Assert.Equal(0, pool.Rented);
    }

    [Fact]
    public void AConsumerOwnsItsFrameEvenWhenSlotCloses()
    {
        var pool = new TrackingPool();
        using var slot = new LatestFrameBuffer();
        slot.Publish(new VideoFrame(1, 1, 0, pool));
        var frame = slot.Take()!;
        slot.Dispose();
        Assert.Equal(0, pool.Returned);
        frame.Buffer[0] = 42;
        frame.Dispose();
        Assert.Equal(1, pool.Returned);
        Assert.Throws<ObjectDisposedException>(() => frame.Buffer);
    }
}

internal sealed class TrackingPool : ArrayPool<byte>
{
    private readonly HashSet<byte[]> _leased = [];
    public int Rented { get; private set; }
    public int Returned { get; private set; }
    public override byte[] Rent(int minimumLength)
    {
        lock (_leased)
        {
            var result = new byte[minimumLength];
            _leased.Add(result);
            Rented++;
            return result;
        }
    }
    public override void Return(byte[] array, bool clearArray = false)
    {
        lock (_leased)
        {
            Assert.True(_leased.Remove(array), "Buffer returned more than once or not rented from this pool.");
            Returned++;
        }
    }
}
