using System.ComponentModel;
using System.Windows;

namespace Veylo.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _closing, _closed;
    private SettingsWindow? _settings;
    private void OpenSettings(object sender, RoutedEventArgs args)
    {
        if (_settings is not null) { _settings.Activate(); return; }
        _settings = new SettingsWindow(_viewModel) { Owner = this };
        _settings.Closed += (_, _) => { _settings = null; if (!_closing) SettingsButton.Focus(); };
        _settings.Show();
    }
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        Loaded += async (_, _) => await _viewModel.InitializeAsync();
        Closing += OnClosing;
    }
    private async void OnClosing(object? sender, CancelEventArgs args)
    {
        if (_closed) return;
        args.Cancel = true;
        if (_closing) return;
        _closing = true;
        try
        {
            await _viewModel.CloseAsync();
            await ((App)System.Windows.Application.Current).ShutdownServicesAsync();
            _closed = true;
            // Cleanup can complete synchronously inside Closing; defer until that event returns.
            _ = Dispatcher.BeginInvoke(Close);
        }
        catch (Exception error)
        {
            _viewModel.ShowError(error);
            _closing = false;
            MessageBox.Show(this, $"Camera cleanup failed: {error.Message}\nClose again to retry.", "Shutdown error");
        }
    }
}
