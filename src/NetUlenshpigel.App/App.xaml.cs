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

        SetBrush("BackgroundBrush", useLightTheme ? "#F1F3F5" : "#111418");
        SetBrush("PanelBrush", useLightTheme ? "#FFFFFF" : "#1B2027");
        SetBrush("AccentBrush", useLightTheme ? "#087F78" : "#42D6C5");
        SetBrush("TextBrush", useLightTheme ? "#20262D" : "#F2F4F7");
        SetBrush("MutedBrush", useLightTheme ? "#66717D" : "#A2ABB7");
        SetBrush("BorderBrush", useLightTheme ? "#D5DAE0" : "#343C47");
        SetBrush("ConsoleBackgroundBrush", useLightTheme ? "#F7F8FA" : "#0B0E12");
        SetBrush("ConsoleTextBrush", useLightTheme ? "#20262D" : "#E8EDF2");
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
