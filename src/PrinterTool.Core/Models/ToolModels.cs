using System.Text.Json.Serialization;

namespace PrinterTool.Core.Models;

public sealed class WakeOnLanResult
{
    public bool Success { get; set; }
    public string MacAddress { get; set; } = "";
    public string Address { get; set; } = "";
    public string Message { get; set; } = "";
}

public sealed class ScanProgress
{
    public int Done { get; set; }
    public int Total { get; set; }
}

public sealed class HostProbeResult
{
    public bool PingOk { get; set; }
    public List<int> OpenPorts { get; set; } = new();
    public string HostName { get; set; } = "";
}

public sealed class ScanHostResult
{
    public string IpAddress { get; set; } = "";
    public string HostName { get; set; } = "";
    public bool IsOnline { get; set; }
    public bool IsPrinter { get; set; }
    public List<int> OpenPorts { get; set; } = new();
    public string QueueName { get; set; } = "";
}

public sealed class NetworkScanResult
{
    public string RangeText { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    public int AddressCount { get; set; }
    public int ScannedCount { get; set; }
    public bool Cancelled { get; set; }
    public List<ScanHostResult> Hosts { get; set; } = new();
    public int PrinterCount => Hosts.Count(h => h.IsPrinter);
}

/// <summary>What a printer reports for itself when asked with one IPP Get-Printer-Attributes request.</summary>
public sealed class IppPrinterInfo
{
    public bool Success { get; set; }
    public string PrinterName { get; set; } = "";
    public string PrinterInfo { get; set; } = "";
    public string MakeAndModel { get; set; } = "";
    public int State { get; set; }
    public string StateMessage { get; set; } = "";
    public string IppUri { get; set; } = "";
}

/// <summary>A printer found on the local network by the Add printer tab.</summary>
public sealed class DiscoveredPrinter
{
    public string IpAddress { get; set; } = "";
    public string HostName { get; set; } = "";
    public string Name { get; set; } = "";
    public string Model { get; set; } = "";
    public string Brand { get; set; } = "Other";
    public bool IppSupported { get; set; }
    public string IppUri { get; set; } = "";
    public List<int> OpenPorts { get; set; } = new();
    public string InstalledQueueName { get; set; } = "";

    [JsonIgnore] public bool IsInstalled => !string.IsNullOrWhiteSpace(InstalledQueueName);
    [JsonIgnore] public bool HasModel => !string.IsNullOrWhiteSpace(Model);
}
