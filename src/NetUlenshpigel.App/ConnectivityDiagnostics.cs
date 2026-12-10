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
            .Select(n => new { Adapter = n, Properties = SafeGetProperties(n), Physical = RepairTools.IsPhysicalAdapter(n) })
            .Where(x => x.Properties is not null)
            .ToArray();

        log.AppendLine("КЛАССИФИКАЦИЯ ИНТЕРФЕЙСОВ");
        foreach (var item in interfaces.OrderByDescending(x => x.Physical).ThenBy(x => x.Adapter.Name))
        {
            var role = item.Physical ? "ФИЗИЧЕСКИЙ" : "ВИРТУАЛЬНЫЙ / VPN";
            var gatewayAddress = item.Properties!.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
            log.AppendLine($"[{role}] {item.Adapter.Name} | {item.Adapter.NetworkInterfaceType} | {item.Adapter.OperationalStatus} | IPv4-шлюз: {gatewayAddress?.ToString() ?? "нет"}");
            log.AppendLine($"    {item.Adapter.Description}");
        }

        // A VPN may have an active default route while the laptop's Wi-Fi is down.
        // Never let that virtual interface become the target of a one-click repair.
        var activePhysical = interfaces.FirstOrDefault(x =>
            x.Physical &&
            x.Adapter.OperationalStatus == OperationalStatus.Up &&
            x.Properties!.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork));

        if (activePhysical is null)
        {
            var candidate = interfaces
                .Where(x => x.Physical)
                .OrderByDescending(x => x.Adapter.OperationalStatus == OperationalStatus.Up)
                .ThenByDescending(x => x.Adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                .ThenBy(x => x.Adapter.Name)
                .FirstOrDefault();

            log.AppendLine();
            log.AppendLine("ФИЗИЧЕСКИЙ КАНАЛ: активный Ethernet/Wi-Fi интерфейс с IPv4-шлюзом не найден.");
            if (candidate is null)
            {
                log.AppendLine("Физические Ethernet/Wi-Fi адаптеры не обнаружены. Виртуальные интерфейсы не будут использоваться для автоматического восстановления.");
                return Result("Физическое подключение не обнаружено",
                    "Не найден физический Ethernet- или Wi-Fi-адаптер с активным IPv4-шлюзом. Обнаруженные VPN/виртуальные интерфейсы не считаются заменой физическому подключению.",
                    "Проверьте наличие и состояние Wi-Fi/сетевой карты в Windows. Автоматическое изменение виртуальных интерфейсов отключено.",
                    "", SuggestedRepair.None, false, log.ToString());
            }

            var candidateProperties = candidate.Properties!;
            var candidateIpv4 = candidateProperties.GetIPv4Properties();
            var candidateAddresses = candidateProperties.UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address).ToArray();
            log.AppendLine($"КАНДИДАТ ДЛЯ ВОССТАНОВЛЕНИЯ: {candidate.Adapter.Name}");
            log.AppendLine($"Тип: {(candidate.Adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Ethernet")}");
            log.AppendLine($"Состояние: {candidate.Adapter.OperationalStatus}");
            log.AppendLine($"IPv4: {(candidateAddresses.Length == 0 ? "не назначен" : string.Join(", ", candidateAddresses))}");
            log.AppendLine($"DHCP: {(candidateIpv4?.IsDhcpEnabled == true ? "включён" : candidateIpv4 is null ? "неизвестно" : "выключен")}");

            var repair = candidate.Adapter.OperationalStatus != OperationalStatus.Up
                ? SuggestedRepair.RestartAdapter
                : candidateIpv4?.IsDhcpEnabled == true
                    ? SuggestedRepair.RenewDhcp
                    : SuggestedRepair.RestartAdapter;

            var recommendation = repair switch
            {
                SuggestedRepair.RenewDhcp => $"Физический адаптер «{candidate.Adapter.Name}» включён, но не получил шлюз. Запросите новый DHCP-адрес.",
                SuggestedRepair.RestartAdapter => $"Проверьте Wi-Fi или кабель. Можно безопасно переподнять физический адаптер «{candidate.Adapter.Name}». VPN и виртуальные интерфейсы не затрагиваются.",
                _ => "Проверьте физическое подключение."
            };

            return Result("Физическое подключение не настроено",
                $"Не найден активный физический интерфейс с IPv4-шлюзом. Выбран физический адаптер «{candidate.Adapter.Name}». Активный VPN-интерфейс не подменяет физический канал.",
                recommendation, candidate.Adapter.Name, repair, false, log.ToString());
        }

        cancellationToken.ThrowIfCancellationRequested();
        var adapter = activePhysical.Adapter;
        var props = activePhysical.Properties!;
        var ipv4 = props.GetIPv4Properties();
        var addresses = props.UnicastAddresses
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address).ToArray();
        var gateway = props.GatewayAddresses
            .Select(g => g.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
        var dnsServers = props.DnsAddresses.Select(a => a.ToString()).ToArray();
        var hasUsableIp = addresses.Any(a => !a.Equals(IPAddress.Any) &&
            !a.ToString().StartsWith("169.254.", StringComparison.Ordinal));

        log.AppendLine();
        log.AppendLine("ОСНОВНОЙ ФИЗИЧЕСКИЙ АДАПТЕР");
        log.AppendLine($"АДАПТЕР: {adapter.Name} ({adapter.Description})");
        log.AppendLine($"Тип: {(adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Ethernet")}");
        log.AppendLine($"Состояние: {adapter.OperationalStatus}");
        log.AppendLine($"IPv4: {(addresses.Length == 0 ? "не назначен" : string.Join(", ", addresses))}");
        log.AppendLine($"DHCP: {(ipv4?.IsDhcpEnabled == true ? "включён" : ipv4 is null ? "неизвестно" : "выключен")}");
        log.AppendLine($"Шлюз: {gateway?.ToString() ?? "не назначен"}");
        log.AppendLine($"DNS: {(dnsServers.Length == 0 ? "не указаны" : string.Join(", ", dnsServers))}");
        log.AppendLine();

        if (!hasUsableIp || gateway is null)
        {
            var repair = ipv4?.IsDhcpEnabled == true ? SuggestedRepair.RenewDhcp : SuggestedRepair.None;
            log.AppendLine("ВЫВОД: у физического адаптера отсутствует корректный IPv4-адрес или шлюз.");
            return Result("Нет корректной IP-конфигурации",
                $"Физический адаптер «{adapter.Name}» не получил полноценные сетевые параметры.",
                repair == SuggestedRepair.RenewDhcp
                    ? $"Запросите новый DHCP-адрес на физическом адаптере «{adapter.Name}»."
                    : "Проверьте статическую IPv4-конфигурацию, кабель/Wi-Fi и настройки роутера.",
                adapter.Name, repair, false, log.ToString());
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
        try
        {
            resolved = await Dns.GetHostAddressesAsync("example.com", cancellationToken);
            log.AppendLine("example.com разрешён: " + string.Join(", ", resolved.Select(a => a.ToString())));
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            if (ex is OperationCanceledException) throw;
            log.AppendLine("DNS-ошибка: " + ex.Message);
        }

        log.AppendLine();
        log.AppendLine("ИНТЕРПРЕТАЦИЯ");
        if (tcpCloudflare || tcpGoogle)
        {
            if (resolved.Length > 0)
            {
                log.AppendLine("Внешняя TCP-связность и DNS работают.");
                return Result("Интернет доступен",
                    "Базовая IP-связность и разрешение DNS работают. Если отдельные сайты не открываются, вероятна проблема приложения, прокси, VPN, фильтрации или конкретного ресурса.",
                    "Проверьте настройки прокси/VPN, браузер и доступность конкретного сайта.", adapter.Name,
                    SuggestedRepair.None, true, log.ToString());
            }

            log.AppendLine("Внешняя TCP-связность есть, но DNS-разрешение не работает.");
            return Result("Обнаружена проблема DNS",
                "До внешних IP-адресов соединение устанавливается, но имя example.com не разрешается.",
                "Сначала очистите DNS-кэш. Если не поможет — проверьте DNS-серверы физического адаптера или роутера.",
                adapter.Name, SuggestedRepair.FlushDns, false, log.ToString());
        }

        if (gatewayPing is not null)
        {
            log.AppendLine("Шлюз отвечает, но внешние TCP-подключения не устанавливаются.");
            return Result("Проблема на маршруте до интернета",
                "Локальное соединение с роутером подтверждено, но внешние TCP-подключения не проходят. Возможна проблема WAN/провайдера или маршрутизации.",
                "Проверьте статус WAN на роутере и подключение провайдера. Сброс сетевых настроек Windows пока не рекомендуется.",
                adapter.Name, SuggestedRepair.None, false, log.ToString());
        }

        log.AppendLine("Нет подтверждения связи со шлюзом и внешними TCP-узлами.");
        return Result("Не удаётся связаться с физическим шлюзом",
            $"Не подтверждена связь с локальным шлюзом через физический адаптер «{adapter.Name}». Возможны проблема Wi-Fi/кабеля, VLAN или роутера. ICMP может быть заблокирован.",
            $"Проверьте физическое подключение. Если проблема сохраняется, можно переподнять только физический адаптер «{adapter.Name}».",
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
