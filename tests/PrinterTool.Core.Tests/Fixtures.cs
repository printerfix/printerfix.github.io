using PrinterTool.Core;
using PrinterTool.Core.Models;
using PrinterTool.Core.Services;

namespace PrinterTool.Core.Tests;

public static class Fixtures
{
    public static string NewTempDir(string prefix = "pt-test")
    {
        var dir = Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static PrinterQueue Hp(string name = "Front Desk HP LaserJet", string? infPath = null)
    {
        const string driver = "HP Universal Printing PCL 6";
        var port = new PortDetails { Name = "IP_192.168.1.40", IpAddress = "192.168.1.40", PortNumber = 9100, ProtocolNumber = 1, Protocol = "Raw (TCP)", Monitor = "TCP/IP port", SnmpEnabled = true, SnmpCommunity = "public" };
        return new PrinterQueue
        {
            Id = AppPaths.PrinterKey(name), Name = name, PortName = port.Name, DriverName = driver, Shared = true, ShareName = "FrontDesk-HP",
            Published = false, Location = "Reception", Comment = "Front desk", PrintProcessor = "winprint", DataType = "RAW", Priority = 5, KeepPrintedJobs = true,
            PermissionSddl = "D:(A;;FA;;;BA)", Connection = ConnectionKind.Network, IpAddress = "192.168.1.40", Brand = "HP", Model = "HP LaserJet Pro M404dn",
            Config = new PrintConfiguration { DuplexingMode = "TwoSidedLongEdge", PaperSize = "A4", Color = true, Collate = true },
            Driver = new DriverDetails { Name = driver, Manufacturer = "HP", Version = "61.360.01.26819", DriverDate = new DateTime(2026, 5, 20), DriverDateText = "20 May 2026", InfPath = infPath ?? @"C:\DriverStore\hpcu360u.inf", OriginalInfName = "hpcu360u.inf", Environment = "Windows x64" },
            Port = port, PrinterStatusText = "Idle"
        };
    }

    public static PrinterQueue StuckHp(string name = "Accounts HP LaserJet 4250")
    {
        var q = Hp(name);
        q.PortName = "IP_192.168.1.50"; q.IpAddress = "192.168.1.50";
        q.Port.Name = "IP_192.168.1.50"; q.Port.IpAddress = "192.168.1.50";
        q.DriverName = "HP LaserJet 4250 PCL 6"; q.Driver.Name = q.DriverName; q.Driver.OriginalInfName = "hp4250.inf"; q.Driver.InfPath = @"C:\DriverStore\hp4250.inf"; q.Driver.Version = "4.0.0.1";
        q.Model = "HP LaserJet 4250"; q.Shared = false; q.ShareName = ""; q.Id = AppPaths.PrinterKey(name);
        q.Jobs.Add(new PrintJobInfo { Id = 42, Document = "Invoice-2291.pdf", Status = "Error - Printing", SubmittedAt = DateTime.Now.AddMinutes(-25), Pages = 3 });
        return q;
    }

    public static PrinterQueue WsdXerox(string name = "Xerox VersaLink C405")
    {
        const string portName = "WSD-3f9a2c1b-4d5e-6f70-8a9b-0c1d2e3f4a5b";
        return new PrinterQueue
        {
            Id = AppPaths.PrinterKey(name), Name = name, PortName = portName, DriverName = "Xerox VersaLink C405 PS", Shared = false,
            Connection = ConnectionKind.Network, Wsd = true, IpAddress = null, Brand = "Xerox", Model = "Xerox VersaLink C405",
            Config = new PrintConfiguration { DuplexingMode = "OneSided", PaperSize = "Letter", Color = true, Collate = true },
            Driver = new DriverDetails { Name = "Xerox VersaLink C405 PS", Manufacturer = "Xerox", Version = "7.5.1", InfPath = @"C:\DriverStore\xeroxc405.inf", OriginalInfName = "xeroxc405.inf", Environment = "Windows x64" },
            Port = new PortDetails { Name = portName, Monitor = "WSD Port", Protocol = "Windows network discovery (WSD)", Wsd = true, ProtocolNumber = 0, SnmpEnabled = false }
        };
    }

    public static PrinterQueue OfflineHp(string name = "Lab HP LaserJet")
    {
        var q = Hp(name);
        q.PortName = "IP_192.168.1.77"; q.IpAddress = "192.168.1.77";
        q.Port.Name = "IP_192.168.1.77"; q.Port.IpAddress = "192.168.1.77";
        q.Offline = true; q.Shared = false; q.ShareName = ""; q.Id = AppPaths.PrinterKey(name); q.Model = "HP LaserJet Pro M428fdw";
        return q;
    }

    public static PrinterQueue UsbKyocera(string name = "Receiving Kyocera TASKalfa")
    {
        return new PrinterQueue
        {
            Id = AppPaths.PrinterKey(name), Name = name, PortName = "USB001", DriverName = "Kyocera TASKalfa 3554ci KX", Shared = false,
            Connection = ConnectionKind.Usb, Brand = "Kyocera", Model = "TASKalfa 3554ci",
            Config = new PrintConfiguration { DuplexingMode = "TwoSidedShortEdge", PaperSize = "A4", Color = true, Collate = false },
            Driver = new DriverDetails { Name = "Kyocera TASKalfa 3554ci KX", Manufacturer = "Kyocera", Version = "8.7.0917.0", InfPath = @"C:\DriverStore\oemsetup.inf", OriginalInfName = "oemsetup.inf", Environment = "Windows x64" },
            Port = new PortDetails { Name = "USB001", Monitor = "USB Monitor", Protocol = "USB", ProtocolNumber = 0, SnmpEnabled = false }
        };
    }

    public static PrinterQueue ConnectionHp(string name = "Print Room HP Color LaserJet")
    {
        const string share = @"\\PRINTSRV01\HP-Color";
        return new PrinterQueue
        {
            Id = AppPaths.PrinterKey(name), Name = name, PortName = share, DriverName = "HP Color LaserJet Pro MFP M479", Shared = false,
            Connection = ConnectionKind.SharedFromAnotherPc, SharePath = share, SharedFrom = "PRINTSRV01", Brand = "HP", Model = "HP Color LaserJet Pro MFP M479",
            Location = "Print Room", Comment = "Shared printer",
            Config = new PrintConfiguration { DuplexingMode = "TwoSidedLongEdge", PaperSize = "Letter", Color = true, Collate = true },
            Driver = new DriverDetails { Name = "HP Color LaserJet Pro MFP M479", Manufacturer = "HP", Version = "61.1.0", InfPath = @"C:\DriverStore\hpm479.inf", OriginalInfName = "hpm479.inf", Environment = "Windows x64" },
            Port = new PortDetails { Name = share, Monitor = "Shared printer", Protocol = "Shared printer", ProtocolNumber = 0, SnmpEnabled = false }
        };
    }

    public static PrinterQueue XeroxLocal(string name = "Xerox WorkCentre 7855")
    {
        return new PrinterQueue
        {
            Id = AppPaths.PrinterKey(name), Name = name, PortName = "XEROX001:", DriverName = "Xerox WorkCentre 7855 PS", Shared = false,
            Connection = ConnectionKind.Local, Brand = "Xerox", Model = "Xerox WorkCentre 7855",
            Config = new PrintConfiguration { DuplexingMode = "OneSided", PaperSize = "Letter", Color = false, Collate = true },
            Driver = new DriverDetails { Name = "Xerox WorkCentre 7855 PS", Manufacturer = "Xerox", Version = "5.0.0", InfPath = @"C:\DriverStore\xerox7855.inf", OriginalInfName = "xerox7855.inf", Environment = "Windows x64" },
            Port = new PortDetails { Name = "XEROX001:", Monitor = "Local Port", Protocol = "Local Port", ProtocolNumber = 0, SnmpEnabled = false }
        };
    }

    public static PrinterQueue BrotherLaser(string name = "Reception Brother HL-L2370DW", string model = "HL-L2370DW", string driverName = "Brother HL-L2370DW series")
    {
        return new PrinterQueue
        {
            Id = AppPaths.PrinterKey(name), Name = name, PortName = "IP_192.168.1.49", DriverName = driverName, Shared = false,
            Connection = ConnectionKind.Network, IpAddress = "192.168.1.49", Brand = "Brother", Model = model,
            Config = new PrintConfiguration { DuplexingMode = "TwoSidedLongEdge", PaperSize = "A4", Color = false, Collate = true },
            Driver = new DriverDetails { Name = driverName, Manufacturer = "Brother", Version = "1.10.0.0", DriverDate = new DateTime(2022, 1, 12), DriverDateText = "12 January 2022", InfPath = @"C:\DriverStore\brupcb0a.inf", OriginalInfName = "BRUPCB0A.INF", Environment = "Windows x64" },
            Port = new PortDetails { Name = "IP_192.168.1.49", IpAddress = "192.168.1.49", PortNumber = 9100, ProtocolNumber = 1, Protocol = "Raw (TCP)", Monitor = "TCP/IP port", SnmpEnabled = true, SnmpCommunity = "public" },
            PrinterStatusText = "Idle"
        };
    }

    public static DriverCandidate SavedDriver(string? infPath = null, string displayName = "HP Universal Print Driver PCL 6", string version = "61.360.01.26819", string modelName = "HP Universal Printing PCL 6", string brand = "HP")
    {
        return new DriverCandidate
        {
            Source = DriverSourceKind.Saved, Brand = brand, DisplayName = displayName, Version = version, InfName = Path.GetFileName(infPath ?? "hpcu360u.inf"),
            ModelName = modelName, InfPath = infPath ?? @"C:\DriverStore\hpcu360u.inf", InstalledPath = infPath ?? @"C:\DriverStore\hpcu360u.inf",
            NeedsDownload = false, ShortSource = "Kept from this PC. Ready now.", FooterSource = "Your saved driver, kept on this PC"
        };
    }

    public static DriverCandidate DownloadDriver(CatalogEntry entry, string infPath, string modelName, string displayName = "HP Universal Print Driver PCL 6", string version = "8.2.0.26819")
    {
        return new DriverCandidate
        {
            Source = DriverSourceKind.Catalog, Brand = entry.Brand, DisplayName = displayName, Version = version, InfName = Path.GetFileName(infPath),
            ModelName = modelName, InfPath = infPath, InstalledPath = "", NeedsDownload = true, CatalogEntry = entry, SizeBytes = 21164147,
            ShortSource = "From the online driver list (updated 2026-12-21)", FooterSource = "HP, from the online driver list (updated 2026-12-21)"
        };
    }

    public sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) { _handler = handler; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(_handler(request));
    }
}
