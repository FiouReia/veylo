using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Veylo.App;
using Veylo.Core;
using Veylo.Platform.Windows;
using Windows.Graphics.Imaging;
using Xunit;

namespace Veylo.WindowsTests;

public sealed class WindowsPreviewTests
{
    [Theory]
    [InlineData(3, 2)]
    [InlineData(641, 7)]
    public async Task NativeBitmapRoundTripPreservesRowsAndReusesWpfBitmap(int width, int height)
    {
        await RunOnStaAsync(() =>
        {
            var pixels = Enumerable.Range(0, width * height * 4).Select(i => (byte)(i % 251)).ToArray();
            using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8,
                width, height, BitmapAlphaMode.Ignore);
            using var slot = new LatestFrameBuffer();
            var renderer = new PreviewRenderer();
            for (var iteration = 0; iteration < 2; iteration++)
            {
                var frame = WindowsCameraSource.CopyBitmap(bitmap, Stopwatch.GetTimestamp());
                Assert.Equal(pixels, frame.Buffer.Take(frame.Length).ToArray());
                slot.Publish(frame);
                var previous = renderer.Bitmap;
                Assert.Equal(iteration == 0, renderer.Present(slot));
                if (iteration > 0) Assert.Same(previous, renderer.Bitmap);
                var actual = new byte[pixels.Length];
                renderer.Bitmap!.CopyPixels(actual, width * 4, 0);
                // Bgr32 intentionally ignores the camera's alpha byte.
                for (var i = 0; i < pixels.Length; i++)
                    if (i % 4 != 3) Assert.Equal(pixels[i], actual[i]);
            }
            Assert.Equal(2, slot.Sample().Presented);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task NoCameraDisablesStartAndAllowsCleanClose()
    {
        await RunOnStaAsync(async () =>
        {
            await using var session = new CameraSession(new EmptySource(), NullLogger<CameraSession>.Instance);
            var viewModel = new MainViewModel(session, new PreviewRenderer(), NullLogger<MainViewModel>.Instance);
            await viewModel.InitializeAsync();
            Assert.Empty(viewModel.Cameras);
            Assert.False(viewModel.StartCommand.CanExecute(null));
            Assert.True(viewModel.RefreshCommand.CanExecute(null));
            Assert.Contains("No color camera", viewModel.Status);
            await viewModel.CloseAsync();
            Assert.False(viewModel.RefreshCommand.CanExecute(null));
        });
    }

    [Fact]
    public async Task BackgroundProcessedPixelsReachReusedWpfRenderer()
    {
        await RunOnStaAsync(async () =>
        {
            var uiThread = Environment.CurrentManagedThreadId;
            var processor = new RecordingFlip();
            await using var pipeline = new FrameProcessingPipeline(() => processor, error => throw error);
            var renderer = new PreviewRenderer();
            var frame = new VideoFrame(2, 1, Stopwatch.GetTimestamp());
            byte[] original = [10, 20, 30, 255, 40, 50, 60, 255];
            original.CopyTo(frame.Buffer, 0);
            pipeline.Publish(frame);
            await WaitForOutputAsync(pipeline.Output);
            Assert.True(renderer.Present(pipeline.Output));
            var pixels = new byte[8];
            renderer.Bitmap!.CopyPixels(pixels, 8, 0);
            Assert.Equal(new byte[] { 40, 50, 60 }, pixels.Take(3));
            Assert.Equal(new byte[] { 10, 20, 30 }, pixels.Skip(4).Take(3));
            Assert.NotEqual(uiThread, processor.ThreadId);
        });
    }

    [Fact]
    public async Task ViewModelChangesProcessorWhileRunningWithoutRestartingSource()
    {
        await RunOnStaAsync(async () =>
        {
            var source = new ControlledSource();
            await using var session = new CameraSession(source, NullLogger<CameraSession>.Instance);
            var viewModel = new MainViewModel(session, new PreviewRenderer(), NullLogger<MainViewModel>.Instance);
            await session.StartAsync(new CameraDevice("test", "Synthetic", "color"), new CameraMode(2, 1, 30, 1, "BGRA8"), default);
            Assert.False(viewModel.CanSelect);
            Assert.True(viewModel.CanSelectProcessor);
            viewModel.SelectedProcessor = VideoProcessors.Grayscale;
            var frame = new VideoFrame(1, 1, Stopwatch.GetTimestamp());
            new byte[] { 0, 0, 255, 17 }.CopyTo(frame.Buffer, 0);
            source.Receive!(frame);
            await WaitForOutputAsync(session.Frames!);
            using (var processed = session.Frames!.Take())
                Assert.Equal(new byte[] { 77, 77, 77, 17 }, processed!.Buffer.Take(4));
            Assert.Equal(1, source.Starts);
            Assert.True(session.IsRunning);
            await viewModel.CloseAsync();
            Assert.False(viewModel.CanSelectProcessor);
            Assert.False(session.IsRunning);
        });
    }

    private static Task WaitForOutputAsync(LatestFrameBuffer frames) => Task.Run(() =>
    {
        if (!SpinWait.SpinUntil(() => frames.Sample().QueueDepth == 1, TimeSpan.FromSeconds(5)))
            throw new TimeoutException("Processed output was not published.");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LiveSelectionRestartsCaptureAndFailureLeavesControlsUsable(bool fail)
    {
        await RunOnStaAsync(async () =>
        {
            var source = new SwitchingSource();
            await using var session = new CameraSession(source, NullLogger<CameraSession>.Instance);
            var vm = new MainViewModel(session, new PreviewRenderer(), NullLogger<MainViewModel>.Instance);
            try
            {
                await vm.InitializeAsync();
                vm.StartCommand.Execute(null);
                await WaitUntilAsync(() => session.IsRunning && vm.CanChangeCapture);
                Assert.False(vm.StartCommand.CanExecute(null));
                vm.SelectedProcessor = VideoProcessors.Grayscale;
                vm.SelectedMode = source.Modes[1];
                await WaitUntilAsync(() => vm.CanChangeCapture);
                Assert.Equal(2, source.Starts);
                Assert.Equal(source.Modes[1], source.CurrentMode);
                Assert.Same(VideoProcessors.Grayscale, vm.SelectedProcessor);
                source.FailStart = fail;
                vm.SelectedCamera = source.Devices[1];
                await WaitUntilAsync(() => vm.CanChangeCapture);
                Assert.Equal(3, source.Starts);
                Assert.Equal(source.Devices[1], source.CurrentDevice);
                Assert.Equal(!fail, session.IsRunning);
                Assert.Equal(fail, vm.StartCommand.CanExecute(null));
                if (fail) Assert.Contains("Test camera busy", vm.Status);
            }
            finally { await vm.CloseAsync(); }
        });
    }

    [Fact]
    public async Task StopCancelsLiveCameraChangeWithoutRestarting()
    {
        await RunOnStaAsync(async () =>
        {
            var source = new SwitchingSource();
            await using var session = new CameraSession(source, NullLogger<CameraSession>.Instance);
            var vm = new MainViewModel(session, new PreviewRenderer(), NullLogger<MainViewModel>.Instance);
            try
            {
                await vm.InitializeAsync();
                vm.StartCommand.Execute(null);
                await WaitUntilAsync(() => session.IsRunning && vm.CanChangeCapture);
                source.BlockModes = true;
                vm.SelectedCamera = source.Devices[1];
                await source.ReadingModes.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(vm.CanChangeCapture);
                await vm.StopAsync();
                Assert.False(session.IsRunning);
                Assert.Equal(1, source.Starts);
                Assert.True(vm.CanChangeCapture);
            }
            finally { await vm.CloseAsync(); }
        });
    }

    private static async Task WaitUntilAsync(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!ready()) await Task.Delay(10, timeout.Token);
    }

    private sealed class SwitchingSource : IVideoSource
    {
        public CameraDevice[] Devices { get; } = [new("one", "One", "color"), new("two", "Two", "color")];
        public CameraMode[] Modes { get; } = [new(1280, 720, 30, 1, "BGRA8"), new(640, 480, 30, 1, "BGRA8")];
        public CameraDevice? CurrentDevice;
        public CameraMode? CurrentMode;
        public int Starts;
        public bool FailStart, BlockModes;
        private bool _running;
        public TaskCompletionSource ReadingModes { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IReadOnlyList<CameraDevice>> GetDevicesAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<CameraDevice>>(Devices);
        public async Task<IReadOnlyList<CameraMode>> GetModesAsync(CameraDevice device, CancellationToken token)
        {
            Assert.False(_running);
            if (BlockModes) { ReadingModes.TrySetResult(); await Task.Delay(Timeout.Infinite, token); }
            return Modes;
        }
        public Task StartAsync(CameraDevice device, CameraMode mode, Action<VideoFrame> receive, Action<Exception> failed, CancellationToken token)
        {
            Assert.False(_running);
            Starts++; CurrentDevice = device; CurrentMode = mode;
            if (FailStart) throw new InvalidOperationException("Test camera busy");
            _running = true;
            return Task.CompletedTask;
        }
        public Task StopAsync() { _running = false; return Task.CompletedTask; }
    }

    private sealed class RecordingFlip : IVideoProcessor
    {
        public string Name => "Flip with thread observation";
        public int ThreadId { get; private set; }
        public void Process(VideoFrame frame, CancellationToken token)
        {
            ThreadId = Environment.CurrentManagedThreadId;
            VideoProcessors.HorizontalFlip.Process(frame, token);
        }
    }

    private sealed class ControlledSource : IVideoSource
    {
        public int Starts { get; private set; }
        public Action<VideoFrame>? Receive { get; private set; }
        public Task<IReadOnlyList<CameraDevice>> GetDevicesAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<CameraDevice>>([]);
        public Task<IReadOnlyList<CameraMode>> GetModesAsync(CameraDevice device, CancellationToken token) => throw new NotSupportedException();
        public Task StartAsync(CameraDevice device, CameraMode mode, Action<VideoFrame> receive, Action<Exception> failed, CancellationToken token)
        {
            Starts++; Receive = receive; return Task.CompletedTask;
        }
        public Task StopAsync() => Task.CompletedTask;
    }

    private static Task RunOnStaAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try { await action(); completion.SetResult(); }
                catch (Exception error) { completion.SetException(error); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    private sealed class EmptySource : IVideoSource
    {
        public Task<IReadOnlyList<CameraDevice>> GetDevicesAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<CameraDevice>>([]);
        public Task<IReadOnlyList<CameraMode>> GetModesAsync(CameraDevice device, CancellationToken token) => throw new NotSupportedException();
        public Task StartAsync(CameraDevice device, CameraMode mode, Action<VideoFrame> receive, Action<Exception> failed, CancellationToken token) => throw new NotSupportedException();
        public Task StopAsync() => Task.CompletedTask;
    }
}
