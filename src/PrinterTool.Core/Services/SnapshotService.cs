using PrinterTool.Core.Models;

namespace PrinterTool.Core.Services;

public sealed class SnapshotService : ISnapshotService
{
    private readonly IPnputilAdapter _pnputil;
    private readonly ILogService _log;
    private readonly string _root;
    private readonly bool _restrictAcl;

    public SnapshotService(IPnputilAdapter pnputil, ILogService? log = null, string? snapshotsRoot = null, bool restrictAcl = false)
    {
        _pnputil = pnputil;
        _log = log ?? new FileLogService();
        _root = snapshotsRoot ?? AppPaths.SnapshotsDir;
        _restrictAcl = restrictAcl;
    }

    public string PrepareFolder(PrinterQueue queue)
    {
        var key = AppPaths.PrinterKey(queue.Name);
        var baseFolder = Path.Combine(_root, key);
        var now = DateTimeOffset.UtcNow;
        var folder = Path.Combine(baseFolder, AppPaths.FormatFolderTimestamp(now));
        var suffix = 1;
        while (Directory.Exists(folder)) folder = Path.Combine(baseFolder, AppPaths.FormatFolderTimestamp(now) + "-" + (++suffix));
        return folder;
    }

    public async Task<DriverBackupCheck> CheckDriverBackupAsync(PrinterQueue queue, CancellationToken ct = default)
    {
        if (queue.Driver.Inbox)
            return new DriverBackupCheck { IsInbox = true, CanSave = true, Message = "The old driver is supplied by Windows and is not exported." };
        if (string.IsNullOrWhiteSpace(queue.Driver.InfPath))
            return new DriverBackupCheck { CanSave = false, Message = "The old driver cannot be saved. Rollback may need Windows Update or a driver folder." };

        try
        {
            var drivers = await _pnputil.EnumDriversAsync(ct).ConfigureAwait(false);
            var file = Path.GetFileName(queue.Driver.InfPath);
            var match = drivers.FirstOrDefault(d =>
                !string.IsNullOrWhiteSpace(d.OriginalName) && d.OriginalName.Equals(file, StringComparison.OrdinalIgnoreCase));
            if (match == null && !string.IsNullOrWhiteSpace(queue.Driver.OriginalInfName))
                match = drivers.FirstOrDefault(d => d.OriginalName.Equals(queue.Driver.OriginalInfName, StringComparison.OrdinalIgnoreCase));
            if (match == null)
                return new DriverBackupCheck { CanSave = false, Message = "The old driver cannot be saved. Rollback may need Windows Update or a driver folder." };
            return new DriverBackupCheck { CanSave = true, PublishedName = match.PublishedName, Message = "The old driver will be saved before removal." };
        }
        catch (Exception ex)
        {
            _log.Error("Could not check whether the old driver can be exported.", ex);
            return new DriverBackupCheck { CanSave = false, Message = "The old driver cannot be saved. Rollback may need Windows Update or a driver folder." };
        }
    }

