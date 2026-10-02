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
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var logDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Veylo", "Logs");
            var services = new ServiceCollection();
            services.AddLogging(builder => builder.AddProvider(new JsonLogProvider(logDirectory)));
            services.AddSingleton<IVideoSource>(provider => new WindowsCameraSource(
                operation => Dispatcher.InvokeAsync(operation).Task.Unwrap(),
                provider.GetRequiredService<ILogger<WindowsCameraSource>>()));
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
            services.AddSingleton<MainViewModel>();
            services.AddSingleton<MainWindow>();
            _services = services.BuildServiceProvider();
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

    public async Task ShutdownServicesAsync()
    {
        if (_services is null) return;
        _services.GetRequiredService<ILogger<App>>().LogInformation("Application shutting down");
        await _services.GetRequiredService<CameraSession>().DisposeAsync();
        await _services.DisposeAsync();
        _services = null;
    }
}
