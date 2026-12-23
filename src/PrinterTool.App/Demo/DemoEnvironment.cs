using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using PrinterTool.Core;
using PrinterTool.Core.Models;
using PrinterTool.Core.Services;

namespace PrinterTool.App.Demo;

internal sealed record DemoCatalogSpec(
    string QueueName,
    string EntryId,
    string Brand,
    string DisplayName,
    string Version,
    string DriverDate,
    string Origin,
    string InfName,
    string ModelName,
    bool NeedsDownload,
    long SizeBytes,
    string InstalledPath)
{
    public string Updated => "2026-12-14";
    public string SizeLabel => SizeBytes > 0 ? $"{SizeBytes / (1024.0 * 1024.0):0.0} MB" : "";
}

/// <summary>
/// In-memory printer backend used only by the --demo mode. It implements the same Core interfaces as
/// the real adapters, so the demo runs through the real inventory, plan, fix and rollback services.
/// Nothing here touches real printers, the driver store, or ProgramData.
/// </summary>
public sealed class DemoEnvironment
{
    public string Root { get; }
    public DemoPrintAdapter Adapter { get; }
    public DemoPnputilAdapter Pnputil { get; }
    public DemoNetworkProbe Probe { get; }
    public DemoCatalogService Catalog { get; }
    public DemoFetchService Fetch { get; }
    public ISnapshotService Snapshots { get; }

    public DemoEnvironment(ILogService log)
    {
        Root = Path.Combine(Path.GetTempPath(), "PrinterToolDemo", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Root);
        Adapter = new DemoPrintAdapter(Root, DemoData.InitialQueues());
        Adapter.Scanners = DemoData.InitialScanners();
        Pnputil = new DemoPnputilAdapter(Adapter, Root);
        Adapter.AttachPnputil(Pnputil);
        Probe = new DemoNetworkProbe();
        Catalog = new DemoCatalogService(Adapter);
        Fetch = new DemoFetchService(Adapter, Catalog);
        Snapshots = new SnapshotService(Pnputil, log, Path.Combine(Root, "snapshots"), restrictAcl: false);
    }

    public void Cleanup()
    {
        try { if (Directory.Exists(Root)) Directory.Delete(Root, true); } catch { }
    }
}

internal static class DemoData
{
    public static readonly IReadOnlyList<DemoCatalogSpec> CatalogSpecs = new List<DemoCatalogSpec>
    {
        new("Office Canon iR-ADV", "demo-canon-pcl6", "Canon", "Canon Generic Plus PCL6", "3.50", "2 December 2026", "saved", "CNP60MA64.INF", "Canon Generic Plus PCL6", false, 0,
            @"C:\Windows\System32\DriverStore\FileRepository\cnp60ma64.inf_amd64_8c31\CNP60MA64.INF"),
        new("Back Office Kyocera TASKalfa", "demo-kyocera-kx-3554", "Kyocera", "Kyocera KX Driver", "8.7.0917", "17 September 2026", "saved", "OEMSETUP.INF", "TASKalfa 3554ci KX", false, 0,
            @"C:\Windows\System32\DriverStore\FileRepository\oemsetup.inf_amd64_6a2b\OEMSETUP.INF"),
        new("Upstairs Canon imageRUNNER", "demo-canon-ufr2", "Canon", "Canon Generic Plus UFR II", "3.50", "2 December 2026", "saved", "CNLB0MA64.INF", "Canon Generic Plus UFR II", false, 0,
            @"C:\Windows\System32\DriverStore\FileRepository\cnlb0ma64.inf_amd64_9a10\CNLB0MA64.INF"),
        new("Accounts HP LaserJet", "demo-hp-upd-pcl6", "HP", "HP Universal Print Driver PCL 6", "8.2.0.26819", "26 September 2026", "online", "HPcu265.INF", "HP Universal Printing PCL 6", true, 21164147,
            @"C:\Windows\System32\DriverStore\FileRepository\hpcu265.inf_amd64_8dd2\HPcu265.INF"),
        new("Store Room HP LaserJet", "demo-hp-upd-pcl6", "HP", "HP Universal Print Driver PCL 6", "8.2.0.26819", "26 September 2026", "saved", "HPcu265.INF", "HP Universal Print Driver PCL 6", false, 0,
            @"C:\Windows\System32\DriverStore\FileRepository\hpcu265.inf_amd64_8dd2\HPcu265.INF"),
        new("Front Desk HP LaserJet", "demo-hp-upd-pcl6", "HP", "HP Universal Print Driver PCL 6", "8.2.0.26819", "26 September 2026", "saved", "HPcu265.INF", "HP Universal Print Driver PCL 6", false, 0,
            @"C:\Windows\System32\DriverStore\FileRepository\hpcu265.inf_amd64_8dd2\HPcu265.INF"),
        new("Studio Kyocera ECOSYS", "demo-kyocera-kx-ecosys", "Kyocera", "Kyocera KX Driver", "8.7.0917", "17 September 2026", "saved", "OEMSETUP.INF", "ECOSYS M3860idn KX", false, 0,
            @"C:\Windows\System32\DriverStore\FileRepository\oemsetup.inf_amd64_6a2b\OEMSETUP.INF"),
        new("Reception Brother HL-L2370DW", "brother-universal-pcl-win-x64", "Brother", "Brother Universal Printer Driver for PCL", "1.10.1.0", "8 March 2022", "online", "BRUPCB0A.INF", "Brother Mono Universal Printer (PCL)", true, 12202928,
            @"C:\Windows\System32\DriverStore\FileRepository\brupcb0a.inf_amd64_5c2e\BRUPCB0A.INF")
    };

    public static DemoCatalogSpec? SpecForQueue(string queueName) =>
        CatalogSpecs.FirstOrDefault(s => s.QueueName.Equals(queueName, StringComparison.OrdinalIgnoreCase));

    public static DemoCatalogSpec? SpecForModel(string modelName) =>
        CatalogSpecs.FirstOrDefault(s => s.ModelName.Equals(modelName, StringComparison.OrdinalIgnoreCase));

