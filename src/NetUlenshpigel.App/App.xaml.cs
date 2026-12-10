using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace NetUlenshpigel;

public partial class App : System.Windows.Application
{
    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NET-ulenshpigel", "Logs");

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        base.OnStartup(e);
        ApplyWindowsTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        WriteStartupLog("Application startup completed.");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        WriteStartupLog("Application exit.");
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        WriteStartupLog("Unhandled WPF exception", e.Exception);
        try
        {
            System.Windows.MessageBox.Show(
                "В программе произошла ошибка. Подробности сохранены в журнале:\n" +
                Path.Combine(LogDirectory, "startup.log"),
                "NET-ulenshpigel — ошибка",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch { }
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        WriteStartupLog("Unhandled application-domain exception", e.ExceptionObject as Exception);
    }

    private static void WriteStartupLog(string message, Exception? exception = null)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            File.AppendAllText(
                Path.Combine(LogDirectory, "startup.log"),
                $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}" +
                (exception is null ? string.Empty : exception + Environment.NewLine) +
                Environment.NewLine);
        }
        catch { }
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
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize");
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
        // XAML Freezable resources can be frozen by WPF. Never mutate the
        // existing brush: replace it with a fresh instance instead.
        var parsedColor = (System.Windows.Media.Color)
            System.Windows.Media.ColorConverter.ConvertFromString(color);

        Resources[key] = new System.Windows.Media.SolidColorBrush(parsedColor);
    }
}
