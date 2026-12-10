using System.Diagnostics;
using System.Net.NetworkInformation;

namespace NetUlenshpigel;

internal static class RepairTools
{
    private static readonly Dictionary<string, string> SafeServices = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DNS-клиент"] = "Dnscache",
        ["DHCP-клиент"] = "Dhcp",
        ["Автонастройка WLAN"] = "WlanSvc",
        ["Список сетей"] = "netprofm",
        ["Служба сведений о сети"] = "NlaSvc"
    };

    public static bool IsAdministrator()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    private static readonly string[] VirtualAdapterMarkers =
    {
        "virtual", "vmware", "virtualbox", "vbox", "hyper-v", "hyperv", "vmswitch",
        "vethernet", "wintun", "wireguard", "tap-windows", "tap adapter", "openvpn",
        "tailscale", "zerotier", "hamachi", "anyconnect", "cisco secure", "fortinet",
        "forticlient", "pulse secure", "globalprotect", "checkpoint", "juniper",
        "protonvpn", "nordlynx", "windscribe", "clash", "sing-box", "loopback"
    };

    // Only physical Ethernet/Wi-Fi adapters are eligible for quick recovery actions.
    // Virtual/VPN interfaces remain visible in diagnostics, but are never selected
    // for the one-click "restart adapter" action.
    public static bool IsPhysicalAdapter(NetworkInterface adapter)
    {
        if (adapter.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211))
            return false;

        var identity = $"{adapter.Name} {adapter.Description} {adapter.Id}";
        return !VirtualAdapterMarkers.Any(marker => identity.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    public static string[] GetAdapterNames() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(IsPhysicalAdapter)
            .Select(a => a.Name).OrderBy(n => n).ToArray();

    public static async Task<string> FlushDnsAsync() =>
        await RunAsync("ipconfig.exe", new[] { "/flushdns" });

    public static async Task<string> RenewDhcpAsync(string? adapterName = null)
    {
        return string.IsNullOrWhiteSpace(adapterName)
            ? await RunAsync("ipconfig.exe", new[] { "/renew" })
            : await RunAsync("ipconfig.exe", new[] { "/renew", adapterName });
    }

    public static async Task<string> ResetWinsockAsync() =>
        await RunAsync("netsh.exe", new[] { "winsock", "reset" });

    public static async Task<string> RestartServiceAsync(string displayName)
    {
        if (!SafeServices.TryGetValue(displayName, out var serviceName))
            return "Эта служба не входит в список безопасных операций.";
        var stop = await RunAsync("sc.exe", new[] { "stop", serviceName });
        await Task.Delay(900);
        var start = await RunAsync("sc.exe", new[] { "start", serviceName });
        return $"Служба: {displayName} ({serviceName})\nОстановка:\n{stop}\n\nЗапуск:\n{start}\n\nЕсли служба уже остановлена или запускается, проверьте её фактическое состояние.";
    }

    public static async Task<string> RestartAdapterAsync(string adapterName)
    {
        var adapter = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(a => string.Equals(a.Name, adapterName, StringComparison.Ordinal));
        if (adapter is null) return "Адаптер не найден. Обновите список устройств.";
        if (!IsPhysicalAdapter(adapter))
            return "Блокировка безопасности: быстрый перезапуск разрешён только для физических Ethernet/Wi-Fi адаптеров. Виртуальные и VPN-интерфейсы не изменяются.";
        var disable = await RunAsync("netsh.exe", new[] { "interface", "set", "interface", $"name={adapter.Name}", "admin=disabled" });
        await Task.Delay(1800);
        var enable = await RunAsync("netsh.exe", new[] { "interface", "set", "interface", $"name={adapter.Name}", "admin=enabled" });
        return $"Адаптер: {adapter.Name}\nОтключение:\n{disable}\n\nПовторное включение:\n{enable}\n\nСвязь через этот адаптер временно прерывается.";
    }

    private static async Task<string> RunAsync(string file, IReadOnlyList<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = CommandOutputEncoding.Current,
                StandardErrorEncoding = CommandOutputEncoding.Current
            };
            foreach (var arg in args) psi.ArgumentList.Add(arg);
            using var process = Process.Start(psi);
            if (process is null) return $"Не удалось запустить {file}.";
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var output = await stdout;
            var error = await stderr;
            var text = string.Join(Environment.NewLine, new[] { output, error }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
            if (process.ExitCode != 0)
                return $"Команда завершилась с кодом {process.ExitCode}. {text}\nПроверьте права администратора и состояние системы.";
            return string.IsNullOrWhiteSpace(text) ? "Операция выполнена. Проверьте фактическое состояние компонента." : text;
        }
        catch (OperationCanceledException) { return "Операция прервана по тайм-ауту."; }
        catch (Exception ex) { return "Ошибка выполнения: " + ex.Message; }
    }
}