    public static DateTime? ParseDate(string text) =>
        DateTime.TryParseExact(text, "d MMMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : null;

    public static List<ScanDeviceInfo> InitialScanners() => new()
    {
        new() { Name = "HP LaserJet Pro MFP M428f/M429f", Status = "OK" },
        new() { Name = "Canon imageRUNNER ADVANCE C5235", Status = "OK" },
        new() { Name = "KYOCERA ECOSYS M3860idn", Status = "OK" }
    };

    public static List<PrinterQueue> InitialQueues()
    {
        var now = DateTime.Now;
        var list = new List<PrinterQueue>();

        list.Add(NetworkQueue("Office Canon iR-ADV", "IP_192.168.1.40", "192.168.1.40", 9100, "Canon", "imageRUNNER ADVANCE C5235",
            "Canon Generic Plus PCL6", "2.90", "12 April 2016", @"C:\Windows\System32\DriverStore\FileRepository\cnp60ma64.inf_amd64_2f8a\CNP60MA64.INF",
            false, false, "TwoSidedLongEdge", "A4", true, "Third floor, east wing", "Main office copier"));

        var back = NetworkQueue("Back Office Kyocera TASKalfa", "IP_192.168.1.43", "192.168.1.43", 9100, "Kyocera", "TASKalfa 3554ci",
            "Microsoft IPP Class Driver", "10.0.26100.1", "8 October 2024", @"C:\Windows\System32\DriverStore\FileRepository\prnms012.inf_amd64_b58f\prnms012.inf",
            false, false, "TwoSidedLongEdge", "A4", true, "Second floor, back office", "Back office copier");
        back.Driver.Generic = true;
        list.Add(back);

        var upstairs = new PrinterQueue
        {
            Id = AppPaths.PrinterKey("Upstairs Canon imageRUNNER"), Name = "Upstairs Canon imageRUNNER",
            PortName = "WSD-4c8e7b2a-1f90-4a03-9d6e-77b3f0c2a111", DriverName = "Canon Generic Plus UFR II",
            Connection = ConnectionKind.Network, Wsd = true, Brand = "Canon", Model = "imageRUNNER 2630i",
            ModelEvidence = "driver and queue name",
            Port = new PortDetails { Name = "WSD-4c8e7b2a-1f90-4a03-9d6e-77b3f0c2a111", Protocol = "Windows network discovery (WSD)", Wsd = true, Monitor = "WSD Port", ProtocolNumber = 0, SnmpEnabled = false },
            Driver = Driver("Canon Generic Plus UFR II", "3.31", "12 March 2024", @"C:\Windows\System32\DriverStore\FileRepository\cnlb0ma64.inf_amd64_41d7\CNLB0MA64.INF", "Canon"),
            Config = Config("TwoSidedLongEdge", "A4", true),
            Location = "Second floor, reception", Comment = "Upstairs copier",
            Jobs = new List<PrintJobInfo>()
        };
        list.Add(upstairs);

        list.Add(NetworkQueue("Repair Room Xerox VersaLink", "IP_192.168.1.48", "192.168.1.48", 9100, "Xerox", "Xerox VersaLink C405",
            "Xerox Global Print Driver PCL6", "5.0", "19 May 2020", @"C:\Windows\System32\DriverStore\FileRepository\xrxgpd.inf_amd64_7b2c\xrxgpd.inf",
            false, false, "TwoSidedLongEdge", "A4", true, "First floor, IT repair bench", "Repair bench printer"));

        list.Add(NetworkQueue("Reception Brother HL-L2370DW", "IP_192.168.1.49", "192.168.1.49", 9100, "Brother", "HL-L2370DW",
            "Brother HL-L2370DW series", "1.10.0.0", "12 January 2022", @"C:\Windows\System32\DriverStore\FileRepository\brupcb0a.inf_amd64_5c2e\BRUPCB0A.INF",
            false, false, "TwoSidedLongEdge", "A4", false, "First floor, reception", "Reception Brother printer"));

        var accounts = NetworkQueue("Accounts HP LaserJet", "IP_192.168.1.41", "192.168.1.41", 9100, "HP", "HP LaserJet Enterprise M507dn",
            "HP Universal Print Driver PCL 6", "8.1.0.25560", "14 January 2026", @"C:\Windows\System32\DriverStore\FileRepository\hpcu265.inf_amd64_5f11\HPcu265.INF",
            false, false, "TwoSidedLongEdge", "A4", false, "Second floor, accounts", "Accounts LaserJet");
        accounts.Jobs.Add(new PrintJobInfo { Id = 42, Document = "March invoices.pdf", Status = "Error – printing", SubmittedAt = now.AddMinutes(-14), Pages = 12 });
        list.Add(accounts);

        var store = NetworkQueue("Store Room HP LaserJet", "IP_192.168.1.45", "192.168.1.45", 9100, "HP", "HP LaserJet Pro M404dn",
            "HP Universal Print Driver PCL 6", "8.1.0.25560", "14 January 2026", @"C:\Windows\System32\DriverStore\FileRepository\hpcu265.inf_amd64_5f11\HPcu265.INF",
            false, false, "TwoSidedLongEdge", "A4", false, "Ground floor, store room", "Store room LaserJet");
        store.Offline = true;
        list.Add(store);

        var front = NetworkQueue("Front Desk HP LaserJet", "IP_192.168.1.42", "192.168.1.42", 9100, "HP", "HP LaserJet Pro M428fdw",
            "HP Universal Print Driver PCL 6", "8.2.0.26819", "26 September 2026", @"C:\Windows\System32\DriverStore\FileRepository\hpcu265.inf_amd64_8dd2\HPcu265.INF",
            true, false, "TwoSidedLongEdge", "A4", false, "First floor, front desk", "Reception LaserJet");
        front.ShareName = "FrontDesk-HP";
        list.Add(front);

        list.Add(new PrinterQueue
        {
            Id = AppPaths.PrinterKey("Print Room HP Color LaserJet"), Name = "Print Room HP Color LaserJet",
            PortName = @"\\PRINTSRV01\HP-Color", DriverName = "HP Universal Print Driver PCL 6",
            Connection = ConnectionKind.SharedFromAnotherPc, SharePath = @"\\PRINTSRV01\HP-Color", SharedFrom = "PRINTSRV01",
            Brand = "HP", Model = "HP Color LaserJet Enterprise M554", ModelEvidence = "driver and queue name",
            Port = new PortDetails { Name = @"\\PRINTSRV01\HP-Color", Protocol = "Shared printer", Monitor = "Shared printer", ProtocolNumber = 0, SnmpEnabled = false },
            Driver = Driver("HP Universal Print Driver PCL 6", "8.2.0.26778", "26 September 2026", "Provided by PRINTSRV01", "HP"),
            Config = Config("TwoSidedLongEdge", "A4", true),
            Location = "Second floor, print room", Comment = "Colour printer from PRINTSRV01"
        });

        list.Add(NetworkQueue("Studio Kyocera ECOSYS", "USB002", null, null, "Kyocera", "ECOSYS M3860idn",
            "Kyocera KX Driver", "8.5.2405", "5 December 2024", @"C:\Windows\System32\DriverStore\FileRepository\oemsetup.inf_amd64_1c04\OEMSETUP.INF",
            false, false, "OneSided", "A4", true, "Studio, design bench", "Studio printer", usb: true));

        return list;
    }

    private static PrintConfiguration Config(string duplex, string paper, bool color) => new()
    {
        DuplexingMode = duplex, PaperSize = paper, Color = color, Collate = true
    };

    private static DriverDetails Driver(string name, string version, string date, string path, string brand)
    {
        var isPath = path.Contains('\\') && path.Contains(':');
        return new DriverDetails
        {
            Name = name, Version = version, DriverDateText = date, DriverDate = ParseDate(date),
            InfPath = path, OriginalInfName = isPath ? Path.GetFileName(path) : "", Manufacturer = brand
        };
    }

    private static PrinterQueue NetworkQueue(string name, string portName, string? ip, int? portNumber, string brand, string model,
        string driverName, string version, string date, string driverPath, bool shared, bool offline, string duplex, string paper, bool color,
        string location, string comment, bool usb = false)
    {
        var port = new PortDetails
        {
            Name = portName, IpAddress = ip, PortNumber = portNumber,
            Protocol = usb ? "USB" : "Raw (TCP)", Monitor = usb ? "USB Monitor" : "TCPMON",
            ProtocolNumber = usb ? 0 : 1, SnmpEnabled = !usb, Wsd = false
        };
        return new PrinterQueue
        {
            Id = AppPaths.PrinterKey(name), Name = name, PortName = portName, DriverName = driverName,
            Shared = shared, ShareName = shared && name.StartsWith("Front Desk") ? "FrontDesk-HP" : "",
            Location = location, Comment = comment, Connection = usb ? ConnectionKind.Usb : ConnectionKind.Network,
            IpAddress = ip, Offline = offline, Brand = brand, Model = model, ModelEvidence = "driver and queue name",
            Port = port, Driver = Driver(driverName, version, date, driverPath, brand),
            Config = Config(duplex, paper, color), Jobs = new List<PrintJobInfo>()
        };
    }
}

public sealed class DemoPrintAdapter : IPrintManagementAdapter
{
    private readonly string _root;
    private readonly List<PrinterQueue> _queues;
    private readonly Dictionary<string, PortDetails> _ports = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PrinterQueue> _removedTemplates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _driverInfByModel = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Version, string Date, string InfPath)> _driverInfo = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PublishedDriver> _seedDrivers = new();
    private DemoPnputilAdapter? _pnputil;

