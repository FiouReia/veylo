using Microsoft.Extensions.Logging.Abstractions;
using Veylo.Core;
using Xunit;

namespace Veylo.Tests;

public sealed class CameraReconnectTests
{
    private static readonly CameraDevice Device = new("wanted", "Camera", "color");
    private static readonly CameraMode Mode = new(2, 2, 30, 1, "BGRA8");
    [Fact]
    public async Task WaitsForOriginalDeviceAndDoesNotStartOtherCamera()
    {
        var source = new Source();
        await using var session = new CameraSession(source, NullLogger<CameraSession>.Instance);
        var attempts = 0;
        var recovery = new CameraReconnect(session, (_, _) => Task.CompletedTask);
        await recovery.RecoverAsync(Device, Mode, attempt =>
        { attempts = attempt; source.Available = attempt == 3; }, default);
        Assert.Equal(3, attempts);
        Assert.Equal(Device, source.Started);
        Assert.True(session.IsRunning);
    }
    [Fact]
    public async Task ExhaustionNeverSubstitutesUnsupportedMode()
    {
        var source = new Source { Available = true, ModeAvailable = false };
        await using var session = new CameraSession(source, NullLogger<CameraSession>.Instance);
        var attempts = 0;
        await Assert.ThrowsAsync<IOException>(() => new CameraReconnect(session, (_, _) => Task.CompletedTask)
            .RecoverAsync(Device, Mode, attempt => attempts = attempt, default));
        Assert.Equal(5, attempts);
        Assert.Null(source.Started);
        Assert.False(session.IsRunning);
    }
    [Fact]
    public async Task StopCancellationEndsPendingRetryWithoutStartingCamera()
    {
        var source = new Source { Available = true };
        await using var session = new CameraSession(source, NullLogger<CameraSession>.Instance);
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovery = new CameraReconnect(session, async (_, token) =>
        { entered.SetResult(); await Task.Delay(Timeout.Infinite, token); });
        var task = recovery.RecoverAsync(Device, Mode, _ => { }, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Null(source.Started);
    }
    [Fact]
    public async Task FailedStartIsReleasedBeforeRetry()
    {
        var source = new Source { Available = true, FailFirstStart = true };
        await using var session = new CameraSession(source, NullLogger<CameraSession>.Instance);
        await new CameraReconnect(session, (_, _) => Task.CompletedTask).RecoverAsync(Device, Mode, _ => { }, default);
        Assert.Equal(2, source.Starts);
        Assert.Equal(1, source.Stops);
        Assert.True(session.IsRunning);
    }
    private sealed class Source : IVideoSource
    {
        public bool Available, FailFirstStart;
        public bool ModeAvailable = true;
        public int Starts, Stops;
        public CameraDevice? Started;
        public Task<IReadOnlyList<CameraDevice>> GetDevicesAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<CameraDevice>>(Available ? [Device] : [new("other", "Other", "color")]);
        public Task<IReadOnlyList<CameraMode>> GetModesAsync(CameraDevice device, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<CameraMode>>(ModeAvailable ? [Mode] : [Mode with { Width = 4 }]);
        public Task StartAsync(CameraDevice device, CameraMode mode, Action<VideoFrame> receive, Action<Exception> failed, CancellationToken token)
        {
            Starts++;
            if (FailFirstStart && Starts == 1) throw new IOException("Busy");
            Started = device;
            return Task.CompletedTask;
        }
        public Task StopAsync() { Stops++; return Task.CompletedTask; }
    }
}
