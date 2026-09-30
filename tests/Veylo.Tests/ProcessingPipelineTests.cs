using System.Collections.Concurrent;
using System.Diagnostics;
using Veylo.Core;
using Xunit;

namespace Veylo.Tests;

public sealed class ProcessingPipelineTests
{
    [Fact]
    public async Task StatefulProcessorResetsOnActivationAndNewSessionOnly()
    {
        var stateful = new ResetCountingProcessor();
        IVideoProcessor selected = stateful;
        var pool = new TrackingPool();
        await using (var pipeline = new FrameProcessingPipeline(() => Volatile.Read(ref selected), error => throw error))
        {
            for (var i = 0; i < 2; i++)
            {
                pipeline.Publish(Frame(1, pool));
                using var output = await PipelineTestFrames.TakeAsync(pipeline.Output);
            }
            Assert.Equal(1, stateful.Resets);
            Volatile.Write(ref selected, VideoProcessors.Original);
            pipeline.Publish(Frame(1, pool));
            using (var output = await PipelineTestFrames.TakeAsync(pipeline.Output)) { }
            Volatile.Write(ref selected, stateful);
            pipeline.Publish(Frame(1, pool));
            using (var output = await PipelineTestFrames.TakeAsync(pipeline.Output)) { }
            Assert.Equal(2, stateful.Resets);
        }
        await using var restarted = new FrameProcessingPipeline(() => stateful, error => throw error);
        restarted.Publish(Frame(1, pool));
        using (var output = await PipelineTestFrames.TakeAsync(restarted.Output)) { }
        Assert.Equal(3, stateful.Resets);
    }

    private sealed class ResetCountingProcessor : IVideoProcessor
    {
        public string Name => "Stateful test processor";
        public int Resets { get; private set; }
        public void Reset() => Resets++;
        public void Process(VideoFrame frame, CancellationToken token) { }
    }

