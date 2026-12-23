using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using PrinterTool.Core.Models;

namespace PrinterTool.Core.Tools;

/// <summary>
/// Probes an IPv4 range with a bounded number of parallel workers. A host is included when it
/// answers ping or has at least one open TCP port. Port 9100, 515, or 631 marks the host as a printer.
/// </summary>
public sealed class NetworkScanner
{
    public static readonly int[] PrinterPorts = { 9100, 515, 631 };
    public static readonly int[] WebPorts = { 80, 443 };

    private readonly IHostProbe _probe;
    private readonly int _maxConcurrency;

    public NetworkScanner(IHostProbe probe, int maxConcurrency = 64)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _maxConcurrency = Math.Max(1, maxConcurrency);
    }

    public async Task<NetworkScanResult> ScanAsync(IpRange range, IReadOnlyDictionary<string, string>? installedPrinters = null,
        IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(range);
        var started = DateTimeOffset.Now;
        var total = range.Count;
        var hosts = new ConcurrentBag<ScanHostResult>();
        var done = 0;
        var cancelled = false;

        try
        {
            await Parallel.ForEachAsync(range.Addresses(), new ParallelOptions { MaxDegreeOfParallelism = _maxConcurrency, CancellationToken = ct },
                async (ip, token) =>
                {
                    var key = ip.ToString();
                    try
                    {
                        var probe = await _probe.ProbeAsync(ip, token).ConfigureAwait(false);
                        if (probe != null && (probe.PingOk || probe.OpenPorts.Count > 0))
                        {
                            var ports = probe.OpenPorts.Distinct().OrderBy(p => p).ToList();
                            var queue = "";
                            installedPrinters?.TryGetValue(key, out queue);
                            hosts.Add(new ScanHostResult
                            {
                                IpAddress = key,
                                HostName = CleanHostName(probe.HostName),
                                IsOnline = true,
                                IsPrinter = ports.Any(p => PrinterPorts.Contains(p)),
                                OpenPorts = ports,
                                QueueName = queue ?? ""
                            });
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // A failed probe counts as no answer from this address.
                    }
                    var current = Interlocked.Increment(ref done);
                    progress?.Report(new ScanProgress { Done = current, Total = total });
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            cancelled = true;
        }

        var list = hosts
            .OrderBy(h => IpToUInt(h.IpAddress))
            .ThenBy(h => h.IpAddress, StringComparer.Ordinal)
            .ToList();
        return new NetworkScanResult
        {
            RangeText = range.DisplayText,
            StartedAt = started,
            FinishedAt = DateTimeOffset.Now,
            AddressCount = total,
            ScannedCount = Volatile.Read(ref done),
            Cancelled = cancelled,
            Hosts = list
        };
    }

    private static string CleanHostName(string? name)
    {
        var text = (name ?? "").Trim().TrimEnd('.');
        if (IPAddress.TryParse(text, out _)) return "";
        return text;
    }

    private static uint IpToUInt(string ip)
    {
        if (!IPAddress.TryParse(ip, out var address)) return 0;
        var b = address.GetAddressBytes();
        if (b.Length != 4) return 0;
        return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
    }
}

/// <summary>Real host probe: ICMP ping, TCP checks on printer and web ports, and reverse DNS.</summary>
public sealed class NetworkHostProbe : IHostProbe
{
    public const int PingTimeoutMs = 650;
    public const int PortTimeoutMs = 320;
    public const int DnsTimeoutMs = 600;

    public async Task<HostProbeResult> ProbeAsync(IPAddress address, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var result = new HostProbeResult();
        // Check ping and every TCP port together. A device that blocks ping can still answer on a web or printer port.
        var ports = NetworkScanner.PrinterPorts.Concat(NetworkScanner.WebPorts).ToArray();
        var pingTask = TryPingAsync(address, ct);
        var portTasks = ports.Select(port => TryTcpAsync(address, port, PortTimeoutMs, ct)).ToArray();
        await Task.WhenAll(portTasks.Append(pingTask)).ConfigureAwait(false);
        result.PingOk = await pingTask.ConfigureAwait(false);
        for (var i = 0; i < ports.Length; i++)
        {
            if (await portTasks[i].ConfigureAwait(false)) result.OpenPorts.Add(ports[i]);
        }
        if (result.PingOk || result.OpenPorts.Count > 0)
            result.HostName = await TryDnsAsync(address, ct).ConfigureAwait(false);
        return result;
    }

    private static async Task<bool> TryPingAsync(IPAddress address, CancellationToken ct)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(address, PingTimeoutMs).WaitAsync(ct).ConfigureAwait(false);
            return reply?.Status == IPStatus.Success;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> TryTcpAsync(IPAddress address, int port, int timeoutMs, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient(address.AddressFamily);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(timeoutMs);
            await client.ConnectAsync(address, port, linked.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<string> TryDnsAsync(IPAddress address, CancellationToken ct)
    {
        try
        {
            var entry = await Dns.GetHostEntryAsync(address).WaitAsync(TimeSpan.FromMilliseconds(DnsTimeoutMs), ct).ConfigureAwait(false);
            var name = (entry.HostName ?? "").Trim().TrimEnd('.');
            return name == address.ToString() ? "" : name;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return "";
        }
    }
}

public sealed class NetworkToolService : IToolNetworkService
{
    private readonly NetworkScanner _scanner;
    private readonly IppProbe _ipp;

    public NetworkToolService() : this(new NetworkHostProbe(), 64, new IppProbe()) { }

    public NetworkToolService(IHostProbe probe, int maxConcurrency = 64, IppProbe? ipp = null)
    {
        _scanner = new NetworkScanner(probe, maxConcurrency);
        _ipp = ipp ?? new IppProbe();
    }

    public Task<IppPrinterInfo> ProbeIppAsync(string ipAddress, CancellationToken ct = default) =>
        _ipp.ProbeAsync(ipAddress, ct);

    public string SuggestedRange() => IpRange.SuggestLocalRange() ?? IpRange.DefaultRange;

    public Task<string?> ResolveMacAsync(string ipAddress, CancellationToken ct = default) =>
        MacAddressResolver.ResolveAsync(ipAddress, ct);

    public Task<WakeOnLanResult> WakeAsync(string mac, string? address = null, CancellationToken ct = default) =>
        WakeOnLan.SendAsync(mac, address, ct);

    public Task<NetworkScanResult> ScanAsync(string rangeText, IReadOnlyDictionary<string, string> installedPrintersByIp,
        IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        if (!IpRange.TryParse(rangeText, out var range, out var error))
            throw new ArgumentException(error, nameof(rangeText));
        return _scanner.ScanAsync(range, installedPrintersByIp, progress, ct);
    }
}
