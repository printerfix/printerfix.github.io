using System.Text.Json.Serialization;

namespace PrinterTool.Core.Models;

public enum ConnectionKind { Network, Usb, SharedFromAnotherPc, Local }

public enum QueueStatus { Attention, Stuck, Offline, Ready, Removed }

public enum FlowMode { Fix, RemoveOnly, Reinstall, Rollback, Install }

public enum DriverSourceKind { Catalog, Saved, Manual, Snapshot, Ipp }

public enum JobClearOutcome { Cleared, Remaining }

public sealed class PrintConfiguration
{
    public string DuplexingMode { get; set; } = "OneSided";
    public string PaperSize { get; set; } = "Letter";
    public bool Color { get; set; } = true;
    public bool Collate { get; set; } = true;

    [JsonIgnore] public string DuplexLabel => DuplexingMode switch
    {
        "TwoSidedLongEdge" => "Two-sided, long edge",
        "TwoSidedShortEdge" => "Two-sided, short edge",
        "OneSided" => "One-sided",
        _ => string.IsNullOrWhiteSpace(DuplexingMode) ? "One-sided" : DuplexingMode
    };
    [JsonIgnore] public string ColorLabel => Color ? "Color" : "Monochrome";
    [JsonIgnore] public string CollateLabel => Collate ? "On" : "Off";
    [JsonIgnore] public string Summary => $"{PaperSize} · {DuplexLabel} · {ColorLabel} · Collate {CollateLabel.ToLowerInvariant()}";

    public PrintConfiguration Clone() => (PrintConfiguration)MemberwiseClone();

    public bool EqualsConfig(PrintConfiguration other) =>
        string.Equals(DuplexingMode, other.DuplexingMode, StringComparison.OrdinalIgnoreCase)
        && string.Equals(PaperSize, other.PaperSize, StringComparison.OrdinalIgnoreCase)
        && Color == other.Color && Collate == other.Collate;
}

public sealed class PrintJobInfo
{
    public int Id { get; set; }
    public string Document { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime? SubmittedAt { get; set; }
    public int Pages { get; set; }

    [JsonIgnore] public TimeSpan Age => SubmittedAt.HasValue ? DateTime.Now - SubmittedAt.Value : TimeSpan.Zero;
    [JsonIgnore] public bool IsStuck => Age.TotalMinutes > 10 || LooksStuck(Status);

    public static bool LooksStuck(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return false;
        var s = status.ToLowerInvariant();
        return s.Contains("error") || s.Contains("offline") || s.Contains("blocked") || s.Contains("intervention") || s.Contains("paused") || s.Contains("not available");
    }

    [JsonIgnore] public string AgeLabel
    {
        get
        {
            var age = Age;
            if (age.TotalMinutes >= 60) return $"{(int)age.TotalHours} hr {age.Minutes} min";
            if (age.TotalMinutes >= 1) return $"{(int)age.TotalMinutes} min";
            return "just now";
        }
    }

    [JsonIgnore] public string Line => $"Job #{Id} · {Document} · {Status} · {AgeLabel}";
}

public sealed class DriverDetails
{
    public string Name { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string Version { get; set; } = "";
    public string DriverDateText { get; set; } = "";
    public DateTime? DriverDate { get; set; }
    public string InfPath { get; set; } = "";
    public string OriginalInfName { get; set; } = "";
    public string Environment { get; set; } = "";
    public bool Inbox { get; set; }
    public bool Generic { get; set; }
    public bool Old { get; set; }

    [JsonIgnore] public string DisplayDate => DriverDate.HasValue ? DriverDate.Value.ToString("d MMMM yyyy") : DriverDateText;
    public DriverDetails Clone() => (DriverDetails)MemberwiseClone();
}

public sealed class PortDetails
{
    public string Name { get; set; } = "";
    public string Monitor { get; set; } = "";
    public string? IpAddress { get; set; }
    public int? PortNumber { get; set; }
    public string Protocol { get; set; } = "Raw (TCP)";
    public int ProtocolNumber { get; set; } = 1;
    public bool SnmpEnabled { get; set; } = true;
    public string SnmpCommunity { get; set; } = "public";
    public string LprQueue { get; set; } = "";
    public bool LprByteCounting { get; set; }
    public bool Wsd { get; set; }
    public PortDetails Clone() => (PortDetails)MemberwiseClone();
}

public sealed class ScanDeviceInfo
{
    public string Name { get; set; } = "";
    public string Status { get; set; } = "";
    public ScanDeviceInfo Clone() => new() { Name = Name, Status = Status };
}

public sealed class PrinterQueue
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string PortName { get; set; } = "";
    public string DriverName { get; set; } = "";
    public bool Shared { get; set; }
    public string ShareName { get; set; } = "";
    public bool Published { get; set; }
    public string Location { get; set; } = "";
    public string Comment { get; set; } = "";
    public string PrintProcessor { get; set; } = "winprint";
    public string DataType { get; set; } = "RAW";
    public int Priority { get; set; } = 1;
    public bool KeepPrintedJobs { get; set; }
    public string StartTime { get; set; } = "";
    public string UntilTime { get; set; } = "";
    public string SeparatorFile { get; set; } = "";
    public string PermissionSddl { get; set; } = "";

