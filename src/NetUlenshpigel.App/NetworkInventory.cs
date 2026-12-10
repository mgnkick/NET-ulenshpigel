using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace NetUlenshpigel;

internal static class NetworkInventory
{
    public static string CreateReport()
    {
        var report = new StringBuilder();
        report.AppendLine($"Сетевые адаптеры • {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        report.AppendLine(new string('=', 72));

        var adapters = NetworkInterface.GetAllNetworkInterfaces()
            .OrderByDescending(a => a.OperationalStatus == OperationalStatus.Up)
            .ThenBy(a => a.Name)
            .ToArray();

        if (adapters.Length == 0)
        {
            report.AppendLine("Сетевые адаптеры не обнаружены.");
            return report.ToString();
        }

        foreach (var adapter in adapters)
        {
            report.AppendLine();
            report.AppendLine(adapter.Name);
            report.AppendLine($"  Описание:       {adapter.Description}");
            report.AppendLine($"  Состояние:      {DescribeStatus(adapter.OperationalStatus)}");
            report.AppendLine($"  Категория:      {(RepairTools.IsPhysicalAdapter(adapter) ? "ФИЗИЧЕСКИЙ адаптер" : "ВИРТУАЛЬНЫЙ / VPN-интерфейс")}");
            report.AppendLine($"  Тип:            {adapter.NetworkInterfaceType}");
            report.AppendLine($"  Скорость:       {(adapter.Speed > 0 ? $"{adapter.Speed / 1_000_000} Мбит/с" : "не определена")}");
            report.AppendLine($"  MAC:            {FormatMac(adapter.GetPhysicalAddress().GetAddressBytes())}");

            try
            {
                var properties = adapter.GetIPProperties();
                var ipv4 = properties.GetIPv4Properties();
                report.AppendLine($"  DHCP IPv4:      {(ipv4?.IsDhcpEnabled == true ? "включён" : ipv4 is null ? "недоступно" : "выключен")}");
                report.AppendLine($"  MTU IPv4:       {(ipv4?.Mtu.ToString() ?? "недоступно")}");
                report.AppendLine($"  IPv4-адреса:    {JoinAddresses(properties.UnicastAddresses.Where(x => x.Address.AddressFamily == AddressFamily.InterNetwork).Select(x => $"{x.Address}/{x.PrefixLength}"))}");
                report.AppendLine($"  IPv6-адреса:    {JoinAddresses(properties.UnicastAddresses.Where(x => x.Address.AddressFamily == AddressFamily.InterNetworkV6).Select(x => x.Address.ToString()))}");
                report.AppendLine($"  Шлюзы:          {JoinAddresses(properties.GatewayAddresses.Select(x => x.Address.ToString()))}");
                report.AppendLine($"  DNS-серверы:    {JoinAddresses(properties.DnsAddresses.Select(x => x.ToString()))}");
            }
            catch (Exception ex)
            {
                report.AppendLine($"  Ошибка чтения свойств: {ex.Message}");
            }
        }

        report.AppendLine();
        report.AppendLine("Примечание: наличие адреса или шлюза само по себе не подтверждает доступность интернета.");
        return report.ToString();
    }

    private static string DescribeStatus(OperationalStatus status) => status switch
    {
        OperationalStatus.Up => "подключён",
        OperationalStatus.Down => "отключён",
        OperationalStatus.Dormant => "ожидание",
        OperationalStatus.NotPresent => "устройство отсутствует",
        OperationalStatus.LowerLayerDown => "нижний уровень недоступен",
        _ => status.ToString()
    };

    private static string JoinAddresses(IEnumerable<string> values)
    {
        var result = values.Distinct().ToArray();
        return result.Length == 0 ? "нет" : string.Join(", ", result);
    }

    private static string FormatMac(byte[] bytes) =>
        bytes.Length == 0 ? "нет" : string.Join("-", bytes.Select(x => x.ToString("X2")));
}
