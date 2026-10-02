using Veylo.Core;
using Xunit;

namespace Veylo.Tests;

public sealed class VideoOutputTests
{
    [Fact]
    public async Task SlowOutputDropsStaleCopiesAndDoesNotOwnPreviewFrame()
    {
        await using var output = new VideoOutput();
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var values = new List<byte>();
        var sink = new DelegateSink((frame, token) =>
        {
            lock (values) values.Add(frame.Buffer[0]);
            if (frame.Buffer[0] == 1) { entered.Set(); release.Wait(token); }
        });
        await output.StartAsync(() => sink);
        using var first = Frame(1); output.Publish(first);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        first.Buffer[0] = 99;
        for (byte i = 2; i <= 9; i++) { using var frame = Frame(i); output.Publish(frame); }
        Assert.Equal(1, output.Metrics!.QueueDepth); Assert.Equal(7, output.Metrics.Dropped);
        release.Set();
        await UntilAsync(() => output.Metrics!.Written == 2);
        await output.StopAsync();
        Assert.Equal(new byte[] { 1, 9 }, values); Assert.True(sink.Disposed);
        Assert.Equal(99, first.Buffer[0]);
    }

    [Fact]
    public async Task SinkWriteFailureDoesNotStopProcessingAndCanRestart()
    {
        await using var output = new VideoOutput();
        await output.StartAsync(() => new DelegateSink((_, _) => throw new IOException("sink lost")));
        Exception? pipelineFailure = null;
        await using var pipeline = new FrameProcessingPipeline(() => VideoProcessors.Original, error => pipelineFailure = error, output);
        pipeline.Publish(Frame(11));
        await UntilAsync(() => output.Failure is not null);
        pipeline.Publish(Frame(22));
        await UntilAsync(() => pipeline.Sample().Processed == 2);
        using var preview = pipeline.Output.Take();
        Assert.NotNull(preview); Assert.Equal(22, preview.Buffer[0]); Assert.Null(pipelineFailure);
        Assert.False(output.IsRunning);
        await output.StartAsync(() => new DelegateSink((_, _) => { }));
        using var retry = Frame(33); output.Publish(retry);
        await UntilAsync(() => output.Metrics!.Written == 1);
        Assert.Null(output.Failure);
    }

    [Fact]
    public async Task StopCancelsBlockedSinkAndLatePublicationIsHarmless()
    {
        await using var output = new VideoOutput();
        using var entered = new ManualResetEventSlim();
        var sink = new DelegateSink((_, token) => { entered.Set(); token.WaitHandle.WaitOne(); token.ThrowIfCancellationRequested(); });
        await output.StartAsync(() => sink);
        using var frame = Frame(7); output.Publish(frame);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        await output.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        output.Publish(frame); Assert.Equal(7, frame.Buffer[0]); Assert.True(sink.Disposed);
        Assert.Null(output.Failure);
    }

    [Fact]
    public async Task SinkDisposalFailureIsReportedWithoutThrowingFromSessionCleanup()
    {
        await using var output = new VideoOutput();
        await output.StartAsync(() => new DelegateSink((_, _) => { }, () => throw new IOException("cleanup failed")));
        await output.StopAsync();
        Assert.False(output.IsRunning); Assert.Equal("cleanup failed", output.Failure!.Message);
    }

    [Fact]
    public async Task InitializationFailureIsReportedWithoutLeavingAnActiveOutput()
    {
        await using var output = new VideoOutput();
        await Assert.ThrowsAsync<InvalidOperationException>(() => output.StartAsync(() => throw new InvalidOperationException("missing provider")));
        Assert.False(output.IsRunning); Assert.Equal("missing provider", output.Failure!.Message);
        await output.StopAsync();
    }
    private static VideoFrame Frame(byte value) { var frame = new VideoFrame(2, 2, 0); frame.Buffer.AsSpan(0, frame.Length).Fill(value); return frame; }
    private static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }
    private sealed class DelegateSink(Action<VideoFrame, CancellationToken> write, Action? dispose = null) : IVideoSink
    {
        public bool Disposed;
        public void Write(VideoFrame frame, CancellationToken token) => write(frame, token);
        public void Dispose() { Disposed = true; dispose?.Invoke(); }
    }
}
