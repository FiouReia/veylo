using System.Windows;

namespace Veylo.App;

public partial class SettingsWindow : Window
{
    public SettingsWindow(MainViewModel viewModel) { InitializeComponent(); DataContext = viewModel; }
    private void CloseSettings(object sender, RoutedEventArgs args) => Close();
}
