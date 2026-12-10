using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NetUlenshpigel;

public partial class MainWindow : Window
{
    private bool IsEngineering => ModeToggle.IsChecked == true;

    public MainWindow()
    {
        InitializeComponent();
        AppendConsole("NET-ulenshpigel 0.1.0 — локальная инженерная консоль");
        AppendConsole("Введите help для справки.");
    }

    private void ModeToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (ConsoleNav is null) return;
        ModeToggle.Content = IsEngineering ? "Инженерный режим" : "Простой режим";
        ConsoleNav.Visibility = IsEngineering ? Visibility.Visible : Visibility.Collapsed;
        RouteNav.Visibility = IsEngineering ? Visibility.Visible : Visibility.Collapsed;
        SystemNav.Visibility = IsEngineering ? Visibility.Visible : Visibility.Collapsed;
        LogsNav.Visibility = IsEngineering ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string page) return;
        HomePage.Visibility = page == "home" ? Visibility.Visible : Visibility.Collapsed;
        ConsolePage.Visibility = page == "console" && IsEngineering ? Visibility.Visible : Visibility.Collapsed;
        PlaceholderPage.Visibility = page is not "home" and not "console" ? Visibility.Visible : Visibility.Collapsed;
        NetworkScanButton.Visibility = page == "network" ? Visibility.Visible : Visibility.Collapsed;
        NetworkOutput.Visibility = page == "network" ? Visibility.Visible : Visibility.Collapsed;
        if (PlaceholderPage.Visibility != Visibility.Visible) return;

        (PageTitle.Text, PageDescription.Text) = page switch
        {
            "network" => ("Проверка сети", "Интерфейсы, шлюз, DNS, доступность узлов и качество соединения."),
            "route" => ("Маршрут / WinMTR", "Трассировка с измерениями по каждому хопу. Отсутствие ICMP-ответа от промежуточного маршрутизатора само по себе не доказывает потерю транзитного трафика."),
            "system" => ("Службы и драйверы", "Инвентаризация сетевых служб, драйверов, устройств и зависимостей. По умолчанию — только чтение."),
            "logs" => ("Журнал и отчёты", "Подробные локальные журналы, фильтрация событий и экспорт диагностического ZIP-пакета."),
            _ => ("Раздел", "Раздел готовится.")
        };
    }

    private void NetworkScan_Click(object sender, RoutedEventArgs e)
    {
        NetworkOutput.Text = "Собираем сведения об адаптерах...";
        try
        {
            NetworkOutput.Text = NetworkInventory.CreateReport();
            AppendConsole("Собрана инвентаризация сетевых адаптеров.");
        }
        catch (Exception ex)
        {
            NetworkOutput.Text = "Не удалось получить сведения о сетевых адаптерах: " + ex.Message;
            AppendConsole("Ошибка инвентаризации сетевых адаптеров: " + ex.Message);
        }
    }

    private async void QuickCheck_Click(object sender, RoutedEventArgs e)
    {
        ResultText.Text = "Выполняется проверка...";
        var gateway = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().GatewayAddresses)
            .Select(g => g.Address)
            .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);

        var first = await ProbeAsync("1.1.1.1");
        var second = await ProbeAsync("8.8.8.8");
        ResultText.Text = $"Шлюз: {gateway?.ToString() ?? "не обнаружен"}\n" +
            $"1.1.1.1: {FormatProbe(first)}\n8.8.8.8: {FormatProbe(second)}\n\n" +
            ExplainConnectivity(gateway, first, second);
        AppendConsole("Выполнена быстрая проверка подключения.");
    }

    private async void DnsCheck_Click(object sender, RoutedEventArgs e)
    {
        ResultText.Text = "Проверяем DNS...";
        try
        {
            var addresses = await Dns.GetHostAddressesAsync("example.com");
            ResultText.Text = "DNS работает. example.com: " + string.Join(", ", addresses.Select(a => a.ToString()));
        }
        catch (Exception ex)
        {
            ResultText.Text = "DNS-запрос не выполнен: " + ex.Message + "\nПроверьте настройки DNS и доступность DNS-сервера.";
        }
        AppendConsole("Выполнена проверка DNS.");
    }

    private static async Task<PingReply?> ProbeAsync(string host)
    {
        try { using var ping = new Ping(); return await ping.SendPingAsync(host, 1800); }
        catch { return null; }
    }

    private static string FormatProbe(PingReply? reply) =>
        reply?.Status == IPStatus.Success ? $"ответ, {reply.RoundtripTime} мс" : $"нет ответа ({reply?.Status.ToString() ?? "ошибка"})";

    private static string ExplainConnectivity(IPAddress? gateway, PingReply? first, PingReply? second)
    {
        if (gateway is null) return "Не найден активный IPv4-шлюз. Проверьте подключение адаптера и получение IP-адреса.";
        if (first?.Status == IPStatus.Success || second?.Status == IPStatus.Success)
            return "Есть IP-связность с внешним узлом. Если сайты не открываются, проверьте DNS, прокси и настройки браузера.";
        return "Внешние узлы не ответили на ICMP. Это может быть фильтрация ping, проблема маршрута или отсутствие доступа. Нужны дополнительные TCP/DNS-проверки.";
    }

    private void Report_Click(object sender, RoutedEventArgs e)
    {
        var report = $"NET-ulenshpigel quick report\r\nTime: {DateTimeOffset.Now:O}\r\nMachine: {Environment.MachineName}\r\nOS: {Environment.OSVersion}\r\n";
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"NET-ulenshpigel-report-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        File.WriteAllText(path, report);
        ResultText.Text = $"Базовый отчёт сохранён на рабочем столе:\n{path}";
    }

    private void Command_Click(object sender, RoutedEventArgs e) => RunCommand();
    private void CommandInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) RunCommand();
    }

    private async void RunCommand()
    {
        var input = CommandInput.Text.Trim();
        if (input.Length == 0) return;
        AppendConsole($"> {input}");
        CommandInput.Clear();
        var parts = input.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var command = parts[0].ToLowerInvariant();
        var argument = parts.Length > 1 ? parts[1].Trim() : "";

        switch (command)
        {
            case "help":
                AppendConsole("Команды: help, about, ipconfig, ping <узел>, dns <имя>, adapters, network, clear");
                break;
            case "about":
                AppendConsole("NET-ulenshpigel 0.1.0 — локальная диагностика Windows.");
                break;
            case "clear":
                ConsoleOutput.Clear();
                break;
            case "ipconfig":
                await RunSystemToolAsync("ipconfig.exe", new[] { "/all" });
                break;
            case "ping":
                if (!IsValidHost(argument)) { AppendConsole("Использование: ping <имя или IP-адрес>"); break; }
                await RunSystemToolAsync("ping.exe", new[] { "-n", "4", argument });
                break;
            case "dns":
                if (!IsValidHost(argument)) { AppendConsole("Использование: dns <имя или IP-адрес>"); break; }
                try
                {
                    var found = await Dns.GetHostAddressesAsync(argument);
                    AppendConsole(string.Join(Environment.NewLine, found.Select(x => x.ToString())));
                }
                catch (Exception ex) { AppendConsole("DNS: " + ex.Message); }
                break;
            case "adapters":
            case "network":
                AppendConsole(NetworkInventory.CreateReport());
                break;
            default:
                AppendConsole("Неизвестная команда. Введите help. Произвольный запуск команд отключён.");
                break;
        }
    }

    private static bool IsValidHost(string value) =>
        value.Length is > 0 and < 254 && value.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or ':');

    private async Task RunSystemToolAsync(string file, IEnumerable<string> args)
    {
        try
        {
            var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start);
            if (process is null) { AppendConsole("Не удалось запустить инструмент Windows."); return; }
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            AppendConsole(await outputTask);
            var error = await errorTask;
            if (!string.IsNullOrWhiteSpace(error)) AppendConsole(error);
        }
        catch (Exception ex) { AppendConsole("Ошибка запуска: " + ex.Message); }
    }

    private void AppendConsole(string text)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => AppendConsole(text)); return; }
        ConsoleOutput.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}");
        ConsoleOutput.ScrollToEnd();
    }
}
