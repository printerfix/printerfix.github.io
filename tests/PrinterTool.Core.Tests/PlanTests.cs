using PrinterTool.Core;
using PrinterTool.Core.Models;
using PrinterTool.Core.Services;
using Xunit;

namespace PrinterTool.Core.Tests;

public class PlanTests
{
    private static Task<FixPlan> PlanAsync(
        FakePrintAdapter adapter, PrinterQueue q, FlowMode mode = FlowMode.Fix, DriverCandidate? driver = null,
        bool driverHelp = false, SnapshotRecord? snapshot = null, string? wsdAddress = null, string? wsdEvidence = null,
        bool overrideOffline = false, string folder = @"C:\ProgramData\PrinterTool\snapshots\demo\20261221-100000Z",
        bool backupUnavailable = false, bool backupInbox = false)
    {
        var svc = new FixPlanService(adapter);
        return svc.BuildAsync(new FlowBuildInput
        {
            Printer = q, Mode = mode, Driver = driver, DriverHelp = driverHelp, Snapshot = snapshot,
            WsdAddress = wsdAddress, WsdEvidence = wsdEvidence, OverrideOffline = overrideOffline, Folder = folder,
            DriverBackupUnavailable = backupUnavailable, DriverBackupMessage = backupInbox ? "The old driver cannot be saved. Rollback may need Windows Update or a driver folder." : null
        });
    }

    private static SnapshotRecord MakeSnapshot(PrinterQueue q, string mode = "Removed only")
    {
        return new SnapshotRecord
        {
            SnapshotId = AppPaths.PrinterKey(q.Name) + "-20261221-100000Z",
            PrinterKey = AppPaths.PrinterKey(q.Name), Folder = @"C:\ProgramData\PrinterTool\snapshots\k\20261221-100000Z",
            Queue = q.CloneShallow(), Mode = mode, Detail = "No reinstall", DriverExported = true,
            ExportedDriverFolder = @"C:\ProgramData\PrinterTool\snapshots\k\20261221-100000Z\driver",
            DriverModel = q.DriverName, DriverInfName = q.Driver.OriginalInfName,
            Journal = new JournalRecord { Status = "Completed", Mode = FlowMode.RemoveOnly }
        };
    }

    private static PrinterQueue RemovedView(PrinterQueue q, SnapshotRecord snap)
    {
        var r = q.CloneShallow();
        r.Removed = true; r.Status = QueueStatus.Removed; r.Jobs.Clear(); r.LatestSnapshot = snap;
        return r;
    }

    [Fact]
    public async Task FixPlan_NormalFix_ShowsSavedStepsSharedNameAndProgress()
    {
        var hp = Fixtures.Hp();
        var adapter = new FakePrintAdapter(new[] { hp });
        var plan = await PlanAsync(adapter, hp, driver: Fixtures.SavedDriver(hp.Driver.InfPath), backupUnavailable: true);

        Assert.True(plan.CanStart);
        Assert.False(plan.ConvertWsd);
        Assert.False(plan.DriverHelp);
        Assert.Equal("192.168.1.40", plan.TargetIp);
        Assert.Equal("IP_192.168.1.40", plan.TargetPortName);
        Assert.Equal("Front Desk HP LaserJet", plan.TargetQueueName);
        Assert.Equal("Start", plan.PrimaryLabel);
        Assert.Equal("New driver", plan.MetaLabel);
        Assert.Equal("Your saved driver, kept on this PC", plan.MetaDriver);
        Assert.Equal(@"C:\ProgramData\PrinterTool\snapshots\demo\20261221-100000Z", plan.SnapshotFolder);

        Assert.Equal(new[]
        {
            "Save this printer's settings and current driver.",
            "Remove the printer from this PC.",
            "Install HP Universal Print Driver PCL 6, version 61.360.01.26819.",
            "Add the printer again at 192.168.1.40.",
            "Put back the paper, duplex, and color settings.",
            "Share it again as FrontDesk-HP."
        }, plan.Steps.Select(s => s.Text).ToArray());

        Assert.Equal(new[] { "save", "driver", "jobs", "remove", "install", "add", "settings", "verify" }, plan.ProgressSteps.Select(s => s.Key).ToArray());
        Assert.Equal("Removed old print jobs", plan.Step("jobs").DoneLabel);
        Assert.Equal("Checked the saved HP driver", plan.Step("driver").DoneLabel);
        Assert.Equal("Added the printer at 192.168.1.40", plan.Step("add").DoneLabel);
        Assert.Equal("Removing old print jobs...", plan.Step("jobs").ActiveLabel);
        Assert.True(plan.Step("save").Safe);
        Assert.True(plan.Step("jobs").Safe);
        Assert.False(plan.Step("remove").Safe);

        Assert.Contains(plan.Tips, t => t.Tone == "ok" && t.Text == "The printer is reachable at 192.168.1.40.");
        Assert.Contains(plan.Tips, t => t.Tone == "ok" && t.Text == "The share name FrontDesk-HP will be kept.");
        Assert.Contains(plan.Tips, t => t.Tone == "warn" && t.Text.Contains("The old driver cannot be saved."));
        Assert.Contains(plan.Tips, t => t.Tone == "info" && t.Text == "Printing on this PC stops for about 1–3 minutes.");
    }

