using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using PrinterTool.Core;
using PrinterTool.Core.Adapters;
using PrinterTool.Core.Drivers;
using PrinterTool.Core.Models;
using PrinterTool.Core.Services;
using Xunit;

namespace PrinterTool.Core.Tests;

public class CoreTests
{
    [Theory]
    [InlineData("192.168.1.40", true)]
    [InlineData(" 10.0.0.5 ", true)]
    [InlineData("1.1.1.1", true)]
    [InlineData("", false)]
    [InlineData("256.1.1.1", false)]
    [InlineData("192.168.1", false)]
    [InlineData("192.168.1.1.1", false)]
    [InlineData("0.1.2.3", false)]
    [InlineData("printer.local", false)]
    [InlineData("192.168.01.5", true)]
    public void IpValidator_ChecksIpv4(string value, bool expected) => Assert.Equal(expected, IpAddressValidator.IsValid(value));

    [Fact]
    public void PlainText_DescribesConnectionsAndWsd()
    {
        var wsd = Fixtures.WsdXerox();
        Assert.Contains("fixed network address", PlainText.ConnectionDescription(wsd, false));
        var conn = Fixtures.ConnectionHp();
        Assert.Contains("shared from PRINTSRV01", PlainText.ConnectionDescription(conn, false));
        var usb = Fixtures.UsbKyocera();
        Assert.Contains("USB", PlainText.ConnectionDescription(usb, false));
    }

    [Theory]
    [InlineData("1.10.1.0", "01.10.01.0", true)]
    [InlineData("8.7.0917", "8.7.0917.0", true)]
    [InlineData("2814751477606408", "10.0.26100.10248", true)]
    [InlineData("281474976710657", "1.0.0.1", true)]
    [InlineData("1.10.0.0", "1.10.1.0", false)]
    [InlineData("", "1.10.1.0", false)]
    [InlineData("custom-build", "custom-build", true)]
    public void DriverVersions_ComparesDottedAndPackedValues(string installed, string catalog, bool same) =>
        Assert.Equal(same, DriverVersions.Same(installed, catalog));

    [Fact]
    public void PlainText_HealthyDescription_ReportsListedDriverUpdate()
    {
        var q = Fixtures.BrotherLaser();
        q.CatalogMatch = new CatalogEntry
        {
            Id = "brother-universal-pcl-win-x64", Brand = "Brother",
            Driver = new CatalogDriver { DisplayName = "Brother Universal Printer Driver for PCL", Version = "1.10.1.0" }
        };
        Assert.Contains("The driver list offers Brother Universal Printer Driver for PCL, version 1.10.1.0.", PlainText.HealthyDescription(q));
        q.Driver.Version = "01.10.01.0";
        Assert.Contains("up to date", PlainText.HealthyDescription(q));
    }

    [Fact]
    public void Classify_RecognizesAllConnectionTypes()
    {
        var wsd = Fixtures.WsdXerox(); wsd.Connection = ConnectionKind.Local; wsd.Wsd = false;
        InventoryService.Classify(wsd);
        Assert.Equal(ConnectionKind.Network, wsd.Connection);
        Assert.True(wsd.Wsd);
        Assert.Equal("Xerox", wsd.Brand);

        var conn = Fixtures.ConnectionHp(); conn.Connection = ConnectionKind.Local;
        InventoryService.Classify(conn);
        Assert.Equal(ConnectionKind.SharedFromAnotherPc, conn.Connection);
        Assert.Equal(@"\\PRINTSRV01\HP-Color", conn.SharePath);
        Assert.Equal("PRINTSRV01", conn.SharedFrom);

        var usb = Fixtures.UsbKyocera(); usb.Connection = ConnectionKind.Local;
        InventoryService.Classify(usb);
        Assert.Equal(ConnectionKind.Usb, usb.Connection);
        Assert.Equal("Kyocera", usb.Brand);

        var hp = Fixtures.Hp(); hp.Connection = ConnectionKind.Local;
        InventoryService.Classify(hp);
        Assert.Equal(ConnectionKind.Network, hp.Connection);
        Assert.Equal("192.168.1.40", hp.IpAddress);
        Assert.False(hp.Wsd);

        var brother = Fixtures.BrotherLaser(); brother.Brand = "";
        InventoryService.Classify(brother);
        Assert.Equal("Brother", brother.Brand);
    }

