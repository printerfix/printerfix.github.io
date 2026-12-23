using System.Net;
using PrinterTool.Core.Models;

namespace PrinterTool.Core;

public interface IHostProbe
{
    Task<HostProbeResult> ProbeAsync(IPAddress address, CancellationToken ct = default);
}

/// <summary>Network tools used by the Tools page: Wake on LAN, MAC lookup, and the IP scanner.</summary>
public interface IToolNetworkService
{
    string SuggestedRange();
    Task<string?> ResolveMacAsync(string ipAddress, CancellationToken ct = default);
    Task<WakeOnLanResult> WakeAsync(string mac, string? address = null, CancellationToken ct = default);

    Task<NetworkScanResult> ScanAsync(string rangeText, IReadOnlyDictionary<string, string> installedPrintersByIp,
        IProgress<ScanProgress>? progress = null, CancellationToken ct = default);

    Task<IppPrinterInfo> ProbeIppAsync(string ipAddress, CancellationToken ct = default);
}