    [Fact]
    public async Task FixPlan_StuckJobsAndDownloadedDriver_UsesDownloadLabel()
    {
        var stuck = Fixtures.StuckHp();
        var adapter = new FakePrintAdapter(new[] { stuck });
        var entry = new CatalogEntry { Id = "hp-test", Brand = "HP" };
        var driver = Fixtures.DownloadDriver(entry, @"C:\Temp\drivers\hpcu360u.inf", "HP Universal Printing PCL 6");
        var plan = await PlanAsync(adapter, stuck, driver: driver);

        Assert.True(plan.CanStart);
        Assert.Equal("Download and start", plan.PrimaryLabel);
        Assert.True(plan.HasStuckJobs);
        Assert.Equal(1, plan.JobsTotal);
        Assert.Contains(plan.Steps, s => s.Text == "Clear the stuck print job." && s.Note == "The job is moved to a safe folder, not deleted.");
        Assert.Equal("Cleared the stuck print job", plan.Step("jobs").DoneLabel);
        Assert.Equal("Clearing the stuck print job...", plan.Step("jobs").ActiveLabel);
        Assert.Equal("Downloaded and checked the HP driver", plan.Step("driver").DoneLabel);
        Assert.Equal("Downloading and checking the HP driver...", plan.Step("driver").ActiveLabel);
        Assert.Contains(plan.Tips, t => t.Tone == "warn" && t.Text == "One stuck print job will be cleared first.");
        Assert.Equal("HP, from the online driver list (updated 2026-12-21)", plan.MetaDriver);
        Assert.Equal("Install HP Universal Print Driver PCL 6, version 8.2.0.26819.", plan.Steps.Single(s => s.Text.StartsWith("Install ")).Text);
    }

