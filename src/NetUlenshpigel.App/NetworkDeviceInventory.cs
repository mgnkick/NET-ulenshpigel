using System.Management;
using System.Text;

namespace NetUlenshpigel;

internal static class NetworkDeviceInventory
{
    public static Task<string> CreateReportAsync() => Task.Run(CreateReport);

    private static string CreateReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("СЕТЕВЫЕ PnP-УСТРОЙСТВА WINDOWS");
        sb.AppendLine($"Получено: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine(new string('=', 88));
        try
        {
            var drivers = ReadSignedDrivers();
            using var searcher = new ManagementObjectSearcher("SELECT Name, Manufacturer, PNPDeviceID, Status, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPClass = 'Net'");
            using var devices = searcher.Get();
            var items = devices.Cast<ManagementObject>()
                .Select(d => new { Name = Read(d, "Name"), Manufacturer = Read(d, "Manufacturer"), Id = Read(d, "PNPDeviceID"), Status = Read(d, "Status"), Code = Read(d, "ConfigManagerErrorCode") })
                .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

            if (items.Length == 0) { sb.AppendLine("Windows не вернула PnP-устройств класса Net."); return sb.ToString(); }
            sb.AppendLine($"Найдено устройств: {items.Length}");
            foreach (var item in items)
            {
                sb.AppendLine();
                sb.AppendLine(item.Name.Length == 0 ? "(без имени)" : item.Name);
                sb.AppendLine($"  Производитель: {Dash(item.Manufacturer)}");
                sb.AppendLine($"  Состояние:     {Dash(item.Status)}");
                sb.AppendLine($"  Код проблемы:  {Problem(item.Code)}");
                sb.AppendLine($"  ID устройства: {Dash(item.Id)}");
                if (drivers.TryGetValue(item.Id, out var driver))
                {
                    sb.AppendLine($"  Поставщик:     {Dash(driver.Provider)}");
                    sb.AppendLine($"  Версия:        {Dash(driver.Version)}");
                    sb.AppendLine($"  INF:           {Dash(driver.Inf)}");
                    sb.AppendLine($"  Дата драйвера: {Dash(driver.Date)}");
                }
                else sb.AppendLine("  Драйвер:       сведения не найдены");
            }
            sb.AppendLine();
            sb.AppendLine("Источник: Windows PnP/WMI — структурированные системные свойства.");
        }
        catch (Exception ex)
        {
            sb.AppendLine("Не удалось получить сведения через Windows Management Instrumentation.");
            sb.AppendLine(ex.GetType().Name + ": " + ex.Message);
            sb.AppendLine("Проверьте состояние службы Windows Management Instrumentation (Winmgmt).");
        }
        return sb.ToString();
    }

    private sealed record DriverInfo(string Provider, string Version, string Inf, string Date);

    private static Dictionary<string, DriverInfo> ReadSignedDrivers()
    {
        var result = new Dictionary<string, DriverInfo>(StringComparer.OrdinalIgnoreCase);
        using var searcher = new ManagementObjectSearcher("SELECT DeviceID, DriverProviderName, DriverVersion, InfName, DriverDate FROM Win32_PnPSignedDriver");
        using var drivers = searcher.Get();
        foreach (ManagementObject d in drivers)
        {
            var id = Read(d, "DeviceID");
            if (id.Length == 0) continue;
            var raw = Read(d, "DriverDate");
            var date = raw.Length >= 8 ? $"{raw[..4]}-{raw.Substring(4, 2)}-{raw.Substring(6, 2)}" : raw;
            result[id] = new DriverInfo(Read(d, "DriverProviderName"), Read(d, "DriverVersion"), Read(d, "InfName"), date);
        }
        return result;
    }

    private static string Read(ManagementBaseObject item, string property)
    {
        try { return Convert.ToString(item[property])?.Trim() ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static string Dash(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
    private static string Problem(string value) => value switch
    {
        "0" => "0 — проблем не обнаружено",
        "10" => "10 — устройство не запускается",
        "28" => "28 — драйвер не установлен",
        "31" => "31 — Windows не может загрузить драйвер",
        "43" => "43 — устройство сообщило об ошибке",
        "45" => "45 — устройство не подключено",
        "" => "неизвестно",
        _ => value + " — код Configuration Manager"
    };
}
