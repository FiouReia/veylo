using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Veylo.Core;
using Veylo.AI;
using Veylo.Platform.Windows;

namespace Veylo.App;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;
    private RunState? _runState;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var dataDirectory = Environment.GetEnvironmentVariable("VEYLO_DATA_DIRECTORY")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Veylo");
            _runState = new RunState(dataDirectory);
            var logDirectory = Path.Combine(dataDirectory, "Logs");
            var services = new ServiceCollection();
            services.AddSingleton(new SettingsStore(dataDirectory));
            services.AddSingleton(_runState);
            services.AddLogging(builder => builder.AddProvider(new JsonLogProvider(logDirectory)));
            services.AddSingleton<IVideoSource>(provider => new WindowsCameraSource(
                operation => Dispatcher.InvokeAsync(operation).Task.Unwrap(),
                provider.GetRequiredService<ILogger<WindowsCameraSource>>()));
            services.AddSingleton<ProcessedFrameHub>();
            services.AddSingleton<PhotoCaptureService>();
            services.AddSingleton<VideoRecordingService>();
            services.AddSingleton<CaptureControls>();
            services.AddSingleton<CameraSession>();
            services.AddSingleton<VideoOutput>();
            services.AddSingleton<BackgroundState>();
            services.AddSingleton<BackgroundControls>();
            services.AddSingleton(provider => new InferenceSettings(InferenceBackend.Automatic,
                FallbackReporter: error => provider.GetRequiredService<ILogger<App>>().LogWarning(error, "DirectML initialization failed; using CPU")));
            services.AddSingleton(provider => new BackgroundRemovalProcessor(new PPHumanSegModel(
                Path.Combine(AppContext.BaseDirectory, "Models", PPHumanSegModel.FileName), provider.GetRequiredService<InferenceSettings>()), backgrounds: provider.GetRequiredService<BackgroundState>()));
            services.AddSingleton<IReadOnlyList<IVideoProcessor>>(provider =>
                [.. VideoProcessors.All, provider.GetRequiredService<BackgroundRemovalProcessor>(), provider.GetRequiredService<RvmProcessor>(),
                    .. provider.GetServices<IVideoProcessor>()]);
            services.AddSingleton(provider => new RvmProcessor(new RvmModel(
                Path.Combine(AppContext.BaseDirectory, "Models", RvmModel.FileName), provider.GetRequiredService<InferenceSettings>()), backgrounds: provider.GetRequiredService<BackgroundState>()));
            services.AddSingleton<IVideoProcessor>(provider => new BackgroundRemovalProcessor(new PPHumanSegModel(
                Path.Combine(AppContext.BaseDirectory, "Models", PPHumanSegModel.FileName)), "AI background removal (CPU)", provider.GetRequiredService<BackgroundState>()));
            services.AddSingleton<IVideoProcessor>(provider => new RvmProcessor(new RvmModel(
                Path.Combine(AppContext.BaseDirectory, "Models", RvmModel.FileName)), "RVM MobileNetV3 (CPU)", provider.GetRequiredService<BackgroundState>()));
            services.AddSingleton<PreviewRenderer>();
            services.AddSingleton(_ => new ThemeService(Resources, Dispatcher));
            services.AddSingleton<MainViewModel>();
            services.AddSingleton<MainWindow>();
            _services = services.BuildServiceProvider();
            DispatcherUnhandledException += (_, args) => LogFatal(args.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, args) => LogFatal(args.ExceptionObject as Exception);
            _services.GetRequiredService<ILogger<App>>().LogInformation("Application started on {OS}; logs at {LogDirectory}",
                Environment.OSVersion.VersionString, logDirectory);
            MainWindow = _services.GetRequiredService<MainWindow>();
            MainWindow.Show();
        }
        catch (Exception error)
        {
            MessageBox.Show($"Application startup failed: {error.Message}", "Veylo", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void LogFatal(Exception? error)
    {
        try { _services?.GetRequiredService<ILogger<App>>().LogCritical(error, "Unhandled error; next launch uses safe startup"); }
        catch { /* Fatal reporting must not hide the original failure. */ }
    }

    public async Task ShutdownServicesAsync()
    {
        if (_services is null) return;
        _services.GetRequiredService<ILogger<App>>().LogInformation("Application shutting down");
        await _services.GetRequiredService<CameraSession>().DisposeAsync();
        // The externally created RunState is owned here, not by the service container.
        await _services.DisposeAsync();
        _services = null;
        _runState?.MarkClean();
        _runState?.Dispose();
        _runState = null;
    }
}
