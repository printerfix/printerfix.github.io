using PrinterTool.Core;
using PrinterTool.Core.Models;
using PrinterTool.Core.Services;
using Xunit;

namespace PrinterTool.Core.Tests;

public class FixServiceTests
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
        File.WriteAllText(path, "[Version]\r\nSignature=\"$Windows NT$\"\r\nProvider=\"HP\"\r\nClass=Printer\r\nDriverVer=05/20/2026,61.360.01.26819\r\n[Manufacturer]\r\nHP=Models,NTamd64\r\n[Models.NTamd64]\r\n\"HP Universal Printing PCL 6\"=Install\r\n[SourceDisksFiles]\r\nmain.gpd=1\r\n");
        return path;
    }

    private static async Task<FixPlan> BuildPlanAsync(string dir, FakePrintAdapter adapter, PrinterQueue queue, FlowMode mode = FlowMode.Fix, DriverCandidate? driver = null, SnapshotRecord? snapshot = null, string? folder = null, bool driverHelp = false, bool overrideOffline = false)
    {
        return await new FixPlanService(adapter).BuildAsync(new FlowBuildInput
        {
            Printer = queue, Mode = mode, Driver = driver, Snapshot = snapshot, DriverHelp = driverHelp,
            OverrideOffline = overrideOffline,
            Folder = folder ?? Path.Combine(dir, "snapshots", AppPaths.PrinterKey(queue.Name), "plan-folder")
        });
    }

    [Fact]
    public async Task FixService_EndToEnd_NetworkFixDownloadsNewDriverRestoresSettings()
    {
        var dir = Fixtures.NewTempDir("pt-fix");
        try
        {
            var oldInf = WriteInf(dir, "olddriver.inf");
            var newInf = WriteInf(dir, "hpcu360u.inf");
            var hp = Fixtures.Hp(infPath: oldInf);
            hp.Driver.OriginalInfName = "olddriver.inf";
            var adapter = new FakePrintAdapter(new[] { hp });
            var pnputil = new FakePnputil(); pnputil.Seed("oem10.inf", "olddriver.inf");
            pnputil.OnDriverDeleted = adapter.UnregisterByOriginalInf;
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var fetch = new FakeFetch();
            var entry = new CatalogEntry { Id = "hp-upd-pcl6-win11-x64", Brand = "HP" };
            fetch.Result = new DriverCandidate
            {
                Source = DriverSourceKind.Catalog, Brand = "HP", DisplayName = "HP Universal Print Driver PCL 6", Version = "8.2.0.26819",
                InfName = "hpcu360u.inf", ModelName = "HP Universal Printing PCL 6", InfPath = newInf, NeedsDownload = true,
                CatalogEntry = entry, SizeBytes = 21164147
            };
            var plan = await BuildPlanAsync(dir, adapter, hp, driver: fetch.Result);
            Assert.True(plan.CanStart);

            var updates = new List<StepProgressUpdate>();
            var fix = new FixService(adapter, pnputil, snapshots, fetch, new NullLog());
            var result = await fix.RunAsync(new FixRunContext { Plan = plan }, new InlineProgress<StepProgressUpdate>(updates.Add));

            Assert.True(result.Success);
            Assert.False(result.Failed);
            Assert.Single(fetch.Calls);
            Assert.Equal("HP LaserJet Pro M404dn", fetch.Calls[0].DeviceModel);
            Assert.Equal("Completed", result.Journal!.Status);
            Assert.Equal(new[] { "save", "driver", "jobs", "remove", "install", "add", "settings", "verify" }, result.Journal.Entries.Select(e => e.StepId).ToArray());
            Assert.All(result.Journal.Entries, e => Assert.Equal("Completed", e.Status));
            Assert.Contains(updates, u => u.StepKey == "driver" && u.Status == "running" && u.Message.StartsWith("Downloading..."));
            Assert.Contains(updates, u => u.StepKey == "driver" && u.Status == "completed" && u.Message.Contains("hpcu360u.inf"));
            Assert.Equal(8, updates.Count(u => u.Status == "completed"));

            var snap = result.Snapshot!;
            Assert.True(File.Exists(Path.Combine(snap.Folder, "snapshot.json")));
            Assert.True(File.Exists(Path.Combine(snap.Folder, "journal.json")));
            Assert.Equal("Fixed", snap.Mode);
            Assert.Contains("HP Universal Print Driver PCL 6 8.2.0.26819", snap.Detail);
            Assert.Equal("Completed", snap.Journal!.Status);

            Assert.Single(adapter.Queues);
            var q = adapter.Queues[0];
            Assert.Equal("Front Desk HP LaserJet", q.Name);
            Assert.Equal("HP Universal Printing PCL 6", q.DriverName);
            Assert.Equal("IP_192.168.1.40", q.PortName);
            Assert.True(q.Shared); Assert.Equal("FrontDesk-HP", q.ShareName);
            Assert.Equal("Reception", q.Location); Assert.Equal("Front desk", q.Comment);
            Assert.Equal(5, q.Priority); Assert.True(q.KeepPrintedJobs);
            Assert.Equal("D:(A;;FA;;;BA)", q.PermissionSddl);
            Assert.Empty(q.Jobs);
            Assert.Equal("A4", q.Config.PaperSize);
            Assert.Equal("TwoSidedLongEdge", q.Config.DuplexingMode);
            Assert.True(q.Config.Color); Assert.True(q.Config.Collate);

            Assert.Contains("remove-queue:Front Desk HP LaserJet", adapter.Calls);
            Assert.Contains("add-queue:Front Desk HP LaserJet:HP Universal Printing PCL 6:IP_192.168.1.40", adapter.Calls);
            Assert.Contains("register-driver:HP Universal Printing PCL 6", adapter.Calls);
            Assert.Contains("restore-config:Front Desk HP LaserJet", adapter.Calls);
            Assert.DoesNotContain("add-port:IP_192.168.1.40:192.168.1.40", adapter.Calls); // existing matching port is reused
            Assert.Contains(pnputil.Calls, c => c.StartsWith("stage:") && c.EndsWith("hpcu360u.inf"));
            Assert.Contains("delete:oem10.inf", pnputil.Calls);
            Assert.DoesNotContain(pnputil.Published, p => p.OriginalName == "olddriver.inf");
            Assert.Contains(pnputil.Published, p => p.OriginalName == "hpcu360u.inf");
            Assert.True(adapter.RegisteredDrivers.Contains("HP Universal Printing PCL 6"));
            Assert.Equal(0, (await snapshots.FindUnfinishedAsync()).Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task FixService_FailureThenRetryResumesAtFailedStep()
    {
        var dir = Fixtures.NewTempDir("pt-retry");
        try
        {
            var oldInf = WriteInf(dir, "olddriver.inf");
            var newInf = WriteInf(dir, "hpcu360u.inf");
            var hp = Fixtures.Hp(infPath: oldInf);
            hp.Driver.OriginalInfName = "olddriver.inf";
            var adapter = new FakePrintAdapter(new[] { hp }) { FailAddQueueOnce = true };
            var pnputil = new FakePnputil(); pnputil.Seed("oem10.inf", "olddriver.inf");
            pnputil.OnDriverDeleted = adapter.UnregisterByOriginalInf;
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var fetch = new FakeFetch();
            var driver = Fixtures.SavedDriver(newInf, "HP Universal Print Driver PCL 6", "8.2.0.26819", "HP Universal Printing PCL 6");
            var plan = await BuildPlanAsync(dir, adapter, hp, driver: driver);
            var fix = new FixService(adapter, pnputil, snapshots, fetch, new NullLog());

            var first = await fix.RunAsync(new FixRunContext { Plan = plan });
            Assert.True(first.Failed);
            Assert.False(first.Success);
            Assert.Equal("OperationFailed", first.ErrorCode);
            Assert.Equal("Simulated add failure.", first.ErrorMessage);
            Assert.Equal(5, first.FailedStepIndex);
            Assert.Equal("Failed", first.Journal!.Status);
            Assert.Equal(5, first.Journal.FailedStepIndex);
            Assert.Equal("Failed", first.Journal.Entries.Single(e => e.Index == 5).Status);
            Assert.Equal("Repair stopped", first.Snapshot!.Mode);
            Assert.Contains("Roll back or try again", first.Snapshot.Detail);
            Assert.Single(await snapshots.FindUnfinishedAsync());
            Assert.True(adapter.Queues.Count == 0);
            Assert.True(pnputil.Published.Any(p => p.OriginalName == "hpcu360u.inf"));
            Assert.True(adapter.RegisteredDrivers.Contains("HP Universal Printing PCL 6"));

            var second = await fix.RunAsync(new FixRunContext
            {
                Plan = plan, StartAtStep = first.FailedStepIndex, ExistingSnapshot = first.Snapshot, ExistingJournal = first.Journal
            });
            Assert.True(second.Success, second.ErrorMessage);
            Assert.Equal("Completed", second.Journal!.Status);
            Assert.Equal(8, second.Journal.Entries.Count);
            Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, second.Journal.Entries.Select(e => e.Index).ToArray());
            Assert.All(second.Journal.Entries, e => Assert.Equal("Completed", e.Status));
            Assert.Equal("Fixed", second.Snapshot!.Mode);
            Assert.Single(adapter.Queues);
            Assert.Equal("TwoSidedLongEdge", adapter.Queues[0].Config.DuplexingMode);
            Assert.Equal("A4", adapter.Queues[0].Config.PaperSize);
            Assert.Empty(await snapshots.FindUnfinishedAsync());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task FixService_StuckJobRequiresSpoolerConsentThenContinues()
    {
        var dir = Fixtures.NewTempDir("pt-stuck");
        try
        {
            var oldInf = WriteInf(dir, "hp4250.inf");
            var newInf = WriteInf(dir, "hp4250new.inf");
            var stuck = Fixtures.StuckHp();
            stuck.Driver.InfPath = oldInf; stuck.Driver.OriginalInfName = "hp4250.inf";
            var adapter = new FakePrintAdapter(new[] { stuck }) { ReturnRemainingJobs = true };
            var pnputil = new FakePnputil(); pnputil.Seed("oem10.inf", "hp4250.inf");
            pnputil.OnDriverDeleted = adapter.UnregisterByOriginalInf;
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var driver = Fixtures.SavedDriver(newInf, "HP LaserJet 4250 PCL 6", "61.0", "HP LaserJet 4250 PCL 6");
            var plan = await BuildPlanAsync(dir, adapter, stuck, driver: driver);
            var fix = new FixService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());

            var first = await fix.RunAsync(new FixRunContext { Plan = plan });
            Assert.True(first.Failed);
            Assert.Equal("SpoolerConsent", first.ErrorCode);
            Assert.Equal("A print job is stuck and will not cancel.", first.ErrorMessage);
            var jobsIndex = plan.ProgressSteps.FindIndex(s => s.Key == "jobs");
            Assert.Equal(jobsIndex, first.FailedStepIndex);
            Assert.Equal("Paused", first.Journal!.Status);
            Assert.Equal("NeedsConsent", first.Journal.Entries.Single(e => e.Index == jobsIndex).Status);
            Assert.Equal("Paused", first.Snapshot!.Journal!.Status);
            Assert.Single(await snapshots.FindUnfinishedAsync());
            Assert.Contains("cancel-jobs:Accounts HP LaserJet 4250", adapter.Calls);
            Assert.DoesNotContain(adapter.Calls, c => c.StartsWith("spooler-quarantine"));

            var second = await fix.RunAsync(new FixRunContext
            {
                Plan = plan, StartAtStep = first.FailedStepIndex, ExistingSnapshot = first.Snapshot, ExistingJournal = first.Journal,
                AllowSpoolerQuarantine = true
            });
            Assert.True(second.Success, second.ErrorMessage);
            Assert.Equal("Completed", second.Journal!.Status);
            Assert.All(second.Journal.Entries, e => Assert.Equal("Completed", e.Status));
            Assert.Contains(adapter.Calls, c => c.StartsWith("spooler-quarantine:"));
            Assert.NotNull(adapter.SpoolerQuarantineFolder);
            Assert.Contains("spool", adapter.SpoolerQuarantineFolder);
            Assert.Single(adapter.Queues);
            Assert.Empty(adapter.Queues[0].Jobs);
            Assert.Equal("TwoSidedLongEdge", adapter.Queues[0].Config.DuplexingMode);
            Assert.Equal("A4", adapter.Queues[0].Config.PaperSize);
            Assert.True(adapter.Queues[0].Config.Color);
            Assert.Equal("Fixed", second.Snapshot!.Mode);
            Assert.Empty(await snapshots.FindUnfinishedAsync());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task FixService_RemoveOnlyThenReinstall_RestoresSavedPrinter()
    {
        var dir = Fixtures.NewTempDir("pt-reinstall");
        try
        {
            var oldInf = WriteInf(dir, "olddriver.inf");
            var hp = Fixtures.Hp(infPath: oldInf);
            hp.Driver.OriginalInfName = "olddriver.inf";
            var adapter = new FakePrintAdapter(new[] { hp });
            var pnputil = new FakePnputil(); pnputil.Seed("oem10.inf", "olddriver.inf");
            pnputil.OnDriverDeleted = adapter.UnregisterByOriginalInf;
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var fix = new FixService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());

            var removePlan = await BuildPlanAsync(dir, adapter, hp, FlowMode.RemoveOnly);
            var removed = await fix.RunAsync(new FixRunContext { Plan = removePlan });
            Assert.True(removed.Success, removed.ErrorMessage);
            Assert.Equal("Removed only", removed.Snapshot!.Mode);
            Assert.Equal("No reinstall", removed.Snapshot.Detail);
            Assert.Equal("Completed", removed.Journal!.Status);
            Assert.Equal(new[] { "save", "jobs", "remove", "cleanup", "verify" }, removed.Journal.Entries.Select(e => e.StepId).ToArray());
            Assert.Empty(adapter.Queues);
            Assert.False(adapter.Ports.ContainsKey("IP_192.168.1.40"));
            Assert.Contains("remove-port:IP_192.168.1.40", adapter.Calls);
            Assert.DoesNotContain(pnputil.Published, p => p.OriginalName == "olddriver.inf");
            Assert.False(adapter.RegisteredDrivers.Contains("HP Universal Printing PCL 6"));
            Assert.True(removed.Snapshot.DriverExported);
            var exportedFolder = removed.Snapshot.ExportedDriverFolder!;
            Assert.True(File.Exists(Path.Combine(exportedFolder, "olddriver.inf")));

            var removedView = hp.CloneShallow();
            removedView.Removed = true; removedView.Status = QueueStatus.Removed; removedView.Jobs.Clear(); removedView.LatestSnapshot = removed.Snapshot;
            var reinstallFolder = Path.Combine(dir, "snapshots", AppPaths.PrinterKey(removedView.Name), "reinstall-folder");
            var reinstallPlan = await BuildPlanAsync(dir, adapter, removedView, FlowMode.Reinstall, snapshot: removed.Snapshot, folder: reinstallFolder);
            Assert.True(reinstallPlan.CanStart);
            Assert.Equal("Front Desk HP LaserJet", reinstallPlan.TargetQueueName);
            Assert.False(reinstallPlan.QueueRenamed);
            Assert.NotNull(reinstallPlan.Driver);
            Assert.Equal("HP Universal Printing PCL 6", reinstallPlan.Driver!.ModelName);

            var reinstalled = await fix.RunAsync(new FixRunContext { Plan = reinstallPlan });
            Assert.True(reinstalled.Success, reinstalled.ErrorMessage + " | journal=" + string.Join(" ; ", reinstalled.Journal?.Entries.Select(e => e.Index + " " + e.StepId + " " + e.Status + " => " + e.Result)) + " | adapterQueues=" + string.Join(",", adapter.Queues.Select(x => x.Name)) + " | target=" + reinstallPlan.TargetQueueName);
            Assert.Equal("Reinstalled", reinstalled.Snapshot!.Mode);
            Assert.Contains("HP Universal Printing PCL 6", reinstalled.Snapshot.Detail);
            Assert.Equal("Completed", reinstalled.Journal!.Status);
            Assert.Equal(new[] { "save", "driver", "add", "settings", "verify" }, reinstalled.Journal.Entries.Select(e => e.StepId).ToArray());
            Assert.Equal(reinstallPlan.SnapshotFolder, reinstalled.Snapshot.Folder);
            Assert.Equal(reinstallFolder, reinstalled.Snapshot.Folder);
            Assert.NotEqual(removed.Snapshot.Folder, reinstalled.Snapshot.Folder);

            Assert.Single(adapter.Queues);
            var q = adapter.Queues[0];
            Assert.Equal("Front Desk HP LaserJet", q.Name);
            Assert.Equal("IP_192.168.1.40", q.PortName);
            Assert.Equal("HP Universal Printing PCL 6", q.DriverName);
            Assert.True(q.Shared); Assert.Equal("FrontDesk-HP", q.ShareName);
            Assert.Equal("Reception", q.Location); Assert.Equal("Front desk", q.Comment);
            Assert.Equal(5, q.Priority); Assert.True(q.KeepPrintedJobs);
            Assert.Equal("A4", q.Config.PaperSize);
            Assert.Equal("TwoSidedLongEdge", q.Config.DuplexingMode);
            Assert.True(q.Config.Color); Assert.True(q.Config.Collate);
            Assert.True(adapter.Ports.ContainsKey("IP_192.168.1.40"));
            Assert.Contains("add-port:IP_192.168.1.40:192.168.1.40", adapter.Calls);
            Assert.Contains(pnputil.Calls, c => c.StartsWith("stage:") && c.EndsWith("olddriver.inf"));
            Assert.True(adapter.RegisteredDrivers.Contains("HP Universal Printing PCL 6"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task RollbackService_RestoresRemovedPrinterMarksSourceAndRecordsSnapshot()
    {
        var dir = Fixtures.NewTempDir("pt-rollback");
        try
        {
            var oldInf = WriteInf(dir, "olddriver.inf");
            var hp = Fixtures.Hp(infPath: oldInf);
            hp.Driver.OriginalInfName = "olddriver.inf";
            var adapter = new FakePrintAdapter(new[] { hp });
            var pnputil = new FakePnputil(); pnputil.Seed("oem10.inf", "olddriver.inf");
            pnputil.OnDriverDeleted = adapter.UnregisterByOriginalInf;
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var fix = new FixService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());
            var removed = await fix.RunAsync(new FixRunContext { Plan = await BuildPlanAsync(dir, adapter, hp, FlowMode.RemoveOnly) });
            Assert.True(removed.Success, removed.ErrorMessage);
            Assert.Empty(adapter.Queues);

            var removedView = hp.CloneShallow();
            removedView.Removed = true; removedView.Status = QueueStatus.Removed; removedView.Jobs.Clear(); removedView.LatestSnapshot = removed.Snapshot;
            var rollbackPlan = await BuildPlanAsync(dir, adapter, removedView, FlowMode.Rollback, snapshot: removed.Snapshot, folder: removed.Snapshot!.Folder);
            Assert.True(rollbackPlan.CanStart);
            Assert.Equal(new[] { "save", "driver", "add", "settings", "verify" }, rollbackPlan.ProgressSteps.Select(s => s.Key).ToArray());

            var rollback = new RollbackService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());
            var result = await rollback.RunAsync(new FixRunContext { Plan = rollbackPlan });
            Assert.True(result.Success, result.ErrorMessage + " | journal=" + string.Join(" ; ", result.Journal?.Entries.Select(e => e.Index + " " + e.StepId + " " + e.Status + " => " + e.Result)) + " | adapterQueues=" + string.Join(",", adapter.Queues.Select(x => x.Name)) + " | target=" + rollbackPlan.TargetQueueName);
            Assert.Equal("Completed", result.Journal!.Status);
            Assert.Equal(FlowMode.Rollback, result.Journal.Mode);
            Assert.Equal("Rolled back", result.Snapshot!.Mode);
            Assert.Equal("Old settings restored", result.Snapshot.Detail);
            Assert.NotEqual(removed.Snapshot.Folder, result.Snapshot.Folder);

            Assert.Single(adapter.Queues);
            var q = adapter.Queues[0];
            Assert.Equal("Front Desk HP LaserJet", q.Name);
            Assert.Equal("HP Universal Printing PCL 6", q.DriverName);
            Assert.Equal("IP_192.168.1.40", q.PortName);
            Assert.Equal("A4", q.Config.PaperSize);
            Assert.Equal("TwoSidedLongEdge", q.Config.DuplexingMode);
            Assert.True(q.Shared); Assert.Equal("FrontDesk-HP", q.ShareName);

            var history = await snapshots.ListSnapshotsAsync(AppPaths.PrinterKey(hp.Name));
            Assert.Equal(2, history.Count);
            var rollbackRecord = history.Single(s => s.Mode == "Rolled back");
            Assert.Equal("Completed", rollbackRecord.Journal!.Status);
            var sourceRecord = history.Single(s => s.Folder == removed.Snapshot.Folder);
            Assert.Equal("RolledBack", sourceRecord.Journal!.Status);
            var unfinished = await snapshots.FindUnfinishedAsync();
            Assert.DoesNotContain(unfinished, s => s.Journal?.Status == "Running" || s.Journal?.Status == "Failed");
            Assert.Empty(unfinished);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task RollbackService_NeedsReplaceConfirmationWhenQueueExists()
    {
        var dir = Fixtures.NewTempDir("pt-rollback-replace");
        try
        {
            var oldInf = WriteInf(dir, "olddriver.inf");
            var hp = Fixtures.Hp(infPath: oldInf);
            hp.Driver.OriginalInfName = "olddriver.inf";
            var adapter = new FakePrintAdapter(new[] { hp });
            var pnputil = new FakePnputil(); pnputil.Seed("oem10.inf", "olddriver.inf");
            pnputil.OnDriverDeleted = adapter.UnregisterByOriginalInf;
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var savedQueue = hp.CloneShallow(); // A4, two-sided, shared
            var snap = await snapshots.CaptureAsync(savedQueue, null, null, true);
            snap.Mode = "Fixed"; snap.Detail = "old";
            snap.Journal!.Status = "Completed";
            await snapshots.UpdateOutcomeAsync(snap, "Fixed", "old", snap.Journal);

            // The live queue now has different settings; rollback must restore the saved ones.
            adapter.Queues[0].Config = new PrintConfiguration { DuplexingMode = "OneSided", PaperSize = "Letter", Color = false, Collate = false };
            adapter.Queues[0].ShareName = "ChangedShare";
            var plan = await BuildPlanAsync(dir, adapter, adapter.Queues[0].CloneShallow(), FlowMode.Rollback, snapshot: snap, folder: snap.Folder);
            var rollback = new RollbackService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());

            var first = await rollback.RunAsync(new FixRunContext { Plan = plan, ReplaceExistingQueue = false });
            Assert.True(first.Failed);
            Assert.Equal("QueueExists", first.ErrorCode);
            Assert.Equal(2, first.FailedStepIndex);
            Assert.Equal("This printer is already installed. Replace it with the saved copy to roll back.", first.ErrorMessage);
            Assert.Single(adapter.Queues);
            Assert.Equal("ChangedShare", adapter.Queues[0].ShareName);
            Assert.Equal("Fixed", snap.Mode);

            var second = await rollback.RunAsync(new FixRunContext
            {
                Plan = plan, StartAtStep = first.FailedStepIndex, ExistingSnapshot = snap, ExistingJournal = first.Journal, ReplaceExistingQueue = true
            });
            Assert.True(second.Success, second.ErrorMessage);
            Assert.Equal("Completed", second.Journal!.Status);
            Assert.Single(adapter.Queues);
            var q = adapter.Queues[0];
            Assert.Equal("A4", q.Config.PaperSize);
            Assert.Equal("TwoSidedLongEdge", q.Config.DuplexingMode);
            Assert.True(q.Config.Color); Assert.True(q.Config.Collate);
            Assert.True(q.Shared); Assert.Equal("FrontDesk-HP", q.ShareName);
            Assert.Equal("Rolled back", second.Snapshot!.Mode);
            var source = (await snapshots.ListSnapshotsAsync(AppPaths.PrinterKey(hp.Name))).Single(s => s.Folder == snap.Folder);
            Assert.Equal("RolledBack", source.Journal!.Status);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task RollbackService_WsdSnapshotWithoutPortStopsWithClearMessage()
    {
        var dir = Fixtures.NewTempDir("pt-rollback-wsd");
        try
        {
            var wsd = Fixtures.WsdXerox();
            var adapter = new FakePrintAdapter(new[] { wsd });
            var pnputil = new FakePnputil(); pnputil.Seed("oem10.inf", "xeroxc405.inf");
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var snap = await snapshots.CaptureAsync(wsd, null, null, true);
            Assert.True(snap.DriverExported);
            adapter.Queues.Clear();
            adapter.Ports.Clear();
            adapter.UnregisterByOriginalInf("xeroxc405.inf");
            var removedView = wsd.CloneShallow(); removedView.Removed = true; removedView.Status = QueueStatus.Removed; removedView.LatestSnapshot = snap;
            var plan = await BuildPlanAsync(dir, adapter, removedView, FlowMode.Rollback, snapshot: snap, folder: snap.Folder);
            var rollback = new RollbackService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());
            var result = await rollback.RunAsync(new FixRunContext { Plan = plan });
            Assert.True(result.Failed);
            Assert.Equal("WsdPortMissing", result.ErrorCode);
            Assert.Equal("Windows network discovery must reconnect this printer before it can be restored.", result.ErrorMessage);
            Assert.Equal(plan.ProgressSteps.FindIndex(s => s.Key == "add"), result.FailedStepIndex);
            Assert.Empty(adapter.Queues);
            Assert.True(adapter.RegisteredDrivers.Contains("Xerox VersaLink C405 PS"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task FixService_ConnectionFix_ReconnectsRestoresSettingsAndReportsUnsupported()
    {
        var dir = Fixtures.NewTempDir("pt-conn");
        try
        {
            var conn = Fixtures.ConnectionHp();
            conn.Driver.InfPath = Path.Combine(dir, "hpm479.inf");
            var adapter = new FakePrintAdapter(new[] { conn }) { UnsupportedConfigField = "Duplex" };
            var pnputil = new FakePnputil();
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var plan = await BuildPlanAsync(dir, adapter, conn);
            Assert.True(plan.CanStart);
            var fix = new FixService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());
            var updates = new List<StepProgressUpdate>();
            var result = await fix.RunAsync(new FixRunContext { Plan = plan }, new InlineProgress<StepProgressUpdate>(updates.Add));

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(new[] { "save", "remove", "connect", "settings", "verify" }, result.Journal!.Entries.Select(e => e.StepId).ToArray());
            Assert.All(result.Journal.Entries, e => Assert.Equal("Completed", e.Status));
            Assert.Contains(result.Journal.Entries.Single(e => e.StepId == "settings").Result, "restored 3 of 4 values; not supported: Duplex");
            Assert.Equal(new[] { "Duplex" }, result.UnsupportedSettings.ToArray());
            Assert.Contains(result.Warnings, w => w.Contains("The old driver cannot be saved."));
            Assert.Equal("Fixed", result.Snapshot!.Mode);
            Assert.Equal("Connection restored", result.Snapshot.Detail);

            Assert.Contains(@"add-connection:\\PRINTSRV01\HP-Color", adapter.Calls);
            Assert.Single(adapter.Queues);
            var q = adapter.Queues[0];
            Assert.Equal("Print Room HP Color LaserJet", q.Name);
            Assert.True(q.Config.Color); Assert.True(q.Config.Collate);
            Assert.Equal("Letter", q.Config.PaperSize);
            Assert.Equal("OneSided", q.Config.DuplexingMode);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task RollbackService_ConnectionReplace_UsesRollbackStepsAndReplacesLiveConnection()
    {
        var dir = Fixtures.NewTempDir("pt-rollback-conn");
        try
        {
            var conn = Fixtures.ConnectionHp();
            var adapter = new FakePrintAdapter(new[] { conn });
            var pnputil = new FakePnputil();
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var savedQueue = conn.CloneShallow();
            var snap = await snapshots.CaptureAsync(savedQueue, null, null, true);
            snap.Mode = "Fixed"; snap.Detail = "old"; snap.Journal!.Status = "Completed";
            await snapshots.UpdateOutcomeAsync(snap, "Fixed", "old", snap.Journal);

            // The live connection still exists with different settings; rollback must replace it.
            adapter.Queues[0].Config = new PrintConfiguration { DuplexingMode = "OneSided", PaperSize = "A4", Color = false, Collate = false };
            var plan = await BuildPlanAsync(dir, adapter, adapter.Queues[0].CloneShallow(), FlowMode.Rollback, snapshot: snap, folder: snap.Folder);
            Assert.Equal(new[] { "save", "driver", "add", "settings", "verify" }, plan.ProgressSteps.Select(s => s.Key).ToArray());
            var rollback = new RollbackService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());

            var first = await rollback.RunAsync(new FixRunContext { Plan = plan, ReplaceExistingQueue = false });
            Assert.True(first.Failed);
            Assert.Equal("QueueExists", first.ErrorCode);
            Assert.Equal(2, first.FailedStepIndex);
            Assert.DoesNotContain(adapter.Calls, c => c.StartsWith("remove-queue") || c.StartsWith("add-connection"));

            var second = await rollback.RunAsync(new FixRunContext
            {
                Plan = plan, StartAtStep = first.FailedStepIndex, ExistingSnapshot = snap, ExistingJournal = first.Journal, ReplaceExistingQueue = true
            });
            Assert.True(second.Success, second.ErrorMessage);
            Assert.Equal("Completed", second.Journal!.Status);
            Assert.Single(adapter.Queues);
            var q = adapter.Queues[0];
            Assert.Equal("Letter", q.Config.PaperSize);
            Assert.Equal("TwoSidedLongEdge", q.Config.DuplexingMode);
            Assert.True(q.Config.Color);
            Assert.Contains("remove-queue:" + conn.Name, adapter.Calls);
            Assert.Contains(@"add-connection:\\PRINTSRV01\HP-Color", adapter.Calls);
            Assert.Equal("Rolled back", second.Snapshot!.Mode);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task FixService_CancelAfterSafeStepStopsBeforeRemoval()
    {
        var dir = Fixtures.NewTempDir("pt-cancel");
        try
        {
            var oldInf = WriteInf(dir, "olddriver.inf");
            var newInf = WriteInf(dir, "hpcu360u.inf");
            var hp = Fixtures.Hp(infPath: oldInf);
            hp.Driver.OriginalInfName = "olddriver.inf";
            var adapter = new FakePrintAdapter(new[] { hp });
            var pnputil = new FakePnputil(); pnputil.Seed("oem10.inf", "olddriver.inf");
            pnputil.OnDriverDeleted = adapter.UnregisterByOriginalInf;
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var driver = Fixtures.SavedDriver(newInf, "HP Universal Print Driver PCL 6", "8.2.0.26819", "HP Universal Print Driver PCL 6");
            var plan = await BuildPlanAsync(dir, adapter, hp, driver: driver);
            var fix = new FixService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());
            var checks = 0;
            Func<bool> cancel = () => ++checks >= 2;

            var result = await fix.RunAsync(new FixRunContext { Plan = plan }, cancelRequested: cancel);
            Assert.True(result.Cancelled);
            Assert.False(result.Success);
            Assert.False(result.Failed);
            Assert.Single(adapter.Queues);
            Assert.DoesNotContain(adapter.Calls, c => c.StartsWith("cancel-jobs") || c.StartsWith("remove-queue") || c.StartsWith("add-queue"));
            Assert.Single(result.Journal!.Entries);
            Assert.Equal("save", result.Journal.Entries[0].StepId);
            Assert.Equal("Completed", result.Journal.Entries[0].Status);
            Assert.Equal("Cancelled", result.Journal.Status);
            Assert.Equal("Stopped", result.Snapshot!.Mode);
            Assert.Equal("Cancelled before changes", result.Snapshot.Detail);
            Assert.Empty(await snapshots.FindUnfinishedAsync());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task FixService_SavesSnapshotInFolderShownOnCheckPlan()
    {
        var dir = Fixtures.NewTempDir("pt-folder");
        try
        {
            var oldInf = WriteInf(dir, "olddriver.inf");
            var newInf = WriteInf(dir, "hpcu360u.inf");
            var hp = Fixtures.Hp(infPath: oldInf);
            hp.Driver.OriginalInfName = "olddriver.inf";
            var adapter = new FakePrintAdapter(new[] { hp });
            var pnputil = new FakePnputil(); pnputil.Seed("oem10.inf", "olddriver.inf");
            pnputil.OnDriverDeleted = adapter.UnregisterByOriginalInf;
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var driver = Fixtures.SavedDriver(newInf, "HP Universal Print Driver PCL 6", "8.2.0.26819", "HP Universal Printing PCL 6");
            var shownFolder = Path.Combine(dir, "snapshots", AppPaths.PrinterKey(hp.Name), "shown-on-check");
            var plan = await BuildPlanAsync(dir, adapter, hp, driver: driver, folder: shownFolder);
            Assert.Equal(shownFolder, plan.SnapshotFolder);

            var fix = new FixService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());
            var result = await fix.RunAsync(new FixRunContext { Plan = plan });

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(shownFolder, result.Snapshot!.Folder);
            Assert.True(File.Exists(Path.Combine(shownFolder, "snapshot.json")));
            Assert.True(File.Exists(Path.Combine(shownFolder, "journal.json")));
            var history = await snapshots.ListSnapshotsAsync(AppPaths.PrinterKey(hp.Name));
            Assert.Equal(shownFolder, Assert.Single(history).Folder);
            Assert.Equal("Completed", result.Journal!.Status);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task RollbackService_OfflinePrinterFixedWithOverride_RollsBackToSavedPrinter()
    {
        var dir = Fixtures.NewTempDir("pt-offline-rollback");
        try
        {
            var oldInf = WriteInf(dir, "olddriver.inf");
            var newInf = WriteInf(dir, "hpcu360u.inf");
            var offline = Fixtures.OfflineHp();
            offline.Driver.InfPath = oldInf;
            offline.Driver.OriginalInfName = "olddriver.inf";
            var adapter = new FakePrintAdapter(new[] { offline });
            var pnputil = new FakePnputil(); pnputil.Seed("oem10.inf", "olddriver.inf");
            pnputil.OnDriverDeleted = adapter.UnregisterByOriginalInf;
            var snapshots = new SnapshotService(pnputil, new NullLog(), Path.Combine(dir, "snapshots"));
            var driver = Fixtures.SavedDriver(newInf, "HP Universal Print Driver PCL 6", "8.2.0.26819", "HP Universal Printing PCL 6");

            // The printer is offline when the user continues with the same address.
            var blocked = await BuildPlanAsync(dir, adapter, offline, driver: driver);
            Assert.True(blocked.OfflineBlocked);
            var fixPlan = await BuildPlanAsync(dir, adapter, offline, driver: driver, overrideOffline: true);
            Assert.True(fixPlan.CanStart);
            var fix = new FixService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());
            var fixedResult = await fix.RunAsync(new FixRunContext { Plan = fixPlan });
            Assert.True(fixedResult.Success, fixedResult.ErrorMessage);
            var snap = fixedResult.Snapshot!;
            Assert.True(snap.Queue.Offline);
            Assert.Single(adapter.Queues);

            // Rollback must not ask for the offline override again.
            var live = adapter.Queues[0].CloneShallow();
            var rollbackPlan = await BuildPlanAsync(dir, adapter, live, FlowMode.Rollback, snapshot: snap, folder: snap.Folder);
            Assert.False(rollbackPlan.OfflineBlocked);
            Assert.True(rollbackPlan.CanStart);
            Assert.Equal("", rollbackPlan.Hint);
            Assert.Equal(new[] { "save", "driver", "add", "settings", "verify" }, rollbackPlan.ProgressSteps.Select(s => s.Key).ToArray());

            var rollback = new RollbackService(adapter, pnputil, snapshots, new FakeFetch(), new NullLog());
            var result = await rollback.RunAsync(new FixRunContext { Plan = rollbackPlan, ReplaceExistingQueue = true });
            Assert.True(result.Success, result.ErrorMessage + " | journal=" + string.Join(" ; ", result.Journal?.Entries.Select(e => e.Index + " " + e.StepId + " " + e.Status + " => " + e.Result)) + " | adapterQueues=" + string.Join(",", adapter.Queues.Select(x => x.Name)));
            Assert.Equal("Completed", result.Journal!.Status);
            Assert.Equal("Rolled back", result.Snapshot!.Mode);
            Assert.Single(adapter.Queues);
            var q = adapter.Queues[0];
            Assert.Equal(offline.Name, q.Name);
            Assert.Equal("IP_192.168.1.77", q.PortName);
            Assert.Equal("A4", q.Config.PaperSize);
            Assert.Equal("TwoSidedLongEdge", q.Config.DuplexingMode);
            Assert.True(q.Config.Color);
            Assert.Empty(await snapshots.FindUnfinishedAsync());
        }
        finally { Directory.Delete(dir, true); }
    }
}