    public ConnectionKind Connection { get; set; } = ConnectionKind.Local;
    public string? IpAddress { get; set; }
    public string? SharePath { get; set; }
    public string SharedFrom { get; set; } = "";
    public bool Wsd { get; set; }
    public bool Offline { get; set; }
    public bool Removed { get; set; }
    public string PrinterStatusText { get; set; } = "";

    public string Brand { get; set; } = "Other";
    public string Model { get; set; } = "";
    public string ModelEvidence { get; set; } = "";

    // Multifunction (print/scan/copy) detection and the scanner devices found for this printer.
    public bool Multifunction { get; set; }
    public bool ScannerCheckOk { get; set; } = true;
    public List<ScanDeviceInfo> Scanners { get; set; } = new();

    public PrintConfiguration Config { get; set; } = new();
    public List<PrintJobInfo> Jobs { get; set; } = new();
    public DriverDetails Driver { get; set; } = new();
    public PortDetails Port { get; set; } = new();

    public QueueStatus Status { get; set; } = QueueStatus.Ready;
    public string Flag { get; set; } = "";
    public string Description { get; set; } = "";

    [JsonIgnore] public bool HasSnapshot => LatestSnapshot is not null;
    [JsonIgnore] public SnapshotRecord? LatestSnapshot { get; set; }
    [JsonIgnore] public CatalogEntry? CatalogMatch { get; set; }

    [JsonIgnore] public string StatusLabel => Status switch
    {
        QueueStatus.Attention => "Needs attention",
        QueueStatus.Stuck => "Jobs stuck",
        QueueStatus.Offline => "Offline",
        QueueStatus.Ready => "Ready",
        QueueStatus.Removed => "Removed",
        _ => "Ready"
    };

    [JsonIgnore] public string ConnectionLabel
    {
        get
        {
            if (Removed) return "Removed from this PC";
            if (Connection == ConnectionKind.Usb) return "USB";
            if (Connection == ConnectionKind.SharedFromAnotherPc) return "Shared from another PC";
            if (Connection == ConnectionKind.Network && Shared) return "Shared from this PC";
            if (Connection == ConnectionKind.Network) return "Network";
            return "Local";
        }
    }

    [JsonIgnore] public string ConnectionAddress
    {
        get
        {
            if (Removed) return "Saved settings kept";
            if (Connection == ConnectionKind.SharedFromAnotherPc) return SharePath ?? "";
            if (Connection == ConnectionKind.Network) return IpAddress ?? "Address not found";
            return PortName;
        }
    }

    [JsonIgnore] public string RowMeta => $"{ConnectionLabel} · {ConnectionAddress} · {DriverName}";
    [JsonIgnore] public string RowFlag => Removed ? "Saved settings are ready" : Flag;

    public PrinterQueue CloneShallow()
    {
        var q = (PrinterQueue)MemberwiseClone();
        q.Config = Config.Clone();
        q.Jobs = Jobs.Select(j => new PrintJobInfo { Id = j.Id, Document = j.Document, Status = j.Status, SubmittedAt = j.SubmittedAt, Pages = j.Pages }).ToList();
        q.Driver = Driver.Clone();
        q.Port = Port.Clone();
        q.Scanners = Scanners.Select(s => s.Clone()).ToList();
        q.LatestSnapshot = null;
        q.CatalogMatch = null;
        return q;
    }
}

public sealed class SnapshotRecord
{
    public int SchemaVersion { get; set; } = 1;
    public string SnapshotId { get; set; } = "";
    public string PrinterKey { get; set; } = "";
    public DateTimeOffset CapturedAt { get; set; }
    public string MachineName { get; set; } = "";
    public string OsBuild { get; set; } = "";
    public string ToolVersion { get; set; } = "";

