using System.Diagnostics;

namespace Veylo.Core;

public sealed record VideoMetrics(long Captured, long Presented, long Dropped, int QueueDepth,
    double CaptureFps, double PreviewFps, double MeanLatencyMs);

/// <summary>A capacity-one owning slot. Closing it is permanent and rejects late callbacks.</summary>
public sealed class LatestFrameBuffer : IDisposable
{
    private readonly object _gate = new();
    private VideoFrame? _pending;
    private bool _closed;
    private long _captured, _presented, _dropped;
    private long _previousCaptured, _previousPresented;
    private long _sampleTimestamp = Stopwatch.GetTimestamp();
    private double _latencySum;

    public void Publish(VideoFrame frame)
    {
        VideoFrame? release;
        lock (_gate)
        {
            _captured++;
            if (_closed) { _dropped++; release = frame; }
            else
            {
                release = _pending;
                _pending = frame;
                if (release is not null) _dropped++;
            }
        }
        release?.Dispose();
    }

    public VideoFrame? Take()
    {
        lock (_gate)
        {
            var frame = _pending;
            _pending = null;
            return frame;
        }
    }

    public void Presented(VideoFrame frame)
    {
        lock (_gate)
        {
            _presented++;
            _latencySum += Stopwatch.GetElapsedTime(frame.ArrivalTimestamp).TotalMilliseconds;
        }
    }

    public VideoMetrics Sample()
    {
        lock (_gate)
        {
            var now = Stopwatch.GetTimestamp();
            var elapsed = Stopwatch.GetElapsedTime(_sampleTimestamp, now).TotalSeconds;
            var count = _presented - _previousPresented;
            var result = new VideoMetrics(_captured, _presented, _dropped, _pending is null ? 0 : 1,
                elapsed > 0 ? (_captured - _previousCaptured) / elapsed : 0,
                elapsed > 0 ? count / elapsed : 0, count > 0 ? _latencySum / count : 0);
            _previousCaptured = _captured;
            _previousPresented = _presented;
            _sampleTimestamp = now;
            _latencySum = 0;
            return result;
        }
    }

    public void Dispose()
    {
        VideoFrame? release;
        lock (_gate)
        {
            _closed = true;
            release = _pending;
            _pending = null;
            if (release is not null) _dropped++;
        }
        release?.Dispose();
    }
}
