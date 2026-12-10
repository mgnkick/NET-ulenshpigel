using System.Windows;
using Microsoft.Win32;

namespace NetUlenshpigel;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ApplyWindowsTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        base.OnExit(e);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General) return;
        Dispatcher.BeginInvoke(new Action(ApplyWindowsTheme));
    }

    private void ApplyWindowsTheme()
    {
        var useLightTheme = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            useLightTheme = Convert.ToInt32(key?.GetValue("AppsUseLightTheme", 0)) == 1;
        }
        catch
        {
            // If Windows theme cannot be read, use the application's dark default.
        }

        SetBrush("BackgroundBrush", useLightTheme ? "#F3F6F9" : "#10151D");
        SetBrush("PanelBrush", useLightTheme ? "#FFFFFF" : "#18212D");
        SetBrush("AccentBrush", "#20A875");
        SetBrush("TextBrush", useLightTheme ? "#17212B" : "#E8EEF5");
        SetBrush("MutedBrush", useLightTheme ? "#5D6B79" : "#94A3B8");
        SetBrush("BorderBrush", useLightTheme ? "#D5DEE7" : "#304052");
        SetBrush("ConsoleBackgroundBrush", useLightTheme ? "#F7FAFC" : "#0B1017");
        SetBrush("ConsoleTextBrush", useLightTheme ? "#155B3C" : "#B8F4D6");
    }

    private void SetBrush(string key, string color)
    {
        if (Resources[key] is not System.Windows.Media.SolidColorBrush brush) return;
        brush.Color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color);
    }
}
