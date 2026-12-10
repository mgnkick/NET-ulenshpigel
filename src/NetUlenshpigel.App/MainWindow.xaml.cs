using System.IO;
using Microsoft.Win32;
using System.ComponentModel;
using System.Security.Principal;
using Forms = System.Windows.Forms;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfMessageBox = System.Windows.MessageBox;
using WpfButton = System.Windows.Controls.Button;

namespace NetUlenshpigel;

public partial class MainWindow : Window
{
    private bool IsEngineering => ModeToggle.IsChecked == true;
    private readonly Forms.NotifyIcon _trayIcon;
    private bool _allowExit;
    private bool _adminCheckDone;
    private CancellationTokenSource? _traceCancellation;
    private ConnectivityResult? _lastConnectivityResult;

    public MainWindow()
    {
        InitializeComponent();

        var trayMenu = new Forms.ContextMenuStrip();
        trayMenu.Items.Add("Открыть NET-ulenshpigel", null, (_, _) => RestoreFromTray());
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add("Полностью выйти", null, (_, _) => ExitApplication());
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = GetApplicationTrayIcon(),
            Text = "NET-ulenshpigel",
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        AppendConsole("NET-ulenshpigel 0.1.0 — локальная инженерная консоль");
        AppendConsole("Введите help для справки.");
    }


    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_adminCheckDone) return;
        _adminCheckDone = true;
        // Приложение стартует в простом режиме: сразу скрываем инженерные разделы.
        ModeToggle_Changed(ModeToggle, new RoutedEventArgs());
        RefreshAdapterPicker();
        await CheckAdministratorRightsAsync();
    }

    private Task CheckAdministratorRightsAsync()
    {
        var isAdministrator = false;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            isAdministrator = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception ex)
        {
            AdminStatus.Text = "Права: не удалось проверить";
            AppendConsole("Не удалось проверить права администратора: " + ex.Message);
            return Task.CompletedTask;
        }

        if (isAdministrator)
        {
            AdminStatus.Text = "Права: администратор";
            AppendConsole("Приложение запущено с правами администратора.");
            return Task.CompletedTask;
        }

        AdminStatus.Text = "Права: обычный пользователь";
        AppendConsole("Приложение запущено без повышения прав.");
        var choice = WpfMessageBox.Show(
            "NET-ulenshpigel запущен без прав администратора.\n\n" +
            "Для части инженерной диагностики (службы, драйверы и системные параметры) потребуются повышенные права.\n\n" +
            "Да — перезапустить программу от имени администратора.\n" +
            "Нет — продолжить в обычном режиме.",
            "Проверка прав NET-ulenshpigel",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.Yes);

        if (choice == MessageBoxResult.Yes)
        {
            try
            {
                var executable = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(executable))
                    throw new InvalidOperationException("Не удалось определить путь к исполняемому файлу.");
                Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true, Verb = "runas" });
                _allowExit = true;
                Close();
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                AppendConsole("Запрос UAC отменён. Продолжаем без прав администратора.");
                AdminStatus.Text = "Права: обычный пользователь";
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show("Не удалось перезапустить программу с повышенными правами:\n" + ex.Message,
                    "NET-ulenshpigel", MessageBoxButton.OK, MessageBoxImage.Warning);
                AppendConsole("Ошибка повышения прав: " + ex.Message);
            }
        }
        return Task.CompletedTask;
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized) return;
        Hide();
        ShowInTaskbar = false;
        _trayIcon.ShowBalloonTip(1800, "NET-ulenshpigel",
            "Программа продолжает работать в системном трее.", Forms.ToolTipIcon.Info);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowExit)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon.ContextMenuStrip?.Dispose();
            return;
        }
        e.Cancel = true;
        Hide();
        ShowInTaskbar = false;
    }

    private static System.Drawing.Icon GetApplicationTrayIcon()
    {
        try
        {
            var executable = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(executable))
            {
                using var extracted = System.Drawing.Icon.ExtractAssociatedIcon(executable);
                if (extracted is not null) return (System.Drawing.Icon)extracted.Clone();
            }
        }
        catch { }

        return (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone();
    }

    private void RestoreFromTray()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApplication()
    {
        _allowExit = true;
        Close();
    }

    private void ModeToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (ConsoleNav is null) return;
        ModeToggle.Content = IsEngineering ? "Вернуться в простой режим" : "Инженерный режим";
        HomeNav.Content = IsEngineering ? "Обзор" : "Помощник";
        NavigationPanel.Visibility = IsEngineering ? Visibility.Visible : Visibility.Collapsed;
        NavigationColumn.Width = IsEngineering ? new GridLength(220) : new GridLength(0);

        // В простом режиме остаются только понятные пользовательские сценарии.
        // Инженерный режим открывает полный набор инструментов и тех. протоколов.
        NetworkNav.Visibility = IsEngineering ? Visibility.Visible : Visibility.Collapsed;
        RecoveryNav.Visibility = IsEngineering ? Visibility.Visible : Visibility.Collapsed;
        RouteNav.Visibility = IsEngineering ? Visibility.Visible : Visibility.Collapsed;
        SystemNav.Visibility = IsEngineering ? Visibility.Visible : Visibility.Collapsed;
        LogsNav.Visibility = IsEngineering ? Visibility.Visible : Visibility.Collapsed;
        ConsoleNav.Visibility = IsEngineering ? Visibility.Visible : Visibility.Collapsed;

        HomeTitle.Text = IsEngineering ? "Обзор диагностики" : "Чем помочь?";
        HomeDescription.Text = IsEngineering
            ? "Сводка состояния подключения и быстрый доступ к диагностическим сценариям. Подробные инструменты находятся в разделах слева."
            : "Выберите проблему. Я проверю подключение, найду вероятную причину и предложу понятный следующий шаг.";

        if (!IsEngineering &&
            (ConsolePage.Visibility == Visibility.Visible ||
             PlaceholderPage.Visibility == Visibility.Visible))
        {
            HomePage.Visibility = Visibility.Visible;
            ConsolePage.Visibility = Visibility.Collapsed;
            PlaceholderPage.Visibility = Visibility.Collapsed;
            NetworkToolsPage.Visibility = Visibility.Collapsed;
            RecoveryToolsPage.Visibility = Visibility.Collapsed;
            RouteToolsPage.Visibility = Visibility.Collapsed;
            SystemToolsPage.Visibility = Visibility.Collapsed;
            LogsToolsPage.Visibility = Visibility.Collapsed;
        }
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not WpfButton button || button.Tag is not string page) return;
        HomePage.Visibility = page == "home" ? Visibility.Visible : Visibility.Collapsed;
        ConsolePage.Visibility = page == "console" && IsEngineering ? Visibility.Visible : Visibility.Collapsed;
        PlaceholderPage.Visibility = page is not "home" and not "console" ? Visibility.Visible : Visibility.Collapsed;
        NetworkToolsPage.Visibility = page == "network" ? Visibility.Visible : Visibility.Collapsed;
        RecoveryToolsPage.Visibility = page == "recovery" ? Visibility.Visible : Visibility.Collapsed;
        RouteToolsPage.Visibility = page == "route" ? Visibility.Visible : Visibility.Collapsed;
        SystemToolsPage.Visibility = page == "system" ? Visibility.Visible : Visibility.Collapsed;
        LogsToolsPage.Visibility = page == "logs" ? Visibility.Visible : Visibility.Collapsed;

        (PageTitle.Text, PageDescription.Text) = page switch
        {
            "recovery" => ("Восстановление", "Безопасные инструменты для восстановления сетевого подключения Windows."),
            "network" => ("Проверка сети", "Адаптеры, адреса, шлюзы, DNS, таблицы маршрутизации, ARP и проверка TCP-портов."),
            "route" => ("Маршрут / WinMTR", "Последовательная трассировка с повторными ICMP-пробами. Потери промежуточных ICMP-ответов не трактуются как потери транзитного трафика."),
            "system" => ("Службы и драйверы", "Инвентаризация служб Windows, сетевых устройств и сетевых компонентов. Все операции только для чтения."),
            "logs" => ("Журнал и отчёты", "Просмотр системных и сетевых событий Windows, экспорт локального диагностического ZIP-отчёта."),
            _ => ("Раздел", "Выберите диагностический инструмент.")
        };
    }


    private void RefreshAdapters_Click(object sender, RoutedEventArgs e) => RefreshAdapterPicker();

    private void RefreshAdapterPicker()
    {
        if (AdapterPicker is null) return;
        var selected = AdapterPicker.SelectedItem as string;
        AdapterPicker.ItemsSource = RepairTools.GetAdapterNames();
        if (selected is not null && AdapterPicker.Items.Contains(selected)) AdapterPicker.SelectedItem = selected;
        else if (AdapterPicker.Items.Count > 0) AdapterPicker.SelectedIndex = 0;
    }

    private bool ConfirmSystemAction(string title, string message) =>
        WpfMessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private bool EnsureAdministratorForRecovery()
    {
        if (RepairTools.IsAdministrator()) return true;
        WpfMessageBox.Show("Для этой операции нужны права администратора. Закройте программу и запустите её от имени администратора.", "Недостаточно прав", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private async void FlushDns_Click(object sender, RoutedEventArgs e)
    {
        SetOutputText(RecoveryOutput, "Очищаем DNS-кэш...");
        SetOutputText(RecoveryOutput, await RepairTools.FlushDnsAsync());
    }

    private async void RenewDhcp_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureAdministratorForRecovery()) return;
        if (!ConfirmSystemAction("Обновление DHCP", "Сетевое подключение может временно прерваться. Продолжить?")) return;
        SetOutputText(RecoveryOutput, "Обновляем DHCP-адреса...");
        SetOutputText(RecoveryOutput, await RepairTools.RenewDhcpAsync());
    }

    private async void ResetWinsock_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureAdministratorForRecovery()) return;
        if (!ConfirmSystemAction("Сброс Winsock", "Будет сброшен каталог Winsock. Для применения потребуется перезагрузка Windows. Продолжить?")) return;
        SetOutputText(RecoveryOutput, "Выполняем сброс Winsock...");
        SetOutputText(RecoveryOutput, await RepairTools.ResetWinsockAsync());
    }

    private async void RestartAdapter_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureAdministratorForRecovery()) return;
        if (AdapterPicker.SelectedItem is not string adapter) { SetOutputText(RecoveryOutput, "Сначала выберите сетевой адаптер."); return; }
        if (!ConfirmSystemAction("Перезапуск адаптера", $"Отключить и снова включить адаптер «{adapter}»? Интернет через него временно пропадёт.")) return;
        SetOutputText(RecoveryOutput, $"Перезапускаем {adapter}...");
        SetOutputText(RecoveryOutput, await RepairTools.RestartAdapterAsync(adapter));
        RefreshAdapterPicker();
    }

    private async void RestartService_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not WpfButton button || button.Tag is not string service) return;
        if (!EnsureAdministratorForRecovery()) return;
        if (!ConfirmSystemAction("Перезапуск службы", $"Перезапустить службу «{service}»? Это может повлиять на сетевое подключение.")) return;
        SetOutputText(RecoveryOutput, $"Перезапускаем службу {service}...");
        SetOutputText(RecoveryOutput, await RepairTools.RestartServiceAsync(service));
    }

    private void NetworkScan_Click(object sender, RoutedEventArgs e)
    {
        SetOutputText(NetworkOutput, "Собираем сведения об адаптерах...");
        try
        {
        SetOutputText(NetworkOutput, NetworkInventory.CreateReport());
            AppendConsole("Собрана инвентаризация сетевых адаптеров.");
        }
        catch (Exception ex)
        {
        SetOutputText(NetworkOutput, "Не удалось получить сведения о сетевых адаптерах: " + ex.Message);
            AppendConsole("Ошибка инвентаризации сетевых адаптеров: " + ex.Message);
        }
    }

    private async void QuickCheck_Click(object sender, RoutedEventArgs e)
    {
        await RunConnectivityDiagnosisAsync();
    }

    private async Task RunConnectivityDiagnosisAsync()
    {
        ResultText.Text = "Проверяем адаптер, IP-конфигурацию, шлюз, внешний TCP-доступ и DNS...";
        RecommendationText.Text = "";
        RepairActionButton.Visibility = Visibility.Collapsed;
        try
        {
            _lastConnectivityResult = await ConnectivityDiagnostics.RunAsync();
            ResultText.Text = _lastConnectivityResult.Summary + Environment.NewLine + Environment.NewLine +
                _lastConnectivityResult.Diagnosis;
            RecommendationText.Text = "Рекомендация: " + _lastConnectivityResult.Recommendation;
            RepairActionButton.Visibility = _lastConnectivityResult.SuggestedRepair == SuggestedRepair.None
                ? Visibility.Collapsed : Visibility.Visible;
            RepairActionButton.IsEnabled = true;

            AppendConsole("=== МАСТЕР ДИАГНОСТИКИ ПОДКЛЮЧЕНИЯ ===");
            AppendConsole(_lastConnectivityResult.Protocol);
            AppendConsole("ИТОГ: " + _lastConnectivityResult.Summary);
            AppendConsole("РЕКОМЕНДАЦИЯ: " + _lastConnectivityResult.Recommendation);
            AppendConsole("======================================");
        }
        catch (OperationCanceledException)
        {
            ResultText.Text = "Диагностика отменена.";
        }
        catch (Exception ex)
        {
            ResultText.Text = "Не удалось выполнить диагностику: " + ex.Message;
            AppendConsole("Ошибка мастера диагностики: " + ex);
        }
    }

    private async void ApplySuggestedRepair_Click(object sender, RoutedEventArgs e)
    {
        if (_lastConnectivityResult is null) return;
        var result = _lastConnectivityResult;
        string operationResult;

        switch (result.SuggestedRepair)
        {
            case SuggestedRepair.FlushDns:
                if (!ConfirmSystemAction("Очистка DNS-кэша",
                    "Будет очищен локальный DNS-кэш Windows. Продолжить?")) return;
                RepairActionButton.IsEnabled = false;
        SetOutputText(RecoveryOutput, "Очищаем DNS-кэш...");
                operationResult = await RepairTools.FlushDnsAsync();
                break;

            case SuggestedRepair.RenewDhcp:
                if (!EnsureAdministratorForRecovery()) return;
                if (!ConfirmSystemAction("Обновление DHCP",
                    "Windows запросит новые IP-параметры. Подключение может временно прерваться. Продолжить?")) return;
                RepairActionButton.IsEnabled = false;
        SetOutputText(RecoveryOutput, "Обновляем DHCP-адреса...");
                operationResult = await RepairTools.RenewDhcpAsync(result.AdapterName);
                break;

            case SuggestedRepair.RestartAdapter:
                if (!EnsureAdministratorForRecovery()) return;
                if (string.IsNullOrWhiteSpace(result.AdapterName))
                {
                    ResultText.Text = "Не удалось определить адаптер для перезапуска. Проверьте подключение вручную.";
                    return;
                }
                if (!ConfirmSystemAction("Перезапуск сетевого адаптера",
                    $"Перезапустить адаптер «{result.AdapterName}»? Сеть временно отключится.")) return;
                RepairActionButton.IsEnabled = false;
        SetOutputText(RecoveryOutput, $"Перезапускаем адаптер {result.AdapterName}...");
                operationResult = await RepairTools.RestartAdapterAsync(result.AdapterName);
                break;

            default:
                return;
        }

        AppendConsole("=== РЕЗУЛЬТАТ ИСПРАВЛЕНИЯ ===");
        AppendConsole(operationResult);
        SetOutputText(RecoveryOutput, operationResult);
        ResultText.Text = "Исправление выполнено. Повторно проверяем подключение...";
        await Task.Delay(1200);
        await RunConnectivityDiagnosisAsync();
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

    private async void Report_Click(object sender, RoutedEventArgs e)
    {
        await RunReportWorkflowAsync();
    }

    private async Task RunReportWorkflowAsync()
    {
        HomeReportButton.IsEnabled = false;
        LogsReportButton.IsEnabled = false;
        ReportProgressBar.Visibility = Visibility.Visible;
        ReportStatusText.Visibility = Visibility.Visible;
        ReportProgressBar.IsIndeterminate = true;
        ReportStatusText.Text = "Подготовка полного диагностического отчёта...";
        try
        {
            var progress = new Progress<string>(stage =>
            {
                ReportStatusText.Text = "Собираем: " + stage;
                SetOutputText(LogsOutput, "ВЫПОЛНЯЕТСЯ СБОР ПОЛНОГО ОТЧЁТА\n\n" + stage +
                    "\n\nMTR не запускается. Не закрывайте приложение до завершения.");
            });

            var report = await Task.Run(async () => await DiagnosticTools.CreateFullReportAsync(progress));
            ReportProgressBar.IsIndeterminate = false;
            ReportProgressBar.Value = 100;
            ReportStatusText.Text = "Сбор завершён. Выберите место сохранения.";

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Куда сохранить диагностический отчёт?",
                FileName = $"NET-ulenshpigel-report-{DateTime.Now:yyyyMMdd-HHmmss}.zip",
                DefaultExt = ".zip",
                AddExtension = true,
                Filter = "ZIP-архив (*.zip)|*.zip",
                OverwritePrompt = true
            };

            if (dialog.ShowDialog(this) != true)
            {
                ReportStatusText.Text = "Сбор завершён, сохранение отменено. Файл не записан.";
                SetOutputText(LogsOutput, "Сбор полного отчёта завершён. Вы отменили выбор места сохранения; файл не записан.");
                ResultText.Text = "Отчёт сформирован, но не сохранён.";
                return;
            }

            ReportStatusText.Text = "Сохраняем ZIP-архив...";
            await DiagnosticTools.SaveReportZipAsync(dialog.FileName, report);
            ReportStatusText.Text = "Отчёт успешно сохранён: " + dialog.FileName;
            SetOutputText(LogsOutput, "ГОТОВО — ПОЛНЫЙ ОТЧЁТ СОХРАНЁН\n" + dialog.FileName +
                "\n\nВ архив включены интерфейсы, IP/DHCP, шлюз, внешняя TCP-связь, DNS, прокси, службы, драйверы, маршруты, ARP и системные события. MTR не запускался." +
                "\n\nПеред отправкой проверьте архив на наличие внутренних адресов и имён компьютеров.");
            ResultText.Text = "Полный диагностический отчёт сохранён:\n" + dialog.FileName;
            AppendConsole("Полный диагностический ZIP-отчёт сохранён: " + dialog.FileName);
        }
        catch (Exception ex)
        {
            ReportStatusText.Text = "Ошибка формирования отчёта.";
            SetOutputText(LogsOutput, "ОШИБКА ФОРМИРОВАНИЯ ОТЧЁТА: " + ex);
            ResultText.Text = "Не удалось сформировать отчёт: " + ex.Message;
            AppendConsole("Ошибка формирования отчёта: " + ex);
        }
        finally
        {
            ReportProgressBar.IsIndeterminate = false;
            ReportProgressBar.Visibility = Visibility.Collapsed;
            HomeReportButton.IsEnabled = true;
            LogsReportButton.IsEnabled = true;
        }
    }

    private async void RouteTable_Click(object sender, RoutedEventArgs e) =>
        SetOutputText(NetworkOutput, await DiagnosticTools.RunFixedToolAsync("route.exe", new[] { "print" }));

    private async void ArpTable_Click(object sender, RoutedEventArgs e) =>
        SetOutputText(NetworkOutput, await DiagnosticTools.RunFixedToolAsync("arp.exe", new[] { "-a" }));

    private async void IpConfig_Click(object sender, RoutedEventArgs e) =>
        SetOutputText(NetworkOutput, await DiagnosticTools.RunFixedToolAsync("ipconfig.exe", new[] { "/all" }));

    private async void TcpTest_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(TcpPortInput.Text, out var port)) { SetOutputText(NetworkOutput, "Порт должен быть числом от 1 до 65535."); return; }
        SetOutputText(NetworkOutput, await DiagnosticTools.TestTcpAsync(TcpHostInput.Text.Trim(), port));
    }

    private void TracePreset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (TracePresetPicker.SelectedIndex < 0 || TraceMaxHopsInput is null) return;
        var profile = TracePresetPicker.SelectedIndex;
        var values = profile switch
        {
            0 => (12, 1, 2, 650, false, "Минимум сетевых проб. Подходит для быстрой проверки без лишней нагрузки."),
            1 => (20, 2, 4, 1000, false, "Сбалансированная проверка для повседневной диагностики."),
            2 => (28, 3, 8, 1200, true, "Больше выборка и DNS-имена. Может выполняться дольше."),
            3 => (40, 4, 12, 1500, true, "Высокая нагрузка на сеть и узлы. Используйте только по необходимости."),
            _ => (0, 0, 0, 0, false, "Ручной режим: изменяйте параметры самостоятельно.")
        };
        if (profile != 4)
        {
            TraceMaxHopsInput.Text = values.Item1.ToString();
            TraceProbesInput.Text = values.Item2.ToString();
            TraceRoundsInput.Text = values.Item3.ToString();
            TraceTimeoutInput.Text = values.Item4.ToString();
            TraceResolveNames.IsChecked = values.Item5;
        }
        TracePresetDescription.Text = values.Item6;
    }

    private async void Trace_Click(object sender, RoutedEventArgs e)
    {
        if (_traceCancellation is not null)
        {
            TraceStatusText.Text = "Останавливаем измерение...";
            TraceButton.IsEnabled = false;
            _traceCancellation.Cancel();
            return;
        }

        if (!DiagnosticTools.IsValidHost(TraceHostInput.Text.Trim()) ||
            !int.TryParse(TraceMaxHopsInput.Text, out var maxHops) ||
            !int.TryParse(TraceProbesInput.Text, out var probes) ||
            !int.TryParse(TraceRoundsInput.Text, out var rounds) ||
            !int.TryParse(TraceTimeoutInput.Text, out var timeout))
        {
            SetOutputText(TraceOutput, "Проверьте адрес назначения и числовые параметры MTR.");
            return;
        }

        if (maxHops is < 1 or > 40 || probes is < 1 or > 5 || rounds is < 1 or > 20 || timeout is < 250 or > 3000)
        {
            SetOutputText(TraceOutput, "Безопасные пределы: хопы 1–40; проб/хоп 1–5; циклы 1–20; тайм-аут 250–3000 мс.");
            return;
        }

        if (TracePresetPicker.SelectedIndex == 3 && !ConfirmSystemAction("Агрессивный режим MTR", "Этот профиль создаёт повышенную частоту ICMP-проб и может нагружать сеть и промежуточные узлы. Продолжить?")) return;

        _traceCancellation = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        TraceButton.IsEnabled = true;
        TraceButton.Content = "Остановить MTR";
        TraceProgress.IsIndeterminate = true;
        TraceStatusText.Text = "Измерение выполняется • лимит времени 2 минуты";
        SetOutputText(TraceOutput, "Подготовка трассировки...");
        try
        {
            // WPF controls are dispatcher-bound: capture all UI values before
            // entering the worker thread. Never read TextBox/CheckBox inside Task.Run.
            var targetHost = TraceHostInput.Text.Trim();
            var resolveNames = TraceResolveNames.IsChecked == true;
            var token = _traceCancellation.Token;
            // MTR выполняется вне UI-потока. Все обращения к WPF-контролам
            // выполняются только через Dispatcher, чтобы исключить cross-thread exceptions.
            var progress = new Progress<string>(snapshot =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    SetOutputText(TraceOutput, snapshot);
                    TraceStatusText.Text = token.IsCancellationRequested
                        ? "Останавливаем..."
                        : "Измерение выполняется...";
                }));
            });
            var result = await Task.Run(() => DiagnosticTools.TraceRouteAsync(
                targetHost, maxHops, probes, token, timeout,
                rounds, resolveNames, progress));
            SetOutputText(TraceOutput, result);
            TraceStatusText.Text = token.IsCancellationRequested ? "Измерение остановлено • статистика сохранена" : "Измерение завершено";
        }
        catch (OperationCanceledException)
        {
            TraceStatusText.Text = "Измерение остановлено • статистика сохранена";
            AppendOutputText(TraceOutput, "\\nИзмерение остановлено пользователем.");
        }
        catch (Exception ex)
        {
            TraceStatusText.Text = "Ошибка измерения";
            SetOutputText(TraceOutput, "Ошибка MTR: " + ex.Message);
        }
        finally
        {
            _traceCancellation?.Dispose();
            _traceCancellation = null;
            TraceButton.IsEnabled = true;
            TraceButton.Content = "Начать MTR";
            TraceProgress.IsIndeterminate = false;
        }
    }

    private async void Services_Click(object sender, RoutedEventArgs e)
    {
        SetOutputText(SystemOutput, "Читаем список служб Windows...");
        SetOutputText(SystemOutput, await DiagnosticTools.RunFixedToolAsync("sc.exe", new[] { "query", "type=", "service", "state=", "all" }));
    }

    private async void Drivers_Click(object sender, RoutedEventArgs e)
    {
        SetOutputText(SystemOutput, "Получаем список сетевых PnP-устройств и сведения о драйверах...");
        SetOutputText(SystemOutput, await NetworkDeviceInventory.CreateReportAsync());
    }

    private async void Bindings_Click(object sender, RoutedEventArgs e)
    {
        SetOutputText(SystemOutput, "Читаем зарегистрированные сетевые компоненты...");
        SetOutputText(SystemOutput, await DiagnosticTools.RunFixedToolAsync("netcfg.exe", new[] { "-s", "n" }));
    }

    private async void SystemEvents_Click(object sender, RoutedEventArgs e)
    {
        SetOutputText(LogsOutput, "Читаем последние системные события...");
        SetOutputText(LogsOutput, await DiagnosticTools.RunFixedToolAsync("wevtutil.exe", new[] { "qe", "System", "/c:60", "/rd:true", "/f:text" }));
    }

    private async void NetworkEvents_Click(object sender, RoutedEventArgs e)
    {
        SetOutputText(LogsOutput, "Читаем журнал NetworkProfile...");
        SetOutputText(LogsOutput, await DiagnosticTools.RunFixedToolAsync("wevtutil.exe", new[] { "qe", "Microsoft-Windows-NetworkProfile/Operational", "/c:60", "/rd:true", "/f:text" }));
    }

    private void Command_Click(object sender, RoutedEventArgs e) => RunCommand();
    private void CommandInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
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
                AppendConsole("Команды: help, about, clear, ipconfig, adapters, route, arp, ping <узел>, dns <имя>, tcp <узел> <порт>, trace <узел>, services, drivers, bindings, events, report, flushdns, renewdhcp, resetwinsock, restartservice <служба>, restartadapter <имя>");
                break;
            case "about":
                AppendConsole("NET-ulenshpigel 0.1.0 — локальная диагностика Windows.");
                break;
            case "clear":
                SetOutputText(ConsoleOutput, string.Empty);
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
            case "route":
                AppendConsole(await DiagnosticTools.RunFixedToolAsync("route.exe", new[] { "print" }));
                break;
            case "arp":
                AppendConsole(await DiagnosticTools.RunFixedToolAsync("arp.exe", new[] { "-a" }));
                break;
            case "tcp":
                var tcpParts = argument.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (tcpParts.Length != 2 || !int.TryParse(tcpParts[1], out var tcpPort))
                    AppendConsole("Использование: tcp <узел> <порт>");
                else AppendConsole(await DiagnosticTools.TestTcpAsync(tcpParts[0], tcpPort));
                break;
            case "trace":
                if (!DiagnosticTools.IsValidHost(argument)) AppendConsole("Использование: trace <узел>");
                else AppendConsole(await DiagnosticTools.TraceRouteAsync(argument));
                break;
            case "services":
                AppendConsole(await DiagnosticTools.RunFixedToolAsync("sc.exe", new[] { "query", "type=", "service", "state=", "all" }));
                break;
            case "drivers":
                AppendConsole(await DiagnosticTools.RunFixedToolAsync("pnputil.exe", new[] { "/enum-devices", "/class", "Net" }));
                break;
            case "bindings":
                AppendConsole(await DiagnosticTools.RunFixedToolAsync("netcfg.exe", new[] { "-s", "n" }));
                break;
            case "events":
                AppendConsole(await DiagnosticTools.RunFixedToolAsync("wevtutil.exe", new[] { "qe", "System", "/c:30", "/rd:true", "/f:text" }));
                break;
            case "report":
                await RunReportWorkflowAsync();
                break;
            case "flushdns":
                AppendConsole(await RepairTools.FlushDnsAsync());
                break;
            case "renewdhcp":
                if (!RepairTools.IsAdministrator()) AppendConsole("Требуются права администратора.");
                else if (ConfirmSystemAction("Обновление DHCP", "Подключение временно прервётся. Продолжить?")) AppendConsole(await RepairTools.RenewDhcpAsync());
                break;
            case "resetwinsock":
                if (!RepairTools.IsAdministrator()) AppendConsole("Требуются права администратора.");
                else if (ConfirmSystemAction("Сброс Winsock", "Потребуется перезагрузка Windows. Продолжить?")) AppendConsole(await RepairTools.ResetWinsockAsync());
                break;
            case "restartservice":
                if (string.IsNullOrWhiteSpace(argument)) AppendConsole("Укажите разрешённое имя службы: DNS-клиент, DHCP-клиент, Автонастройка WLAN, Служба сведений о сети, Список сетей.");
                else if (!RepairTools.IsAdministrator()) AppendConsole("Требуются права администратора.");
                else if (ConfirmSystemAction("Перезапуск службы", "Перезапустить службу " + argument + "?")) AppendConsole(await RepairTools.RestartServiceAsync(argument));
                break;
            case "restartadapter":
                if (string.IsNullOrWhiteSpace(argument)) AppendConsole("Использование: restartadapter <точное имя адаптера>");
                else if (!RepairTools.IsAdministrator()) AppendConsole("Требуются права администратора.");
                else if (ConfirmSystemAction("Перезапуск адаптера", "Отключить и снова включить адаптер " + argument + "? Связь прервётся.")) AppendConsole(await RepairTools.RestartAdapterAsync(argument));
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
            var outputTask = ReadProcessStreamAsync(process.StandardOutput.BaseStream);
            var errorTask = ReadProcessStreamAsync(process.StandardError.BaseStream);
            await process.WaitForExitAsync();
            var output = CommandOutputEncoding.Decode(await outputTask);
            var error = CommandOutputEncoding.Decode(await errorTask);
            if (!string.IsNullOrWhiteSpace(output)) AppendConsole(output);
            if (!string.IsNullOrWhiteSpace(error)) AppendConsole(error);
        }
        catch (Exception ex) { AppendConsole("Ошибка запуска: " + ex.Message); }
    }

    private static async Task<byte[]> ReadProcessStreamAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private static void SetOutputText(System.Windows.Controls.RichTextBox box, string? text)
    {
        if (!box.Dispatcher.CheckAccess())
        {
            box.Dispatcher.Invoke(() => SetOutputText(box, text));
            return;
        }

        box.Document.Blocks.Clear();
        AppendOutputText(box, text ?? string.Empty);
    }

    private static void AppendOutputText(System.Windows.Controls.RichTextBox box, string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (!box.Dispatcher.CheckAccess())
        {
            box.Dispatcher.Invoke(() => AppendOutputText(box, text));
            return;
        }

        var entityPattern = new System.Text.RegularExpressions.Regex(
            @"(?i)\b(?:АДАПТЕР|ШЛЮЗ|DNS|IPv4|IPv6|MAC|СЛУЖБА|УЗЕЛ|HOST|DEVICE|INTERFACE)\b|(?<![\w])(?:\d{1,3}\.){3}\d{1,3}(?::\d{1,5})?|[0-9A-Fa-f]{2}(?:-[0-9A-Fa-f]{2}){5}|(?:[a-z0-9-]+\.)+[a-z]{2,}",

            System.Text.RegularExpressions.RegexOptions.Compiled);
        foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var lower = line.ToLowerInvariant();
            var color = lower.Contains("ошиб") || lower.Contains("не удалось") ||
                        lower.Contains("недоступ") || lower.Contains("failed") ||
                        lower.Contains("failure") || lower.Contains("нет соединения") ||
                        lower.Contains("не найден") || lower.Contains("сбой")
                ? "#FFFF647C"
                : lower.Contains("предупреж") || lower.Contains("warning") ||
                  lower.Contains("тайм-аут") || lower.Contains("фильтрац") ||
                  lower.Contains("останов") || lower.Contains("неизвест")
                    ? "#FFF3B94F"
                    : lower.Contains("успеш") || lower.Contains("доступен") ||
                      lower.Contains("подключён") || lower.Contains("работает") ||
                      lower.Contains("ответ от") || lower.Contains("разрешён") ||
                      lower.Contains("success") || lower.Contains("reachable")
                        ? "#FF35C98A"
                        : lower.StartsWith(">") || lower.Contains("запускаем") ||
                          lower.Contains("выполняем") || lower.Contains("проверка ")
                            ? "#FF42D6C5"
                            : "#FFE8EDF2";

            var paragraph = new System.Windows.Documents.Paragraph
            {
                Margin = new System.Windows.Thickness(0),
                LineHeight = 17
            };
            var position = 0;
            foreach (System.Text.RegularExpressions.Match match in entityPattern.Matches(line))
            {
                if (match.Index > position)
                    paragraph.Inlines.Add(new System.Windows.Documents.Run(line[position..match.Index])
                    { Foreground = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color)) });
                paragraph.Inlines.Add(new System.Windows.Documents.Run(match.Value)
                { Foreground = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FF65A9FF")), FontWeight = FontWeights.SemiBold });
                position = match.Index + match.Length;
            }
            if (position < line.Length || line.Length == 0)
                paragraph.Inlines.Add(new System.Windows.Documents.Run(line[position..])
                { Foreground = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color)) });
            box.Document.Blocks.Add(paragraph);
        }
        box.ScrollToEnd();
    }

    private void AppendConsole(string text)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => AppendConsole(text)); return; }
        AppendOutputText(ConsoleOutput, $"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}");
        ConsoleOutput.ScrollToEnd();
    }
}
