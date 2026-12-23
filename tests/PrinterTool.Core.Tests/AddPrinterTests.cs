using System.Net;
using System.Text;
using PrinterTool.Core;
using PrinterTool.Core.Drivers;
using PrinterTool.Core.Models;
using PrinterTool.Core.Services;
using PrinterTool.Core.Tools;
using Xunit;

namespace PrinterTool.Core.Tests;

public class AddPrinterTests
{
    private sealed class InlineProgress<T> : IProgress<T>
    {
        private readonly Action<T> _report;
        public InlineProgress(Action<T> report) { _report = report; }
        public void Report(T value) => _report(value);
    }

    private static string WriteInf(string dir, string name = "driver.inf")
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, "[Version]\r\nSignature=\"$Windows NT$\"\r\nProvider=\"HP\"\r\nClass=Printer\r\nDriverVer=05/20/2026,61.360.01.26819\r\n[Manufacturer]\r\nHP=Models,NTamd64\r\n[Models.NTamd64]\r\n\"HP Universal Printing PCL 6\"=Install\r\n");
        return path;
    }

    private static DiscoveredPrinter Device(string ip = "192.168.1.61", string name = "Lab HP LaserJet", string model = "HP LaserJet Pro M404dn",
        string brand = "HP", bool ipp = true, string? uri = null, string host = "hp-m404-lab") => new()
    {
        IpAddress = ip, HostName = host, Name = name, Model = model, Brand = brand,
        IppSupported = ipp, IppUri = ipp ? (uri ?? $"http://{ip}:631/ipp/print") : "",
        OpenPorts = new List<int> { 631, 9100 }
    };

    private static PrinterQueue InstallQueue(DiscoveredPrinter d) => new()
    {
        Id = "new:" + d.IpAddress, Name = d.Name, PortName = $"IP_{d.IpAddress}", Connection = ConnectionKind.Network,
        IpAddress = d.IpAddress, Brand = d.Brand, Model = d.Model,
        Port = new PortDetails { Name = $"IP_{d.IpAddress}", IpAddress = d.IpAddress, PortNumber = 9100, ProtocolNumber = 1, Protocol = "Raw (TCP)", Monitor = "TCP/IP port", SnmpEnabled = true, SnmpCommunity = "public" },
        Driver = new DriverDetails(), Config = new PrintConfiguration(), Jobs = new List<PrintJobInfo>()
    };

    private static Task<FixPlan> InstallPlanAsync(FakePrintAdapter adapter, DiscoveredPrinter d, DriverCandidate? driver) =>
        new FixPlanService(adapter).BuildAsync(new FlowBuildInput { Printer = InstallQueue(d), Mode = FlowMode.Install, Driver = driver, Device = d });

    private static DriverCandidate CatalogCandidate(DiscoveredPrinter d, string display = "HP Universal Print Driver PCL 6", string version = "8.2.0.26819",
        string modelName = "HP Universal Printing PCL 6", CatalogEntry? entry = null, string? infPath = null)
    {
        entry ??= new CatalogEntry { Id = "hp-upd-pcl6-win11-x64", Brand = "HP" };
        return new DriverCandidate
        {
            Source = DriverSourceKind.Catalog, Brand = entry.Brand, DisplayName = display, Version = version, InfName = "hpcu360u.inf",
            ModelName = modelName, InfPath = infPath ?? "", NeedsDownload = true, SizeBytes = 21164147, CatalogEntry = entry,
            ShortSource = "From the online driver list (updated 2026-12-22)", FooterSource = $"{entry.Brand}, from the online driver list (updated 2026-12-22)"
        };
    }

    private static DriverCandidate IppCandidate() => new()
    {
        Source = DriverSourceKind.Ipp, Brand = "Microsoft", DisplayName = "Microsoft IPP Class Driver", Version = "",
        ModelName = "Microsoft IPP Class Driver", InfName = "", InfPath = "", IsInbox = true, NeedsDownload = false,
        ShortSource = "Built into Windows. No download.", FooterSource = "Windows built-in IPP driver", Catalog = new Catalog()
    };

    // ---------- IPP probe ----------

    private static void AddAttr(List<byte> b, byte tag, string name, byte[] value)
    {
        b.Add(tag);
        b.Add((byte)(name.Length >> 8)); b.Add((byte)(name.Length & 0xFF));
        b.AddRange(Encoding.ASCII.GetBytes(name));
        b.Add((byte)(value.Length >> 8)); b.Add((byte)(value.Length & 0xFF));
        b.AddRange(value);
    }

    private static byte[] TextWithLanguage(string lang, string text)
    {
        var b = new List<byte>();
        b.Add((byte)(lang.Length >> 8)); b.Add((byte)(lang.Length & 0xFF));
        b.AddRange(Encoding.ASCII.GetBytes(lang));
        var t = Encoding.UTF8.GetBytes(text);
        b.Add((byte)(t.Length >> 8)); b.Add((byte)(t.Length & 0xFF));
        b.AddRange(t);
        return b.ToArray();
    }

    private static byte[] IppResponse(params (byte Tag, string Name, byte[] Value)[] attrs)
    {
        var b = new List<byte> { 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x02 };
        foreach (var a in attrs) AddAttr(b, a.Tag, a.Name, a.Value);
        b.Add(0x03);
        return b.ToArray();
    }

    [Fact]
    public void IppProbe_Request_IsGetPrinterAttributesForThePrinterUri()
    {
        var bytes = IppProbe.BuildGetPrinterAttributes("ipp://192.168.1.60:631/ipp/print");
        Assert.Equal(0x01, bytes[0]);
        Assert.Equal(0x01, bytes[1]);
        Assert.Equal(0x00, bytes[2]);
        Assert.Equal(0x0B, bytes[3]); // Get-Printer-Attributes
        Assert.Equal(0x01, bytes[8]); // operation-attributes-tag
        Assert.Equal(0x03, bytes[^1]); // end-of-attributes-tag
        var text = Encoding.ASCII.GetString(bytes);
        Assert.Contains("attributes-charset", text);
        Assert.Contains("utf-8", text);
        Assert.Contains("attributes-natural-language", text);
        Assert.Contains("ipp://192.168.1.60:631/ipp/print", text);
        var requested = Encoding.ASCII.GetString(bytes, bytes.Length - 160, 160);
        Assert.Contains("requested-attributes", requested);
        foreach (var name in new[] { "printer-name", "printer-make-and-model", "printer-info", "printer-state", "printer-state-message" })
            Assert.Contains(name, Encoding.ASCII.GetString(bytes));
    }

    [Fact]
    public void IppProbe_ParseResponse_ReadsNameModelStateAndIgnoresExtraValues()
    {
        var body = IppResponse(
            (0x42, "printer-name", Encoding.UTF8.GetBytes("Copy Room Xerox")),
            (0x21, "printer-is-accepting-jobs", new byte[] { 0, 0, 0, 1 }),
            (0x41, "printer-make-and-model", Encoding.UTF8.GetBytes("Xerox VersaLink C405")),
            (0x4A, "printer-state-message", TextWithLanguage("en", "Ready to print")),
            (0x23, "printer-state", new byte[] { 0, 0, 0, 3 }),
            (0x4B, "printer-info", TextWithLanguage("en-us", "Copy room color printer")));
        var info = IppProbe.ParseResponse(body, "http://192.168.1.60:631/ipp/print");

        Assert.True(info.Success);
        Assert.Equal("Copy Room Xerox", info.PrinterName);
        Assert.Equal("Xerox VersaLink C405", info.MakeAndModel);
        Assert.Equal("Ready to print", info.StateMessage);
        Assert.Equal("Copy room color printer", info.PrinterInfo);
        Assert.Equal(3, info.State);
        Assert.Equal("http://192.168.1.60:631/ipp/print", info.IppUri);
    }

    [Fact]
    public void IppProbe_ParseResponse_RejectsErrorsAndShortData()
    {
        var error = IppResponse((0x42, "printer-name", Encoding.UTF8.GetBytes("Copy Room")));
        error[2] = 0x04; error[3] = 0x06; // client-error-not-found
        Assert.False(IppProbe.ParseResponse(error, "http://192.168.1.60:631/ipp/print").Success);
        Assert.False(IppProbe.ParseResponse(Array.Empty<byte>(), "x").Success);
        Assert.False(IppProbe.ParseResponse(new byte[] { 1, 1, 0, 0, 0, 0, 0, 1, 0x02, 0x42, 0x00 }, "x").Success);
        var substituted = IppResponse((0x42, "printer-name", Encoding.UTF8.GetBytes("Copy Room")));
        substituted[3] = 0x01; // successful-ok-ignored-or-substituted-attributes
        Assert.True(IppProbe.ParseResponse(substituted, "x").Success);
    }

    [Fact]
    public async Task IppProbe_ProbeAsync_TriesCommonPathsAndParsesTheFirstAnswer()
    {
        var requests = new List<(string Path, string? ContentType, string Body)>();
        var handler = new Fixtures.StubHandler(req =>
        {
            var bodyBytes = req.Content!.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            requests.Add((req.RequestUri!.AbsolutePath, req.Content.Headers.ContentType?.MediaType, Encoding.ASCII.GetString(bodyBytes)));
            if (req.RequestUri.AbsolutePath == "/ipp/printer")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(IppResponse((0x42, "printer-name", Encoding.UTF8.GetBytes("Lab HP")), (0x41, "printer-make-and-model", Encoding.UTF8.GetBytes("HP LaserJet Pro M404dn")))) };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var probe = new IppProbe(handler, 1000);
        var info = await probe.ProbeAsync("192.168.1.61");

        Assert.True(info.Success);
        Assert.Equal("Lab HP", info.PrinterName);
        Assert.Equal("HP LaserJet Pro M404dn", info.MakeAndModel);
        Assert.Equal("http://192.168.1.61:631/ipp/printer", info.IppUri);
        Assert.Equal(2, requests.Count);
        Assert.Equal("/ipp/print", requests[0].Path);
        Assert.Equal("application/ipp", requests[0].ContentType);
        Assert.Contains("ipp://192.168.1.61:631/ipp/print", requests[0].Body);
        Assert.Contains("ipp://192.168.1.61:631/ipp/printer", requests[1].Body);
    }

    [Fact]
    public async Task IppProbe_ProbeAsync_ReturnsFailureWhenNoPathAnswersOrAddressIsInvalid()
    {
        var calls = 0;
        var probe = new IppProbe(new Fixtures.StubHandler(_ => { calls++; return new HttpResponseMessage(HttpStatusCode.NotFound); }), 1000);
        var none = await probe.ProbeAsync("192.168.1.61");
        Assert.False(none.Success);
        Assert.Equal(3, calls);
        Assert.Equal("", none.IppUri);

        var bad = await probe.ProbeAsync("not-an-address");
        Assert.False(bad.Success);
        Assert.Equal(3, calls);
    }

    // ---------- Discovery ----------

    [Fact]
    public void PrinterDiscovery_FromScan_ListsNewPrintersFirstAndUsesIppIdentity()
    {
        var scan = new NetworkScanResult
        {
            AddressCount = 254, ScannedCount = 254,
            Hosts = new List<ScanHostResult>
            {
                new() { IpAddress = "192.168.1.1", HostName = "router", IsOnline = true, IsPrinter = false, OpenPorts = new List<int> { 80 } },
                new() { IpAddress = "192.168.1.62", HostName = "taskalfa-2f", IsOnline = true, IsPrinter = true, OpenPorts = new List<int> { 515, 631, 9100 } },
                new() { IpAddress = "192.168.1.41", HostName = "hp-m507", IsOnline = true, IsPrinter = true, OpenPorts = new List<int> { 631, 9100 }, QueueName = "Accounts HP LaserJet" },
                new() { IpAddress = "192.168.1.60", HostName = "unlisted-printer", IsOnline = true, IsPrinter = true, OpenPorts = new List<int> { 631, 9100 } },
                new() { IpAddress = "not-an-ip", HostName = "broken", IsOnline = true, IsPrinter = true, OpenPorts = new List<int> { 9100 } }
            }
        };
        var identities = new Dictionary<string, IppPrinterInfo>
        {
            ["192.168.1.60"] = new() { Success = true, PrinterName = "Copy Room Xerox VersaLink", MakeAndModel = "Xerox VersaLink C405", IppUri = "http://192.168.1.60:631/ipp/print" },
            ["192.168.1.62"] = new() { Success = true, PrinterName = "Second Floor Kyocera TASKalfa", MakeAndModel = "Kyocera TASKalfa 3554ci", IppUri = "http://192.168.1.62:631/ipp/print" }
        };
        var installed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["192.168.1.41"] = "Accounts HP LaserJet" };

        var printers = PrinterDiscovery.FromScan(scan, installed, ip => identities.TryGetValue(ip, out var info) ? info : null);

        Assert.Equal(3, printers.Count);
        Assert.Equal(new[] { "192.168.1.60", "192.168.1.62", "192.168.1.41" }, printers.Select(p => p.IpAddress).ToArray());
        var xerox = printers[0];
        Assert.Equal("Copy Room Xerox VersaLink", xerox.Name);
        Assert.Equal("Xerox VersaLink C405", xerox.Model);
        Assert.Equal("Xerox", xerox.Brand);
        Assert.True(xerox.IppSupported);
        Assert.Equal("http://192.168.1.60:631/ipp/print", xerox.IppUri);
        Assert.False(xerox.IsInstalled);
        Assert.Equal("Kyocera", printers[1].Brand);
        Assert.True(printers[1].IppSupported);
        var accounts = printers[2];
        Assert.True(accounts.IsInstalled);
        Assert.Equal("Accounts HP LaserJet", accounts.InstalledQueueName);
        Assert.False(accounts.IppSupported);
        Assert.Equal("hp-m507", accounts.Name);
        Assert.False(accounts.HasModel);
        Assert.Equal("HP", accounts.Brand);
    }

    [Fact]
    public void PrinterDiscovery_Create_FallsBackToHostNameAndCleansQueueNames()
    {
        var plain = PrinterDiscovery.Create("192.168.1.70", "xerox-c405", new[] { 9100, 631, 631 }, null, null);
        Assert.Equal("xerox-c405", plain.Name);
        Assert.Equal("Xerox", plain.Brand);
        Assert.Equal("", plain.Model);
        Assert.False(plain.IppSupported);
        Assert.Equal(new[] { 631, 9100 }, plain.OpenPorts.ToArray());

        var noHost = PrinterDiscovery.Create("192.168.1.71", "", new[] { 9100 }, null, null);
        Assert.Equal("Printer 192.168.1.71", noHost.Name);
        Assert.Equal("Other", noHost.Brand);

        var odd = PrinterDiscovery.Create("192.168.1.72", "lab", new[] { 631 }, new IppPrinterInfo
        {
            Success = true, PrinterName = "Lab/HP, Color; Printer? ", MakeAndModel = "  HP   LaserJet   Pro  ", IppUri = "http://192.168.1.72:631/ipp/print"
        }, "Existing Queue");
        Assert.Equal("Lab HP Color Printer?", odd.Name);
        Assert.Equal("HP LaserJet Pro", odd.Model);
        Assert.Equal("Existing Queue", odd.InstalledQueueName);
        Assert.True(odd.IsInstalled);

        var modelOnly = PrinterDiscovery.Create("192.168.1.73", "", new[] { 631 }, new IppPrinterInfo { Success = true, MakeAndModel = "Brother HL-L2370DW series", IppUri = "http://192.168.1.73:631/ipp/print" }, null);
        Assert.Equal("Brother HL-L2370DW series", modelOnly.Name);
        Assert.Equal("Brother", modelOnly.Brand);
    }

    [Fact]
    public void PrinterDiscovery_DetectBrand_MatchesTheKnownMakers()
    {
        Assert.Equal("HP", PrinterDiscovery.DetectBrand("HP LaserJet Pro M404dn"));
        Assert.Equal("HP", PrinterDiscovery.DetectBrand("OfficeJet Pro 9020"));
        Assert.Equal("Kyocera", PrinterDiscovery.DetectBrand("Kyocera TASKalfa 3554ci"));
        Assert.Equal("Xerox", PrinterDiscovery.DetectBrand("Xerox VersaLink C405"));
        Assert.Equal("Brother", PrinterDiscovery.DetectBrand("Brother HL-L2370DW series"));
        Assert.Equal("Canon", PrinterDiscovery.DetectBrand("Canon imageRUNNER ADVANCE C5235"));
        Assert.Equal("Other", PrinterDiscovery.DetectBrand("Acme Printer 3000"));
        Assert.Equal("Other", PrinterDiscovery.DetectBrand(""));
    }

    [Fact]
    public void PrinterDiscovery_IppHostFromPortName_ReadsTheAddressFromAnIppUrl()
    {
        Assert.Equal("192.168.1.60", PrinterDiscovery.IppHostFromPortName("http://192.168.1.60:631/ipp/print"));
        Assert.Equal("192.168.1.60", PrinterDiscovery.IppHostFromPortName("https://192.168.1.60/ipp/printer"));
        Assert.Equal("192.168.1.60", PrinterDiscovery.IppHostFromPortName("ipp://192.168.1.60:631/ipp/print"));
        Assert.Equal("", PrinterDiscovery.IppHostFromPortName("IP_192.168.1.60"));
        Assert.Equal("", PrinterDiscovery.IppHostFromPortName("printer.example.com"));
        Assert.Equal("", PrinterDiscovery.IppHostFromPortName(""));
    }

    // ---------- Catalog device matching ----------

    private static string RepoCatalogDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "catalog", "drivers.json");
            if (File.Exists(candidate)) return Path.Combine(dir.FullName, "catalog");
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("catalog/drivers.json was not found above the test folder.");
    }

    [Fact]
    public async Task CatalogMatch_ResolvesNewKyoceraAndHpPrintersAndRejectsUnknownMakers()
    {
        var catalog = new DriverCatalogService(catalogDir: RepoCatalogDir(), log: new NullLog());
        await catalog.LoadAsync();

        var kyocera = catalog.ResolveDevice("Kyocera", "Kyocera TASKalfa 3554ci", "Second Floor Kyocera TASKalfa");
        Assert.NotNull(kyocera);
        Assert.Equal(DriverSourceKind.Catalog, kyocera!.Source);
        Assert.Equal("Kyocera KX Driver", kyocera.DisplayName);
        Assert.Equal("8.7.0917", kyocera.Version);
        Assert.Equal("Kyocera TASKalfa 3554ci KX", kyocera.ModelName);
        Assert.True(kyocera.NeedsDownload);
        Assert.Equal("kyocera-kx-win-x64", kyocera.CatalogEntry!.Id);
        Assert.Equal("TASKalfa 3554ci", DriverCatalogService.TemplateDeviceModel(kyocera.CatalogEntry, "Kyocera TASKalfa 3554ci"));
        Assert.Equal("TASKalfa 3554ci", DriverCatalogService.TemplateDeviceModel(kyocera.CatalogEntry, "TASKalfa 3554ci KX"));
        Assert.Equal("TASKalfa 3554ci", DriverCatalogService.TemplateDeviceModel(kyocera.CatalogEntry, "TASKalfa 3554ci"));

        var hp = catalog.ResolveDevice("HP", "HP LaserJet Pro M404dn", "Lab HP LaserJet");
        Assert.NotNull(hp);
        Assert.Equal("HP Universal Print Driver PCL 6", hp!.DisplayName);
        Assert.Equal("HP Universal Printing PCL 6", hp.ModelName);
        Assert.Equal("HP", hp.Brand);
        Assert.True(hp.NeedsDownload);
        Assert.StartsWith("hp-upd-pcl6-", hp.CatalogEntry!.Id);
        Assert.Equal(21164147, hp.SizeBytes);

        var brother = catalog.ResolveDevice("Brother", "Brother HL-L2370DW series", "Lab Brother");
        Assert.NotNull(brother);
        Assert.Equal("Brother Universal Printer Driver for PCL", brother!.DisplayName);
        Assert.Equal("Brother Mono Universal Printer (PCL)", brother.ModelName);

        Assert.Null(catalog.ResolveDevice("Xerox", "Xerox VersaLink C405", "Copy Room Xerox VersaLink"));
        Assert.Null(catalog.ResolveDevice("HP", "HP ScanJet Pro", "Scanner"));
        Assert.Null(catalog.MatchDevice("Kyocera", "", "TASKalfa without a model"));
    }

    // ---------- Install plan ----------

    [Fact]
    public async Task InstallPlan_DownloadedDriver_UsesRawPortAndDownloadSteps()
    {
        var device = Device();
        var adapter = new FakePrintAdapter(Array.Empty<PrinterQueue>());
        var driver = CatalogCandidate(device);
        var plan = await InstallPlanAsync(adapter, device, driver);

        Assert.True(plan.IsInstall);
        Assert.False(plan.IppInstall);
        Assert.True(plan.CanStart);
        Assert.Equal("192.168.1.61", plan.TargetIp);
        Assert.Equal("IP_192.168.1.61", plan.TargetPortName);
        Assert.Equal("Lab HP LaserJet", plan.TargetQueueName);
        Assert.False(plan.PortRenamed);
        Assert.False(plan.QueueRenamed);
        Assert.Equal("Download and start", plan.PrimaryLabel);
        Assert.Equal("New driver", plan.MetaLabel);
        Assert.Equal("HP, from the online driver list (updated 2026-12-22)", plan.MetaDriver);
        Assert.Equal("HP LaserJet Pro M404dn", plan.FetchModel);
        Assert.Equal(new[]
        {
            "Download and check HP Universal Print Driver PCL 6, version 8.2.0.26819.",
            "Install HP Universal Print Driver PCL 6.",
            "Add the printer at 192.168.1.61.",
            "Check the printer."
        }, plan.Steps.Select(s => s.Text).ToArray());
        Assert.Equal(new[] { "driver", "install", "add", "verify" }, plan.ProgressSteps.Select(s => s.Key).ToArray());
        Assert.True(plan.Step("driver").Safe);
        Assert.False(plan.Step("install").Safe);
        Assert.Equal("Downloaded and checked the HP driver", plan.Step("driver").DoneLabel);
        Assert.Equal("Added the printer at 192.168.1.61", plan.Step("add").DoneLabel);
        Assert.Contains(plan.Tips, t => t.Tone == "ok" && t.Text == "The printer answered at 192.168.1.61.");
        Assert.Contains(plan.Tips, t => t.Tone == "info" && t.Text == "The printer will be added to this PC. No other printer changes.");
        Assert.DoesNotContain(plan.Tips, t => t.Text.Contains("stops for about 1–3 minutes"));
        Assert.Equal("", plan.SnapshotFolder);
    }

    [Fact]
    public async Task InstallPlan_KyoceraTemplate_FetchesWithModelWithoutBrandAndSuffix()
    {
        var device = Device("192.168.1.62", "Second Floor Kyocera TASKalfa", "Kyocera TASKalfa 3554ci", "Kyocera");
        var entry = new CatalogEntry
        {
            Id = "kyocera-kx-win-x64", Brand = "Kyocera",
            Driver = new CatalogDriver { DisplayName = "Kyocera KX Driver", Version = "8.7.0917", Model = new CatalogModelSpec { Template = "Kyocera ${deviceModel} KX" } }
        };
        var driver = new DriverCandidate
        {
            Source = DriverSourceKind.Catalog, Brand = "Kyocera", DisplayName = "Kyocera KX Driver", Version = "8.7.0917", InfName = "OEMSETUP.INF",
            ModelName = "Kyocera TASKalfa 3554ci KX", NeedsDownload = true, CatalogEntry = entry, SizeBytes = 252520971,
            FooterSource = "Kyocera, from the online driver list (updated 2026-12-22)"
        };
        var plan = await InstallPlanAsync(new FakePrintAdapter(Array.Empty<PrinterQueue>()), device, driver);

        Assert.True(plan.CanStart);
        Assert.Equal("TASKalfa 3554ci", plan.FetchModel);
        Assert.Equal("Kyocera TASKalfa 3554ci KX", plan.Driver!.ModelName);
        Assert.Equal("IP_192.168.1.62", plan.TargetPortName);
        Assert.Equal("Download and start", plan.PrimaryLabel);
    }

    [Fact]
    public async Task InstallPlan_IppDriver_AddsWithIppUrlAndNoRawPort()
    {
        var device = Device("192.168.1.60", "Copy Room Xerox VersaLink", "Xerox VersaLink C405", "Xerox");
        var plan = await InstallPlanAsync(new FakePrintAdapter(Array.Empty<PrinterQueue>()), device, IppCandidate());

        Assert.True(plan.IsInstall);
        Assert.True(plan.IppInstall);
        Assert.True(plan.CanStart);
        Assert.Equal("http://192.168.1.60:631/ipp/print", plan.IppUrl);
        Assert.Equal("", plan.TargetPortName);
        Assert.Equal("Add printer", plan.PrimaryLabel);
        Assert.Equal("Windows IPP driver (Microsoft IPP Class Driver)", plan.MetaDriver);
        Assert.Equal(new[] { "Add the printer at 192.168.1.60.", "Check the printer." }, plan.Steps.Select(s => s.Text).ToArray());
        Assert.Equal(new[] { "install", "add", "verify" }, plan.ProgressSteps.Select(s => s.Key).ToArray());
        Assert.Equal("Prepared the Windows IPP driver", plan.Step("install").DoneLabel);
        Assert.Contains("Add-Printer -Name \"Copy Room Xerox VersaLink\" -IppURL \"http://192.168.1.60:631/ipp/print\"", plan.Step("add").Technical);
        Assert.Contains(plan.Tips, t => t.Tone == "ok" && t.Text == "The printer answered at 192.168.1.60 with IPP.");
        Assert.Contains(plan.Tips, t => t.Tone == "info" && t.Text == "The Windows IPP driver is built in. Some extra printer features may not be shown.");
    }

    [Fact]
    public async Task InstallPlan_WithoutDriver_CannotStartAndShowsHint()
    {
        var device = Device("192.168.1.60", "Copy Room Xerox VersaLink", "", "Other", ipp: false, host: "unlisted-printer");
        var plan = await InstallPlanAsync(new FakePrintAdapter(Array.Empty<PrinterQueue>()), device, null);

        Assert.False(plan.CanStart);
        Assert.Equal("Choose a driver source above to continue.", plan.Hint);
        Assert.Equal("Add printer", plan.PrimaryLabel);
        Assert.Contains(plan.Steps, s => s.Text == "Add the printer at 192.168.1.60.");
    }

    [Fact]
    public async Task InstallPlan_NameAndPortCollisions_AddNumbersWithoutTouchingOtherPrinters()
    {
        // Another printer already has the name and the port name points at a different address.
        var other = Fixtures.Hp("Lab HP LaserJet");
        var adapter = new FakePrintAdapter(new[] { other });
        adapter.Ports["IP_192.168.1.61"] = new PortDetails { Name = "IP_192.168.1.61", IpAddress = "192.168.1.99", PortNumber = 9100, ProtocolNumber = 1 };
        var device = Device();
        var plan = await InstallPlanAsync(adapter, device, CatalogCandidate(device));

        Assert.True(plan.CanStart);
        Assert.True(plan.QueueRenamed);
        Assert.Equal("Lab HP LaserJet (2)", plan.TargetQueueName);
        Assert.True(plan.PortRenamed);
        Assert.Equal("IP_192.168.1.61-2", plan.TargetPortName);
        Assert.Contains(plan.Tips, t => t.Tone == "info" && t.Text == "A printer named Lab HP LaserJet already exists on this PC. The new printer will be named Lab HP LaserJet (2).");
        Assert.Contains(plan.Tips, t => t.Tone == "info" && t.Text == "The port name IP_192.168.1.61 is already in use. The new port will be named IP_192.168.1.61-2.");
        Assert.Equal("Added the printer at 192.168.1.61", plan.Step("add").DoneLabel);

        // A matching port is reused and a queue for the same address keeps the plain name.
        var samePort = new FakePrintAdapter(Array.Empty<PrinterQueue>());
        samePort.Ports["IP_192.168.1.61"] = new PortDetails { Name = "IP_192.168.1.61", IpAddress = "192.168.1.61", PortNumber = 9100, ProtocolNumber = 1 };
        var plain = await InstallPlanAsync(samePort, device, CatalogCandidate(device));
        Assert.False(plain.PortRenamed);
        Assert.Equal("IP_192.168.1.61", plain.TargetPortName);

        var existing = Fixtures.Hp("Lab HP LaserJet");
        existing.PortName = "IP_192.168.1.61"; existing.IpAddress = "192.168.1.61"; existing.Port.Name = "IP_192.168.1.61"; existing.Port.IpAddress = "192.168.1.61";
        var samePrinter = await InstallPlanAsync(new FakePrintAdapter(new[] { existing }), device, CatalogCandidate(device));
        Assert.False(samePrinter.QueueRenamed);
        Assert.Equal("Lab HP LaserJet", samePrinter.TargetQueueName);
        Assert.False(samePrinter.PortRenamed);
    }

    // ---------- Install run ----------

    private static FixService MakeFix(FakePrintAdapter adapter, FakePnputil pnputil, SnapshotService snapshots, FakeFetch fetch) =>
        new(adapter, pnputil, snapshots, fetch, new NullLog());

    [Fact]
    public async Task InstallRun_DownloadedDriver_AddsPrinterOnRawPort9100()
    {
        var dir = Fixtures.NewTempDir("pt-install");
        try
        {
            var newInf = WriteInf(dir, "hpcu360u.inf");
            var device = Device();
            var adapter = new FakePrintAdapter(Array.Empty<PrinterQueue>());
            var pnputil = new FakePnputil();
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var entry = new CatalogEntry { Id = "hp-upd-pcl6-win11-x64", Brand = "HP" };
            var fetch = new FakeFetch { Result = CatalogCandidate(device, entry: entry, infPath: newInf) };
            var plan = await InstallPlanAsync(adapter, device, fetch.Result);
            var updates = new List<StepProgressUpdate>();

            var result = await MakeFix(adapter, pnputil, snapshots, fetch).RunAsync(new FixRunContext { Plan = plan }, new InlineProgress<StepProgressUpdate>(updates.Add));

            Assert.True(result.Success);
            Assert.Null(result.Snapshot);
            Assert.Single(fetch.Calls);
            Assert.Equal("HP LaserJet Pro M404dn", fetch.Calls[0].DeviceModel);
            Assert.Equal(new[] { "driver", "install", "add", "verify" }, result.Journal!.Entries.Select(e => e.StepId).ToArray());
            Assert.All(result.Journal.Entries, e => Assert.Equal("Completed", e.Status));
            Assert.Equal("Completed", result.Journal.Status);
            Assert.Contains(updates, u => u.StepKey == "driver" && u.Status == "running" && u.Message.StartsWith("Downloading..."));

            var q = Assert.Single(adapter.Queues);
            Assert.Equal("Lab HP LaserJet", q.Name);
            Assert.Equal("HP Universal Printing PCL 6", q.DriverName);
            Assert.Equal("IP_192.168.1.61", q.PortName);
            Assert.Equal(ConnectionKind.Network, q.Connection);
            Assert.Equal("192.168.1.61", q.IpAddress);
            Assert.Equal(new[] { "register-driver:HP Universal Printing PCL 6", "add-port:IP_192.168.1.61:192.168.1.61", "add-queue:Lab HP LaserJet:HP Universal Printing PCL 6:IP_192.168.1.61" },
                adapter.Calls.Where(c => !c.StartsWith("update-queue")).ToArray());
            Assert.Contains(pnputil.Calls, c => c.StartsWith("stage:") && c.EndsWith("hpcu360u.inf"));
            Assert.DoesNotContain(adapter.Calls, c => c.StartsWith("remove-queue"));
            Assert.Equal(0, (await snapshots.FindUnfinishedAsync()).Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task InstallRun_KyoceraTemplate_FetchesWithModelWithoutBrand()
    {
        var dir = Fixtures.NewTempDir("pt-install-kyo");
        try
        {
            var newInf = WriteInf(dir, "OEMSETUP.INF");
            var device = Device("192.168.1.62", "Second Floor Kyocera TASKalfa", "Kyocera TASKalfa 3554ci", "Kyocera");
            var entry = new CatalogEntry
            {
                Id = "kyocera-kx-win-x64", Brand = "Kyocera",
                Driver = new CatalogDriver { DisplayName = "Kyocera KX Driver", Version = "8.7.0917", Model = new CatalogModelSpec { Template = "Kyocera ${deviceModel} KX" } }
            };
            var adapter = new FakePrintAdapter(Array.Empty<PrinterQueue>());
            var pnputil = new FakePnputil();
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var fetch = new FakeFetch
            {
                Result = new DriverCandidate
                {
                    Source = DriverSourceKind.Catalog, Brand = "Kyocera", DisplayName = "Kyocera KX Driver", Version = "8.7.0917", InfName = "OEMSETUP.INF",
                    ModelName = "Kyocera TASKalfa 3554ci KX", InfPath = newInf, NeedsDownload = true, CatalogEntry = entry, SizeBytes = 252520971
                }
            };
            var plan = await InstallPlanAsync(adapter, device, fetch.Result);
            var result = await MakeFix(adapter, pnputil, snapshots, fetch).RunAsync(new FixRunContext { Plan = plan });

            Assert.True(result.Success);
            Assert.Single(fetch.Calls);
            Assert.Equal("TASKalfa 3554ci", fetch.Calls[0].DeviceModel);
            var q = Assert.Single(adapter.Queues);
            Assert.Equal("Second Floor Kyocera TASKalfa", q.Name);
            Assert.Equal("Kyocera TASKalfa 3554ci KX", q.DriverName);
            Assert.Equal("IP_192.168.1.62", q.PortName);
            Assert.Contains("register-driver:Kyocera TASKalfa 3554ci KX", adapter.Calls);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task InstallRun_Ipp_AddsWithIppUrlAndRetriesAfterFailure()
    {
        var dir = Fixtures.NewTempDir("pt-install-ipp");
        try
        {
            var device = Device("192.168.1.60", "Copy Room Xerox VersaLink", "Xerox VersaLink C405", "Xerox");
            var adapter = new FakePrintAdapter(Array.Empty<PrinterQueue>()) { FailAddIppOnce = true };
            var pnputil = new FakePnputil();
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var fetch = new FakeFetch();
            var fix = MakeFix(adapter, pnputil, snapshots, fetch);
            var plan = await InstallPlanAsync(adapter, device, IppCandidate());

            var failed = await fix.RunAsync(new FixRunContext { Plan = plan });
            Assert.False(failed.Success);
            Assert.True(failed.Failed);
            Assert.Equal(1, failed.FailedStepIndex);
            Assert.Equal("Failed", failed.Journal!.Status);
            Assert.Equal(new[] { "install", "add" }, failed.Journal.Entries.Select(e => e.StepId).ToArray());
            Assert.Empty(adapter.Queues);
            Assert.Contains("add-ipp:Copy Room Xerox VersaLink:http://192.168.1.60:631/ipp/print", adapter.Calls);

            var retry = await fix.RunAsync(new FixRunContext { Plan = plan, StartAtStep = 1, ExistingJournal = failed.Journal });
            Assert.True(retry.Success);
            Assert.Equal("Completed", retry.Journal!.Status);
            Assert.Null(retry.Snapshot);
            var q = Assert.Single(adapter.Queues);
            Assert.Equal("Copy Room Xerox VersaLink", q.Name);
            Assert.Equal("Microsoft IPP Class Driver", q.DriverName);
            Assert.Equal("http://192.168.1.60:631/ipp/print", q.PortName);
            Assert.Equal("192.168.1.60", q.IpAddress);
            Assert.Equal(ConnectionKind.Network, q.Connection);
            Assert.Equal(new[] { "install", "add", "verify" }, retry.Journal.Entries.Select(e => e.StepId).ToArray());
            Assert.Empty(pnputil.Calls);
            Assert.Empty(fetch.Calls);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task InstallRun_Ipp_WhenThePrinterIsAlreadyThere_FinishesWithoutASecondQueue()
    {
        var dir = Fixtures.NewTempDir("pt-install-ipp2");
        try
        {
            var device = Device("192.168.1.60", "Copy Room Xerox VersaLink", "Xerox VersaLink C405", "Xerox");
            var adapter = new FakePrintAdapter(Array.Empty<PrinterQueue>());
            var pnputil = new FakePnputil();
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var plan = await InstallPlanAsync(adapter, device, IppCandidate());
            var fix = MakeFix(adapter, pnputil, snapshots, new FakeFetch());

            var first = await fix.RunAsync(new FixRunContext { Plan = plan });
            Assert.True(first.Success);
            var second = await fix.RunAsync(new FixRunContext { Plan = plan, StartAtStep = 1 });
            Assert.True(second.Success);
            Assert.Single(adapter.Queues);
            Assert.Equal(1, adapter.Calls.Count(c => c.StartsWith("add-ipp:")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task InstallRun_DownloadedDriver_RetryAfterInstallFailureUsesTheCheckedDriver()
    {
        var dir = Fixtures.NewTempDir("pt-install-retry");
        try
        {
            var newInf = WriteInf(dir, "hpcu360u.inf");
            var device = Device();
            var adapter = new FakePrintAdapter(Array.Empty<PrinterQueue>()) { FailRegisterOnce = true };
            var pnputil = new FakePnputil();
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var entry = new CatalogEntry { Id = "hp-upd-pcl6-win11-x64", Brand = "HP" };
            var fetch = new FakeFetch { Result = CatalogCandidate(device, entry: entry, infPath: newInf) };
            var plan = await InstallPlanAsync(adapter, device, fetch.Result);
            var fix = MakeFix(adapter, pnputil, snapshots, fetch);

            var failed = await fix.RunAsync(new FixRunContext { Plan = plan });
            Assert.False(failed.Success);
            Assert.Equal("DriverInstall", failed.ErrorCode);
            Assert.Equal(1, failed.FailedStepIndex);
            Assert.Equal("install", failed.Journal!.Entries[1].StepId);
            Assert.Single(fetch.Calls);
            Assert.NotNull(failed.ResolvedDriver);
            Assert.Equal(newInf, failed.ResolvedDriver!.InfPath);
            Assert.Empty(adapter.Queues);

            var retry = await fix.RunAsync(new FixRunContext
            {
                Plan = plan, StartAtStep = failed.FailedStepIndex, ExistingJournal = failed.Journal,
                ResolvedDriver = failed.ResolvedDriver, RegisteredDriverName = failed.RegisteredDriverName,
                ReuseExistingDriver = failed.ReuseExistingDriver
            });

            Assert.True(retry.Success);
            Assert.Single(fetch.Calls);
            Assert.Equal(new[] { "driver", "install", "add", "verify" }, retry.Journal!.Entries.Select(e => e.StepId).ToArray());
            Assert.Equal(new[] { "Completed", "Completed", "Completed", "Completed" }, retry.Journal.Entries.Select(e => e.Status).ToArray());
            Assert.Equal(1, retry.Journal.Entries.Count(e => e.StepId == "install" && e.Result == "driver staged and registered"));
            var q = Assert.Single(adapter.Queues);
            Assert.Equal("Lab HP LaserJet", q.Name);
            Assert.Equal("HP Universal Printing PCL 6", q.DriverName);
            Assert.Equal("IP_192.168.1.61", q.PortName);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task InstallRun_ManualFolderDriver_AddsPrinterOnRawPort9100()
    {
        var dir = Fixtures.NewTempDir("pt-install-manual");
        try
        {
            var newInf = WriteInf(dir, "OEMSETUP.INF");
            var device = Device("192.168.1.62", "Second Floor Kyocera TASKalfa", "Kyocera TASKalfa 3554ci", "Kyocera");
            var adapter = new FakePrintAdapter(Array.Empty<PrinterQueue>());
            var pnputil = new FakePnputil();
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var fetch = new FakeFetch();
            var manual = new DriverCandidate
            {
                Source = DriverSourceKind.Manual, Brand = "Kyocera", DisplayName = "Kyocera TASKalfa 3554ci GPD", Version = "1.0",
                ModelName = "Kyocera TASKalfa 3554ci GPD", InfName = "OEMSETUP.INF", InfPath = newInf, NeedsDownload = false,
                ShortSource = "From the folder you chose", FooterSource = "Kyocera, from the folder you chose"
            };
            var plan = await InstallPlanAsync(adapter, device, manual);

            Assert.True(plan.CanStart);
            Assert.Equal("Add printer", plan.PrimaryLabel);
            Assert.Equal(new[] { "driver", "install", "add", "verify" }, plan.ProgressSteps.Select(s => s.Key).ToArray());
            Assert.Equal("Checked the Kyocera driver", plan.Step("driver").DoneLabel);

            var result = await MakeFix(adapter, pnputil, snapshots, fetch).RunAsync(new FixRunContext { Plan = plan });

            Assert.True(result.Success);
            Assert.Empty(fetch.Calls);
            Assert.Contains(pnputil.Calls, c => c.StartsWith("stage:") && c.EndsWith("OEMSETUP.INF"));
            var q = Assert.Single(adapter.Queues);
            Assert.Equal("Second Floor Kyocera TASKalfa", q.Name);
            Assert.Equal("Kyocera TASKalfa 3554ci GPD", q.DriverName);
            Assert.Equal("IP_192.168.1.62", q.PortName);
            Assert.Equal("192.168.1.62", q.IpAddress);
            Assert.Equal(new[] { "register-driver:Kyocera TASKalfa 3554ci GPD", "add-port:IP_192.168.1.62:192.168.1.62", "add-queue:Second Floor Kyocera TASKalfa:Kyocera TASKalfa 3554ci GPD:IP_192.168.1.62" },
                adapter.Calls.Where(c => !c.StartsWith("update-queue")).ToArray());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task InstallRun_NameAndPortCollisions_AddsWithNumberedNameAndPortAndLeavesOtherPrinter()
    {
        var dir = Fixtures.NewTempDir("pt-install-collide");
        try
        {
            var newInf = WriteInf(dir, "hpcu360u.inf");
            var other = Fixtures.Hp("Lab HP LaserJet");
            var adapter = new FakePrintAdapter(new[] { other });
            adapter.Ports["IP_192.168.1.61"] = new PortDetails { Name = "IP_192.168.1.61", IpAddress = "192.168.1.99", PortNumber = 9100, ProtocolNumber = 1 };
            var pnputil = new FakePnputil();
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var device = Device();
            var manual = new DriverCandidate
            {
                Source = DriverSourceKind.Manual, Brand = "HP", DisplayName = "HP Universal Printing PCL 6", Version = "8.2.0.26819",
                ModelName = "HP Universal Printing PCL 6", InfName = "hpcu360u.inf", InfPath = newInf, NeedsDownload = false,
                ShortSource = "From the folder you chose", FooterSource = "HP, from the folder you chose"
            };
            var plan = await InstallPlanAsync(adapter, device, manual);
            Assert.Equal("Lab HP LaserJet (2)", plan.TargetQueueName);
            Assert.Equal("IP_192.168.1.61-2", plan.TargetPortName);

            var result = await MakeFix(adapter, pnputil, snapshots, new FakeFetch()).RunAsync(new FixRunContext { Plan = plan });

            Assert.True(result.Success);
            Assert.Equal(2, adapter.Queues.Count);
            var added = adapter.Queues.Single(q => q.Name == "Lab HP LaserJet (2)");
            Assert.Equal("IP_192.168.1.61-2", added.PortName);
            Assert.Equal("192.168.1.61", added.IpAddress);
            var original = adapter.Queues.Single(q => q.Name == "Lab HP LaserJet");
            Assert.Equal("192.168.1.40", original.IpAddress);
            Assert.Equal("192.168.1.99", adapter.Ports["IP_192.168.1.61"].IpAddress);
            Assert.Equal("192.168.1.61", adapter.Ports["IP_192.168.1.61-2"].IpAddress);
            Assert.DoesNotContain(adapter.Calls, c => c.StartsWith("remove-queue") || c.StartsWith("remove-port"));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---------- Inventory classification of IPP queues ----------

    [Fact]
    public void Inventory_Classify_IppUrlPortIsANetworkPrinter()
    {
        var q = new PrinterQueue
        {
            Name = "Copy Room Xerox VersaLink", PortName = "http://192.168.1.60:631/ipp/print", DriverName = "Microsoft IPP Class Driver",
            Connection = ConnectionKind.Local,
            Driver = new DriverDetails { Name = "Microsoft IPP Class Driver", Manufacturer = "Microsoft", Version = "10.0.26100.1", Inbox = true },
            Port = new PortDetails
            {
                Name = "http://192.168.1.60:631/ipp/print", Monitor = "IPP Port", Protocol = "IPP (TCP)", ProtocolNumber = 1, PortNumber = 631,
                IpAddress = PrinterDiscovery.IppHostFromPortName("http://192.168.1.60:631/ipp/print")
            }
        };
        InventoryService.Classify(q);

        Assert.Equal(ConnectionKind.Network, q.Connection);
        Assert.Equal("192.168.1.60", q.IpAddress);
        Assert.False(q.Wsd);
        Assert.Equal("IPP (TCP)", q.Port.Protocol);
        Assert.Equal(631, q.Port.PortNumber);
        Assert.Equal("Xerox", q.Brand);
        Assert.True(q.Driver.Generic);
    }
}
