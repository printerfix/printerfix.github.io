using PrinterTool.Core;
using PrinterTool.Core.Models;
using PrinterTool.Core.Tools;

namespace PrinterTool.App.Demo;

/// <summary>What a demo printer reports about itself over IPP.</summary>
internal sealed record DemoIppIdentity(string Name, string Model, string Brand);

internal static class DemoIpp
{
    public static readonly IReadOnlyDictionary<string, DemoIppIdentity> ByIp = new Dictionary<string, DemoIppIdentity>(StringComparer.OrdinalIgnoreCase)
    {
        ["192.168.1.40"] = new("Office Canon iR-ADV", "Canon imageRUNNER ADVANCE C5235", "Canon"),
        ["192.168.1.41"] = new("Accounts HP LaserJet", "HP LaserJet Enterprise M507dn", "HP"),
        ["192.168.1.42"] = new("Front Desk HP LaserJet", "HP LaserJet Pro M428fdw", "HP"),
        ["192.168.1.43"] = new("Back Office Kyocera TASKalfa", "Kyocera TASKalfa 3554ci", "Kyocera"),
        ["192.168.1.45"] = new("Store Room HP LaserJet", "HP LaserJet Pro M404dn", "HP"),
        ["192.168.1.48"] = new("Repair Room Xerox VersaLink", "Xerox VersaLink C405", "Xerox"),
        ["192.168.1.49"] = new("Reception Brother HL-L2370DW", "Brother HL-L2370DW series", "Brother"),
        ["192.168.1.60"] = new("Copy Room Xerox VersaLink", "Xerox VersaLink C405", "Xerox"),
        ["192.168.1.61"] = new("Lab HP LaserJet", "HP LaserJet Pro M404dn", "HP"),
        ["192.168.1.62"] = new("Second Floor Kyocera TASKalfa", "Kyocera TASKalfa 3554ci", "Kyocera")
    };

    public static DemoIppIdentity? Find(string? ip) => ByIp.TryGetValue((ip ?? "").Trim(), out var v) ? v : null;
}

/// <summary>
/// Demo version of the Tools services. It simulates a small office network and never opens a socket.
/// </summary>
internal sealed class DemoToolNetworkService : IToolNetworkService
{
    private static readonly Dictionary<string, string> MacByIp = new(StringComparer.OrdinalIgnoreCase)
    {
        ["192.168.1.40"] = "00:1A:2B:3C:4D:40",
        ["192.168.1.41"] = "00:1A:2B:3C:4D:41",
        ["192.168.1.42"] = "00:1A:2B:3C:4D:42",
        ["192.168.1.43"] = "00:1A:2B:3C:4D:43",
        ["192.168.1.45"] = "00:1A:2B:3C:4D:45",
        ["192.168.1.48"] = "00:1A:2B:3C:4D:48",
        ["192.168.1.49"] = "00:1A:2B:3C:4D:49"
    };

    private sealed record DemoHost(string Ip, string Name, int[] Ports);

    private static readonly DemoHost[] Hosts =
    {
        new("192.168.1.1", "router", new[] { 80 }),
        new("192.168.1.10", "fileserver", new[] { 80, 443 }),
        new("192.168.1.20", "reception-pc", Array.Empty<int>()),
        new("192.168.1.40", "canon-ir-adv", new[] { 80, 515, 631, 9100 }),
        new("192.168.1.41", "hp-m507", new[] { 443, 631, 9100 }),
        new("192.168.1.42", "hp-m428", new[] { 80, 631, 9100 }),
        new("192.168.1.43", "taskalfa", new[] { 80, 515, 631, 9100 }),
        new("192.168.1.45", "hp-m404", new[] { 631, 9100 }),
        new("192.168.1.48", "xerox-c405", new[] { 80, 631, 9100 }),
        new("192.168.1.49", "brother-hl", new[] { 515, 9100 }),
        new("192.168.1.60", "unlisted-printer", new[] { 631, 9100 }),
        new("192.168.1.61", "hp-m404-lab", new[] { 80, 631, 9100 }),
        new("192.168.1.62", "taskalfa-2f", new[] { 515, 631, 9100 })
    };

    public string SuggestedRange() => IpRange.DefaultRange;

    public async Task<IppPrinterInfo> ProbeIppAsync(string ipAddress, CancellationToken ct = default)
    {
        await Task.Delay(120, ct).ConfigureAwait(false);
        var key = (ipAddress ?? "").Trim();
        var info = DemoIpp.Find(key);
        if (info == null) return new IppPrinterInfo();
        return new IppPrinterInfo
        {
            Success = true,
            PrinterName = info.Name,
            PrinterInfo = info.Name,
            MakeAndModel = info.Model,
            State = 3,
            IppUri = $"http://{key}:631/ipp/print"
        };
    }

    public async Task<string?> ResolveMacAsync(string ipAddress, CancellationToken ct = default)
    {
        await Task.Delay(180, ct).ConfigureAwait(false);
        return MacByIp.TryGetValue((ipAddress ?? "").Trim(), out var mac) ? mac : null;
    }

    public async Task<WakeOnLanResult> WakeAsync(string mac, string? address = null, CancellationToken ct = default)
    {
        if (!WakeOnLan.TryParseMac(mac, out var bytes))
            return new WakeOnLanResult { Success = false, Message = WakeOnLan.MacFormatHint };
        if (!WakeOnLan.TryValidateAddress(address, out var target, out var error))
            return new WakeOnLanResult { Success = false, Message = error };
        await Task.Delay(220, ct).ConfigureAwait(false);
        var formatted = WakeOnLan.FormatMac(bytes);
        return new WakeOnLanResult
        {
            Success = true,
            MacAddress = formatted,
            Address = target,
            Message = $"Demo: wake packet sent to {formatted} through {target}."
        };
    }

    public async Task<NetworkScanResult> ScanAsync(string rangeText, IReadOnlyDictionary<string, string> installedPrintersByIp,
        IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        if (!IpRange.TryParse(rangeText, out var range, out var error))
            throw new ArgumentException(error, nameof(rangeText));
        var started = DateTimeOffset.Now;
        var hosts = new List<ScanHostResult>();
        var total = range.Count;
        var done = 0;
        var cancelled = false;
        var delay = total > 400 ? 2 : total > 100 ? 6 : 25;
        var byIp = Hosts.ToDictionary(h => h.Ip, StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var ip in range.Addresses())
            {
                ct.ThrowIfCancellationRequested();
                var key = ip.ToString();
                if (byIp.TryGetValue(key, out var demo))
                {
                    var queue = "";
                    installedPrintersByIp?.TryGetValue(key, out queue);
                    hosts.Add(new ScanHostResult
                    {
                        IpAddress = key,
                        HostName = demo.Name,
                        IsOnline = true,
                        IsPrinter = demo.Ports.Any(p => NetworkScanner.PrinterPorts.Contains(p)),
                        OpenPorts = demo.Ports.OrderBy(p => p).ToList(),
                        QueueName = queue ?? ""
                    });
                }
                done++;
                progress?.Report(new ScanProgress { Done = done, Total = total });
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            cancelled = true;
        }
        return new NetworkScanResult
        {
            RangeText = range.DisplayText,
            StartedAt = started,
            FinishedAt = DateTimeOffset.Now,
            AddressCount = total,
            ScannedCount = done,
            Cancelled = cancelled,
            Hosts = hosts
        };
    }
}
