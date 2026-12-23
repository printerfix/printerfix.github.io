using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PrinterTool.Core.Drivers;
using PrinterTool.Core.Models;

namespace PrinterTool.Core.Adapters;

public sealed class PrintManagementAdapter : IPrintManagementAdapter
{
    private readonly IPowerShellHost _host;
    private static readonly JsonSerializerOptions DtoOptions = CreateDtoOptions();

    public PrintManagementAdapter(IPowerShellHost host) { _host = host; }

    private static JsonSerializerOptions CreateDtoOptions()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true };
        o.Converters.Add(new FlexibleListConverter<RawJobDto>());
        o.Converters.Add(new FlexibleListConverter<RawQueueDto>());
        return o;
    }

    public async Task<RawInventory> GetInventoryAsync(CancellationToken ct = default)
    {
        var data = await _host.InvokeAsync("inventory.ps1", new { }, 90000, ct).ConfigureAwait(false);
        var dto = data.ValueKind == JsonValueKind.Undefined ? new InventoryDto() : data.Deserialize<InventoryDto>(DtoOptions) ?? new InventoryDto();
        var inv = new RawInventory();
        foreach (var r in dto.Queues ?? new List<RawQueueDto>())
        {
            if (string.IsNullOrWhiteSpace(r.Name)) continue;
            inv.Queues.Add(ToQueue(r));
        }
        inv.Scanners = (dto.Scanners ?? new List<RawScanDto>())
            .Where(s => !string.IsNullOrWhiteSpace(s.Name))
            .Select(s => new ScanDeviceInfo { Name = s.Name!.Trim(), Status = (s.Status ?? "").Trim() })
            .ToList();
        inv.ScannerCheckOk = dto.ScannerCheckOk ?? false;
        return inv;
    }

    private static PrinterQueue ToQueue(RawQueueDto r)
    {
        var portName = r.PortName ?? "";
        var driverName = r.DriverName ?? "";
        var q = new PrinterQueue
        {
            Id = AppPaths.PrinterKey(r.Name ?? ""),
            Name = r.Name ?? "",
            PortName = portName,
            DriverName = driverName,
            Shared = r.Shared,
            ShareName = r.ShareName ?? "",
            Published = r.Published,
            Location = r.Location ?? "",
            Comment = r.Comment ?? "",
            PrintProcessor = r.PrintProcessor ?? "",
            DataType = r.DataType ?? "",
            Priority = r.Priority,
            KeepPrintedJobs = r.KeepPrintedJobs,
            StartTime = NormalizeTime(r.StartTime),
            UntilTime = NormalizeTime(r.UntilTime),
            SeparatorFile = r.SeparatorFile ?? "",
            PermissionSddl = r.PermissionSddl ?? "",
            Offline = r.WorkOffline || r.WmiStatus == 7,
            PrinterStatusText = r.WmiStatus == 7 ? "Offline" : (r.WmiStatus == 4 ? "Printing" : r.WmiStatus == 3 ? "Idle" : "")
        };

        var cfg = r.Config ?? new RawConfigDto();
        q.Config = new PrintConfiguration
        {
            DuplexingMode = string.IsNullOrWhiteSpace(cfg.DuplexingMode) ? "OneSided" : cfg.DuplexingMode,
            PaperSize = string.IsNullOrWhiteSpace(cfg.PaperSize) ? "Letter" : cfg.PaperSize,
            Color = cfg.Color,
            Collate = cfg.Collate
        };

        var d = r.Driver ?? new RawDriverDto();
        var info = new DriverDetails
        {
            Name = string.IsNullOrWhiteSpace(d.Name) ? driverName : d.Name,
            Manufacturer = d.Manufacturer ?? "",
            Version = "",
            InfPath = d.InfPath ?? "",
            Environment = d.Environment ?? ""
        };
        try
        {
            if (!string.IsNullOrWhiteSpace(info.InfPath) && File.Exists(info.InfPath))
            {
                var inf = InfParser.Parse(info.InfPath);
                info.Version = inf.DriverVersion;
                info.DriverDate = inf.DriverDate;
                info.DriverDateText = inf.DriverDateRaw;
                info.OriginalInfName = inf.InfName;
            }
        }
        catch { /* Driver date is optional; do not flag when it cannot be read. */ }
        if (string.IsNullOrWhiteSpace(info.Version) && !string.IsNullOrWhiteSpace(d.Version)) info.Version = d.Version;
        if (string.IsNullOrWhiteSpace(info.OriginalInfName) && !string.IsNullOrWhiteSpace(info.InfPath)) info.OriginalInfName = Path.GetFileName(info.InfPath);
        info.Generic = IsGenericDriver(info.Name) || IsGenericDriver(info.Manufacturer);
        info.Inbox = IsInbox(info);
        q.Driver = info;

        var p = r.Port ?? new RawPortDto();
        var port = new PortDetails
        {
            Name = string.IsNullOrWhiteSpace(p.Name) ? portName : p.Name,
            Monitor = p.Monitor ?? "",
            IpAddress = string.IsNullOrWhiteSpace(p.IpAddress) ? null : p.IpAddress,
            PortNumber = p.PortNumber > 0 ? p.PortNumber : null,
            Protocol = string.IsNullOrWhiteSpace(p.Protocol) ? "Local Port" : p.Protocol,
            ProtocolNumber = p.ProtocolNumber,
            SnmpEnabled = p.SnmpEnabled,
            SnmpCommunity = p.SnmpCommunity ?? "public",
            LprQueue = p.LprQueue ?? "",
            LprByteCounting = p.LprByteCounting,
            Wsd = p.Wsd || portName.StartsWith("WSD-", StringComparison.OrdinalIgnoreCase)
        };
        if (string.IsNullOrWhiteSpace(port.IpAddress))
        {
            var m = Regex.Match(portName, @"^IP_((?:\d{1,3}\.){3}\d{1,3})", RegexOptions.IgnoreCase);
            if (m.Success) port.IpAddress = m.Groups[1].Value;
            else
            {
                // An IPP port can be named after its URL, for example http://192.168.1.60:631/ipp/print.
                var ippHost = PrinterTool.Core.Tools.PrinterDiscovery.IppHostFromPortName(portName);
                if (ippHost.Length > 0) port.IpAddress = ippHost;
            }
        }
        q.Port = port;

        q.Jobs = (r.Jobs ?? new List<RawJobDto>()).Select(j => new PrintJobInfo
        {
            Id = j.Id,
            Document = j.Document ?? "",
            Status = j.Status ?? "",
            SubmittedAt = DateTime.TryParse(j.SubmittedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : null,
            Pages = j.Pages
        }).ToList();

        return q;
    }

    private static string NormalizeTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt.ToString("o") : value;
    }

    public static bool IsGenericDriver(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return Regex.IsMatch(name, @"(?i)Microsoft IPP Class Driver|Remote Desktop Easy Print|Universal Print Class Driver|Generic / Text Only|Generic Driver|Microsoft Print To PDF|Microsoft XPS Document Writer");
    }

    private static bool IsInbox(DriverDetails d)
    {
        if (d.Manufacturer.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)) return true;
        var file = Path.GetFileName(d.InfPath);
        return Regex.IsMatch(file, @"(?i)^(prnms|ntprint|unidrv|pscript|mxdw|prnca|prnbr|prnep|prnky|prnrc|prnxx)");
    }

    private async Task<JsonElement> OpAsync(object request, CancellationToken ct) =>
        await _host.InvokeAsync("print-ops.ps1", request, 180000, ct).ConfigureAwait(false);

    private static string Str(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString()) : "";

    private static bool Bool(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b) && b));

    private static int Int(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var v) && v.TryGetInt32(out var i) ? i : 0;

    private static List<string> StringList(JsonElement data, string name)
    {
        var list = new List<string>();
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(name, out var v)) return list;
        if (v.ValueKind == JsonValueKind.Array)
            foreach (var item in v.EnumerateArray()) if (item.ValueKind == JsonValueKind.String) list.Add(item.GetString() ?? "");
        else if (v.ValueKind == JsonValueKind.String) list.Add(v.GetString() ?? "");
        return list;
    }

    public async Task<IReadOnlyList<PrintJobInfo>> GetJobsAsync(string queueName, CancellationToken ct = default)
    {
        var inv = await GetInventoryAsync(ct).ConfigureAwait(false);
        return inv.Queues.FirstOrDefault(q => q.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase))?.Jobs ?? new List<PrintJobInfo>();
    }

    public async Task<JobClearOutcome> CancelJobsAsync(string queueName, CancellationToken ct = default)
    {
        var data = await OpAsync(new { action = "cancel-jobs", name = queueName }, ct).ConfigureAwait(false);
        return Int(data, "remaining") > 0 ? JobClearOutcome.Remaining : JobClearOutcome.Cleared;
    }

    public async Task ClearSpoolerAndQuarantineAsync(string quarantineFolder, CancellationToken ct = default)
    {
        await OpAsync(new { action = "spooler-quarantine", quarantineFolder }, ct).ConfigureAwait(false);
    }

    public async Task RemoveQueueAsync(string queueName, CancellationToken ct = default) =>
        await OpAsync(new { action = "remove-queue", name = queueName }, ct).ConfigureAwait(false);

    public async Task AddQueueAsync(QueueAddSpec s, CancellationToken ct = default)
    {
        var req = new Dictionary<string, object?>
        {
            ["action"] = "add-queue", ["name"] = s.Name, ["driverName"] = s.DriverName, ["portName"] = s.PortName,
            ["connectionName"] = s.ConnectionName, ["comment"] = s.Comment, ["location"] = s.Location, ["shareName"] = s.ShareName,
            ["shared"] = s.Shared, ["published"] = s.Published, ["printProcessor"] = s.PrintProcessor, ["datatype"] = s.DataType,
            ["priority"] = s.Priority, ["keepPrintedJobs"] = s.KeepPrintedJobs, ["startTime"] = s.StartTime, ["untilTime"] = s.UntilTime,
            ["separatorFile"] = s.SeparatorFile, ["permissionSddl"] = s.PermissionSddl
        };
        await OpAsync(req, ct).ConfigureAwait(false);
    }

    public async Task UpdateQueueAsync(QueueUpdateSpec s, CancellationToken ct = default)
    {
        var req = new Dictionary<string, object?>
        {
            ["action"] = "update-queue", ["name"] = s.Name, ["shared"] = s.Shared, ["shareName"] = s.ShareName, ["published"] = s.Published,
            ["comment"] = s.Comment, ["location"] = s.Location, ["printProcessor"] = s.PrintProcessor, ["datatype"] = s.DataType,
            ["priority"] = s.Priority, ["keepPrintedJobs"] = s.KeepPrintedJobs, ["startTime"] = s.StartTime, ["untilTime"] = s.UntilTime,
            ["separatorFile"] = s.SeparatorFile, ["permissionSddl"] = s.PermissionSddl
        };
        await OpAsync(req, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> RestoreConfigurationAsync(string queueName, PrintConfiguration config, CancellationToken ct = default)
    {
        var data = await OpAsync(new
        {
            action = "restore-config", name = queueName, duplexingMode = config.DuplexingMode, paperSize = config.PaperSize,
            color = config.Color, collate = config.Collate
        }, ct).ConfigureAwait(false);
        return StringList(data, "unsupported");
    }

    public async Task AddTcpPortAsync(PortDetails port, CancellationToken ct = default)
    {
        await OpAsync(new
        {
            action = "add-port", name = port.Name, ipAddress = port.IpAddress ?? "", portNumber = port.PortNumber ?? 9100,
            snmpEnabled = port.SnmpEnabled, snmpCommunity = port.SnmpCommunity, protocolNumber = port.ProtocolNumber,
            lprQueue = port.LprQueue, lprByteCounting = port.LprByteCounting
        }, ct).ConfigureAwait(false);
    }

    public async Task RemovePortAsync(string portName, CancellationToken ct = default) =>
        await OpAsync(new { action = "remove-port", name = portName }, ct).ConfigureAwait(false);

    public async Task AddConnectionAsync(string sharePath, CancellationToken ct = default) =>
        await OpAsync(new { action = "add-connection", sharePath }, ct).ConfigureAwait(false);

    public async Task<bool> QueueExistsAsync(string queueName, CancellationToken ct = default)
    {
        var data = await OpAsync(new { action = "queue-exists", name = queueName }, ct).ConfigureAwait(false);
        return Bool(data, "exists");
    }

    public async Task<bool> PortExistsAsync(string portName, CancellationToken ct = default)
    {
        var data = await OpAsync(new { action = "port-exists", name = portName }, ct).ConfigureAwait(false);
        return Bool(data, "exists");
    }

    public async Task<PortDetails?> GetPortDetailsAsync(string portName, CancellationToken ct = default)
    {
        var data = await OpAsync(new { action = "port-info", name = portName }, ct).ConfigureAwait(false);
        if (!Bool(data, "exists")) return null;
        var protocolNumber = Int(data, "protocolNumber");
        return new PortDetails
        {
            Name = portName,
            IpAddress = string.IsNullOrWhiteSpace(Str(data, "ipAddress")) ? null : Str(data, "ipAddress"),
            PortNumber = Int(data, "portNumber") > 0 ? Int(data, "portNumber") : null,
            ProtocolNumber = protocolNumber,
            Protocol = protocolNumber == 2 ? "LPR" : "Raw (TCP)",
            LprQueue = Str(data, "lprQueue")
        };
    }

    public async Task<IReadOnlyList<string>> GetQueuesUsingPortAsync(string portName, CancellationToken ct = default)
    {
        var data = await OpAsync(new { action = "queues-using-port", name = portName }, ct).ConfigureAwait(false);
        return StringList(data, "names");
    }

    public async Task<IReadOnlyList<string>> GetQueuesUsingDriverAsync(string driverName, CancellationToken ct = default)
    {
        var data = await OpAsync(new { action = "queues-using-driver", driverName }, ct).ConfigureAwait(false);
        return StringList(data, "names");
    }

    public async Task RegisterDriverAsync(string modelName, CancellationToken ct = default) =>
        await OpAsync(new { action = "register-driver", modelName }, ct).ConfigureAwait(false);

    public async Task<bool> DriverRegisteredAsync(string modelName, CancellationToken ct = default)
    {
        var data = await OpAsync(new { action = "driver-exists", modelName }, ct).ConfigureAwait(false);
        return Bool(data, "exists");
    }

    public async Task PrintTestPageAsync(string queueName, CancellationToken ct = default) =>
        await OpAsync(new { action = "print-test", name = queueName }, ct).ConfigureAwait(false);

    public async Task AddIppPrinterAsync(string queueName, string ippUrl, CancellationToken ct = default) =>
        await OpAsync(new { action = "add-ipp", name = queueName, ippUrl }, ct).ConfigureAwait(false);

    // DTOs
    private sealed class InventoryDto
    {
        public List<RawQueueDto>? Queues { get; set; }
        public List<RawScanDto>? Scanners { get; set; }
        public bool? ScannerCheckOk { get; set; }
    }
    private sealed class RawScanDto
    {
        public string? Name { get; set; }
        public string? Status { get; set; }
    }
    private sealed class RawQueueDto
    {
        public string? Name { get; set; }
        public string? DriverName { get; set; }
        public string? PortName { get; set; }
        public bool Shared { get; set; }
        public string? ShareName { get; set; }
        public bool Published { get; set; }
        public string? Location { get; set; }
        public string? Comment { get; set; }
        public string? PrintProcessor { get; set; }
        public string? DataType { get; set; }
        public int Priority { get; set; }
        public bool KeepPrintedJobs { get; set; }
        public string? StartTime { get; set; }
        public string? UntilTime { get; set; }
        public string? SeparatorFile { get; set; }
        public string? PermissionSddl { get; set; }
        public bool WorkOffline { get; set; }
        public int WmiStatus { get; set; }
        public List<RawJobDto>? Jobs { get; set; }
        public RawDriverDto? Driver { get; set; }
        public RawPortDto? Port { get; set; }
        public RawConfigDto? Config { get; set; }
    }
    private sealed class RawJobDto
    {
        public int Id { get; set; }
        public string? Document { get; set; }
        public string? Status { get; set; }
        public string? SubmittedAt { get; set; }
        public int Pages { get; set; }
    }
    private sealed class RawDriverDto
    {
        public string? Name { get; set; }
        public string? Manufacturer { get; set; }
        public string? Version { get; set; }
        public string? InfPath { get; set; }
        public string? Environment { get; set; }
    }
    private sealed class RawPortDto
    {
        public string? Name { get; set; }
        public string? Monitor { get; set; }
        public string? IpAddress { get; set; }
        public int? PortNumber { get; set; }
        public string? Protocol { get; set; }
        public int ProtocolNumber { get; set; }
        public bool SnmpEnabled { get; set; }
        public string? SnmpCommunity { get; set; }
        public string? LprQueue { get; set; }
        public bool LprByteCounting { get; set; }
        public bool Wsd { get; set; }
    }
    private sealed class RawConfigDto
    {
        public string? DuplexingMode { get; set; }
        public string? PaperSize { get; set; }
        public bool Color { get; set; } = true;
        public bool Collate { get; set; } = true;
    }
}

public sealed class FlexibleListConverter<T> : JsonConverter<List<T>>
{
    public override List<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return new List<T>();
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            var list = new List<T>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray) break;
                var item = JsonSerializer.Deserialize<T>(ref reader, options);
                if (item is not null) list.Add(item);
            }
            return list;
        }
        var single = JsonSerializer.Deserialize<T>(ref reader, options);
        return single is null ? new List<T>() : new List<T> { single };
    }

    public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value) JsonSerializer.Serialize(writer, item, options);
        writer.WriteEndArray();
    }
}
