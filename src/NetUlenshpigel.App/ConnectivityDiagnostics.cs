using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace NetUlenshpigel;

internal enum SuggestedRepair
{
    None,
    FlushDns,
    RenewDhcp,
    RestartAdapter
}

internal sealed record ConnectivityResult(
    string Summary,
    string Diagnosis,
    string Recommendation,
    string AdapterName,
    SuggestedRepair SuggestedRepair,
    bool InternetAvailable,
    string Protocol);

internal static class ConnectivityDiagnostics
{
    public static async Task<ConnectivityResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var log = new StringBuilder();
        log.AppendLine("NET-ulenshpigel — мастер диагностики подключения");
        log.AppendLine($"Время: {DateTimeOffset.Now:O}");
        log.AppendLine(new string('=', 72));

        var interfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(n => new
            {
                Adapter = n,
                Properties = SafeGetProperties(n)
            })
            .Where(x => x.Properties is not null)
            .OrderByDescending(x => x.Adapter.OperationalStatus == OperationalStatus.Up)
            .ToArray();

        var active = interfaces.FirstOrDefault(x =>
            x.Adapter.OperationalStatus == OperationalStatus.Up &&
            x.Properties!.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork));

        if (active is null)
        {
            var anyUp = interfaces.FirstOrDefault(x => x.Adapter.OperationalStatus == OperationalStatus.Up);
            var name = anyUp?.Adapter.Name ?? "";
            log.AppendLine("АДАПТЕР: активный интерфейс с IPv4-шлюзом не найден.");
            foreach (var item in interfaces)
                log.AppendLine($"  {item.Adapter.Name}: {item.Adapter.OperationalStatus}");
            return Result("Подключение не настроено", "Не найден активный сетевой интерфейс с IPv4-шлюзом.",
                "Проверьте кабель или Wi-Fi. Если адаптер подключён, обновите DHCP-адрес. При необходимости перезапустите адаптер.",
                name, SuggestedRepair.RenewDhcp, false, log.ToString());
        }

        cancellationToken.ThrowIfCancellationRequested();
        var adapter = active.Adapter;
        var props = active.Properties!;
        var ipv4 = props.GetIPv4Properties();
        var addresses = props.UnicastAddresses
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address)
            .ToArray();
        var gateway = props.GatewayAddresses
            .Select(g => g.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
        var dnsServers = props.DnsAddresses.Select(a => a.ToString()).ToArray();
        var hasUsableIp = addresses.Any(a => !a.Equals(IPAddress.Any) &&
            !a.ToString().StartsWith("169.254.", StringComparison.Ordinal));

        log.AppendLine($"АДАПТЕР: {adapter.Name} ({adapter.Description})");
        log.AppendLine($"Состояние: {adapter.OperationalStatus}");
        log.AppendLine($"IPv4: {(addresses.Length == 0 ? "не назначен" : string.Join(", ", addresses))}");
        log.AppendLine($"DHCP: {(ipv4?.IsDhcpEnabled == true ? "включён" : ipv4 is null ? "неизвестно" : "выключен")}");
        log.AppendLine($"Шлюз: {gateway?.ToString() ?? "не назначен"}");
        log.AppendLine($"DNS: {(dnsServers.Length == 0 ? "не указаны" : string.Join(", ", dnsServers))}");
        log.AppendLine();

        if (!hasUsableIp || gateway is null)
        {
            log.AppendLine("ВЫВОД: отсутствует корректный IPv4-адрес или шлюз.");
            return Result("Нет корректной IP-конфигурации", "Компьютер не получил полноценные сетевые параметры.",
                "Если используется DHCP — запросите обновление адреса. Проверьте кабель, Wi-Fi и DHCP на роутере.",
                adapter.Name, SuggestedRepair.RenewDhcp, false, log.ToString());
        }

        log.AppendLine("ПРОВЕРКА ШЛЮЗА");
        var gatewayPing = await PingAsync(gateway, cancellationToken);
        log.AppendLine(gatewayPing is null ? "ICMP-ответ от шлюза не получен (это может быть фильтрация ping)." :
            $"Ответ от шлюза: {gatewayPing.RoundtripTime} мс.");

        log.AppendLine();
        log.AppendLine("ПРОВЕРКА ВНЕШНЕЙ TCP-СВЯЗНОСТИ");
        var tcpCloudflare = await TestTcpAsync("1.1.1.1", 443, cancellationToken);
        var tcpGoogle = await TestTcpAsync("8.8.8.8", 443, cancellationToken);
        log.AppendLine($"1.1.1.1:443 — {(tcpCloudflare ? "доступен" : "нет соединения")}");
        log.AppendLine($"8.8.8.8:443 — {(tcpGoogle ? "доступен" : "нет соединения")}");

        log.AppendLine();
        log.AppendLine("ПРОВЕРКА DNS");
        IPAddress[] resolved = Array.Empty<IPAddress>();
        string? dnsError = null;
        try
        {
            resolved = await Dns.GetHostAddressesAsync("example.com", cancellationToken);
            log.AppendLine("example.com разрешён: " + string.Join(", ", resolved.Select(a => a.ToString())));
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            if (ex is OperationCanceledException) throw;
            dnsError = ex.Message;
            log.AppendLine("DNS-ошибка: " + ex.Message);
        }

        log.AppendLine();
        log.AppendLine("ИНТЕРПРЕТАЦИЯ");
        if (tcpCloudflare || tcpGoogle)
        {
            if (resolved.Length > 0)
            {
                log.AppendLine("Внешняя TCP-связность и DNS работают.");
                return Result("Интернет доступен", "Базовая IP-связность и разрешение DNS работают. Если отдельные сайты не открываются, вероятна проблема приложения, прокси, фильтрации или конкретного ресурса.",
                    "Проверьте настройки прокси/VPN, браузер и доступность конкретного сайта.", adapter.Name,
                    SuggestedRepair.None, true, log.ToString());
            }

            log.AppendLine("Внешняя TCP-связность есть, но DNS-разрешение не работает.");
            return Result("Обнаружена проблема DNS", "До внешних IP-адресов соединение устанавливается, но имя example.com не разрешается.",
                "Сначала очистите DNS-кэш. Если не поможет — проверьте DNS-серверы, указанные в настройках адаптера или роутера.",
                adapter.Name, SuggestedRepair.FlushDns, false, log.ToString());
        }

        if (gatewayPing is not null)
        {
            log.AppendLine("Шлюз отвечает, но внешние TCP-подключения не устанавливаются.");
            return Result("Проблема на маршруте до интернета", "Локальное соединение с роутером подтверждено, но внешние TCP-подключения не проходят. Возможна проблема WAN/провайдера или маршрутизации.",
                "Проверьте статус WAN на роутере и подключение провайдера. Повторите тест позже; сброс сетевых настроек Windows пока не рекомендуется.",
                adapter.Name, SuggestedRepair.None, false, log.ToString());
        }

        log.AppendLine("Нет подтверждения связи со шлюзом и внешними TCP-узлами.");
        return Result("Не удаётся связаться с сетью", "Не подтверждена связь с локальным шлюзом. Возможны проблема Wi-Fi/кабеля, адаптера, VLAN или роутера. ICMP может быть заблокирован, поэтому вывод основан также на TCP-тестах.",
            "Проверьте физическое подключение и Wi-Fi. Если проблема сохраняется, перезапустите выбранный сетевой адаптер.",
            adapter.Name, SuggestedRepair.RestartAdapter, false, log.ToString());
    }

    private static IPInterfaceProperties? SafeGetProperties(NetworkInterface adapter)
    {
        try { return adapter.GetIPProperties(); }
        catch { return null; }
    }

    private static async Task<PingReply?> PingAsync(IPAddress address, CancellationToken token)
    {
        try
        {
            using var ping = new Ping();
            return await ping.SendPingAsync(address, 1400).WaitAsync(token);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private static async Task<bool> TestTcpAsync(string host, int port, CancellationToken token)
    {
        try
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(host, port, timeout.Token);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { return false; }
    }

    private static ConnectivityResult Result(string summary, string diagnosis, string recommendation,
        string adapter, SuggestedRepair repair, bool internet, string protocol) =>
        new(summary, diagnosis, recommendation, adapter, repair, internet, protocol);
}
