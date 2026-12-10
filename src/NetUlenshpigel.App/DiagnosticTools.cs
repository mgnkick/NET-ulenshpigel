using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace NetUlenshpigel;

internal static class DiagnosticTools
{
    public static async Task<string> TraceRouteAsync(string host, int maxHops = 24, int probesPerHop = 3, CancellationToken cancellationToken = default)
    {
        if (!IsValidHost(host)) return "Укажите корректное имя узла или IP-адрес.";
        IPAddress destination;
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
            destination = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                ?? addresses.FirstOrDefault()
                ?? throw new InvalidOperationException("DNS не вернул адресов.");
        }
        catch (Exception ex) { return $"Не удалось определить адрес {host}: {ex.Message}"; }

        var sb = new StringBuilder();
        sb.AppendLine($"Трассировка до {host} [{destination}]");
        sb.AppendLine($"Максимум узлов: {maxHops}; проб: {probesPerHop}; время: {DateTimeOffset.Now:O}");
        sb.AppendLine("Хоп  Потери     Мин/ср/макс, мс       Узел");
        sb.AppendLine(new string('-', 76));
        var reached = false;

        for (var ttl = 1; ttl <= maxHops && !reached; ttl++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var replies = new List<(IPAddress Address, long Ms)>();
            var unanswered = 0;
            for (var probe = 0; probe < probesPerHop; probe++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var ping = new Ping();
                    var sw = Stopwatch.StartNew();
                    var reply = await ping.SendPingAsync(destination, 1400, new byte[32], new PingOptions(ttl, true));
                    sw.Stop();
                    if (reply.Status is IPStatus.TtlExpired or IPStatus.Success)
                    {
                        if (reply.Address is not null) replies.Add((reply.Address, reply.Status == IPStatus.Success ? reply.RoundtripTime : sw.ElapsedMilliseconds));
                        if (reply.Status == IPStatus.Success) reached = true;
                    }
                    else unanswered++;
                }
                catch { unanswered++; }
            }

            var loss = (int)Math.Round(unanswered * 100d / probesPerHop);
            if (replies.Count == 0)
            {
                sb.AppendLine($"{ttl,3}  {loss,3}%       *   *   *             нет ICMP-ответа");
                continue;
            }

            var times = replies.Select(x => x.Ms).ToArray();
            var min = times.Min();
            var avg = times.Average();
            var max = times.Max();
            var address = replies[^1].Address;
            string name = address.ToString();
            try
            {
                var entry = await Dns.GetHostEntryAsync(address);
                if (!string.IsNullOrWhiteSpace(entry.HostName)) name += $" ({entry.HostName})";
            }
            catch { }

            sb.AppendLine($"{ttl,3}  {loss,3}%       {min,4}/{avg,4:0}/{max,4}       {name}");
            if (reached) sb.AppendLine("      Достигнут конечный узел.");
        }

        sb.AppendLine();
        sb.AppendLine("ВАЖНО: потери на промежуточном хопе не означают потерю транзитного трафика.");
        sb.AppendLine("Маршрутизаторы могут ограничивать ответы ICMP TTL Expired. Оценивайте потери по конечному узлу и последующим хопам.");
        if (!reached) sb.AppendLine("Конечный узел не подтвердил достижение по ICMP в пределах заданного TTL. Это не исключает доступность TCP/UDP-служб.");
        return sb.ToString();
    }

    public static async Task<string> TestTcpAsync(string host, int port, int timeoutMs = 3000)
    {
        if (!IsValidHost(host) || port is < 1 or > 65535) return "Формат: tcp <узел> <порт 1-65535>";
        using var client = new TcpClient();
        var sw = Stopwatch.StartNew();
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            await client.ConnectAsync(host, port, cts.Token);
            sw.Stop();
            return $"TCP {host}:{port} — ДОСТУПЕН, подключение за {sw.ElapsedMilliseconds} мс.";
        }
        catch (OperationCanceledException) { return $"TCP {host}:{port} — тайм-аут ({timeoutMs} мс)."; }
        catch (Exception ex) { return $"TCP {host}:{port} — ошибка подключения: {ex.Message}"; }
    }

    public static async Task<string> CreateFullReportAsync()
    {
        var sb = new StringBuilder();
        sb.AppendLine("NET-ulenshpigel — диагностический отчёт");
        sb.AppendLine($"Дата: {DateTimeOffset.Now:O}");
        sb.AppendLine($"Компьютер: {Environment.MachineName}");
        sb.AppendLine($"Пользователь: {Environment.UserName}");
        sb.AppendLine($"ОС: {Environment.OSVersion}");
        sb.AppendLine($"64-bit OS: {Environment.Is64BitOperatingSystem}; 64-bit process: {Environment.Is64BitProcess}");
        sb.AppendLine();
        sb.AppendLine(NetworkInventory.CreateReport());
        sb.AppendLine(await RunFixedToolAsync("route.exe", new[] { "print" }));
        sb.AppendLine(await RunFixedToolAsync("arp.exe", new[] { "-a" }));
        sb.AppendLine(await RunFixedToolAsync("ipconfig.exe", new[] { "/all" }));
        return sb.ToString();
    }

    public static async Task<string> RunFixedToolAsync(string file, IReadOnlyList<string> args)
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ipconfig.exe", "route.exe", "arp.exe", "sc.exe", "pnputil.exe", "wevtutil.exe", "netcfg.exe"
        };
        if (!allowed.Contains(file)) return "Инструмент не входит в белый список.";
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
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var stdout = process.StandardOutput.ReadToEndAsync(cts.Token);
            var stderr = process.StandardError.ReadToEndAsync(cts.Token);
            await process.WaitForExitAsync(cts.Token);
            var output = await stdout;
            var error = await stderr;
            return string.Join(Environment.NewLine, new[] { output, error }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
        }
        catch (Exception ex) { return $"{file}: {ex.Message}"; }
    }

    public static async Task<string> ExportReportAsync()
    {
        var report = await CreateFullReportAsync();
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var path = Path.Combine(desktop, $"NET-ulenshpigel-report-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("diagnostic-report.txt");
            await using var stream = entry.Open();
            await using var writer = new StreamWriter(stream, new UTF8Encoding(true));
            await writer.WriteAsync(report);
        }
        return path;
    }

    public static bool IsValidHost(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length < 254 &&
        value.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or ':' or '%');
}
