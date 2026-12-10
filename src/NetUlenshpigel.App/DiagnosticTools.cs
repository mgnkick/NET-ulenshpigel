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
    public static async Task<string> TraceRouteAsync(
        string host,
        int maxHops = 24,
        int probesPerHop = 3,
        CancellationToken cancellationToken = default,
        int timeoutMs = 1400,
        int rounds = 5,
        bool resolveNames = true,
        IProgress<string>? progress = null)
    {
        if (!IsValidHost(host)) return "Укажите корректное имя узла или IP-адрес.";
        if (maxHops is < 1 or > 64) return "Число переходов должно быть от 1 до 64.";
        if (probesPerHop is < 1 or > 10) return "Число проб на узел должно быть от 1 до 10.";
        if (timeoutMs is < 250 or > 10000) return "Тайм-аут должен быть от 250 до 10000 мс.";
        if (rounds is < 1 or > 100) return "Число циклов должно быть от 1 до 100.";

        IPAddress destination;
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
            destination = addresses.FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork)
                ?? throw new InvalidOperationException("Для MTR-режима нужен IPv4-адрес назначения.");
        }
        catch (Exception ex) { return $"Не удалось определить IPv4-адрес {host}: {ex.Message}"; }

        var hops = Enumerable.Range(1, maxHops).Select(ttl => new HopStatistics(ttl)).ToArray();
        var output = new StringBuilder();
        output.AppendLine($"NET-ulenshpigel MTR — {host} [{destination}]");
        output.AppendLine($"Циклы: {rounds}; проб/цикл: {probesPerHop}; тайм-аут: {timeoutMs} мс; максимум хопов: {maxHops}");
        output.AppendLine("Потери ниже — доля проб без ICMP-ответа от конкретного хопа, а не доказательство потери транзитного трафика.");
        output.AppendLine();
        var reached = false;
        int? destinationTtl = null;
        var lastSnapshot = "";

        for (var round = 1; round <= rounds && !cancellationToken.IsCancellationRequested; round++)
        {
            for (var ttl = 1; ttl <= (destinationTtl ?? maxHops) && !cancellationToken.IsCancellationRequested; ttl++)
            {
                var hop = hops[ttl - 1];
                for (var probeIndex = 0; probeIndex < probesPerHop; probeIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    hop.Sent++;
                    try
                    {
                        using var ping = new Ping();
                        var sw = Stopwatch.StartNew();
                        var reply = await ping.SendPingAsync(destination, timeoutMs, new byte[32], new PingOptions(ttl, true))
                            .WaitAsync(TimeSpan.FromMilliseconds(timeoutMs + 500), cancellationToken);
                        sw.Stop();

                        if (reply.Status is IPStatus.TtlExpired or IPStatus.Success)
                        {
                            if (reply.Address is not null)
                            {
                                var elapsed = reply.Status == IPStatus.Success ? reply.RoundtripTime : sw.ElapsedMilliseconds;
                                hop.Replies++;
                                hop.Times.Add(elapsed);
                                hop.Address = reply.Address;
                            }
                            if (reply.Status == IPStatus.Success) { reached = true; destinationTtl ??= ttl; }
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { /* тайм-аут или отсутствие ICMP-ответа */ }
                }
            }

            var snapshot = BuildMtrSnapshot(host, destination, hops, round, rounds, resolveNames, reached);
            lastSnapshot = snapshot;
            progress?.Report(snapshot);
        }

        output.AppendLine(lastSnapshot.Length > 0 ? lastSnapshot : BuildMtrSnapshot(host, destination, hops, 0, rounds, resolveNames, reached));
        if (cancellationToken.IsCancellationRequested) output.AppendLine("\nИзмерение остановлено пользователем. Сохранена накопленная статистика.");
        output.AppendLine();
        output.AppendLine("Интерпретация: если промежуточный узел не отвечает, но последующие узлы или назначение отвечают, это обычно ICMP-фильтрация/ограничение ответов, а не потеря транзитного трафика.");
        output.AppendLine("Для оценки качества маршрута ориентируйтесь на стабильность задержек и ответы конечного узла. ICMP MTR не заменяет тестирование TCP-порта приложения.");
        return output.ToString();
    }

    private sealed class HopStatistics(int ttl)
    {
        public int Ttl { get; } = ttl;
        public int Sent { get; set; }
        public int Replies { get; set; }
        public IPAddress? Address { get; set; }
        public List<long> Times { get; } = new();
    }

    private static string BuildMtrSnapshot(string host, IPAddress destination, HopStatistics[] hops,
        int round, int totalRounds, bool resolveNames, bool reached)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"MTR {host} [{destination}] — цикл {round}/{totalRounds}");
        sb.AppendLine("Hop  Loss%   Sent  Last   Avg    Best   Wrst   StDev  Address / hostname");
        sb.AppendLine(new string('-', 100));
        foreach (var hop in hops)
        {
            if (hop.Sent == 0) continue;
            var loss = (hop.Sent - hop.Replies) * 100d / hop.Sent;
            var times = hop.Times;
            var last = times.Count > 0 ? times[^1] : (long?)null;
            var avg = times.Count > 0 ? times.Average() : (double?)null;
            var best = times.Count > 0 ? times.Min() : (long?)null;
            var worst = times.Count > 0 ? times.Max() : (long?)null;
            var deviation = times.Count > 1 ? Math.Sqrt(times.Sum(x => Math.Pow(x - avg!.Value, 2)) / times.Count) : 0;
            var address = hop.Address?.ToString() ?? "*";
            if (resolveNames && hop.Address is not null)
            {
                try
                {
                    var entry = Dns.GetHostEntry(hop.Address);
                    if (!string.IsNullOrWhiteSpace(entry.HostName)) address += " (" + entry.HostName + ")";
                }
                catch { }
            }
            sb.AppendLine($"{hop.Ttl,3}  {loss,5:0.0}% {hop.Sent,5}  {Fmt(last),5}  {Fmt(avg),5}  {Fmt(best),5}  {Fmt(worst),5}  {deviation,5:0.0}  {address}");
        }
        if (reached) sb.AppendLine("Назначение отвечает на ICMP (достигнут конечный узел).");
        return sb.ToString();
    }

    private static string Fmt(double? value) => value.HasValue ? value.Value.ToString("0.0") : "*";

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
            };
            foreach (var arg in args) psi.ArgumentList.Add(arg);
            using var process = Process.Start(psi);
            if (process is null) return $"Не удалось запустить {file}.";
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var stdout = ReadStreamBytesAsync(process.StandardOutput.BaseStream, cts.Token);
            var stderr = ReadStreamBytesAsync(process.StandardError.BaseStream, cts.Token);
            await process.WaitForExitAsync(cts.Token);
            var output = CommandOutputEncoding.Decode(await stdout);
            var error = CommandOutputEncoding.Decode(await stderr);
            return string.Join(Environment.NewLine, new[] { output, error }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
        }
        catch (Exception ex) { return $"{file}: {ex.Message}"; }
    }

    private static async Task<byte[]> ReadStreamBytesAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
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