    public async Task<SnapshotRecord> CaptureAsync(PrinterQueue queue, string? resolvedWsdAddress = null, string? wsdEvidence = null, bool exportDriver = true, CancellationToken ct = default, string? folder = null)
    {
        var targetFolder = string.IsNullOrWhiteSpace(folder) ? PrepareFolder(queue) : folder!;
        Directory.CreateDirectory(targetFolder);
        TryRestrictAcl(targetFolder);
        Directory.CreateDirectory(Path.Combine(targetFolder, "logs"));

        var snapshot = new SnapshotRecord
        {
            SchemaVersion = 1,
            PrinterKey = AppPaths.PrinterKey(queue.Name),
            CapturedAt = DateTimeOffset.UtcNow,
            MachineName = Environment.MachineName,
            OsBuild = Environment.OSVersion.VersionString,
            ToolVersion = AppPaths.ToolVersion,
            Mode = "In progress",
            Detail = "",
            Folder = targetFolder,
            JournalFolder = Path.Combine(targetFolder, "journal.json"),
            Queue = CloneSavedQueue(queue),
            JobsCount = queue.Jobs.Count,
            ResolvedWsdAddress = resolvedWsdAddress,
            WsdEvidence = wsdEvidence,
            DriverInfName = queue.Driver.OriginalInfName,
            DriverModel = queue.DriverName
        };
        snapshot.SnapshotId = AppPaths.PrinterKey(queue.Name) + "-" + Path.GetFileName(targetFolder);

        if (!exportDriver)
        {
            snapshot.DriverExportMessage = "The saved driver package comes from an earlier snapshot.";
        }
        else if (queue.Driver.Inbox)
        {
            snapshot.DriverExported = false;
            snapshot.DriverExportMessage = "Inbox driver: supplied by Windows, not exported.";
        }
        else
        {
            var check = await CheckDriverBackupAsync(queue, ct).ConfigureAwait(false);
            snapshot.DriverPublishedName = check.PublishedName;
            if (!check.CanSave)
            {
                snapshot.DriverExportFailed = true;
                snapshot.DriverExportMessage = check.Message;
            }
            else if (!string.IsNullOrWhiteSpace(check.PublishedName))
            {
                try
                {
                    var driverDir = Path.Combine(targetFolder, "driver");
                    await _pnputil.ExportDriverAsync(check.PublishedName!, driverDir, ct).ConfigureAwait(false);
                    snapshot.DriverExported = Directory.Exists(driverDir);
                    snapshot.ExportedDriverFolder = snapshot.DriverExported ? driverDir : null;
                    snapshot.DriverExportMessage = "The old driver was saved to the snapshot folder.";
                }
                catch (Exception ex)
                {
                    snapshot.DriverExportFailed = true;
                    snapshot.DriverExportMessage = "The old driver cannot be saved. Rollback may need Windows Update or a driver folder.";
                    _log.Error("Driver export failed during snapshot.", ex);
                }
            }
        }

        snapshot.Journal = new JournalRecord
        {
            PrinterKey = snapshot.PrinterKey,
            PrinterName = queue.Name,
            Mode = FlowMode.Fix,
            Status = "Running",
            StartedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        Json.WriteAtomic(Path.Combine(targetFolder, "snapshot.json"), snapshot);
        Json.WriteAtomic(Path.Combine(targetFolder, "journal.json"), snapshot.Journal);
        _log.Info($"Snapshot captured for \"{queue.Name}\" at {targetFolder}");
        return snapshot;
    }

    private static PrinterQueue CloneSavedQueue(PrinterQueue q)
    {
        var c = q.CloneShallow();
        c.Jobs = new List<PrintJobInfo>();
        c.LatestSnapshot = null;
        c.Status = QueueStatus.Ready;
        c.Flag = "";
        c.Description = "";
        return c;
    }

    public Task SaveJournalAsync(SnapshotRecord snapshot, JournalRecord journal, CancellationToken ct = default)
    {
        snapshot.Journal = journal;
        var folder = snapshot.Folder;
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
            Json.WriteAtomic(Path.Combine(folder, "journal.json"), journal);
            Json.WriteAtomic(Path.Combine(folder, "snapshot.json"), snapshot);
        }
        return Task.CompletedTask;
    }

    public async Task UpdateOutcomeAsync(SnapshotRecord snapshot, string mode, string detail, JournalRecord journal, CancellationToken ct = default)
    {
        snapshot.Mode = mode;
        snapshot.Detail = detail;
        snapshot.Journal = journal;
        if (!string.IsNullOrWhiteSpace(snapshot.Folder))
        {
            Directory.CreateDirectory(snapshot.Folder);
            Json.WriteAtomic(Path.Combine(snapshot.Folder, "journal.json"), journal);
            Json.WriteAtomic(Path.Combine(snapshot.Folder, "snapshot.json"), snapshot);
        }
        await Task.CompletedTask;
    }

    public async Task<SnapshotRecord> RecordRollbackAsync(PrinterQueue restoredQueue, SnapshotRecord source, JournalRecord journal, CancellationToken ct = default)
    {
        var folder = PrepareFolder(restoredQueue);
        Directory.CreateDirectory(folder);
        TryRestrictAcl(folder);
        var snap = new SnapshotRecord
        {
            SchemaVersion = 1,
            PrinterKey = AppPaths.PrinterKey(restoredQueue.Name),
            CapturedAt = DateTimeOffset.UtcNow,
            MachineName = Environment.MachineName,
            OsBuild = Environment.OSVersion.VersionString,
            ToolVersion = AppPaths.ToolVersion,
            Mode = "Rolled back",
            Detail = "Old settings restored",
            Folder = folder,
            JournalFolder = Path.Combine(folder, "journal.json"),
            Queue = CloneSavedQueue(restoredQueue),
            JobsCount = 0,
            ResolvedWsdAddress = source.ResolvedWsdAddress,
            WsdEvidence = source.WsdEvidence,
            DriverPublishedName = source.DriverPublishedName,
            DriverExported = source.DriverExported,
            ExportedDriverFolder = source.ExportedDriverFolder,
            DriverExportFailed = source.DriverExportFailed,
            DriverExportMessage = source.DriverExportMessage,
            DriverInfName = restoredQueue.Driver.OriginalInfName,
            DriverModel = restoredQueue.DriverName,
            Journal = journal
        };
        snap.SnapshotId = AppPaths.PrinterKey(restoredQueue.Name) + "-" + Path.GetFileName(folder);
        Json.WriteAtomic(Path.Combine(folder, "snapshot.json"), snap);
        Json.WriteAtomic(Path.Combine(folder, "journal.json"), journal);
        await Task.CompletedTask;
        return snap;
    }

