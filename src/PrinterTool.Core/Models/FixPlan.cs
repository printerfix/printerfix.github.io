using System.Text.Json.Serialization;

namespace PrinterTool.Core.Models;

public sealed class PlanStep
{
    public string Text { get; set; } = "";
    public string Note { get; set; } = "";
}

public sealed class PlanTip
{
    public string Tone { get; set; } = "info"; // ok | info | warn
    public string Text { get; set; } = "";
}

public sealed class ProgressStepDef
{
    public string Key { get; set; } = "";
    public string DoneLabel { get; set; } = "";
    public string ActiveLabel { get; set; } = "";
    public string PendingLabel { get; set; } = "";
    public bool Safe { get; set; }
    public string TimeHint { get; set; } = "";
    public string Technical { get; set; } = "";
    public string Undo { get; set; } = "";
}

public sealed class FlowBuildInput
{
    public PrinterQueue Printer { get; set; } = new();
    public FlowMode Mode { get; set; } = FlowMode.Fix;
    public SnapshotRecord? Snapshot { get; set; }
    public DriverCandidate? Driver { get; set; }
    public bool DriverHelp { get; set; }
    public string? WsdAddress { get; set; }
    public string? WsdEvidence { get; set; }
    public bool OverrideOffline { get; set; }
    public bool DriverBackupUnavailable { get; set; }
    public string? DriverBackupMessage { get; set; }
    public string Folder { get; set; } = "";
    // Set only for FlowMode.Install: the printer found on the network that will be added.
    public DiscoveredPrinter? Device { get; set; }
}

public sealed class FixPlan
{
    public PrinterQueue Printer { get; set; } = new();
    public FlowMode Mode { get; set; }
    public SnapshotRecord? Snapshot { get; set; }
    public DriverCandidate? Driver { get; set; }
    public bool DriverHelp { get; set; }

    // Scanner state for multifunction printers. Print drivers and scanner drivers are separate.
    public bool IsMultifunction { get; set; }
    public bool ScannerCheckOk { get; set; } = true;
    public List<string> ScannerNames { get; set; } = new();
    public bool HasScanner => ScannerNames.Count > 0;

    public bool IsRemoveOnly => Mode == FlowMode.RemoveOnly;
    public bool IsReinstall => Mode == FlowMode.Reinstall;
    public bool IsRollback => Mode == FlowMode.Rollback;
    public bool IsInstall => Mode == FlowMode.Install;
    public bool IsConnection => Printer.Connection == ConnectionKind.SharedFromAnotherPc;
    public bool IsUsb => Printer.Connection == ConnectionKind.Usb;
    public bool IsNetwork => Printer.Connection == ConnectionKind.Network;
    public bool ConvertWsd { get; set; }
    public string? TargetIp { get; set; }
    public string? SharePath { get; set; }
    public string TargetPortName { get; set; } = "";    public string SourcePortName { get; set; } = "";
    public string TargetQueueName { get; set; } = "";
    public string SourceQueueName { get; set; } = "";
    public bool QueueRenamed { get; set; }
    public bool PortRenamed { get; set; }
    public bool PortNameCollision { get; set; }    public string SnapshotFolder { get; set; } = "";
    public int JobsToClear { get; set; }
    public int JobsTotal { get; set; }
    public bool HasStuckJobs => JobsToClear > 0;
    public bool NeedsWsdAddress { get; set; }
    public bool OfflineBlocked { get; set; }
    public bool DriverBackupUnavailable { get; set; }
    public string DriverBackupMessage { get; set; } = "";
    public bool CanStart { get; set; } = true;
    public string Hint { get; set; } = "";
    public string PrimaryLabel { get; set; } = "Start";
    public string MetaLabel { get; set; } = "New driver";
    public string MetaDriver { get; set; } = "";

    // Add-printer plan details. IppInstall adds the queue with Add-Printer -IppURL and the Windows IPP driver.
    [JsonIgnore] public DiscoveredPrinter? Device { get; set; }
    public bool IppInstall { get; set; }
    public string IppUrl { get; set; } = "";
    public string InstallModel { get; set; } = "";
    public string FetchModel { get; set; } = "";

    public List<PlanStep> Steps { get; set; } = new();
    public List<PlanTip> Tips { get; set; } = new();
    public List<ProgressStepDef> ProgressSteps { get; set; } = new();

    public bool IsConnectionRestore => IsConnection;
    public bool TargetIsNetwork => IsNetwork && !ConvertWsd ? true : ConvertWsd;

    [JsonIgnore] public string? SavedPortIp => Snapshot?.Queue.Port.IpAddress ?? Snapshot?.Queue.IpAddress;

    public string AddPhrase()
    {
        if (IsConnection) return $"to {SharePath}";
        if (IsUsb) return "on the same USB port";
        if (ConvertWsd) return !string.IsNullOrWhiteSpace(TargetIp) ? $"at {TargetIp}" : "at a fixed network address";
        if (IsNetwork) return !string.IsNullOrWhiteSpace(TargetIp) ? $"at {TargetIp}" : "with its saved network port";
        return "on the same port";
    }

    public (string Done, string Active, string Pending) AddLabels()
    {
        if (IsConnection)
        {
            var p = SharePath ?? "";
            return ($"Reconnected to {p}", $"Reconnecting to {p}...", $"Reconnecting to {p}");
        }
        if (IsUsb)
            return ("Added the printer back on the USB port", "Adding the printer back on the USB port...", "Adding the printer back on the USB port");
        if (!string.IsNullOrWhiteSpace(TargetIp))
            return ($"Added the printer at {TargetIp}", $"Adding the printer at {TargetIp}...", $"Adding the printer at {TargetIp}");
        return ("Added the printer back", "Adding the printer back...", "Adding the printer back");
    }

    public ProgressStepDef Step(string key) => ProgressSteps.First(s => s.Key == key);
}
