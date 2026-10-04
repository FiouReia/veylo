using Microsoft.Extensions.Logging.Abstractions;
using Veylo.Core;
using Xunit;

namespace Veylo.Tests;

public sealed class CameraSessionTests
{
    private static readonly CameraDevice Device = new("test", "Test source", "color");
    private static readonly CameraMode Mode = new(2, 2, 30000, 1001, "BGRA8");
    private static CameraSession Create(FakeSource source) => new(source, NullLogger<CameraSession>.Instance);

    [Fact]
    public async Task FailedStartupReleasesPartialResourcesAndCanRestart()
    {
        var source = new FakeSource { Startup = _ => throw new InvalidOperationException("Device busy") };
        await using var session = Create(source);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.StartAsync(Device, Mode, default));
        Assert.False(session.IsRunning);
        Assert.Equal(1, source.Stops);
        source.Startup = _ => Task.CompletedTask;
        await session.StartAsync(Device, Mode, default);
        Assert.True(session.IsRunning);
        Assert.Null(session.Failure);
        await session.StopAsync();
        await session.StopAsync();
        Assert.Equal(2, source.Stops);
    }

    [Fact]
    public async Task CancellationDuringStartupRollsBack()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FakeSource { Startup = async token =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        } };
        await using var session = Create(source);
        using var cancellation = new CancellationTokenSource();
        var start = session.StartAsync(Device, Mode, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
        Assert.False(session.IsRunning);
        Assert.Equal(1, source.Stops);
    }

    [Fact]
    public async Task LateCallbackFromOldSessionCannotEnterRestartedSession()
    {
        var source = new FakeSource();
        await using var session = Create(source);
        await session.StartAsync(Device, Mode, default);
        var oldReceive = source.Receive!;
        await session.StopAsync();
        await session.StartAsync(Device, Mode, default);
        var pool = new TrackingPool();
        oldReceive(new VideoFrame(2, 2, 0, pool));
        Assert.Equal(1, pool.Returned);
        Assert.Null(session.Frames!.Take());
        source.Receive!(new VideoFrame(2, 2, 0, pool));
        using (var processed = await PipelineTestFrames.TakeAsync(session.Frames))
            Assert.Equal(2, processed.Width);
        await session.StopAsync();
        Assert.Equal(2, pool.Returned);
    }

    [Fact]
    public async Task StopWaitsForStartupWithoutOverlappingNativeCalls()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FakeSource { Startup = async _ => { entered.SetResult(); await release.Task; } };
        await using var session = Create(source);
        var start = session.StartAsync(Device, Mode, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stop = session.StopAsync();
        Assert.False(stop.IsCompleted);
        Assert.Equal(0, source.Stops);
        release.SetResult();
        await Task.WhenAll(start, stop).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(session.IsRunning);
        Assert.Equal(1, source.Stops);
    }

    [Fact]
    public async Task DeviceFailureStopsCaptureWithoutUiParticipation()
    {
        var source = new FakeSource();
        await using var session = Create(source);
        await session.StartAsync(Device, Mode, default);
        var error = new IOException("Disconnected");
        source.Failed!(error);
        await source.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(session.IsRunning);
        Assert.Same(error, Assert.IsType<CameraCaptureException>(session.Failure).InnerException);
    }

    [Fact]
    public async Task DisposalRejectsNewOperationsAndReleasesPendingFrame()
    {
        var source = new FakeSource();
        var session = Create(source);
        var pool = new TrackingPool();
        await session.StartAsync(Device, Mode, default);
        source.Receive!(new VideoFrame(2, 2, 0, pool));
        await session.DisposeAsync();
        await session.DisposeAsync();
        Assert.Equal(1, pool.Returned);
        Assert.Equal(1, source.Stops);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.StartAsync(Device, Mode, default));
    }

    [Fact]
    public async Task ProcessorFailureStopsSessionAndOriginalCanRestartSameSource()
    {
        var source = new FakeSource();
        await using var session = Create(source);
        session.SelectProcessor(new ThrowingProcessor());
        await session.StartAsync(Device, Mode, default);
        var pool = new TrackingPool();
        source.Receive!(new VideoFrame(2, 1, 0, pool));
        await source.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await session.StopAsync(); // Also joins failure cleanup and worker disposal.
        Assert.IsType<VideoProcessingException>(session.Failure);
        Assert.Equal(1, pool.Returned);
        Assert.False(session.IsRunning);
        session.SelectProcessor(VideoProcessors.Original);
        await session.StartAsync(Device, Mode, default);
        var frame = new VideoFrame(1, 1, 0, pool);
        frame.Buffer[0] = 99;
        source.Receive!(frame);
        using (var output = await PipelineTestFrames.TakeAsync(session.Frames!)) Assert.Equal(99, output.Buffer[0]);
        Assert.Null(session.Failure);
        await session.StopAsync();
        Assert.Equal(2, pool.Returned);
    }

    [Fact]
    public async Task SelectionPersistsAcrossStopAndCameraChange()
    {
        var source = new FakeSource();
        await using var session = Create(source);
        session.SelectProcessor(VideoProcessors.HorizontalFlip);
        var pool = new TrackingPool();
        foreach (var device in new[] { Device, new CameraDevice("second", "Second source", "color2") })
        {
            await session.StartAsync(device, Mode, default);
            var frame = new VideoFrame(2, 1, 0, pool);
            frame.Buffer[0] = 1; frame.Buffer[4] = 2;
            source.Receive!(frame);
            using (var output = await PipelineTestFrames.TakeAsync(session.Frames!)) Assert.Equal(2, output.Buffer[0]);
            await session.StopAsync();
        }
        Assert.Equal(2, pool.Returned);
        Assert.Same(VideoProcessors.HorizontalFlip, session.Processor);
    }

    [Fact]
    public async Task DeviceFailureClosesProcessedConsumersAndReleasesSnapshots()
    {
        var source = new FakeSource();
        await using var hub = new ProcessedFrameHub();
        await using var session = new CameraSession(source, NullLogger<CameraSession>.Instance, processedFrames: hub);
        await session.StartAsync(Device, Mode, default);
        var pool = new TrackingPool();
        source.Receive!(new VideoFrame(2, 2, 0, pool));
        using (var preview = await PipelineTestFrames.TakeAsync(session.Frames!)) { }
        Assert.True(hub.HasFrame());
        var consumer = new CompletionConsumer();
        hub.Attach(consumer);
        source.Failed!(new IOException("Disconnected"));
        await consumer.Done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await session.StopAsync();
        Assert.Contains("Camera interrupted", consumer.Reason);
        Assert.False(hub.HasFrame());
        Assert.Equal(2, pool.Returned);
    }

    private sealed class CompletionConsumer : IProcessedFrameConsumer
    {
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? Reason;
        public void Publish(VideoFrame frame) { }
        public Task CompleteAsync(string reason) { Reason = reason; Done.TrySetResult(); return Task.CompletedTask; }
    }
    private sealed class ThrowingProcessor : IVideoProcessor
    {
        public string Name => "Broken test processor";
        public void Process(VideoFrame frame, CancellationToken token) => throw new InvalidOperationException("Test failure");
    }

    private sealed class FakeSource : IVideoSource
    {
        public Func<CancellationToken, Task> Startup { get; set; } = _ => Task.CompletedTask;
        public Action<VideoFrame>? Receive { get; private set; }
        public Action<Exception>? Failed { get; private set; }
        public int Stops { get; private set; }
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IReadOnlyList<CameraDevice>> GetDevicesAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<CameraDevice>>([Device]);
        public Task<IReadOnlyList<CameraMode>> GetModesAsync(CameraDevice device, CancellationToken token) => Task.FromResult<IReadOnlyList<CameraMode>>([Mode]);
        public Task StartAsync(CameraDevice device, CameraMode mode, Action<VideoFrame> receive, Action<Exception> failed, CancellationToken token)
        {
            Receive = receive;
            Failed = failed;
            return Startup(token);
        }
        public Task StopAsync() { Stops++; Stopped.TrySetResult(); return Task.CompletedTask; }
    }
}