    public async Task MarkJournalRolledBackAsync(SnapshotRecord source, CancellationToken ct = default)
    {
        if (source.Journal == null) return;
        source.Journal.Status = "RolledBack";
        source.Journal.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveJournalAsync(source, source.Journal, ct).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<SnapshotRecord>> ListSnapshotsAsync(string printerKey, CancellationToken ct = default)
    {
        var list = new List<SnapshotRecord>();
        var baseDir = Path.Combine(_root, printerKey);
        if (!Directory.Exists(baseDir)) return Task.FromResult<IReadOnlyList<SnapshotRecord>>(list);
        foreach (var dir in Directory.EnumerateDirectories(baseDir))
        {
            var file = Path.Combine(dir, "snapshot.json");
            if (!File.Exists(file)) continue;
            try
            {
                var snap = Json.Deserialize<SnapshotRecord>(File.ReadAllText(file));
                if (snap != null) list.Add(snap);
            }
            catch (Exception ex) { _log.Error($"Could not read snapshot {file}.", ex); }
        }
        return Task.FromResult<IReadOnlyList<SnapshotRecord>>(list.OrderByDescending(s => s.CapturedAt).ToList());
    }

    public async Task<SnapshotRecord?> GetLatestAsync(string printerKey, CancellationToken ct = default) =>
        (await ListSnapshotsAsync(printerKey, ct).ConfigureAwait(false)).FirstOrDefault();

    public async Task<IReadOnlyList<SnapshotRecord>> ListLatestPerPrinterAsync(CancellationToken ct = default)
    {
        var list = new List<SnapshotRecord>();
        if (!Directory.Exists(_root)) return list;
        foreach (var keyDir in Directory.EnumerateDirectories(_root))
        {
            var latest = await GetLatestAsync(Path.GetFileName(keyDir), ct).ConfigureAwait(false);
            if (latest != null) list.Add(latest);
        }
        return list;
    }

    public async Task<IReadOnlyList<SnapshotRecord>> FindUnfinishedAsync(CancellationToken ct = default)
    {
        var result = new List<SnapshotRecord>();
        if (!Directory.Exists(_root)) return result;
        foreach (var keyDir in Directory.EnumerateDirectories(_root))
        {
            var key = Path.GetFileName(keyDir);
            var latest = await GetLatestAsync(key, ct).ConfigureAwait(false);
            if (latest?.Journal != null && (latest.Journal.Status == "Running" || latest.Journal.Status == "Failed" || latest.Journal.Status == "Paused"))
                result.Add(latest);
        }
        return result;
    }

    public Task<string> ReadLogAsync(SnapshotRecord snapshot, CancellationToken ct = default)
    {
        if (snapshot.Journal == null) return Task.FromResult("No log was saved for this operation.");
        var lines = new List<string>();
        foreach (var e in snapshot.Journal.Entries)
        {
            var end = e.EndedAt.HasValue ? " · " + (e.EndedAt.Value - e.StartedAt).TotalSeconds.ToString("0.0") + "s" : "";
            lines.Add($"[{e.StartedAt.ToLocalTime():HH:mm:ss}] {e.Status.ToUpperInvariant()} {e.Operation}{end}{(string.IsNullOrWhiteSpace(e.Result) ? "" : " → " + e.Result)}");
        }
        if (string.IsNullOrWhiteSpace(snapshot.Journal.ErrorMessage) == false)
            lines.Add($"[{snapshot.Journal.UpdatedAt.ToLocalTime():HH:mm:ss}] FAIL {snapshot.Journal.ErrorMessage}");
        if (snapshot.Journal.Status == "Failed")
            lines.Add($"journal.json → failed at step {snapshot.Journal.FailedStepIndex}; snapshot kept; no settings deleted");
        return Task.FromResult(string.Join(Environment.NewLine, lines));
    }

    private void TryRestrictAcl(string folder)
    {
        if (!_restrictAcl) return;
        try
        {
            var args = new[] { folder, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F" };
            var res = ProcessHelper.RunAsync("icacls.exe", args, timeoutMs: 15000).GetAwaiter().GetResult();
            if (res.ExitCode != 0) _log.Error("Could not restrict snapshot folder permissions: " + res.StdErr.Trim());
        }
        catch (Exception ex) { _log.Error("Could not restrict snapshot folder permissions.", ex); }
    }
}