    public string Mode { get; set; } = "Snapshot";
    public string Detail { get; set; } = "";
    public string Folder { get; set; } = "";
    public string JournalFolder { get; set; } = "";

    public PrinterQueue Queue { get; set; } = new();
    public int JobsCount { get; set; }
    public string? ResolvedWsdAddress { get; set; }
    public string? WsdEvidence { get; set; }

    public string? DriverPublishedName { get; set; }
    public bool DriverExported { get; set; }
    public string? ExportedDriverFolder { get; set; }
    public bool DriverExportFailed { get; set; }
    public string? DriverExportMessage { get; set; }
    public string? DriverModel { get; set; }
    public string? DriverInfName { get; set; }

    public JournalRecord? Journal { get; set; }

    [JsonIgnore] public string CapturedLabel => CapturedAt.ToLocalTime().ToString("d MMMM yyyy, HH:mm");
}

public sealed class JournalRecord
{
    public string PrinterKey { get; set; } = "";
    public string PrinterName { get; set; } = "";
    public FlowMode Mode { get; set; }
    public string Status { get; set; } = "Running";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public int FailedStepIndex { get; set; } = -1;
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public List<JournalEntry> Entries { get; set; } = new();
}

public sealed class JournalEntry
{
    public int Index { get; set; }
    public string StepId { get; set; } = "";
    public string Operation { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string Result { get; set; } = "";
    public string Undo { get; set; } = "";
}

public sealed class Catalog
{
    public int SchemaVersion { get; set; } = 1;
    public string CatalogVersion { get; set; } = "";
    public DateTimeOffset GeneratedAt { get; set; }
    public List<CatalogEntry> Entries { get; set; } = new();
}

public sealed class CatalogEntry
{
    public string Id { get; set; } = "";
    public string Brand { get; set; } = "";
    public List<string> Windows { get; set; } = new();
    public string Arch { get; set; } = "x64";
    public int Rank { get; set; }
    public CatalogMatch Match { get; set; } = new();
    public CatalogDriver Driver { get; set; } = new();
}

public sealed class CatalogMatch
{
    public string DriverNameRegex { get; set; } = "";
    public string ModelRegex { get; set; } = "";
    public string? RequiresDriverPageLanguage { get; set; }
}

public sealed class CatalogDriver
{
    public string DisplayName { get; set; } = "";
    public string Version { get; set; } = "";
    public string DriverDate { get; set; } = "";
    public string Url { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Archive { get; set; } = "zip";
    public string InfName { get; set; } = "";
    public CatalogModelSpec Model { get; set; } = new();
}

public sealed class CatalogModelSpec
{
    public string? Literal { get; set; }
    public string? Template { get; set; }
}

public sealed class DriverCandidate
{
    public DriverSourceKind Source { get; set; } = DriverSourceKind.Catalog;
    public string Brand { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Version { get; set; } = "";
    public string DriverDateText { get; set; } = "";
    public string InfName { get; set; } = "";
    public string ModelName { get; set; } = "";
    public string InfPath { get; set; } = "";
    public string InstalledPath { get; set; } = "";
    public string? Folder { get; set; }
    public string? ExportedDriverFolder { get; set; }
    public bool NeedsDownload { get; set; }
    public long SizeBytes { get; set; }
    public bool IsInbox { get; set; }
    public string ShortSource { get; set; } = "";
    public string FooterSource { get; set; } = "";
    public CatalogEntry? CatalogEntry { get; set; }
    public Catalog Catalog { get; set; } = new();

    [JsonIgnore] public string SizeLabel => SizeBytes > 0 ? $"{SizeBytes / (1024.0 * 1024.0):0.0} MB" : "";
}

public sealed class RawInventory
{
    public List<PrinterQueue> Queues { get; set; } = new();

    // Imaging devices (scanners) installed on this PC, from Windows Plug and Play.
    public List<ScanDeviceInfo> Scanners { get; set; } = new();
    public bool ScannerCheckOk { get; set; } = true;
}
