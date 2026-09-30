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
