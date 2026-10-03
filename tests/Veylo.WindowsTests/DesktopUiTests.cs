using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Veylo.AI;
using Veylo.App;
using Veylo.Core;
using Xunit;

namespace Veylo.WindowsTests;

public sealed class DesktopUiTests
{
    [Fact]
    public async Task ThemeResourcesUpdateAndMaintainReadableContrast()
    {
        await OnSta(() =>
        {
            var resources = new ResourceDictionary();
            using var themes = new ThemeService(resources, Dispatcher.CurrentDispatcher);
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark, AppTheme.System })
            {
                themes.Apply(theme);
                Assert.Equal(theme, themes.Selected);
                foreach (var foreground in new[] { "TextPrimary", "TextSecondary", "TextMuted" })
                    Assert.True(Contrast(((SolidColorBrush)resources[foreground]).Color, ((SolidColorBrush)resources["Surface"]).Color) >= 4.5);
                Assert.True(Contrast(((SolidColorBrush)resources["AccentText"]).Color, ((SolidColorBrush)resources["Accent"]).Color) >= 4.5);
            }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task ContextualBackgroundRestoresAiAndNonePreservesChosenBackground()
    {
        await OnSta(async () =>
        {
            using var processor = new RvmProcessor(new RvmModel("unused-until-capture.onnx"));
            await using var session = new CameraSession(new EmptySource(), NullLogger<CameraSession>.Instance);
            var vm = new MainViewModel(session, new PreviewRenderer(), NullLogger<MainViewModel>.Instance,
                [.. VideoProcessors.All, processor]);
            try
            {
                Assert.Equal("None", vm.BackgroundEffect);
                vm.BackgroundEffect = "Blur";
                Assert.Same(processor, vm.SelectedProcessor);
                Assert.Equal(BackgroundKind.Blur, vm.Backgrounds.Kind);
                vm.BackgroundEffect = "None";
                Assert.Same(VideoProcessors.Original, vm.SelectedProcessor);
                Assert.Equal(BackgroundKind.Blur, vm.Backgrounds.Kind);
                vm.BackgroundEffect = "Color";
                Assert.Same(processor, vm.SelectedProcessor);
                Assert.Equal(BackgroundKind.Solid, vm.Backgrounds.Kind);
                vm.SelectedProcessor = VideoProcessors.Grayscale;
                Assert.Equal("None", vm.BackgroundEffect);
                Assert.Contains("Grayscale", vm.ProcessingState);
            }
            finally { await vm.CloseAsync(); }
        });
    }

    [Fact]
    public async Task ThemeChoiceSurvivesSettingsAndViewModelRecreation()
    {
        await OnSta(async () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "Veylo-ui-" + Guid.NewGuid());
            try
            {
                var store = new SettingsStore(directory);
                await using var session = new CameraSession(new EmptySource(), NullLogger<CameraSession>.Instance);
                var vm = new MainViewModel(session, new PreviewRenderer(), NullLogger<MainViewModel>.Instance, settingsStore: store);
                await vm.InitializeAsync();
                vm.SelectedTheme = AppTheme.Dark;
                await vm.CloseAsync();
                Assert.Equal(AppTheme.Dark, store.Load().Theme);
                await using var secondSession = new CameraSession(new EmptySource(), NullLogger<CameraSession>.Instance);
                var second = new MainViewModel(secondSession, new PreviewRenderer(), NullLogger<MainViewModel>.Instance, settingsStore: store);
                Assert.Equal(AppTheme.Dark, second.SelectedTheme);
                Assert.False(secondSession.IsRunning);
                await second.CloseAsync();
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        });
    }

    private static double Contrast(Color a, Color b)
    {
        static double Channel(byte value) { var c = value / 255d; return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
        static double Luminance(Color c) => .2126 * Channel(c.R) + .7152 * Channel(c.G) + .0722 * Channel(c.B);
        var x = Luminance(a); var y = Luminance(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }
    private static Task OnSta(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try { await action(); completion.TrySetResult(); }
                catch (Exception error) { completion.TrySetException(error); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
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
