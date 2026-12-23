using PrinterTool.Core;
using PrinterTool.Core.Adapters;
using PrinterTool.Core.Models;

namespace PrinterTool.Core.Tests;

public sealed class FakePrintAdapter : IPrintManagementAdapter
{
    public List<PrinterQueue> Queues { get; } = new();
    public Dictionary<string, PortDetails> Ports { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> RegisteredDrivers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> DriverInfByName { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, PrinterQueue> ConnectionTemplates { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Calls { get; } = new();
    public bool FailAddQueueOnce { get; set; }
    public bool ReturnRemainingJobs { get; set; }
    public string? UnsupportedConfigField { get; set; }
    public string? SpoolerQuarantineFolder { get; private set; }
    public bool ShareConflict { get; set; }
    public List<ScanDeviceInfo> Scanners { get; set; } = new();
    public bool ScannerCheckOk { get; set; } = true;

    public FakePrintAdapter(IEnumerable<PrinterQueue> queues)
    {
        foreach (var q in queues)
        {
            var c = q.CloneShallow();
            Queues.Add(c);
            if (!string.IsNullOrWhiteSpace(c.PortName) && !Ports.ContainsKey(c.PortName))
                Ports[c.PortName] = c.Port.Clone();
            if (c.Connection == ConnectionKind.SharedFromAnotherPc && !string.IsNullOrWhiteSpace(c.SharePath))
                ConnectionTemplates[c.SharePath!] = c.CloneShallow();
            if (c.Connection != ConnectionKind.SharedFromAnotherPc)
            {
                if (!string.IsNullOrWhiteSpace(c.DriverName))
                {
                    RegisteredDrivers.Add(c.DriverName);
                    if (!string.IsNullOrWhiteSpace(c.Driver.OriginalInfName)) DriverInfByName[c.DriverName] = c.Driver.OriginalInfName;
                    else if (!string.IsNullOrWhiteSpace(c.Driver.InfPath)) DriverInfByName[c.DriverName] = Path.GetFileName(c.Driver.InfPath);
                }
                if (!string.IsNullOrWhiteSpace(c.Driver.Name)) RegisteredDrivers.Add(c.Driver.Name);
            }
        }
    }

    public void UnregisterByOriginalInf(string originalInf)
    {
        var names = DriverInfByName.Where(kv => Path.GetFileName(kv.Value).Equals(Path.GetFileName(originalInf), StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList();
        foreach (var n in names) RegisteredDrivers.Remove(n);
    }

    public Task<RawInventory> GetInventoryAsync(CancellationToken ct = default)
    {
        var inv = new RawInventory { ScannerCheckOk = ScannerCheckOk };
        foreach (var q in Queues) inv.Queues.Add(q.CloneShallow());
        inv.Scanners = Scanners.Select(s => s.Clone()).ToList();
        return Task.FromResult(inv);
    }

    public Task<IReadOnlyList<PrintJobInfo>> GetJobsAsync(string queueName, CancellationToken ct = default)
    {
        var q = Find(queueName);
        return Task.FromResult<IReadOnlyList<PrintJobInfo>>(q?.Jobs.Select(j => new PrintJobInfo { Id = j.Id, Document = j.Document, Status = j.Status, SubmittedAt = j.SubmittedAt, Pages = j.Pages }).ToList() ?? new List<PrintJobInfo>());
    }

    public Task<JobClearOutcome> CancelJobsAsync(string queueName, CancellationToken ct = default)
    {
        Calls.Add("cancel-jobs:" + queueName);
        var q = Find(queueName);
        if (ReturnRemainingJobs) return Task.FromResult(JobClearOutcome.Remaining);
        q?.Jobs.Clear();
        return Task.FromResult(JobClearOutcome.Cleared);
    }

    public Task ClearSpoolerAndQuarantineAsync(string quarantineFolder, CancellationToken ct = default)
    {
        Calls.Add("spooler-quarantine:" + quarantineFolder);
        SpoolerQuarantineFolder = quarantineFolder;
        foreach (var q in Queues) q.Jobs.Clear();
        ReturnRemainingJobs = false;
        return Task.CompletedTask;
    }

    public Task RemoveQueueAsync(string queueName, CancellationToken ct = default)
    {
        Calls.Add("remove-queue:" + queueName);
        Queues.RemoveAll(q => q.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase));
        return Task.CompletedTask;
    }

    public Task AddQueueAsync(QueueAddSpec spec, CancellationToken ct = default)
    {
        Calls.Add("add-queue:" + spec.Name + ":" + spec.DriverName + ":" + spec.PortName);
        if (FailAddQueueOnce) { FailAddQueueOnce = false; throw new InvalidOperationException("Simulated add failure."); }
        if (Queues.Any(q => q.Name.Equals(spec.Name, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("A printer with this name already exists.");
        if (!RegisteredDrivers.Contains(spec.DriverName)) throw new InvalidOperationException("Driver " + spec.DriverName + " is not registered.");
        Ports.TryGetValue(spec.PortName, out var port);
        var conn = spec.PortName.StartsWith("\\\\", StringComparison.Ordinal) ? ConnectionKind.SharedFromAnotherPc
            : spec.PortName.StartsWith("USB", StringComparison.OrdinalIgnoreCase) ? ConnectionKind.Usb
            : port?.IpAddress != null ? ConnectionKind.Network : ConnectionKind.Local;
        var q = new PrinterQueue
        {
            Name = spec.Name, PortName = spec.PortName, DriverName = spec.DriverName, Id = AppPaths.PrinterKey(spec.Name),
            Shared = spec.Shared, ShareName = spec.ShareName, Published = spec.Published, Location = spec.Location, Comment = spec.Comment,
            PrintProcessor = spec.PrintProcessor, DataType = spec.DataType, Priority = spec.Priority ?? 1, KeepPrintedJobs = spec.KeepPrintedJobs ?? false,
            StartTime = spec.StartTime, UntilTime = spec.UntilTime, SeparatorFile = spec.SeparatorFile, PermissionSddl = spec.PermissionSddl,
            Connection = conn, IpAddress = port?.IpAddress, SharePath = conn == ConnectionKind.SharedFromAnotherPc ? spec.PortName : null,
            Port = port?.Clone() ?? new PortDetails { Name = spec.PortName },
            Driver = new DriverDetails { Name = spec.DriverName, Manufacturer = "" },
            Config = new PrintConfiguration()
        };
        if (conn == ConnectionKind.SharedFromAnotherPc) q.SharedFrom = (q.SharePath ?? "").TrimStart('\\').Split('\\').FirstOrDefault() ?? "";
        Queues.Add(q);
        return Task.CompletedTask;
    }

    public Task UpdateQueueAsync(QueueUpdateSpec spec, CancellationToken ct = default)
    {
        Calls.Add("update-queue:" + spec.Name);
        var q = Find(spec.Name) ?? throw new InvalidOperationException("The printer was not found.");
        if (ShareConflict && spec.Shared && spec.ShareName == "TakenShare") throw new InvalidOperationException("The share name is already in use.");
        q.Shared = spec.Shared; q.ShareName = spec.ShareName; q.Published = spec.Published; q.Comment = spec.Comment; q.Location = spec.Location;
        q.PrintProcessor = spec.PrintProcessor; q.DataType = spec.DataType; q.Priority = spec.Priority; q.KeepPrintedJobs = spec.KeepPrintedJobs;
        q.StartTime = spec.StartTime; q.UntilTime = spec.UntilTime; q.SeparatorFile = spec.SeparatorFile; q.PermissionSddl = spec.PermissionSddl;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> RestoreConfigurationAsync(string queueName, PrintConfiguration config, CancellationToken ct = default)
    {
        Calls.Add("restore-config:" + queueName);
        var q = Find(queueName) ?? throw new InvalidOperationException("The printer was not found.");
        var unsupported = new List<string>();
        if (UnsupportedConfigField == "Duplex") unsupported.Add("Duplex"); else q.Config.DuplexingMode = config.DuplexingMode;
        if (UnsupportedConfigField == "Paper size") unsupported.Add("Paper size"); else q.Config.PaperSize = config.PaperSize;
        if (UnsupportedConfigField == "Color") unsupported.Add("Color"); else q.Config.Color = config.Color;
        if (UnsupportedConfigField == "Collate") unsupported.Add("Collate"); else q.Config.Collate = config.Collate;
        return Task.FromResult<IReadOnlyList<string>>(unsupported);
    }

    public Task AddTcpPortAsync(PortDetails port, CancellationToken ct = default)
    {
        Calls.Add("add-port:" + port.Name + ":" + port.IpAddress);
        if (Ports.ContainsKey(port.Name)) throw new InvalidOperationException("Another port already uses this name.");
        Ports[port.Name] = port.Clone();
        return Task.CompletedTask;
    }

    public Task RemovePortAsync(string portName, CancellationToken ct = default)
    {
        Calls.Add("remove-port:" + portName);
        Ports.Remove(portName);
        return Task.CompletedTask;
    }

    public Task AddConnectionAsync(string sharePath, CancellationToken ct = default)
    {
        Calls.Add("add-connection:" + sharePath);
        if (!ConnectionTemplates.TryGetValue(sharePath, out var template)) throw new InvalidOperationException("The shared printer was not found.");
        var q = template.CloneShallow();
        q.Id = AppPaths.PrinterKey(q.Name);
        q.Connection = ConnectionKind.SharedFromAnotherPc;
        q.SharePath = sharePath;
        q.PortName = sharePath;
        q.Port.Name = sharePath;
        q.Jobs.Clear();
        q.Config = new PrintConfiguration();
        Queues.RemoveAll(x => x.Name.Equals(q.Name, StringComparison.OrdinalIgnoreCase));
        Queues.Add(q);
        return Task.CompletedTask;
    }

    public Task<bool> QueueExistsAsync(string queueName, CancellationToken ct = default) => Task.FromResult(Queues.Any(q => q.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase)));
    public Task<bool> PortExistsAsync(string portName, CancellationToken ct = default) => Task.FromResult(Ports.ContainsKey(portName));
    public Task<PortDetails?> GetPortDetailsAsync(string portName, CancellationToken ct = default) => Task.FromResult(Ports.TryGetValue(portName, out var p) ? p.Clone() : null);
    public Task<IReadOnlyList<string>> GetQueuesUsingPortAsync(string portName, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>(Queues.Where(q => q.PortName.Equals(portName, StringComparison.OrdinalIgnoreCase)).Select(q => q.Name).ToList());
    public Task<IReadOnlyList<string>> GetQueuesUsingDriverAsync(string driverName, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>(Queues.Where(q => q.DriverName.Equals(driverName, StringComparison.OrdinalIgnoreCase)).Select(q => q.Name).ToList());
    public bool FailRegisterOnce { get; set; }
    public Task RegisterDriverAsync(string modelName, CancellationToken ct = default)
    {
        Calls.Add("register-driver:" + modelName);
        if (FailRegisterOnce) { FailRegisterOnce = false; throw new InvalidOperationException("Simulated driver register failure."); }
        RegisteredDrivers.Add(modelName);
        return Task.CompletedTask;
    }
    public Task<bool> DriverRegisteredAsync(string modelName, CancellationToken ct = default) => Task.FromResult(RegisteredDrivers.Contains(modelName));
    public Task PrintTestPageAsync(string queueName, CancellationToken ct = default)
    {
        Calls.Add("print-test:" + queueName);
        return Task.CompletedTask;
    }

    public bool FailAddIppOnce { get; set; }

    public Task AddIppPrinterAsync(string queueName, string ippUrl, CancellationToken ct = default)
    {
        Calls.Add("add-ipp:" + queueName + ":" + ippUrl);
        if (FailAddIppOnce) { FailAddIppOnce = false; throw new InvalidOperationException("Simulated IPP add failure."); }
        if (Queues.Any(q => q.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("A printer with this name already exists.");
        var host = Uri.TryCreate(ippUrl, UriKind.Absolute, out var uri) ? uri.Host : "";
        var q = new PrinterQueue
        {
            Id = AppPaths.PrinterKey(queueName), Name = queueName, PortName = ippUrl, DriverName = "Microsoft IPP Class Driver",
            Connection = ConnectionKind.Network, IpAddress = host,
            Port = new PortDetails { Name = ippUrl, IpAddress = host, PortNumber = 631, ProtocolNumber = 1, Protocol = "IPP (TCP)", Monitor = "IPP Port" },
            Driver = new DriverDetails
            {
                Name = "Microsoft IPP Class Driver", Manufacturer = "Microsoft", Inbox = true, Generic = true,
                InfPath = @"C:\Windows\System32\DriverStore\FileRepository\prnms012.inf_amd64_test\prnms012.inf", OriginalInfName = "prnms012.inf", Version = "10.0.26100.1"
            },
            Config = new PrintConfiguration()
        };
        Queues.Add(q);
        return Task.CompletedTask;
    }

    private PrinterQueue? Find(string name) => Queues.FirstOrDefault(q => q.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

public sealed class FakePnputil : IPnputilAdapter
{
    public List<PublishedDriver> Published { get; } = new();
    public List<string> Calls { get; } = new();
    public Action<string>? OnDriverDeleted { get; set; }
    public bool FailExports { get; set; }
    public string? FailDeleteContaining { get; set; }

    public Task<IReadOnlyList<PublishedDriver>> EnumDriversAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<PublishedDriver>>(Published.Select(Clone).ToList());

    public Task StageDriverAsync(string infPath, CancellationToken ct = default)
    {
        Calls.Add("stage:" + infPath);
        var original = Path.GetFileName(infPath);
        if (!Published.Any(p => p.OriginalName.Equals(original, StringComparison.OrdinalIgnoreCase)))
            Published.Add(new PublishedDriver { PublishedName = $"oem{Published.Count + 10}.inf", OriginalName = original, Provider = "Vendor", ClassName = "Printer", Version = "1.0" });
        return Task.CompletedTask;
    }

    public Task DeleteDriverAsync(string publishedName, CancellationToken ct = default)
    {
        Calls.Add("delete:" + publishedName);
        var p = Published.FirstOrDefault(x => x.PublishedName.Equals(publishedName, StringComparison.OrdinalIgnoreCase));
        if (p != null && FailDeleteContaining != null && p.OriginalName.Contains(FailDeleteContaining, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Driver package is in use.");
        if (p != null) { Published.Remove(p); OnDriverDeleted?.Invoke(p.OriginalName); }
        return Task.CompletedTask;
    }

    public Task ExportDriverAsync(string publishedName, string targetFolder, CancellationToken ct = default)
    {
        Calls.Add("export:" + publishedName);
        if (FailExports) throw new InvalidOperationException("Export failed.");
        Directory.CreateDirectory(targetFolder);
        var p = Published.FirstOrDefault(x => x.PublishedName.Equals(publishedName, StringComparison.OrdinalIgnoreCase));
        var file = p?.OriginalName ?? "driver.inf";
        File.WriteAllText(Path.Combine(targetFolder, file), "[Version]\r\nSignature=\"$Windows NT$\"\r\nProvider=\"Vendor\"\r\nClass=Printer\r\nDriverVer=05/20/2026,61.360.01.26819\r\n[Manufacturer]\r\n%V%=V,NTamd64\r\n[V.NTamd64]\r\n\"Saved Printer\"=S\r\n[S]\r\n");
        return Task.CompletedTask;
    }

    public void Seed(string publishedName, string originalName) =>
        Published.Add(new PublishedDriver { PublishedName = publishedName, OriginalName = originalName, Provider = "HP", ClassName = "Printer", Version = "1.0" });

    private static PublishedDriver Clone(PublishedDriver p) => new() { PublishedName = p.PublishedName, OriginalName = p.OriginalName, Provider = p.Provider, ClassName = p.ClassName, Version = p.Version };
}

public sealed class FakeSignatureVerifier : ISignatureVerifier
{
    public Func<string, string, SignatureCheckResult>? Handler { get; set; }
    public Task<SignatureCheckResult> VerifyAsync(string infPath, string brandOrMicrosoft, CancellationToken ct = default) =>
        Task.FromResult(Handler?.Invoke(infPath, brandOrMicrosoft) ?? new SignatureCheckResult { Valid = true, HasCatalogFile = true, Subject = "CN=Test Publisher" });
}

public sealed class FakeFetch : IDriverFetchService
{
    public DriverCandidate? Result { get; set; }
    public Exception? Error { get; set; }
    public List<(CatalogEntry Entry, string DeviceModel)> Calls { get; } = new();
    public Task<DriverCandidate> AcquireAsync(CatalogEntry entry, string deviceModel, IProgress<DriverDownloadProgress>? progress = null, CancellationToken ct = default)
    {
        Calls.Add((entry, deviceModel));
        if (Error != null) throw Error;
        progress?.Report(new DriverDownloadProgress { Stage = "Downloading", BytesReceived = 1024, TotalBytes = 2048 });
        progress?.Report(new DriverDownloadProgress { Stage = "Checking", BytesReceived = 2048, TotalBytes = 2048 });
        return Task.FromResult(Result ?? throw new InvalidOperationException("No fetch result was configured."));
    }
}

public sealed class FakeProbe : INetworkProbe
{
    public Func<string, int, bool> Handler { get; set; } = (_, _) => true;
    public bool Internet { get; set; } = true;
    public Task<bool> ProbeTcpAsync(string address, int port, int timeoutMs = 900, CancellationToken ct = default) => Task.FromResult(Handler(address, port));
    public bool IsInternetAvailable() => Internet;
}

public sealed class FakeCatalog : IDriverCatalogService
{
    public Catalog Catalog { get; } = new() { CatalogVersion = "test" };
    public Func<PrinterQueue, CatalogEntry?>? MatchHandler { get; set; }
    public Func<PrinterQueue, DriverCandidate?>? ResolveHandler { get; set; }
    public Func<string, string, string, CatalogEntry?>? MatchDeviceHandler { get; set; }
    public Func<string, string, string, DriverCandidate?>? ResolveDeviceHandler { get; set; }
    public Task<Catalog> LoadAsync(CancellationToken ct = default) => Task.FromResult(Catalog);
    public Task<CatalogUpdateResult> UpdateAsync(CancellationToken ct = default) => Task.FromResult(new CatalogUpdateResult { Updated = true });
    public CatalogEntry? Match(PrinterQueue queue) => MatchHandler?.Invoke(queue);
    public DriverCandidate? Resolve(PrinterQueue queue) => ResolveHandler?.Invoke(queue);
    public CatalogEntry? MatchDevice(string brand, string modelText, string deviceName) => MatchDeviceHandler?.Invoke(brand, modelText, deviceName);
    public DriverCandidate? ResolveDevice(string brand, string modelText, string deviceName) => ResolveDeviceHandler?.Invoke(brand, modelText, deviceName);
}

public sealed class NullLog : ILogService
{
    public string LogDirectory => "";
    public void Info(string message) { }
    public void Error(string message, Exception? ex = null) { }
}
