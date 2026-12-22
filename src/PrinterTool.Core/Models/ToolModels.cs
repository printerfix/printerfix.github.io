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