    public string? FailNextOperation { get; set; }
    public List<ScanDeviceInfo> Scanners { get; set; } = new();

    public DemoPrintAdapter(string root, List<PrinterQueue> queues)
    {
        _root = root;
        Directory.CreateDirectory(Path.Combine(root, "infs"));
        _queues = queues;
        SeedState();
    }

    private void SeedState()
    {
        _ports.Clear(); _removedTemplates.Clear(); _driverInfByModel.Clear(); _driverInfo.Clear(); _seedDrivers.Clear(); _registeredModels.Clear();
        var publishedIndex = 1;
        var addedPublished = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in _queues)
        {
            q.Id = AppPaths.PrinterKey(q.Name);
            _ports[q.PortName] = q.Port.Clone();
            if (q.Connection != ConnectionKind.SharedFromAnotherPc && !string.IsNullOrWhiteSpace(q.DriverName))
            {
                _driverInfByModel[q.DriverName] = q.Driver.OriginalInfName;
                _driverInfo[q.DriverName] = (q.Driver.Version, q.Driver.DisplayDate, q.Driver.InfPath);
                if (!string.IsNullOrWhiteSpace(q.Driver.OriginalInfName) && addedPublished.Add(q.Driver.OriginalInfName))
                {
                    _seedDrivers.Add(new PublishedDriver
                    {
                        PublishedName = $"oem{publishedIndex++:00}.inf",
                        OriginalName = q.Driver.OriginalInfName,
                        Provider = q.Driver.Manufacturer,
                        ClassName = "Printer",
                        Version = q.Driver.Version
                    });
                }
            }
        }
    }

    public void AttachPnputil(DemoPnputilAdapter pnputil)
    {
        _pnputil = pnputil;
        _pnputil.ResetDrivers(_seedDrivers);
    }

    public IReadOnlyList<PublishedDriver> SeedDrivers => _seedDrivers;

    public string EnsureDummyInf(string infName, string modelName)
    {
        var safe = string.IsNullOrWhiteSpace(infName) ? "driver.inf" : Path.GetFileName(infName);
        var path = Path.Combine(_root, "infs", safe);
        if (!File.Exists(path))
        {
            File.WriteAllText(path,
                "[Version]\r\nSignature=\"$Windows NT$\"\r\nProvider=\"Demo\"\r\n\r\n[Manufacturer]\r\n%Demo%=\r\n\r\n[Demo]\r\n\"" + modelName + "\"=INSTALL\r\n");
        }
        return path;
    }

    private static PrinterQueue DeepClone(PrinterQueue q)
    {
        var json = JsonSerializer.Serialize(q, Json.Options);
        return JsonSerializer.Deserialize<PrinterQueue>(json, Json.Options)!;
    }

    private async Task GuardAsync(string? operation, int delayMs, CancellationToken ct)
    {
        if (delayMs > 0) await Task.Delay(delayMs, ct).ConfigureAwait(false);
        if (operation != null && string.Equals(FailNextOperation, operation, StringComparison.OrdinalIgnoreCase))
        {
            FailNextOperation = null;
            await Task.Delay(220, ct).ConfigureAwait(false);
            throw new InvalidOperationException("Simulated failure for the demo.");
        }
    }

    public async Task<RawInventory> GetInventoryAsync(CancellationToken ct = default)
    {
        await Task.Delay(60, ct).ConfigureAwait(false);
        return new RawInventory
        {
            Queues = _queues.Select(DeepClone).ToList(),
            Scanners = Scanners.Select(s => s.Clone()).ToList(),
            ScannerCheckOk = true
        };
    }

    public async Task<IReadOnlyList<PrintJobInfo>> GetJobsAsync(string queueName, CancellationToken ct = default)
    {
        await Task.Delay(30, ct).ConfigureAwait(false);
        var q = _queues.FirstOrDefault(x => x.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase));
        return q?.Jobs.Select(j => new PrintJobInfo { Id = j.Id, Document = j.Document, Status = j.Status, SubmittedAt = j.SubmittedAt, Pages = j.Pages }).ToList() ?? new List<PrintJobInfo>();
    }

    public async Task<JobClearOutcome> CancelJobsAsync(string queueName, CancellationToken ct = default)
    {
        await GuardAsync(null, 260, ct).ConfigureAwait(false);
        var q = _queues.FirstOrDefault(x => x.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase));
        q?.Jobs.Clear();
        return JobClearOutcome.Cleared;
    }

    public async Task ClearSpoolerAndQuarantineAsync(string quarantineFolder, CancellationToken ct = default)
    {
        await GuardAsync(null, 300, ct).ConfigureAwait(false);
        foreach (var q in _queues) q.Jobs.Clear();
    }

    public async Task RemoveQueueAsync(string queueName, CancellationToken ct = default)
    {
        await GuardAsync("remove-queue", 450, ct).ConfigureAwait(false);
        var q = _queues.FirstOrDefault(x => x.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase));
        if (q == null) return;
        _removedTemplates[q.Name] = DeepClone(q);
        _queues.Remove(q);
    }

    public async Task AddQueueAsync(QueueAddSpec spec, CancellationToken ct = default)
    {
        await GuardAsync("add-queue", 450, ct).ConfigureAwait(false);
        var template = _removedTemplates.TryGetValue(spec.Name, out var t) ? t : null;
        _ports.TryGetValue(spec.PortName, out var port);
        var q = template != null ? DeepClone(template) : new PrinterQueue { Name = spec.Name, Config = new PrintConfiguration { DuplexingMode = "OneSided", PaperSize = "A4", Color = true, Collate = true } };
        q.Name = spec.Name;
        q.Id = AppPaths.PrinterKey(spec.Name);
        q.PortName = spec.PortName;
        q.DriverName = spec.DriverName;
        q.ConnectionNameFields(spec);
        q.Port = port?.Clone() ?? new PortDetails { Name = spec.PortName };
        if (q.Port.Monitor.Contains("USB", StringComparison.OrdinalIgnoreCase) || q.PortName.StartsWith("USB", StringComparison.OrdinalIgnoreCase))
        {
            q.Connection = ConnectionKind.Usb; q.IpAddress = null; q.SharePath = null; q.Wsd = false;
        }
        else if (q.Port.Wsd || q.PortName.StartsWith("WSD-", StringComparison.OrdinalIgnoreCase))
        {
            q.Connection = ConnectionKind.Network; q.Wsd = true; q.IpAddress = null; q.SharePath = null;
        }
        else if (!string.IsNullOrWhiteSpace(q.Port.IpAddress))
        {
            q.Connection = ConnectionKind.Network; q.IpAddress = q.Port.IpAddress; q.SharePath = null; q.Wsd = false;
        }
        else
        {
            q.Connection = ConnectionKind.Local; q.IpAddress = null; q.SharePath = null; q.Wsd = false;
        }

        var registeredDifferent = _registeredModels.Contains(spec.DriverName) && _driverInfo.TryGetValue(spec.DriverName, out var regInfo)
            && !string.IsNullOrWhiteSpace(regInfo.Version) && !string.Equals(regInfo.Version, template?.Driver.Version, StringComparison.OrdinalIgnoreCase);
        if (template != null && template.DriverName.Equals(spec.DriverName, StringComparison.OrdinalIgnoreCase) && !registeredDifferent)
        {
            q.Driver = template.Driver.Clone();
        }
        else
        {
            var info = _driverInfo.TryGetValue(spec.DriverName, out var di) ? di : (Version: "", Date: "", InfPath: "");
            var specInfo = DemoData.SpecForModel(spec.DriverName);
            var infName = _driverInfByModel.TryGetValue(spec.DriverName, out var mapped) ? mapped : (specInfo != null ? specInfo.InfName : Path.GetFileName(info.InfPath));
            q.Driver = new DriverDetails
            {
                Name = spec.DriverName,
                Version = !string.IsNullOrWhiteSpace(info.Version) ? info.Version : (specInfo?.Version ?? ""),
                DriverDateText = !string.IsNullOrWhiteSpace(info.Date) ? info.Date : (specInfo?.DriverDate ?? ""),
                DriverDate = DemoData.ParseDate(!string.IsNullOrWhiteSpace(info.Date) ? info.Date : (specInfo?.DriverDate ?? "")),
                InfPath = !string.IsNullOrWhiteSpace(info.InfPath) ? info.InfPath : (specInfo?.InstalledPath ?? EnsureDummyInf(infName, spec.DriverName)),
                OriginalInfName = infName,
                Manufacturer = specInfo?.Brand ?? template?.Driver.Manufacturer ?? q.Brand,
                Inbox = false, Generic = false, Old = false
            };
        }
        q.Jobs = new List<PrintJobInfo>();
        q.Offline = false; q.Removed = false;
        q.Wsd = q.Connection == ConnectionKind.Network && (q.Port.Wsd || q.PortName.StartsWith("WSD-", StringComparison.OrdinalIgnoreCase));
        _queues.RemoveAll(x => x.Name.Equals(q.Name, StringComparison.OrdinalIgnoreCase));
        _queues.Add(q);
    }

    public async Task AddConnectionAsync(string sharePath, CancellationToken ct = default)
    {
        await GuardAsync("add-connection", 420, ct).ConfigureAwait(false);
        var template = _removedTemplates.Values.LastOrDefault(t => t.Connection == ConnectionKind.SharedFromAnotherPc &&
            (string.Equals(t.SharePath, sharePath, StringComparison.OrdinalIgnoreCase) || string.Equals(t.PortName, sharePath, StringComparison.OrdinalIgnoreCase)));
        var name = template?.Name ?? sharePath.TrimStart('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "Shared printer";
        var q = template != null ? DeepClone(template) : new PrinterQueue
        {
            Name = name, DriverName = "HP Universal Print Driver PCL 6",
            Driver = new DriverDetails { Name = "HP Universal Print Driver PCL 6", Version = "8.2.0.26778", DriverDateText = "26 September 2026", DriverDate = DemoData.ParseDate("26 September 2026") },
            Config = new PrintConfiguration { DuplexingMode = "OneSided", PaperSize = "A4", Color = true, Collate = true }
        };
        q.Name = name;
        q.Id = AppPaths.PrinterKey(name);
        q.Connection = ConnectionKind.SharedFromAnotherPc;
        q.SharePath = sharePath; q.PortName = sharePath;
        q.SharedFrom = sharePath.TrimStart('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        q.IpAddress = null; q.Wsd = false; q.Offline = false; q.Removed = false;
        q.Port = new PortDetails { Name = sharePath, Protocol = "Shared printer", Monitor = "Shared printer", ProtocolNumber = 0, SnmpEnabled = false };
        q.Jobs = new List<PrintJobInfo>();
        _queues.RemoveAll(x => x.Name.Equals(q.Name, StringComparison.OrdinalIgnoreCase));
        _queues.Add(q);
    }

    public async Task UpdateQueueAsync(QueueUpdateSpec spec, CancellationToken ct = default)
    {
        await GuardAsync(null, 140, ct).ConfigureAwait(false);
        var q = _queues.FirstOrDefault(x => x.Name.Equals(spec.Name, StringComparison.OrdinalIgnoreCase));
        if (q == null) return;
        q.Shared = spec.Shared; q.ShareName = spec.ShareName; q.Published = spec.Published;
        q.Comment = spec.Comment; q.Location = spec.Location; q.PrintProcessor = spec.PrintProcessor;
        q.DataType = spec.DataType; q.Priority = spec.Priority; q.KeepPrintedJobs = spec.KeepPrintedJobs;
        q.StartTime = spec.StartTime; q.UntilTime = spec.UntilTime; q.SeparatorFile = spec.SeparatorFile;
        q.PermissionSddl = spec.PermissionSddl;
    }

    public async Task<IReadOnlyList<string>> RestoreConfigurationAsync(string queueName, PrintConfiguration config, CancellationToken ct = default)
    {
        await GuardAsync(null, 230, ct).ConfigureAwait(false);
        var q = _queues.FirstOrDefault(x => x.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase));
        if (q != null) q.Config = config.Clone();
        return Array.Empty<string>();
    }

    public async Task AddTcpPortAsync(PortDetails port, CancellationToken ct = default)
    {
        await GuardAsync(null, 170, ct).ConfigureAwait(false);
        _ports[port.Name] = port.Clone();
    }

    public async Task RemovePortAsync(string portName, CancellationToken ct = default)
    {
        await GuardAsync(null, 170, ct).ConfigureAwait(false);
        _ports.Remove(portName);
    }

    public async Task<bool> QueueExistsAsync(string queueName, CancellationToken ct = default)
    {
        await Task.Delay(25, ct).ConfigureAwait(false);
        return _queues.Any(x => x.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<bool> PortExistsAsync(string portName, CancellationToken ct = default)
    {
        await Task.Delay(25, ct).ConfigureAwait(false);
        return _ports.ContainsKey(portName);
    }

    public async Task<PortDetails?> GetPortDetailsAsync(string portName, CancellationToken ct = default)
    {
        await Task.Delay(25, ct).ConfigureAwait(false);
        return _ports.TryGetValue(portName, out var p) ? p.Clone() : null;
    }

    public async Task<IReadOnlyList<string>> GetQueuesUsingPortAsync(string portName, CancellationToken ct = default)
    {
        await Task.Delay(25, ct).ConfigureAwait(false);
        return _queues.Where(q => q.PortName.Equals(portName, StringComparison.OrdinalIgnoreCase)).Select(q => q.Name).ToList();
    }

    public async Task<IReadOnlyList<string>> GetQueuesUsingDriverAsync(string driverName, CancellationToken ct = default)
    {
        await Task.Delay(25, ct).ConfigureAwait(false);
        return _queues.Where(q => q.DriverName.Equals(driverName, StringComparison.OrdinalIgnoreCase)).Select(q => q.Name).ToList();
    }

    public async Task RegisterDriverAsync(string modelName, CancellationToken ct = default)
    {
        await GuardAsync("register-driver", 380, ct).ConfigureAwait(false);
        var spec = DemoData.SpecForModel(modelName);
        _driverInfo[modelName] = spec != null
            ? (spec.Version, spec.DriverDate, spec.InstalledPath)
            : (_driverInfo.TryGetValue(modelName, out var old) ? old : ("1.0", "", EnsureDummyInf("driver.inf", modelName)));
        _driverInfByModel[modelName] = spec?.InfName ?? (_driverInfByModel.TryGetValue(modelName, out var inf) ? inf : "driver.inf");
        if (_registeredModels.Add(modelName))
        {
            var pnputil = _pnputil;
            pnputil?.RegisterDriver(modelName, _driverInfByModel[modelName], _driverInfo[modelName].Version, spec?.Brand ?? "");
        }
    }

    private readonly HashSet<string> _registeredModels = new(StringComparer.OrdinalIgnoreCase);

    public async Task<bool> DriverRegisteredAsync(string modelName, CancellationToken ct = default)
    {
        await Task.Delay(25, ct).ConfigureAwait(false);
        return _registeredModels.Contains(modelName);
    }

    public async Task PrintTestPageAsync(string queueName, CancellationToken ct = default)
    {
        await Task.Delay(280, ct).ConfigureAwait(false);
    }

    public async Task AddIppPrinterAsync(string queueName, string ippUrl, CancellationToken ct = default)
    {
        await GuardAsync("add-ipp", 650, ct).ConfigureAwait(false);
        if (_queues.Any(x => x.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("A printer named " + queueName + " already exists.");
        var host = Uri.TryCreate(ippUrl, UriKind.Absolute, out var uri) ? uri.Host : "";
        var info = DemoIpp.Find(host);
        var q = new PrinterQueue
        {
            Name = queueName, Id = AppPaths.PrinterKey(queueName), PortName = ippUrl, DriverName = "Microsoft IPP Class Driver",
            Connection = ConnectionKind.Network, IpAddress = host, Wsd = false, Offline = false, Removed = false,
            Brand = info?.Brand ?? "Other", Model = info?.Model ?? queueName, ModelEvidence = info != null ? "IPP" : "network scan",
            Port = new PortDetails
            {
                Name = ippUrl, IpAddress = host, PortNumber = 631, ProtocolNumber = 1, Protocol = "IPP (TCP)", Monitor = "IPP Port",
                SnmpEnabled = false, SnmpCommunity = "public"
            },
            Driver = new DriverDetails
            {
                Name = "Microsoft IPP Class Driver", Manufacturer = "Microsoft", Version = "10.0.26100.1", DriverDateText = "8 October 2024",
                DriverDate = DemoData.ParseDate("8 October 2024"),
                InfPath = @"C:\Windows\System32\DriverStore\FileRepository\prnms012.inf_amd64_b58f\prnms012.inf",
                OriginalInfName = "prnms012.inf", Inbox = true, Generic = true
            },
            Config = new PrintConfiguration { DuplexingMode = "OneSided", PaperSize = "A4", Color = true, Collate = true },
            Jobs = new List<PrintJobInfo>()
        };
        _queues.Add(q);
    }

    public void UnregisterByOriginalInf(string originalInfName)
    {
        if (string.IsNullOrWhiteSpace(originalInfName)) return;
        var models = _driverInfByModel.Where(kv => kv.Value.Equals(originalInfName, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList();
        foreach (var model in models) _registeredModels.Remove(model);
    }

    public void Reset(List<PrinterQueue> queues)
    {
        _queues.Clear(); _queues.AddRange(queues);
        FailNextOperation = null;
        SeedState();
        _pnputil?.ResetDrivers(_seedDrivers);
    }
}

internal static class QueueSpecExtensions
{
    public static void ConnectionNameFields(this PrinterQueue q, QueueAddSpec spec)
    {
        if (spec.Shared) { q.Shared = true; q.ShareName = string.IsNullOrWhiteSpace(spec.ShareName) ? q.ShareName : spec.ShareName; }
        if (!string.IsNullOrEmpty(spec.Comment)) q.Comment = spec.Comment;
        if (!string.IsNullOrEmpty(spec.Location)) q.Location = spec.Location;
        if (!string.IsNullOrEmpty(spec.PrintProcessor)) q.PrintProcessor = spec.PrintProcessor;
        if (!string.IsNullOrEmpty(spec.DataType)) q.DataType = spec.DataType;
        if (spec.Priority.HasValue) q.Priority = spec.Priority.Value;
        if (spec.KeepPrintedJobs.HasValue) q.KeepPrintedJobs = spec.KeepPrintedJobs.Value;
        if (!string.IsNullOrEmpty(spec.StartTime)) q.StartTime = spec.StartTime;
        if (!string.IsNullOrEmpty(spec.UntilTime)) q.UntilTime = spec.UntilTime;
        if (!string.IsNullOrEmpty(spec.SeparatorFile)) q.SeparatorFile = spec.SeparatorFile;
        if (!string.IsNullOrEmpty(spec.PermissionSddl)) q.PermissionSddl = spec.PermissionSddl;
    }
}

public sealed class DemoPnputilAdapter : IPnputilAdapter
{
    private readonly DemoPrintAdapter _adapter;
    private readonly string _root;
    private readonly List<PublishedDriver> _drivers = new();
    private int _nextIndex = 50;

    public DemoPnputilAdapter(DemoPrintAdapter adapter, string root)
    {
        _adapter = adapter; _root = root;
    }

    public void ResetDrivers(IEnumerable<PublishedDriver> drivers)
    {
        _drivers.Clear();
        _drivers.AddRange(drivers.Select(d => new PublishedDriver { PublishedName = d.PublishedName, OriginalName = d.OriginalName, Provider = d.Provider, ClassName = d.ClassName, Version = d.Version }));
        _nextIndex = 50;
    }

    public void RegisterDriver(string modelName, string infName, string version, string provider)
    {
        if (string.IsNullOrWhiteSpace(infName)) return;
        if (_drivers.Any(d => d.OriginalName.Equals(infName, StringComparison.OrdinalIgnoreCase))) return;
        _drivers.Add(new PublishedDriver { PublishedName = $"oem{_nextIndex++:00}.inf", OriginalName = infName, Provider = string.IsNullOrWhiteSpace(provider) ? "Demo" : provider, ClassName = "Printer", Version = version });
    }

    public async Task<IReadOnlyList<PublishedDriver>> EnumDriversAsync(CancellationToken ct = default)
    {
        await Task.Delay(50, ct).ConfigureAwait(false);
        return _drivers.Select(d => new PublishedDriver { PublishedName = d.PublishedName, OriginalName = d.OriginalName, Provider = d.Provider, ClassName = d.ClassName, Version = d.Version }).ToList();
    }

    public async Task StageDriverAsync(string infPath, CancellationToken ct = default)
    {
        await Task.Delay(150, ct).ConfigureAwait(false);
        if (!File.Exists(infPath)) throw new FileNotFoundException("The driver setup file was not found.", infPath);
    }

    public async Task DeleteDriverAsync(string publishedName, CancellationToken ct = default)
    {
        await Task.Delay(220, ct).ConfigureAwait(false);
        var d = _drivers.FirstOrDefault(x => x.PublishedName.Equals(publishedName, StringComparison.OrdinalIgnoreCase));
        if (d == null) throw new InvalidOperationException("The old driver package could not be removed.");
        _drivers.Remove(d);
        _adapter.UnregisterByOriginalInf(d.OriginalName);
    }

    public async Task ExportDriverAsync(string publishedName, string targetFolder, CancellationToken ct = default)
    {
        await Task.Delay(180, ct).ConfigureAwait(false);
        var d = _drivers.FirstOrDefault(x => x.PublishedName.Equals(publishedName, StringComparison.OrdinalIgnoreCase));
        if (d == null) throw new InvalidOperationException("The old driver could not be saved to the snapshot folder.");
        Directory.CreateDirectory(targetFolder);
        var path = Path.Combine(targetFolder, d.OriginalName);
        File.WriteAllText(path, "[Version]\r\nSignature=\"$Windows NT$\"\r\nProvider=\"Demo\"\r\n");
    }
}

public sealed class DemoNetworkProbe : INetworkProbe
{
    public async Task<bool> ProbeTcpAsync(string address, int port, int timeoutMs = 900, CancellationToken ct = default)
    {
        await Task.Delay(40, ct).ConfigureAwait(false);
        if (!IpAddressValidator.IsValid(address)) return false;
        return !address.Equals("192.168.1.45", StringComparison.Ordinal);
    }

    public bool IsInternetAvailable() => true;

    public async Task<bool> ProbePrinterAsync(string address, CancellationToken ct = default)
    {
        await Task.Delay(620, ct).ConfigureAwait(false);
        return true;
    }
}

public sealed class DemoCatalogService : IDriverCatalogService
{
    private readonly DemoPrintAdapter _adapter;
    private readonly List<CatalogEntry> _entries = new();
    public Catalog Catalog { get; }

    public DemoCatalogService(DemoPrintAdapter adapter)
    {
        _adapter = adapter;
        Catalog = new Catalog
        {
            SchemaVersion = 1,
            CatalogVersion = "2026.12.1-demo",
            GeneratedAt = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero)
        };
        foreach (var spec in DemoData.CatalogSpecs)
        {
            var size = spec.SizeBytes > 0 ? spec.SizeBytes : 1_200_000;
            var entry = new CatalogEntry
            {
                Id = spec.EntryId,
                Brand = spec.Brand,
                Windows = new List<string> { "10", "11" },
                Arch = "x64",
                Rank = 100,
                Match = new CatalogMatch { DriverNameRegex = ".", ModelRegex = "." },
                Driver = new CatalogDriver
                {
                    DisplayName = spec.DisplayName,
                    Version = spec.Version,
                    DriverDate = spec.DriverDate,
                    Url = $"https://ftp.hp.com/demo/{spec.EntryId}.zip",
                    Sha256 = new string('a', 64),
                    SizeBytes = size,
                    Archive = "zip",
                    InfName = spec.InfName,
                    Model = new CatalogModelSpec { Literal = spec.ModelName }
                }
            };
            _entries.Add(entry);
            Catalog.Entries.Add(entry);
        }
    }

    public Task<Catalog> LoadAsync(CancellationToken ct = default) => Task.FromResult(Catalog);

    public async Task<CatalogUpdateResult> UpdateAsync(CancellationToken ct = default)
    {
        await Task.Delay(350, ct).ConfigureAwait(false);
        return new CatalogUpdateResult { Updated = false, Message = "Up to date. Checked just now." };
    }

    public CatalogEntry? Match(PrinterQueue queue)
    {
        if (queue.Connection == ConnectionKind.SharedFromAnotherPc) return null;
        var spec = DemoData.SpecForQueue(queue.Name);
        if (spec != null)
            return _entries.FirstOrDefault(e => e.Id == spec.EntryId && e.Driver.Model.Literal == spec.ModelName)
                   ?? _entries.FirstOrDefault(e => e.Id == spec.EntryId);
        // Printers added by the Add printer tab have no saved spec. Match them by brand, model, and name.
        return MatchDevice(queue.Brand, queue.Model, queue.Name);
    }

    public DriverCandidate? Resolve(PrinterQueue queue)
    {
        if (queue.Connection == ConnectionKind.SharedFromAnotherPc) return null;
        var spec = DemoData.SpecForQueue(queue.Name);
        if (spec == null)
        {
            var found = MatchDevice(queue.Brand, queue.Model, queue.Name);
            if (found == null) return null;
            var same = DriverVersions.Same(queue.Driver.Version, found.Driver.Version);
            var listName = same ? "saved driver list" : "online driver list";
            return new DriverCandidate
            {
                Source = DriverSourceKind.Catalog,
                Brand = found.Brand,
                DisplayName = found.Driver.DisplayName,
                Version = found.Driver.Version,
                DriverDateText = found.Driver.DriverDate,
                InfName = found.Driver.InfName,
                ModelName = !string.IsNullOrWhiteSpace(found.Driver.Model.Literal) ? found.Driver.Model.Literal! : found.Driver.DisplayName,
                InfPath = same ? queue.Driver.InfPath : "",
                InstalledPath = same ? queue.Driver.InfPath : "",
                NeedsDownload = !same,
                SizeBytes = found.Driver.SizeBytes,
                CatalogEntry = found,
                Catalog = Catalog,
                ShortSource = $"From the {listName} (updated 2026-12-14)",
                FooterSource = $"{found.Brand}, from the {listName} (updated 2026-12-14)"
            };
        }
        var entry = Match(queue);
        var list = spec.NeedsDownload ? "online driver list" : "saved driver list";
        return new DriverCandidate
        {
            Source = DriverSourceKind.Catalog,
            Brand = spec.Brand,
            DisplayName = spec.DisplayName,
            Version = spec.Version,
            DriverDateText = spec.DriverDate,
            InfName = spec.InfName,
            ModelName = spec.ModelName,
            InfPath = spec.NeedsDownload ? "" : _adapter.EnsureDummyInf(spec.InfName, spec.ModelName),
            InstalledPath = spec.NeedsDownload ? "" : spec.InstalledPath,
            NeedsDownload = spec.NeedsDownload,
            SizeBytes = spec.SizeBytes,
            CatalogEntry = entry,
            Catalog = Catalog,
            ShortSource = $"From the {list} (updated {spec.Updated})",
            FooterSource = $"{spec.Brand}, from the {list} (updated {spec.Updated})"
        };
    }

    public CatalogEntry? MatchDevice(string brand, string modelText, string deviceName)
    {
        var id = EntryIdForDevice(brand, modelText, deviceName);
        return id == null ? null : _entries.FirstOrDefault(e => e.Id == id);
    }

    public DriverCandidate? ResolveDevice(string brand, string modelText, string deviceName)
    {
        var entry = MatchDevice(brand, modelText, deviceName);
        if (entry == null) return null;
        var d = entry.Driver;
        var model = !string.IsNullOrWhiteSpace(d.Model.Literal)
            ? d.Model.Literal!
            : (d.Model.Template ?? "").Replace("${deviceModel}", modelText ?? "");
        if (string.IsNullOrWhiteSpace(model)) model = d.DisplayName;
        return new DriverCandidate
        {
            Source = DriverSourceKind.Catalog,
            Brand = entry.Brand,
            DisplayName = d.DisplayName,
            Version = d.Version,
            DriverDateText = d.DriverDate,
            InfName = d.InfName,
            ModelName = model,
            InfPath = "",
            InstalledPath = "",
            NeedsDownload = true,
            SizeBytes = d.SizeBytes,
            CatalogEntry = entry,
            Catalog = Catalog,
            ShortSource = "From the online driver list (updated 2026-12-14)",
            FooterSource = $"{entry.Brand}, from the online driver list (updated 2026-12-14)"
        };
    }

    private static string? EntryIdForDevice(string brand, string modelText, string deviceName)
    {
        var text = $"{brand} {modelText} {deviceName}";
        if (brand.Equals("HP", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(text, @"(?i)\b(LaserJet|OfficeJet|PageWide)\b")) return "demo-hp-upd-pcl6";
        if (brand.Equals("Kyocera", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(text, @"(?i)TASKalfa")) return "demo-kyocera-kx-3554";
        if (brand.Equals("Kyocera", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(text, @"(?i)ECOSYS")) return "demo-kyocera-kx-ecosys";
        if (brand.Equals("Brother", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(text, @"(?i)\b(HL-|MFC-|DCP-)")) return "brother-universal-pcl-win-x64";
        if (brand.Equals("Canon", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(text, @"(?i)imageRUNNER|iR-ADV")) return "demo-canon-ufr2";
        return null;
    }
}

public sealed class DemoFetchService : IDriverFetchService
{
    private readonly DemoPrintAdapter _adapter;
    private readonly IDriverCatalogService _catalog;

    public DemoFetchService(DemoPrintAdapter adapter, IDriverCatalogService catalog)
    {
        _adapter = adapter; _catalog = catalog;
    }

    public async Task<DriverCandidate> AcquireAsync(CatalogEntry entry, string deviceModel, IProgress<DriverDownloadProgress>? progress = null, CancellationToken ct = default)
    {
        var spec = DemoData.CatalogSpecs.FirstOrDefault(s => s.EntryId == entry.Id);
        var d = entry.Driver;
        var total = spec?.SizeBytes ?? d.SizeBytes;
        progress?.Report(new DriverDownloadProgress { Stage = "Downloading", BytesReceived = total / 4, TotalBytes = total });
        await Task.Delay(320, ct).ConfigureAwait(false);
        progress?.Report(new DriverDownloadProgress { Stage = "Downloading", BytesReceived = total * 3 / 4, TotalBytes = total });
        await Task.Delay(320, ct).ConfigureAwait(false);
        progress?.Report(new DriverDownloadProgress { Stage = "Checking", BytesReceived = total, TotalBytes = total });
        await Task.Delay(180, ct).ConfigureAwait(false);
        var model = d.Model?.Literal ?? (d.Model?.Template ?? "").Replace("${deviceModel}", deviceModel);
        var infName = spec?.InfName ?? d.InfName;
        var infPath = _adapter.EnsureDummyInf(infName, model);
        return new DriverCandidate
        {
            Source = DriverSourceKind.Catalog,
            Brand = entry.Brand,
            DisplayName = d.DisplayName,
            Version = d.Version,
            DriverDateText = d.DriverDate,
            InfName = infName,
            ModelName = model,
            InfPath = infPath,
            Folder = Path.GetDirectoryName(infPath),
            InstalledPath = infPath,
            NeedsDownload = false,
            SizeBytes = d.SizeBytes,
            CatalogEntry = entry,
            Catalog = _catalog.Catalog,
            ShortSource = "From the online driver list",
            FooterSource = $"{entry.Brand}, from the online driver list"
        };
    }
}