    [Fact]
    public async Task SlowProcessorKeepsOnlyNewestWaitingFrameAndRunsOffPublisherThread()
    {
        var pool = new TrackingPool();
        using var processor = new BlockingProcessor();
        await using var pipeline = new FrameProcessingPipeline(() => processor, error => throw error);
        var publisherThread = Environment.CurrentManagedThreadId;
        pipeline.Publish(Frame(1, pool));
        await processor.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        for (byte i = 2; i <= 9; i++) pipeline.Publish(Frame(i, pool));
        var busy = pipeline.Sample();
        Assert.Equal(1, busy.CaptureQueueDepth);
        Assert.Equal(7, busy.InputDropped);
        Assert.Equal(7, pool.Returned);
        Assert.NotEqual(publisherThread, processor.ThreadId);
        processor.Release.Set();
        using (var latest = await PipelineTestFrames.TakeAsync(pipeline.Output, frame => frame.Buffer[0] == 9))
        {
            Assert.True(latest.ProcessingStartedTimestamp >= latest.ArrivalTimestamp);
            Assert.True(latest.ProcessingFinishedTimestamp >= latest.ProcessingStartedTimestamp);
            pipeline.Output.Presented(latest);
        }
        Assert.Equal(new byte[] { 1, 9 }, processor.Seen.ToArray());
        await pipeline.StopAsync();
        Assert.Equal(9, pool.Returned);
        Assert.True(pipeline.Completion.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task StopCancelsActiveProcessorReleasesPendingFrameAndRejectsLatePublication()
    {
        var pool = new TrackingPool();
        using var processor = new BlockingProcessor();
        Exception? failure = null;
        await using var pipeline = new FrameProcessingPipeline(() => processor, error => failure = error);
        pipeline.Publish(Frame(1, pool));
        await processor.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        pipeline.Publish(Frame(2, pool));
        await pipeline.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        pipeline.Publish(Frame(3, pool));
        await pipeline.StopAsync();
        Assert.Null(failure);
        Assert.Null(pipeline.Output.Take());
        Assert.Equal(3, pool.Returned);
        Assert.Equal(3, pipeline.Sample().Dropped);
        Assert.True(pipeline.Completion.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task ProcessorSelectionChangesBetweenFramesWithoutReplacingWorker()
    {
        using var first = new BlockingProcessor();
        IVideoProcessor selected = first;
        await using var pipeline = new FrameProcessingPipeline(() => Volatile.Read(ref selected), error => throw error);
        var pool = new TrackingPool();
        pipeline.Publish(Frame(1, pool));
        await first.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Volatile.Write(ref selected, VideoProcessors.HorizontalFlip);
        var second = new VideoFrame(2, 1, Stopwatch.GetTimestamp(), pool);
        second.Buffer[0] = 10; second.Buffer[4] = 20;
        pipeline.Publish(second);
        first.Release.Set();
        using (var output = await PipelineTestFrames.TakeAsync(pipeline.Output, frame => frame.Width == 2))
        {
            Assert.Equal(20, output.Buffer[0]);
            Assert.Equal(10, output.Buffer[4]);
        }
        Assert.Single(first.Seen);
        Assert.False(pipeline.Completion.IsCompleted);
        await pipeline.StopAsync();
        Assert.Equal(2, pool.Returned);
    }

    [Fact]
    public async Task ConcurrentPublishAndStopReturnAllBuffersAndDoNotSignalDisposedHandle()
    {
        var pool = new TrackingPool();
        await using var pipeline = new FrameProcessingPipeline(() => VideoProcessors.Original, error => throw error);
        await Task.WhenAll(Task.Run(() => Parallel.For(0, 300, _ => pipeline.Publish(Frame(1, pool)))),
            Task.Run(pipeline.StopAsync));
        await pipeline.StopAsync();
        Assert.Equal(300, pool.Returned);
        Assert.Null(pipeline.Output.Take());
        Assert.Equal(300, pipeline.Sample().Dropped);
    }

    [Fact]
    public async Task IdleWorkerStopsAndMetricsCountBothHandoffs()
    {
        await using var empty = new FrameProcessingPipeline(() => VideoProcessors.Original, error => throw error);
        await empty.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(empty.Completion.IsCompletedSuccessfully);

        await using var pipeline = new FrameProcessingPipeline(() => VideoProcessors.Grayscale, error => throw error);
        var pool = new TrackingPool();
        pipeline.Publish(Frame(42, pool));
        using (var output = await PipelineTestFrames.TakeAsync(pipeline.Output)) pipeline.Output.Presented(output);
        var sample = pipeline.Sample();
        Assert.Equal(1, sample.Captured);
        Assert.Equal(1, sample.Processed);
        Assert.Equal(1, sample.Presented);
        Assert.Equal(0, sample.Dropped);
        Assert.Equal(0, sample.CaptureQueueDepth);
        Assert.Equal(0, sample.PreviewQueueDepth);
        Assert.True(sample.CaptureFps > 0 && sample.ProcessingFps > 0 && sample.PreviewFps > 0);
        Assert.True(sample.MeanLatencyMs >= sample.MeanProcessingMs);
        var next = pipeline.Sample();
        Assert.Equal(0, next.ProcessingFps);
        Assert.Equal(0, next.MeanProcessingMs);
    }

    private static VideoFrame Frame(byte value, TrackingPool pool)
    {
        var frame = new VideoFrame(1, 1, Stopwatch.GetTimestamp(), pool);
        frame.Buffer[0] = value;
        return frame;
    }

    private sealed class BlockingProcessor : IVideoProcessor, IDisposable
    {
        public string Name => "Controlled test processor";
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new();
        public ConcurrentQueue<byte> Seen { get; } = new();
        public int ThreadId { get; private set; }
        public void Process(VideoFrame frame, CancellationToken token)
        {
            Seen.Enqueue(frame.Buffer[0]);
            ThreadId = Environment.CurrentManagedThreadId;
            Entered.TrySetResult();
            Release.Wait(token);
        }
        public void Dispose() => Release.Dispose();
    }
}

internal static class PipelineTestFrames
{
    // Bounded observation of an asynchronous output, not a fixed sleep or performance assertion.
    public static Task<VideoFrame> TakeAsync(LatestFrameBuffer buffer, Func<VideoFrame, bool>? accept = null) => Task.Run(() =>
    {
        VideoFrame? found = null;
        if (!SpinWait.SpinUntil(() =>
        {
            var frame = buffer.Take();
            if (frame is null) return false;
            if (accept is not null && !accept(frame)) { frame.Dispose(); return false; }
            found = frame;
            return true;
        }, TimeSpan.FromSeconds(5))) throw new TimeoutException("No matching processed frame arrived.");
        return found!;
    });
}
