using PrinterTool.Core.Models;

namespace PrinterTool.Core;

public sealed class DriverBackupCheck
{
    public bool IsInbox { get; set; }
    public bool CanSave { get; set; }
    public string? PublishedName { get; set; }
    public string Message { get; set; } = "";
}

public interface ISnapshotService
{
    string PrepareFolder(PrinterQueue queue);
    Task<DriverBackupCheck> CheckDriverBackupAsync(PrinterQueue queue, CancellationToken ct = default);
    Task<SnapshotRecord> CaptureAsync(PrinterQueue queue, string? resolvedWsdAddress = null, string? wsdEvidence = null, bool exportDriver = true, CancellationToken ct = default, string? folder = null);
    Task SaveJournalAsync(SnapshotRecord snapshot, JournalRecord journal, CancellationToken ct = default);
    Task UpdateOutcomeAsync(SnapshotRecord snapshot, string mode, string detail, JournalRecord journal, CancellationToken ct = default);
    Task<SnapshotRecord> RecordRollbackAsync(PrinterQueue restoredQueue, SnapshotRecord source, JournalRecord journal, CancellationToken ct = default);
    Task MarkJournalRolledBackAsync(SnapshotRecord source, CancellationToken ct = default);
    Task<IReadOnlyList<SnapshotRecord>> ListSnapshotsAsync(string printerKey, CancellationToken ct = default);
    Task<SnapshotRecord?> GetLatestAsync(string printerKey, CancellationToken ct = default);
    Task<IReadOnlyList<SnapshotRecord>> ListLatestPerPrinterAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SnapshotRecord>> FindUnfinishedAsync(CancellationToken ct = default);
    Task<string> ReadLogAsync(SnapshotRecord snapshot, CancellationToken ct = default);
}

public interface IInventoryService
{
    Task<InventoryResult> GetInventoryAsync(CancellationToken ct = default);
}

public sealed class InventoryResult
{
    public List<PrinterQueue> Printers { get; set; } = new();
    public List<SnapshotRecord> Unfinished { get; set; } = new();
    public string? LoadError { get; set; }
}

public sealed class FixRunResult
{
    public bool Success { get; set; }
    public bool Cancelled { get; set; }
    public bool Failed { get; set; }
    public int FailedStepIndex { get; set; } = -1;
    public string ErrorCode { get; set; } = "";
    public string ErrorMessage { get; set; } = "";
    public List<string> UnsupportedSettings { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public bool DriverRemovalFailedButContinued { get; set; }
    public bool RebootNeeded { get; set; }
    public PrinterQueue? RestoredQueue { get; set; }
    public SnapshotRecord? Snapshot { get; set; }
    public JournalRecord? Journal { get; set; }
    public string? WsdEvidence { get; set; }
    // What the driver step found, so a retry that starts later does not download or resolve again.
    public DriverCandidate? ResolvedDriver { get; set; }
    public string? RegisteredDriverName { get; set; }
    public bool ReuseExistingDriver { get; set; }
}

public sealed class StepProgressUpdate
{
    public int StepIndex { get; set; }
    public string StepKey { get; set; } = "";
    public string Status { get; set; } = "started"; // started | completed | failed | skipped
    public string Technical { get; set; } = "";
    public string Message { get; set; } = "";
    public bool CancelAllowed { get; set; }
}
