using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Veylo.App;

public enum AppTheme { System, Light, Dark }

/// <summary>Updates semantic brushes without recreating views or touching video resources.</summary>
public sealed class ThemeService : IDisposable
{
    private readonly ResourceDictionary _resources;
    private readonly Dispatcher _dispatcher;
    private bool _disposed;
    public AppTheme Selected { get; private set; }
    public ThemeService(ResourceDictionary resources, Dispatcher dispatcher)
    {
        _resources = resources; _dispatcher = dispatcher;
        Apply(AppTheme.System);
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }
    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs args)
    {
        if (_disposed || _dispatcher.HasShutdownStarted) return;
        _dispatcher.BeginInvoke(() => { if (!_disposed) Apply(Selected); });
    }
    public void Apply(AppTheme theme)
    {
        Selected = theme;
        var dark = theme == AppTheme.Dark || theme == AppTheme.System && IsSystemDark();
        Set("Background", dark ? "#15181E" : "#F4F6F9");
        Set("Surface", dark ? "#20252D" : "#FFFFFF");
        Set("SurfaceSecondary", dark ? "#2B323D" : "#E9EEF5");
        Set("Border", dark ? "#465160" : "#C3CCD9");
        Set("TextPrimary", dark ? "#F1F4F9" : "#182334");
        Set("TextSecondary", dark ? "#BCC6D4" : "#47566B");
        Set("TextMuted", dark ? "#A1AEC0" : "#5D6D81");
        Set("Accent", dark ? "#80B4FF" : "#185ABC");
        Set("AccentHover", dark ? "#A7CDFF" : "#104795");
        Set("AccentText", dark ? "#12243E" : "#FFFFFF");
        Set("Success", dark ? "#82D9AC" : "#186A42");
        Set("Warning", dark ? "#F0CA78" : "#805000");
        Set("Error", dark ? "#FFABA6" : "#B3261E");
        Set("PreviewBackground", "#202020");
        Set("PreviewText", "#C4CEDB");
        if (SystemParameters.HighContrast)
        {
            foreach (var name in new[] { "Background", "Surface", "SurfaceSecondary", "PreviewBackground" })
                _resources[name] = SystemColors.WindowBrush;
            foreach (var name in new[] { "TextPrimary", "TextSecondary", "TextMuted", "Border", "Success", "Warning", "Error", "PreviewText" })
                _resources[name] = SystemColors.WindowTextBrush;
            _resources["Accent"] = _resources["AccentHover"] = SystemColors.HighlightBrush;
            _resources["AccentText"] = SystemColors.HighlightTextBrush;
        }
    }
    private void Set(string key, string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze(); _resources[key] = brush;
    }
    private static bool IsSystemDark()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int value && value == 0; }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return false; }
    }
    public void Dispose() { _disposed = true; SystemEvents.UserPreferenceChanged -= OnPreferenceChanged; }
}