    [Fact]
    public async Task FixPlan_WsdNeedsCheckedAddressThenConvertsToFixedIp()
    {
        var wsd = Fixtures.WsdXerox();
        var adapter = new FakePrintAdapter(new[] { wsd });
        var driver = Fixtures.SavedDriver(@"C:\x\xeroxc405.inf", "Xerox VersaLink C405 PS", "7.5.1", "Xerox VersaLink C405 PS", "Xerox");
        var blocked = await PlanAsync(adapter, wsd, driver: driver);
        Assert.True(blocked.NeedsWsdAddress);
        Assert.False(blocked.CanStart);
        Assert.True(blocked.ConvertWsd);
        Assert.Equal("fixed TCP/IP port", blocked.TargetPortName);
        Assert.Contains("address", blocked.Hint, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(blocked.Steps, s => s.Text == "Add the printer again at a fixed network address.");
        Assert.Contains(blocked.Tips, t => t.Text == "The printer uses Windows network discovery, which often stops working.");

        var ready = await PlanAsync(adapter, wsd, driver: driver, wsdAddress: " 192.168.1.60 ", wsdEvidence: "Printer answered on port 9100");
        Assert.False(ready.NeedsWsdAddress);
        Assert.True(ready.CanStart);
        Assert.Equal("192.168.1.60", ready.TargetIp);
        Assert.Equal("IP_192.168.1.60", ready.TargetPortName);
        Assert.Equal("", ready.Hint);
        Assert.Contains(ready.Steps, s => s.Text == "Add the printer again at 192.168.1.60."
            && s.Note == "It will use a fixed network address instead of Windows network discovery.");
        Assert.Contains(ready.Tips, t => t.Tone == "ok" && t.Text == "The printer answered at 192.168.1.60.");
        Assert.Contains(ready.Tips, t => t.Tone == "info" && t.Text == "The printer will switch from Windows network discovery to a fixed network address.");
        Assert.Contains(ready.Tips, t => t.Tone == "info" && t.Text == "The old Windows discovery port stays on this PC so rollback remains possible.");
        Assert.Equal("Added the printer at 192.168.1.60", ready.Step("add").DoneLabel);
    }

    [Fact]
    public async Task FixPlan_OfflinePrinterBlocksUntilOverride()
    {
        var offline = Fixtures.OfflineHp();
        var adapter = new FakePrintAdapter(new[] { offline });
        var plan = await PlanAsync(adapter, offline, driver: Fixtures.SavedDriver(offline.Driver.InfPath));
        Assert.True(plan.OfflineBlocked);
        Assert.False(plan.CanStart);
        Assert.Contains("address will stay the same", plan.Hint);
        Assert.Contains(plan.Tips, t => t.Tone == "warn" && t.Text == "The printer does not answer at 192.168.1.77 right now.");

        var overridePlan = await PlanAsync(adapter, offline, driver: Fixtures.SavedDriver(offline.Driver.InfPath), overrideOffline: true);
        Assert.False(overridePlan.OfflineBlocked);
        Assert.True(overridePlan.CanStart);
        Assert.Equal("", overridePlan.Hint);
        Assert.Contains(overridePlan.Tips, t => t.Tone == "warn" && t.Text == "The printer does not answer at 192.168.1.77 right now.");
    }

    [Fact]
    public async Task FixPlan_UnknownDriverNeedsDriverHelpAndDriverChoice()
    {
        var xerox = Fixtures.XeroxLocal();
        var adapter = new FakePrintAdapter(new[] { xerox });
        var blocked = await PlanAsync(adapter, xerox, driverHelp: true);
        Assert.True(blocked.DriverHelp);
        Assert.Null(blocked.Driver);
        Assert.False(blocked.CanStart);
        Assert.Contains("driver source", blocked.Hint);
        Assert.Contains(blocked.Steps, s => s.Text == "Install a recent driver for this printer." && s.Note == "Choose a driver source above first.");
        Assert.Equal("Checked the saved Xerox driver", blocked.Step("driver").DoneLabel);
        Assert.Equal("Not chosen yet.", blocked.MetaDriver);

        var driver = Fixtures.SavedDriver(@"C:\x\xerox7855.inf", "Xerox WorkCentre 7855 PS", "5.0.0", "Xerox WorkCentre 7855 PS", "Xerox");
        var ready = await PlanAsync(adapter, xerox, driver: driver, driverHelp: true);
        Assert.True(ready.CanStart);
        Assert.Contains(ready.Steps, s => s.Text == "Install Xerox WorkCentre 7855 PS, version 5.0.0.");
        Assert.Contains(ready.Steps, s => s.Text == "Add the printer again on the same port.");
        Assert.Equal("Checked the saved Xerox driver", ready.Step("driver").DoneLabel);
    }

    [Fact]
    public async Task FixPlan_RemoveOnly_IncludesCleanupAndStuckJobRules()
    {
        var hp = Fixtures.Hp();
        var adapter = new FakePrintAdapter(new[] { hp });
        var plan = await PlanAsync(adapter, hp, FlowMode.RemoveOnly);
        Assert.True(plan.CanStart);
        Assert.Equal("Remove printer", plan.PrimaryLabel);
        Assert.Equal("Reinstall", plan.MetaLabel);
        Assert.Equal("Not included. Saved settings stay on this PC.", plan.MetaDriver);
        Assert.Equal(new[] { "Save this printer's settings and current driver.", "Remove the printer from this PC.", "Remove the unused driver and network port." }, plan.Steps.Select(s => s.Text).ToArray());
        Assert.Equal(new[] { "save", "jobs", "remove", "cleanup", "verify" }, plan.ProgressSteps.Select(s => s.Key).ToArray());
        Assert.Equal("Removed the unused driver and port", plan.Step("cleanup").DoneLabel);
        Assert.Equal("Removed old print jobs", plan.Step("jobs").DoneLabel);
        Assert.Contains(plan.Tips, t => t.Text == "The printer will be unavailable on this PC until you add it back.");
        Assert.DoesNotContain(plan.Steps, s => s.Text == "Clear the stuck print job.");

        var stuck = Fixtures.StuckHp();
        var stuckPlan = await PlanAsync(new FakePrintAdapter(new[] { stuck }), stuck, FlowMode.RemoveOnly);
        Assert.Contains(stuckPlan.Steps, s => s.Text == "Clear the stuck print job.");
        Assert.Equal("Cleared the stuck print job", stuckPlan.Step("jobs").DoneLabel);
        Assert.Contains(stuckPlan.Tips, t => t.Tone == "warn" && t.Text == "One stuck print job will be cleared first.");
        Assert.True(stuckPlan.CanStart);

        var conn = Fixtures.ConnectionHp();
        var connPlan = await PlanAsync(new FakePrintAdapter(new[] { conn }), conn, FlowMode.RemoveOnly);
        Assert.Equal(new[] { "Save this printer's connection settings.", "Remove the printer connection from this PC." }, connPlan.Steps.Select(s => s.Text).ToArray());
        Assert.Equal(new[] { "save", "jobs", "remove", "verify" }, connPlan.ProgressSteps.Select(s => s.Key).ToArray());
        Assert.Contains(connPlan.Tips, t => t.Text == "Other PCs that use this shared printer are not changed.");

        var usb = Fixtures.UsbKyocera();
        var usbPlan = await PlanAsync(new FakePrintAdapter(new[] { usb }), usb, FlowMode.RemoveOnly);
        Assert.Contains("USB port stays in place", usbPlan.Steps.Single(s => s.Text.StartsWith("Remove the unused driver")).Note);
    }

    [Fact]
    public async Task FixPlan_ConnectionAndUsbPlansKeepConnectionSpecificWording()
    {
        var conn = Fixtures.ConnectionHp();
        var plan = await PlanAsync(new FakePrintAdapter(new[] { conn }), conn);
        Assert.True(plan.CanStart);
        Assert.True(plan.IsConnection);
        Assert.Equal("Start", plan.PrimaryLabel);
        Assert.Equal("Not needed. The driver stays on PRINTSRV01.", plan.MetaDriver);
        Assert.Equal(@"\\PRINTSRV01\HP-Color", plan.SharePath);
        Assert.Equal(new[]
        {
            "Save this printer's connection settings.",
            "Remove the printer connection from this PC.",
            @"Reconnect to \\PRINTSRV01\HP-Color.",
            "Put back the paper, duplex, and color settings."
        }, plan.Steps.Select(s => s.Text).ToArray());
        Assert.Equal(new[] { "save", "remove", "connect", "settings", "verify" }, plan.ProgressSteps.Select(s => s.Key).ToArray());
        Assert.Equal(@"Reconnected to \\PRINTSRV01\HP-Color", plan.Step("connect").DoneLabel);
        Assert.Equal(@"Reconnecting to \\PRINTSRV01\HP-Color...", plan.Step("connect").ActiveLabel);
        Assert.Contains(plan.Tips, t => t.Tone == "ok" && t.Text == "The driver stays on PRINTSRV01. Nothing is installed on this PC.");
        Assert.Contains(plan.Tips, t => t.Text == "Only this PC's connection changes.");

        var usb = Fixtures.UsbKyocera();
        var usbPlan = await PlanAsync(new FakePrintAdapter(new[] { usb }), usb, driver: Fixtures.SavedDriver(@"C:\x\oemsetup.inf", "Kyocera TASKalfa 3554ci KX", "8.7.0917.0", "Kyocera TASKalfa 3554ci KX", "Kyocera"));
        Assert.True(usbPlan.CanStart);
        Assert.True(usbPlan.IsUsb);
        Assert.Null(usbPlan.TargetIp);
        Assert.Equal("USB001", usbPlan.TargetPortName);
        Assert.Equal(new[]
        {
            "Save this printer's settings and current driver.",
            "Remove the printer from this PC.",
            "Install Kyocera TASKalfa 3554ci KX, version 8.7.0917.0.",
            "Add the printer again on the same USB port.",
            "Put back the paper, duplex, and color settings."
        }, usbPlan.Steps.Select(s => s.Text).ToArray());
        Assert.Contains(usbPlan.Tips, t => t.Tone == "ok" && t.Text == "The USB port will not be changed.");
        Assert.Contains(usbPlan.Tips, t => t.Tone == "info" && t.Text == "Keep the printer turned on and connected by USB.");
        Assert.Equal("Added the printer back on the USB port", usbPlan.Step("add").DoneLabel);
    }

    [Fact]
    public async Task FixPlan_Reinstall_UsesSavedDriverAndRenamesOnCollisions()
    {
        var hp = Fixtures.Hp();
        var snap = MakeSnapshot(hp);
        var removed = RemovedView(hp, snap);
        var empty = new FakePrintAdapter(Array.Empty<PrinterQueue>());
        var plan = await PlanAsync(empty, removed, FlowMode.Reinstall, snapshot: snap, folder: snap.Folder);

        Assert.True(plan.CanStart);
        Assert.True(plan.IsReinstall);
        Assert.Equal("Reinstall printer", plan.PrimaryLabel);
        Assert.Equal("Saved driver", plan.MetaLabel);
        Assert.Equal("The saved driver in the snapshot folder", plan.MetaDriver);
        Assert.False(plan.QueueRenamed);
        Assert.False(plan.PortRenamed);
        Assert.Equal(new[]
        {
            "Use the saved HP Universal Printing PCL 6, version 61.360.01.26819.",
            "Add the printer back at 192.168.1.40.",
            "Put back the paper, duplex, and color settings.",
            "Check the printer."
        }, plan.Steps.Select(s => s.Text).ToArray());
        Assert.Equal(new[] { "save", "driver", "add", "settings", "verify" }, plan.ProgressSteps.Select(s => s.Key).ToArray());
        Assert.Equal("Read saved settings", plan.Step("save").DoneLabel);
        Assert.Equal("Prepared the saved driver", plan.Step("driver").DoneLabel);
        Assert.Contains(plan.Tips, t => t.Tone == "info" && t.Text == "The saved driver and settings are on this PC.");
        Assert.DoesNotContain(plan.Tips, t => t.Text.StartsWith("The old driver is not used"));

        // Queue name collision + port name collision.
        var live = Fixtures.Hp();
        var collisionAdapter = new FakePrintAdapter(new[] { live });
        collisionAdapter.Ports["IP_192.168.1.40"].IpAddress = "192.168.1.99";
        var col = await PlanAsync(collisionAdapter, RemovedView(hp, snap), FlowMode.Reinstall, snapshot: snap, folder: snap.Folder);
        Assert.True(col.QueueRenamed);
        Assert.Equal("Front Desk HP LaserJet-new", col.TargetQueueName);
        Assert.True(col.PortRenamed);
        Assert.True(col.PortNameCollision);
        Assert.Equal("IP_192.168.1.40-new", col.TargetPortName);
        Assert.Contains(col.Tips, t => t.Tone == "info" && t.Text == "The name Front Desk HP LaserJet is already in use. The new printer will be named Front Desk HP LaserJet-new.");
        Assert.Contains(col.Tips, t => t.Tone == "info" && t.Text == "The port name IP_192.168.1.40 is already in use. The new port will be named IP_192.168.1.40-new.");
    }

    [Fact]
    public async Task FixPlan_RollbackAndWsdReinstall_ReuseSavedState()
    {
        var hp = Fixtures.Hp();
        var snap = MakeSnapshot(hp, "Fixed");
        var empty = new FakePrintAdapter(Array.Empty<PrinterQueue>());
        var rollback = await PlanAsync(empty, RemovedView(hp, snap), FlowMode.Rollback, snapshot: snap, folder: snap.Folder);
        Assert.True(rollback.CanStart);
        Assert.True(rollback.IsRollback);
        Assert.Equal("Start", rollback.PrimaryLabel);
        Assert.Equal("The saved driver in the snapshot folder", rollback.MetaDriver);
        Assert.Equal(new[]
        {
            "Use the saved HP Universal Printing PCL 6, version 61.360.01.26819.",
            "Add the printer back at 192.168.1.40.",
            "Put back the paper, duplex, and color settings.",
            "Check the printer."
        }, rollback.Steps.Select(s => s.Text).ToArray());
        Assert.Equal(new[] { "save", "driver", "add", "settings", "verify" }, rollback.ProgressSteps.Select(s => s.Key).ToArray());

        var wsd = Fixtures.WsdXerox();
        var wsdSnap = MakeSnapshot(wsd, "Removed only");
        var wsdPlan = await PlanAsync(new FakePrintAdapter(Array.Empty<PrinterQueue>()), RemovedView(wsd, wsdSnap), FlowMode.Reinstall, snapshot: wsdSnap, folder: wsdSnap.Folder);
        Assert.False(wsdPlan.ConvertWsd);
        Assert.Null(wsdPlan.TargetIp);
        Assert.Equal("WSD-3f9a2c1b-4d5e-6f70-8a9b-0c1d2e3f4a5b", wsdPlan.TargetPortName);
        Assert.Contains(wsdPlan.Steps, s => s.Text == "Add the printer back with its saved network port.");
        Assert.Equal("Added the printer back", wsdPlan.Step("add").DoneLabel);
        Assert.Equal("The saved driver in the snapshot folder", wsdPlan.MetaDriver);
    }

    [Fact]
    public async Task FixPlan_MultifunctionPrinter_ReportsScannerState()
    {
        var canon = Fixtures.Hp("Office Canon iR-ADV");
        canon.Brand = "Canon"; canon.Model = "imageRUNNER ADVANCE C5235";
        canon.DriverName = "Canon Generic Plus PCL6"; canon.Driver.Name = canon.DriverName; canon.Driver.Manufacturer = "Canon";
        canon.Scanners.Add(new ScanDeviceInfo { Name = "Canon imageRUNNER ADVANCE C5235", Status = "OK" });
        var driver = Fixtures.SavedDriver(canon.Driver.InfPath, "Canon Generic Plus PCL6", "3.50", "Canon Generic Plus PCL6", "Canon");
        var adapter = new FakePrintAdapter(new[] { canon });
        var withScanner = await PlanAsync(adapter, canon, driver: driver);
        Assert.True(withScanner.IsMultifunction);
        Assert.True(withScanner.ScannerCheckOk);
        Assert.True(withScanner.HasScanner);
        Assert.Equal(new[] { "Canon imageRUNNER ADVANCE C5235" }, withScanner.ScannerNames.ToArray());

        var missing = canon.CloneShallow();
        missing.Scanners.Clear();
        var noScanner = await PlanAsync(new FakePrintAdapter(new[] { missing }), missing, driver: driver);
        Assert.True(noScanner.IsMultifunction);
        Assert.True(noScanner.ScannerCheckOk);
        Assert.False(noScanner.HasScanner);

        missing.ScannerCheckOk = false;
        var uncheckedPlan = await PlanAsync(new FakePrintAdapter(new[] { missing }), missing, driver: driver);
        Assert.True(uncheckedPlan.IsMultifunction);
        Assert.False(uncheckedPlan.ScannerCheckOk);
        Assert.Empty(uncheckedPlan.ScannerNames);

        var hp = Fixtures.Hp();
        var single = await PlanAsync(new FakePrintAdapter(new[] { hp }), hp, driver: Fixtures.SavedDriver(hp.Driver.InfPath));
        Assert.False(single.IsMultifunction);
        Assert.Empty(single.ScannerNames);

        var shared = Fixtures.ConnectionHp();
        shared.Scanners.Add(new ScanDeviceInfo { Name = "HP Color LaserJet Pro MFP M479", Status = "OK" });
        var sharedPlan = await PlanAsync(new FakePrintAdapter(new[] { shared }), shared);
        Assert.False(sharedPlan.IsMultifunction);
        Assert.Empty(sharedPlan.ScannerNames);
    }

    [Fact]
    public async Task FixPlan_RollbackOfOfflineSavedPrinter_IsNotBlocked()
    {
        var offline = Fixtures.OfflineHp();
        var snap = MakeSnapshot(offline, "Fixed");
        Assert.True(snap.Queue.Offline);
        var adapter = new FakePrintAdapter(Array.Empty<PrinterQueue>());

        var rollback = await PlanAsync(adapter, RemovedView(offline, snap), FlowMode.Rollback, snapshot: snap, folder: snap.Folder);
        Assert.False(rollback.OfflineBlocked);
        Assert.True(rollback.CanStart);
        Assert.Equal("", rollback.Hint);

        var fix = await PlanAsync(adapter, offline, driver: Fixtures.SavedDriver(offline.Driver.InfPath));
        Assert.True(fix.OfflineBlocked);
    }
}