    [Fact]
    public async Task Inventory_EvaluatesStatusesAndAddsRemovedQueues()
    {
        var dir = Fixtures.NewTempDir();
        try
        {
            var hp = Fixtures.Hp();
            var stuck = Fixtures.StuckHp();
            var offline = Fixtures.OfflineHp();
            var wsd = Fixtures.WsdXerox();
            var conn = Fixtures.ConnectionHp();
            var adapter = new FakePrintAdapter(new[] { hp, stuck, offline, wsd, conn });
            var pnputil = new FakePnputil();
            pnputil.Seed("oem10.inf", "hpcu360u.inf");
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var probe = new FakeProbe { Handler = (addr, _) => addr != "192.168.1.77" };
            var catalog = new FakeCatalog();
            var svc = new InventoryService(adapter, snapshots, probe, catalog, new NullLog());

            var result = await svc.GetInventoryAsync();
            Assert.Null(result.LoadError);
            Assert.Equal(5, result.Printers.Count);
            Assert.Equal(QueueStatus.Stuck, result.Printers.Single(p => p.Name == stuck.Name).Status);
            Assert.Contains("1 job stuck", result.Printers.Single(p => p.Name == stuck.Name).Flag);
            Assert.Equal(QueueStatus.Offline, result.Printers.Single(p => p.Name == offline.Name).Status);
            Assert.Equal(QueueStatus.Attention, result.Printers.Single(p => p.Name == wsd.Name).Status);
            Assert.Equal("Uses Windows network discovery", result.Printers.Single(p => p.Name == wsd.Name).Flag);
            Assert.Equal(QueueStatus.Ready, result.Printers.Single(p => p.Name == conn.Name).Status);
            Assert.Equal(QueueStatus.Attention, result.Printers.Single(p => p.Name == hp.Name).Status);
            Assert.Equal("No recent driver listed", result.Printers.Single(p => p.Name == hp.Name).Flag);
            Assert.Equal(QueueStatus.Attention, result.Printers[0].Status);
            Assert.Equal(hp.Name, result.Printers[0].Name);

            // Capture a snapshot for a queue that is not in the live list: it must appear as removed.
            var ghost = Fixtures.Hp("Old Storage HP LaserJet");
            ghost.Driver.InfPath = @"C:\DriverStore\hpcu360u.inf";
            var snap = await snapshots.CaptureAsync(ghost, null, null, true);
            Assert.True(File.Exists(Path.Combine(snap.Folder, "snapshot.json")));
            snap.Journal!.Status = "Completed"; snap.Mode = "Removed only";
            await snapshots.SaveJournalAsync(snap, snap.Journal);
            await snapshots.UpdateOutcomeAsync(snap, "Removed only", "No reinstall", snap.Journal);

            using var cts = new CancellationTokenSource();
            var result2 = await svc.GetInventoryAsync();
            var removed = result2.Printers.Single(p => p.Name == "Old Storage HP LaserJet");
            Assert.True(removed.Removed);
            Assert.Equal(QueueStatus.Removed, removed.Status);
            Assert.NotNull(removed.LatestSnapshot);
            Assert.Contains("Removed from this PC", removed.ConnectionLabel);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Snapshot_ExportsDriverAndRecordsOutcomes()
    {
        var dir = Fixtures.NewTempDir();
        try
        {
            var hp = Fixtures.Hp();
            var pnputil = new FakePnputil();
            pnputil.Seed("oem10.inf", "hpcu360u.inf");
            var snaps = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var check = await snaps.CheckDriverBackupAsync(hp);
            Assert.True(check.CanSave);
            Assert.Equal("oem10.inf", check.PublishedName);

            var snap = await snaps.CaptureAsync(hp, null, null, true);
            Assert.True(snap.DriverExported);
            Assert.True(Directory.Exists(snap.ExportedDriverFolder));
            Assert.NotEmpty(Directory.EnumerateFiles(snap.ExportedDriverFolder!, "*.inf"));
            Assert.Empty(snap.Queue.Jobs);
            Assert.Equal("Running", snap.Journal!.Status);

            snap.Journal.Status = "Failed";
            snap.Journal.FailedStepIndex = 2;
            snap.Journal.ErrorMessage = "Boom";
            await snaps.SaveJournalAsync(snap, snap.Journal);
            var unfinished = await snaps.FindUnfinishedAsync();
            Assert.Single(unfinished);
            var log = await snaps.ReadLogAsync(unfinished[0]);
            Assert.Contains("FAIL Boom", log);

            await snaps.UpdateOutcomeAsync(snap, "Repair stopped", "Roll back or try again", snap.Journal);
            Assert.Equal("Repair stopped", snap.Mode);
            var reloaded = await snaps.GetLatestAsync(AppPaths.PrinterKey(hp.Name));
            Assert.NotNull(reloaded);
            Assert.Equal("Repair stopped", reloaded!.Mode);
            Assert.Equal(2, reloaded.Journal!.FailedStepIndex);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Snapshot_InboxDriverAndExportFailure()
    {
        var dir = Fixtures.NewTempDir();
        try
        {
            var inbox = Fixtures.XeroxLocal();
            inbox.Driver.Inbox = true;
            var pnputil = new FakePnputil();
            var snaps = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var check = await snaps.CheckDriverBackupAsync(inbox);
            Assert.True(check.IsInbox);
            Assert.True(check.CanSave);
            var snap = await snaps.CaptureAsync(inbox, null, null, true);
            Assert.False(snap.DriverExported);

            var hp = Fixtures.Hp();
            var p2 = new FakePnputil { FailExports = true };
            p2.Seed("oem10.inf", "hpcu360u.inf");
            var snaps2 = new SnapshotService(p2, new NullLog(), Path.Combine(dir, "snapshots2"));
            var snap2 = await snaps2.CaptureAsync(hp, null, null, true);
            Assert.False(snap2.DriverExported);
            Assert.True(snap2.DriverExportFailed);
            Assert.Contains("cannot be saved", snap2.DriverExportMessage);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Catalog_LoadsSignedCatalogMatchesAndResolves()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "catalog");
        var svc = new DriverCatalogService(dir, null, new NullLog());
        var catalog = await svc.LoadAsync();
        Assert.Equal(4, catalog.Entries.Count);
        Assert.Contains(catalog.Entries, e => e.Id == "hp-upd-pcl6-win11-x64");
        Assert.Contains(catalog.Entries, e => e.Id == "brother-universal-pcl-win-x64");

        var oldOs = Environment.GetEnvironmentVariable("PRINTERTOOL_OS_FAMILY");
        try
        {
            Environment.SetEnvironmentVariable("PRINTERTOOL_OS_FAMILY", "11");
            var hp = Fixtures.Hp();
            Assert.Equal("hp-upd-pcl6-win11-x64", svc.Match(hp)?.Id);
            var resolved = svc.Resolve(hp);
            Assert.NotNull(resolved);
            Assert.True(resolved!.NeedsDownload);
            Assert.Equal("HP Universal Printing PCL 6", resolved.ModelName);
            Assert.True(resolved.InfPath == "");

            var upToDate = Fixtures.Hp();
            upToDate.Driver.Version = "8.2.0.26819";
            var same = svc.Resolve(upToDate);
            Assert.NotNull(same);
            Assert.False(same!.NeedsDownload);
            Assert.Equal(upToDate.Driver.InfPath, same.InfPath);

            var kyocera = Fixtures.UsbKyocera();
            kyocera.Driver.Version = "8.7.0917";
            var k = svc.Resolve(kyocera);
            Assert.NotNull(k);
            Assert.Equal("Kyocera TASKalfa 3554ci KX", k!.ModelName);
            Assert.False(k.NeedsDownload);

            var brother = Fixtures.BrotherLaser();
            Assert.Equal("brother-universal-pcl-win-x64", svc.Match(brother)?.Id);
            var brotherResolved = svc.Resolve(brother);
            Assert.NotNull(brotherResolved);
            Assert.True(brotherResolved!.NeedsDownload);
            Assert.Equal("Brother Mono Universal Printer (PCL)", brotherResolved.ModelName);
            Assert.Equal("1.10.1.0", brotherResolved.Version);
            Assert.Equal(12202928, brotherResolved.SizeBytes);

            var brotherCurrent = Fixtures.BrotherLaser();
            brotherCurrent.Driver.Version = "01.10.01.0";
            var brotherSame = svc.Resolve(brotherCurrent);
            Assert.NotNull(brotherSame);
            Assert.False(brotherSame!.NeedsDownload);
            var brotherPacked = Fixtures.BrotherLaser();
            brotherPacked.Driver.Version = "1.10.1.0";
            Assert.False(svc.Resolve(brotherPacked)!.NeedsDownload);

            var brotherInkjet = Fixtures.BrotherLaser("Reception Brother MFC-J5330DW", "MFC-J5330DW", "Brother MFC-J5330DW series");
            Assert.Null(svc.Match(brotherInkjet));

            Environment.SetEnvironmentVariable("PRINTERTOOL_OS_FAMILY", "10");
            Assert.Equal("hp-upd-pcl6-win10-x64", svc.Match(hp)?.Id);
            Assert.Equal("brother-universal-pcl-win-x64", svc.Match(brother)?.Id);

            var xerox = Fixtures.XeroxLocal();
            Assert.Null(svc.Match(xerox));
        }
        finally { Environment.SetEnvironmentVariable("PRINTERTOOL_OS_FAMILY", oldOs); }
    }

    [Fact]
    public async Task Catalog_BrotherEntryMatchesOnlyListedMonochromePclModels()
    {
        var svc = new DriverCatalogService(Path.Combine(AppContext.BaseDirectory, "catalog"), null, new NullLog());
        await svc.LoadAsync();
        var oldOs = Environment.GetEnvironmentVariable("PRINTERTOOL_OS_FAMILY");
        try
        {
            Environment.SetEnvironmentVariable("PRINTERTOOL_OS_FAMILY", "11");
            // Models from Brother's "Supported models of Universal Printer Driver for PCL" page.
            var supported = new[]
            {
                "DCP-8110DN", "DCP-8150DN", "DCP-8155DN", "DCP-L2540DW", "DCP-L2550DW", "DCP-L2640DW", "DCP-L2647DW", "DCP-L5500DN", "DCP-L5510DN", "DCP-L5600DN", "DCP-L5650DN",
                "HL-2270DW", "HL-2280DW", "HL-5440D", "HL-5450DN", "HL-5470DW", "HL-5470DWT", "HL-6180DW", "HL-6180DWT", "HL-EX415DW",
                "HL-L2360DW", "HL-L2370DW(XL)", "HL-L2379DW", "HL-L2380DW", "HL-L2395DW", "HL-L2460DW(XL)", "HL-L2480DW", "HL-L2865DW", "HL-L5000D", "HL-L5100DN", "HL-L5200DW(T)", "HL-L5210DN", "HL-L5210DW(T)", "HL-L5215DW",
                "HL-L6200DW(T)", "HL-L6210DW(T)", "HL-L6217DW", "HL-L6250DW", "HL-L6300DW", "HL-L6310DW", "HL-L6400DW(T)", "HL-L6415DW(T)", "HL-S7000DN",
                "MFC-7860DW", "MFC-8510DN", "MFC-8710DW", "MFC-8810DW", "MFC-8910DW", "MFC-8950DW", "MFC-8950DWT", "MFC-EX915DW",
                "MFC-L2720DW", "MFC-L2730DW", "MFC-L2740DW", "MFC-L2750DW(XL)", "MFC-L2759DW", "MFC-L2900DW(XL)", "MFC-L2980DW", "MFC-L5700DW", "MFC-L5705DW", "MFC-L5710DN", "MFC-L5710DW", "MFC-L5715DW", "MFC-L5717DW", "MFC-L5800DW", "MFC-L5850DW", "MFC-L5900DW", "MFC-L5915DW", "MFC-L6700DW", "MFC-L6750DW", "MFC-L6800DW", "MFC-L6810DW", "MFC-L6900DW", "MFC-L6915DW"
            };
            foreach (var model in supported)
            {
                var q = Fixtures.BrotherLaser($"Reception Brother {model}", model, $"Brother {model} series");
                Assert.Equal("brother-universal-pcl-win-x64", svc.Match(q)?.Id);
            }
            // Unlisted mono host-based models, inkjets, colour lasers, and scanners must not get the mono PCL driver.
            var unsupported = new[] { "HL-L2350DW", "MFC-L2710DW", "MFC-J5330DW", "DCP-T310", "HL-L8360CDW", "MFC-L8900CDW", "MFC-L3770CDW", "ADS-2700W", "HL-L2370DWX" };
            foreach (var model in unsupported)
            {
                var q = Fixtures.BrotherLaser($"Reception Brother {model}", model, $"Brother {model} series");
                Assert.Null(svc.Match(q));
            }
        }
        finally { Environment.SetEnvironmentVariable("PRINTERTOOL_OS_FAMILY", oldOs); }
    }

    [Fact]
    public async Task Catalog_RejectsTamperedAndInvalidCatalogs()
    {
        var src = Path.Combine(AppContext.BaseDirectory, "catalog");
        var dir = Fixtures.NewTempDir("pt-cat");
        try
        {
            var json = File.ReadAllText(Path.Combine(src, "drivers.json"));
            var sigText = File.ReadAllText(Path.Combine(src, "drivers.json.sig"));
            Assert.True(CatalogSignature.Verify(Encoding.UTF8.GetBytes(json), Convert.FromBase64String(sigText.Trim())));
            Assert.False(CatalogSignature.Verify(Encoding.UTF8.GetBytes(json.Replace("2026.12.2", "2026.12.3")), Convert.FromBase64String(sigText.Trim())));

            File.WriteAllText(Path.Combine(dir, "drivers.json"), json.Replace("2026.12.2", "2026.12.3"));
            File.WriteAllText(Path.Combine(dir, "drivers.json.sig"), sigText);
            var svc = new DriverCatalogService(dir, null, new NullLog());
            await Assert.ThrowsAsync<InvalidDataException>(() => svc.LoadAsync());
        }
        finally { Directory.Delete(dir, true); }

        Assert.Throws<InvalidDataException>(() => DriverCatalogService.ParseAndValidate("{\"schemaVersion\":1,\"catalogVersion\":\"x\",\"entries\":[]}"));
        Assert.Throws<InvalidDataException>(() => DriverCatalogService.ParseAndValidate("not json"));
        var valid = @"{
          ""schemaVersion"": 1, ""catalogVersion"": ""t"", ""generatedAt"": ""2026-01-01T00:00:00Z"",
          ""entries"": [{ ""id"": ""a"", ""brand"": ""HP"", ""windows"": [""11""], ""arch"": ""x64"", ""rank"": 1,
            ""match"": { ""driverNameRegex"": ""HP"", ""modelRegex"": ""LaserJet"" },
            ""driver"": { ""displayName"": ""HP UPD"", ""version"": ""1"", ""url"": ""https://ftp.hp.com/x.zip"", ""sha256"": """ + new string('a', 64) + @""", ""sizeBytes"": 10, ""archive"": ""zip"", ""infName"": ""a.inf"", ""model"": { ""literal"": ""HP Universal Printing PCL 6"" } } }]
        }";
        Assert.Equal(1, DriverCatalogService.ParseAndValidate(valid).Entries.Count);
        Assert.Throws<InvalidDataException>(() => DriverCatalogService.ParseAndValidate(valid.Replace("https://ftp.hp.com/x.zip", "https://evil.example/x.zip")));
        Assert.Throws<InvalidDataException>(() => DriverCatalogService.ParseAndValidate(valid.Replace(new string('a', 64), "xyz")));
        Assert.Throws<InvalidDataException>(() => DriverCatalogService.ParseAndValidate(valid.Replace("\"id\": \"a\"", "\"id\": \"\"") .Replace("[\n", "[\n")));
    }

    [Fact]
    public void InfParser_ParsesSectionsStringsModelsAndFiles()
    {
        var inf = "[Version]\r\nSignature=\"$Windows NT$\"\r\nProvider=%V%\r\nClass=Printer\r\nDriverVer=09/17/2026,8.7.0917.0\r\nCatalogFile=oemsetup.cat\r\n[Strings]\r\nV=\"KYOCERA Document Solutions Inc.\"\r\n[Manufacturer]\r\n%V%=KYO,NTamd64\r\n[KYO.NTamd64]\r\n\"Kyocera TASKalfa 3554ci KX\"=INSTALL\r\n%MODEL%=INSTALL\r\n[Strings]\r\nMODEL=\"Kyocera ECOSYS M3860idn KX\"\r\n[SourceDisksNames]\r\n1=\"CD\",,,\r\n2=\"Core\",oemsetup.cab,,\r\n[SourceDisksFiles]\r\nmain.gpd=1\r\nhelper.dll=1\r\ncompressed.DLL=1\r\noptional.exe=1,\\TOOLS\r\n[INSTALL]\r\nCopyFiles=@main.gpd\r\n";
        var parsed = InfParser.ParseText(inf, @"C:\pkg\64bit\OEMSETUP.INF");
        Assert.Equal("KYOCERA Document Solutions Inc.", parsed.Provider);
        Assert.Equal("Printer", parsed.ClassName);
        Assert.Equal("8.7.0917.0", parsed.DriverVersion);
        Assert.Equal(new DateTime(2026, 9, 17), parsed.DriverDate);
        Assert.Contains("Kyocera TASKalfa 3554ci KX", parsed.Models);
        Assert.Contains("Kyocera ECOSYS M3860idn KX", parsed.Models);
        Assert.Equal(2, parsed.Models.Count);
        Assert.Contains("oemsetup.cab", parsed.PackageCabs);
        Assert.Contains("oemsetup.cat", parsed.RequiredFiles);
        Assert.DoesNotContain("optional.exe", parsed.RequiredFiles);

        Assert.Equal("Kyocera TASKalfa 3554ci KX", InfParser.ResolveModel(new CatalogModelSpec { Template = "Kyocera ${deviceModel} KX" }, "TASKalfa 3554ci", parsed.Models));
        Assert.Null(InfParser.ResolveModel(new CatalogModelSpec { Template = "Kyocera ${deviceModel} KX" }, "Unknown Model", parsed.Models));
        Assert.Equal("Kyocera ECOSYS M3860idn KX", InfParser.ResolveModel(new CatalogModelSpec { Literal = "Kyocera ECOSYS M3860idn KX" }, "", parsed.Models));
        Assert.Equal("^hpcu\\d{3}\\.inf$", InfParser.WildcardToRegex("hpcu###.inf"));

        var root = Fixtures.NewTempDir("pt-inf");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "64bit"));
            var infPath = Path.Combine(root, "64bit", "OEMSETUP.INF");
            File.WriteAllText(infPath, inf);
            File.WriteAllText(Path.Combine(root, "64bit", "main.gpd"), "x");
            File.WriteAllText(Path.Combine(root, "64bit", "COMPRESSED.DL_"), "x");
            // helper.dll is missing, but the vendor cab is present in the package.
            File.WriteAllText(Path.Combine(root, "64bit", "oemsetup.cab"), "cab");
            File.WriteAllText(Path.Combine(root, "64bit", "oemsetup.cat"), "cat");
            var p2 = InfParser.Parse(infPath);
            Assert.Empty(InfParser.FindMissingRequiredFiles(p2, root));
            File.Delete(Path.Combine(root, "64bit", "oemsetup.cab"));
            Assert.Contains("helper.dll", InfParser.FindMissingRequiredFiles(p2, root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ManualScanner_FindsInfValidatesSignatureAndModels()
    {
        var root = Fixtures.NewTempDir("pt-manual");
        try
        {
            var infPath = Path.Combine(root, "oemsetup.inf");
            File.WriteAllText(infPath, "[Version]\r\nSignature=\"$Windows NT$\"\r\nProvider=\"HP\"\r\nClass=Printer\r\nDriverVer=05/20/2026,61.360.01.26819\r\n[Manufacturer]\r\nHP=Models,NTamd64\r\n[Models.NTamd64]\r\n\"HP LaserJet Test Printer\"=Install\r\n[SourceDisksFiles]\r\nmain.gpd=1\r\n");
            File.WriteAllText(Path.Combine(root, "main.gpd"), "x");
            var sig = new FakeSignatureVerifier();
            var scanner = new ManualDriverScanner(sig, new NullLog());
            var scan = await scanner.ScanAsync(root);
            Assert.Single(scan.Files);
            Assert.Equal("HP LaserJet Test Printer", scan.Files[0].DisplayName);
            Assert.True(scan.Files[0].SignatureValid);

            var candidate = await scanner.ValidateAsync(infPath, "HP LaserJet Test Printer", "HP LaserJet Test Printer", false);
            Assert.Equal(DriverSourceKind.Manual, candidate.Source);
            Assert.Equal("HP LaserJet Test Printer", candidate.ModelName);
            Assert.Equal("61.360.01.26819", candidate.Version);
            Assert.Equal("HP", candidate.Brand);

            sig.Handler = (_, _) => new SignatureCheckResult { Valid = false, Message = "The signer is not trusted." };
            var rejected = await Assert.ThrowsAsync<DriverValidationException>(() => scanner.ValidateAsync(infPath, null, null, false));
            Assert.Equal("Signature", rejected.Code);
            var accepted = await scanner.ValidateAsync(infPath, null, null, true);
            Assert.Equal("HP LaserJet Test Printer", accepted.ModelName);
            var scan2 = await scanner.ScanAsync(root);
            Assert.False(scan2.Files[0].SignatureValid);
            Assert.Contains("not trusted", scan2.Files[0].SignatureMessage);

            var empty = Fixtures.NewTempDir("pt-empty");
            var emptyScan = await scanner.ScanAsync(empty);
            Assert.Empty(emptyScan.Files);
            Assert.Contains("No printer driver file was found", emptyScan.Message);
            Directory.Delete(empty, true);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task DriverFetch_DownloadsVerifiesExtractsAndValidates()
    {
        var root = Fixtures.NewTempDir("pt-fetch");
        try
        {
            var infText = "[Version]\r\nSignature=\"$Windows NT$\"\r\nProvider=\"HP\"\r\nClass=Printer\r\nDriverVer=05/20/2026,61.360.01.26819\r\n[Manufacturer]\r\nHP=Models,NTamd64\r\n[Models.NTamd64]\r\n\"HP Universal Printing PCL 6\"=Install\r\n[SourceDisksFiles]\r\nmain.gpd=1\r\n";
            var zipPath = Path.Combine(root, "pkg.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                WriteEntry(zip, "driver/hpcu360u.inf", infText);
                WriteEntry(zip, "driver/main.gpd", "x");
            }
            var bytes = await File.ReadAllBytesAsync(zipPath);
            var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var entry = new CatalogEntry
            {
                Id = "hp-test", Brand = "HP", Windows = new() { "11" }, Arch = "x64", Rank = 100,
                Match = new CatalogMatch { DriverNameRegex = "HP", ModelRegex = "LaserJet" },
                Driver = new CatalogDriver
                {
                    DisplayName = "HP Universal Print Driver PCL 6", Version = "8.2.0.26819", DriverDate = "20 May 2026",
                    Url = "https://ftp.hp.com/driver.zip", Sha256 = sha, SizeBytes = bytes.Length, Archive = "zip", InfName = "driver/hpcu360u.inf",
                    Model = new CatalogModelSpec { Literal = "HP Universal Printing PCL 6" }
                }
            };
            var handler = new Fixtures.StubHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
            var service = new DriverFetchService(new FakeSignatureVerifier(), new NullLog(), handler);
            var acquired = await service.AcquireAsync(entry, "HP LaserJet Pro M404dn");
            Assert.Equal("HP Universal Printing PCL 6", acquired.ModelName);
            Assert.False(acquired.NeedsDownload);
            Assert.True(File.Exists(acquired.InfPath));
            Assert.Equal("driver/hpcu360u.inf", Path.GetRelativePath(acquired.Folder!, acquired.InfPath).Replace('\\', '/'));

            CatalogEntry Copy(CatalogDriver d) => new() { Id = entry.Id, Brand = entry.Brand, Windows = new List<string>(entry.Windows), Arch = entry.Arch, Rank = entry.Rank, Match = entry.Match, Driver = d };
            CatalogDriver CopyDriver() => new()
            {
                DisplayName = entry.Driver.DisplayName, Version = entry.Driver.Version, DriverDate = entry.Driver.DriverDate, Url = entry.Driver.Url,
                Sha256 = entry.Driver.Sha256, SizeBytes = entry.Driver.SizeBytes, Archive = entry.Driver.Archive, InfName = entry.Driver.InfName,
                Model = new CatalogModelSpec { Literal = entry.Driver.Model.Literal, Template = entry.Driver.Model.Template }
            };
            var badDriver = CopyDriver(); badDriver.Sha256 = new string('0', 64);
            var bad = Copy(badDriver);
            var svcBad = new DriverFetchService(new FakeSignatureVerifier(), new NullLog(), handler);
            var ex = await Assert.ThrowsAsync<DriverValidationException>(() => svcBad.AcquireAsync(bad, "HP LaserJet Pro M404dn"));
            Assert.Equal("Checksum", ex.Code);
            Assert.Equal("The driver download did not finish safely.", ex.Message);

            var badModelDriver = CopyDriver(); badModelDriver.Model = new CatalogModelSpec { Literal = "HP Model That Does Not Exist" };
            var badModel = Copy(badModelDriver);
            var svcModel = new DriverFetchService(new FakeSignatureVerifier(), new NullLog(), handler);
            var ex2 = await Assert.ThrowsAsync<DriverValidationException>(() => svcModel.AcquireAsync(badModel, "HP LaserJet Pro M404dn"));
            Assert.Equal("ModelNotFound", ex2.Code);

            var matchDir = Path.Combine(root, "x");
            Directory.CreateDirectory(matchDir);
            File.WriteAllText(Path.Combine(matchDir, "hpcu360u.inf"), "x");
            Assert.Equal(1, DriverFetchService.FindMatchingInfs(matchDir, "hpcu###u.inf").Count);
            var extractRoot = Path.Combine(root, "nested");
            Directory.CreateDirectory(Path.Combine(extractRoot, "64bit"));
            File.WriteAllText(Path.Combine(extractRoot, "64bit", "OEMSETUP.INF"), "x");
            Assert.Single(DriverFetchService.FindMatchingInfs(extractRoot, "64bit/OEMSETUP.INF"));
            Assert.Empty(DriverFetchService.FindMatchingInfs(extractRoot, "32bit/OEMSETUP.INF"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task DriverFetch_ExeArchiveUsesBundled7Zip()
    {
        var root = Fixtures.NewTempDir("pt-exe");
        try
        {
            var infText = "[Version]\r\nSignature=\"$Windows NT$\"\r\nProvider=\"Brother\"\r\nClass=Printer\r\nDriverVer=03/08/2022,01.10.01.0\r\n[Manufacturer]\r\nBrother=Models,NTamd64\r\n[Models.NTamd64]\r\n\"Brother Mono Universal Printer (PCL)\"=Install\r\n[SourceDisksFiles]\r\nmain.gpd=1\r\n";
            byte[] Pack(params (string Name, string Text)[] entries)
            {
                var path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".exe");
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
                    foreach (var e in entries) WriteEntry(zip, e.Name, e.Text);
                return File.ReadAllBytes(path);
            }
            CatalogEntry MakeEntry(byte[] data, string url) => new()
            {
                Id = "brother-test", Brand = "Brother", Windows = new() { "10", "11" }, Arch = "x64", Rank = 80,
                Match = new CatalogMatch { DriverNameRegex = "Brother", ModelRegex = "HL-" },
                Driver = new CatalogDriver
                {
                    DisplayName = "Brother Universal Printer Driver for PCL", Version = "1.10.1.0", DriverDate = "08 March 2022",
                    Url = url, Sha256 = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(), SizeBytes = data.Length, Archive = "exe",
                    InfName = "PCL/PCL/64/BRUPCB0A.INF", Model = new CatalogModelSpec { Literal = "Brother Mono Universal Printer (PCL)" }
                }
            };
            Fixtures.StubHandler Handler(byte[] data) => new(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(data) });

            var good = Pack(("PCL/PCL/64/BRUPCB0A.INF", infText), ("PCL/PCL/64/main.gpd", "x"));
            var service = new DriverFetchService(new FakeSignatureVerifier(), new NullLog(), Handler(good));
            var acquired = await service.AcquireAsync(MakeEntry(good, "https://download.brother.com/welcome/dlf107285/test.exe"), "HL-L2370DW");
            Assert.Equal("Brother Mono Universal Printer (PCL)", acquired.ModelName);
            Assert.True(File.Exists(acquired.InfPath));
            Assert.Equal("PCL/PCL/64/BRUPCB0A.INF", Path.GetRelativePath(acquired.Folder!, acquired.InfPath).Replace('\\', '/'));
            try { Directory.Delete(Directory.GetParent(acquired.Folder!)!.FullName, true); } catch { }

            var evil = Pack(("../evil.txt", "bad"));
            var svcEvil = new DriverFetchService(new FakeSignatureVerifier(), new NullLog(), Handler(evil));
            var ex = await Assert.ThrowsAsync<DriverValidationException>(() => svcEvil.AcquireAsync(MakeEntry(evil, "https://download.brother.com/welcome/dlf107285/evil.exe"), "HL-L2370DW"));
            Assert.Equal("Archive", ex.Code);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void DriverFetch_ZipSlipIsRejected()
    {
        var root = Fixtures.NewTempDir("pt-zip");
        try
        {
            var zipPath = Path.Combine(root, "evil.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                WriteEntry(zip, "../evil.txt", "bad");
            var dest = Path.Combine(root, "out");
            var ex = Assert.Throws<DriverValidationException>(() => DriverFetchService.ExtractZipSafe(zipPath, dest));
            Assert.Equal("Archive", ex.Code);
            Assert.False(File.Exists(Path.Combine(root, "evil.txt")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("HP", "HP LaserJet Pro MFP M428fdw", true)]
    [InlineData("HP", "HP LaserJet Pro M428fdw", true)]
    [InlineData("HP", "HP OfficeJet Pro 9730e", true)]
    [InlineData("HP", "HP PageWide Pro 477dw MFP", true)]
    [InlineData("HP", "HP DeskJet 1112", false)]
    [InlineData("HP", "HP OfficeJet Pro 8210", false)]
    [InlineData("HP", "HP LaserJet Pro M404dn", false)]
    [InlineData("HP", "HP LaserJet Enterprise M507dn", false)]
    [InlineData("HP", "HP PageWide Pro 552dw", false)]
    [InlineData("HP", "HP Color LaserJet Enterprise M554", false)]
    [InlineData("Canon", "imageRUNNER ADVANCE C5235", true)]
    [InlineData("Canon", "imageRUNNER 2630i", true)]
    [InlineData("Canon", "imageCLASS MF445dw", true)]
    [InlineData("Canon", "Color imageCLASS X MF1238", true)]
    [InlineData("Canon", "i-SENSYS MF445dw", true)]
    [InlineData("Canon", "MAXIFY MB5420", true)]
    [InlineData("Canon", "MAXIFY GX7020", true)]
    [InlineData("Canon", "PIXMA TS8320", true)]
    [InlineData("Canon", "PIXMA TS202", false)]
    [InlineData("Canon", "PIXMA TR150", false)]
    [InlineData("Canon", "PIXMA G5020", false)]
    [InlineData("Canon", "PIXMA G6020", true)]
    [InlineData("Canon", "imageCLASS LBP236dw", false)]
    [InlineData("Canon", "MAXIFY iB4120", false)]
    [InlineData("Canon", "PIXMA iP8720", false)]
    [InlineData("Canon", "i-SENSYS LBP236dw", false)]
    [InlineData("Kyocera", "TASKalfa 3554ci", true)]
    [InlineData("Kyocera", "ECOSYS M3860idn", true)]
    [InlineData("Kyocera", "ECOSYS MA2100cfx", true)]
    [InlineData("Kyocera", "ECOSYS P3150dn", false)]
    [InlineData("Kyocera", "ECOSYS FS-2100DN", false)]
    [InlineData("Brother", "MFC-L2750DW", true)]
    [InlineData("Brother", "DCP-L2540DW", true)]
    [InlineData("Brother", "HL-L2395DW", true)]
    [InlineData("Brother", "HL-L2390DW", true)]
    [InlineData("Brother", "HL-L3290CDW", true)]
    [InlineData("Brother", "HL-L2370DW", false)]
    [InlineData("Brother", "HL-L2350DW", false)]
    [InlineData("Xerox", "Xerox VersaLink C405", false)]
    [InlineData("Other", "Acme MFP 500", true)]
    public void ScannerSupport_DetectsMultifunctionPrinters(string brand, string model, bool expected) =>
        Assert.Equal(expected, ScannerSupport.IsMultifunction(brand, model, model));

    [Fact]
    public void ScannerSupport_MatchesInstalledScannersBySeriesName()
    {
        var devices = new List<ScanDeviceInfo>
        {
            new() { Name = "HP LaserJet Pro MFP M428f/M429f", Status = "OK" },
            new() { Name = "HP OfficeJet Pro 9010 series", Status = "OK" },
            new() { Name = "Canon MF440 Series", Status = "OK" },
            new() { Name = "Canon MF750C Series", Status = "OK" },
            new() { Name = "Canon TS8300 series _B9DA35000000", Status = "OK" },
            new() { Name = "Canon MB5400 series", Status = "OK" },
            new() { Name = "Canon imageRUNNER ADVANCE C5235", Status = "OK" },
            new() { Name = "KYOCERA ECOSYS M3860idn", Status = "OK" },
            new() { Name = "Brother MFC-L2750DW series", Status = "OK" },
            new() { Name = "Brother HL-L2370DW series", Status = "OK" }
        };
        string? One(string brand, string model) => ScannerSupport.Match(brand, model, "Queue", null, devices).SingleOrDefault()?.Name;
        Assert.Equal("HP LaserJet Pro MFP M428f/M429f", One("HP", "HP LaserJet Pro M428fdw"));
        Assert.Equal("HP OfficeJet Pro 9010 series", One("HP", "HP OfficeJet Pro 9015"));
        Assert.Equal("Canon MF440 Series", One("Canon", "imageCLASS MF445dw"));
        Assert.Equal("Canon MF750C Series", One("Canon", "Color imageCLASS MF753Cdw"));
        Assert.Equal("Canon TS8300 series _B9DA35000000", One("Canon", "PIXMA TS8320"));
        Assert.Equal("Canon MB5400 series", One("Canon", "MAXIFY MB5420"));
        Assert.Equal("Canon imageRUNNER ADVANCE C5235", One("Canon", "imageRUNNER ADVANCE C5235"));
        Assert.Equal("KYOCERA ECOSYS M3860idn", One("Kyocera", "ECOSYS M3860idn"));
        Assert.Equal("Brother MFC-L2750DW series", One("Brother", "MFC-L2750DW"));
        Assert.Empty(ScannerSupport.Match("Brother", "MFC-L2710DW", "Queue", null, devices));
        Assert.Empty(ScannerSupport.Match("Kyocera", "TASKalfa 3554ci", "Queue", null, devices));
        Assert.Empty(ScannerSupport.Match("HP", "HP LaserJet Pro M404dn", "Queue", null, devices));
        Assert.Empty(ScannerSupport.Match("Canon", "imageCLASS LBP236dw", "Queue", null, devices));
    }

    [Theory]
    [InlineData("HP", "HP LaserJet Pro M428fdw", "To scan, install HP Full Feature Software or HP Scan Software.")]
    [InlineData("Canon", "imageRUNNER ADVANCE C5235", "To scan, install Canon Network ScanGear.")]
    [InlineData("Canon", "imageCLASS MF445dw", "To scan, install Canon MF Drivers with ScanGear MF and MF Scan Utility.")]
    [InlineData("Canon", "PIXMA TS8320", "To scan, install the Canon IJ Scan Utility.")]
    [InlineData("Canon", "MAXIFY MB5420", "To scan, install the Canon IJ Scan Utility.")]
    [InlineData("Kyocera", "TASKalfa 3554ci", "To scan, install the Kyocera TWAIN/WIA driver and Quick Scan.")]
    [InlineData("Brother", "MFC-L2750DW", "To scan, install the Brother Full Driver & Software Package.")]
    [InlineData("Other", "Acme MFP 500", "To scan, install the full software package from the manufacturer.")]
    public void ScannerSupport_ScanPackageHint_NamesVendorPackage(string brand, string model, string expected) =>
        Assert.Equal(expected, ScannerSupport.ScanPackageHint(brand, model));

    [Fact]
    public void ScannerSupport_DetectsMultifunctionFromDriverName()
    {
        Assert.True(ScannerSupport.IsMultifunction("HP", "Front Office", "Front Office", "HP LaserJet MFP M428f PCL-6"));
        Assert.False(ScannerSupport.IsMultifunction("HP", "HP DeskJet 1112", "Desk 1", "HP DeskJet 1110 series"));
        Assert.False(ScannerSupport.IsMultifunction("Brother", "HL-L2370DW", "HL-L2370DW", "Brother HL-L2370DW series"));
    }

    [Fact]
    public async Task Inventory_MarksMultifunctionPrintersAndMatchesScanners()
    {
        var dir = Fixtures.NewTempDir();
        try
        {
            var canon = Fixtures.Hp("Office Canon iR-ADV");
            canon.Brand = "Canon"; canon.Model = "imageCLASS MF445dw";
            canon.DriverName = "Canon Generic Plus PCL6"; canon.Driver.Name = canon.DriverName; canon.Driver.Manufacturer = "Canon";
            var hp = Fixtures.Hp();
            var shared = Fixtures.ConnectionHp();
            shared.Model = "HP Color LaserJet Pro MFP M479";
            shared.DriverName = "HP Universal Print Driver PCL 6"; shared.Driver.Name = shared.DriverName;
            var adapter = new FakePrintAdapter(new[] { canon, hp, shared });
            adapter.Scanners.Add(new ScanDeviceInfo { Name = "Canon MF440 Series", Status = "OK" });
            var pnputil = new FakePnputil();
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var svc = new InventoryService(adapter, snapshots, new FakeProbe(), new FakeCatalog(), new NullLog());

            var result = await svc.GetInventoryAsync();
            var liveCanon = result.Printers.Single(p => p.Name == canon.Name);
            Assert.True(liveCanon.Multifunction);
            Assert.True(liveCanon.ScannerCheckOk);
            Assert.Equal("Canon MF440 Series", Assert.Single(liveCanon.Scanners).Name);
            var liveHp = result.Printers.Single(p => p.Name == hp.Name);
            Assert.False(liveHp.Multifunction);
            Assert.Empty(liveHp.Scanners);
            var liveShared = result.Printers.Single(p => p.Name == shared.Name);
            Assert.False(liveShared.Multifunction);
            Assert.Empty(liveShared.Scanners);

            adapter.ScannerCheckOk = false;
            adapter.Scanners.Clear();
            var none = await svc.GetInventoryAsync();
            var noCheck = none.Printers.Single(p => p.Name == canon.Name);
            Assert.True(noCheck.Multifunction);
            Assert.False(noCheck.ScannerCheckOk);
            Assert.Empty(noCheck.Scanners);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void WriteEntry(ZipArchive zip, string name, string text)
    {
        var e = zip.CreateEntry(name);
        using var s = e.Open();
        var b = Encoding.UTF8.GetBytes(text);
        s.Write(b, 0, b.Length);
    }
}
