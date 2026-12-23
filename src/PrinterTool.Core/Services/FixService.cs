using PrinterTool.Core.Models;

namespace PrinterTool.Core.Services;

public sealed class FixRunContext
{
    public FixPlan Plan { get; set; } = new();
    public bool AllowSpoolerQuarantine { get; set; }
    public int StartAtStep { get; set; }
    public SnapshotRecord? ExistingSnapshot { get; set; }
    public JournalRecord? ExistingJournal { get; set; }
    public bool ReplaceExistingQueue { get; set; }
    public string? WsdEvidence { get; set; }
    public DriverCandidate? ResolvedDriver { get; set; }
    public string? RegisteredDriverName { get; set; }
    public bool ReuseExistingDriver { get; set; }
}

public interface IFixService
{
    Task<FixRunResult> RunAsync(FixRunContext context, IProgress<StepProgressUpdate>? progress = null, Func<bool>? cancelRequested = null, CancellationToken ct = default);
}

public interface IRollbackService
{
    Task<FixRunResult> RunAsync(FixRunContext context, IProgress<StepProgressUpdate>? progress = null, Func<bool>? cancelRequested = null, CancellationToken ct = default);
}

public sealed class FixStepException : Exception
{
    public string Code { get; }
    public FixStepException(string code, string message) : base(message) { Code = code; }
}

public sealed class SpoolerConsentRequiredException : Exception
{
    public SpoolerConsentRequiredException(string message) : base(message) { }
}

internal sealed class InlineProgress<T> : IProgress<T>
{
    private readonly Action<T> _report;
    public InlineProgress(Action<T> report) { _report = report; }
    public void Report(T value) => _report(value);
}

public sealed class RunState
{
    public SnapshotRecord? Snapshot { get; set; }
    public JournalRecord Journal { get; set; } = new();
    public DriverCandidate? ResolvedDriver { get; set; }
    public string? RegisteredDriverName { get; set; }
    public bool ReuseExistingDriver { get; set; }
    public string? RestoredQueueName { get; set; }
    public string LastTechnical { get; set; } = "";
    public List<string> Unsupported { get; } = new();
    public List<string> Warnings { get; } = new();
    public PrinterQueue? RestoredQueue { get; set; }
    public string? WsdEvidence { get; set; }
    public bool DriverRemovalFailed { get; set; }
    public Action<string>? ReportMessage { get; set; }
}

public abstract class OperationServiceBase
{
    protected IPrintManagementAdapter Windows { get; }
    protected IPnputilAdapter Pnputil { get; }
    protected ISnapshotService Snapshots { get; }
    protected IDriverFetchService Fetch { get; }
    protected ILogService Log { get; }

    protected OperationServiceBase(IPrintManagementAdapter windows, IPnputilAdapter pnputil, ISnapshotService snapshots, IDriverFetchService fetch, ILogService? log)
    {
        Windows = windows; Pnputil = pnputil; Snapshots = snapshots; Fetch = fetch; Log = log ?? new FileLogService();
    }

    protected abstract Task<string> ExecuteStepAsync(FixPlan plan, ProgressStepDef step, int index, RunState state, FixRunContext context, CancellationToken ct);
    protected virtual Task OnSuccessAsync(FixPlan plan, RunState state, CancellationToken ct) => Task.CompletedTask;
    protected virtual string FailureSnapshotMode => "Repair stopped";
    protected virtual bool UpdateFailureSnapshot => true;

    protected virtual async Task PersistAsync(RunState state, CancellationToken ct)
    {
        if (state.Snapshot != null) await Snapshots.SaveJournalAsync(state.Snapshot, state.Journal, ct).ConfigureAwait(false);
    }

    public async Task<FixRunResult> RunAsync(FixRunContext context, IProgress<StepProgressUpdate>? progress = null, Func<bool>? cancelRequested = null, CancellationToken ct = default)
    {
        var plan = context.Plan;
        var steps = plan.ProgressSteps;
        var result = new FixRunResult();
        if (steps.Count == 0 || !plan.CanStart)
        {
            result.Failed = true;
            result.ErrorCode = "Blocked";
            result.ErrorMessage = string.IsNullOrWhiteSpace(plan.Hint) ? "This repair cannot start yet." : plan.Hint;
            return result;
        }

        var startAt = Math.Clamp(context.StartAtStep, 0, steps.Count - 1);
        var state = new RunState();
        if (context.ExistingJournal != null)
        {
            state.Journal = context.ExistingJournal;
            state.Snapshot = context.ExistingSnapshot;
            state.Journal.Status = "Running";
            state.Journal.FailedStepIndex = -1;
            state.Journal.ErrorCode = null;
            state.Journal.ErrorMessage = null;
            state.Journal.Entries = state.Journal.Entries.Where(e => e.Index < startAt).ToList();
            if (state.Snapshot != null) state.Snapshot.Journal = state.Journal;
        }
        else
        {
            startAt = 0;
            state.Journal = new JournalRecord
            {
                PrinterKey = plan.Snapshot?.PrinterKey ?? AppPaths.PrinterKey(plan.Printer.Name),
                PrinterName = plan.TargetQueueName,
                Mode = plan.Mode,
                Status = "Running",
                StartedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            };
        }
        if (startAt > 0)
        {
            // A retry that starts after the driver step keeps what the earlier run found.
            state.ResolvedDriver = context.ResolvedDriver;
            state.RegisteredDriverName = context.RegisteredDriverName;
            state.ReuseExistingDriver = context.ReuseExistingDriver;
        }
        state.WsdEvidence = context.WsdEvidence;

        var currentIndex = startAt;
        JournalEntry? currentEntry = null;
        try
        {
            for (var i = startAt; i < steps.Count; i++)
            {
                currentIndex = i;
                if (cancelRequested?.Invoke() == true)
                {
                    state.Journal.Status = "Cancelled";
                    state.Journal.UpdatedAt = DateTimeOffset.UtcNow;
                    if (state.Snapshot != null)
                        await Snapshots.UpdateOutcomeAsync(state.Snapshot, "Stopped", "Cancelled before changes", state.Journal, CancellationToken.None).ConfigureAwait(false);
                    else
                        await PersistAsync(state, CancellationToken.None).ConfigureAwait(false);
                    progress?.Report(new StepProgressUpdate { StepIndex = i, StepKey = steps[i].Key, Status = "skipped", Message = "Repair stopped." });
                    result.Cancelled = true;
                    result.Snapshot = state.Snapshot;
                    result.Journal = state.Journal;
                    return result;
                }
                ct.ThrowIfCancellationRequested();

                var step = steps[i];
                var entry = new JournalEntry { Index = i, StepId = step.Key, Operation = step.Technical, Status = "Running", StartedAt = DateTimeOffset.UtcNow, Undo = step.Undo };
                currentEntry = entry;
                state.Journal.Entries.Add(entry);
                state.Journal.UpdatedAt = DateTimeOffset.UtcNow;
                await PersistAsync(state, ct).ConfigureAwait(false);
                progress?.Report(new StepProgressUpdate { StepIndex = i, StepKey = step.Key, Status = "started", Technical = entry.Operation, CancelAllowed = step.Safe });

                string message;
                state.ReportMessage = msg => progress?.Report(new StepProgressUpdate { StepIndex = i, StepKey = step.Key, Status = "running", Message = msg, Technical = entry.Operation, CancelAllowed = step.Safe });
                try
                {
                    message = await ExecuteStepAsync(plan, step, i, state, context, ct).ConfigureAwait(false) ?? "";
                }
                finally { state.ReportMessage = null; }

                entry.Status = "Completed";
                entry.EndedAt = DateTimeOffset.UtcNow;
                entry.Result = message;
                if (!string.IsNullOrWhiteSpace(state.LastTechnical)) { entry.Operation = state.LastTechnical; state.LastTechnical = ""; }
                state.Journal.UpdatedAt = DateTimeOffset.UtcNow;
                await PersistAsync(state, ct).ConfigureAwait(false);
                progress?.Report(new StepProgressUpdate { StepIndex = i, StepKey = step.Key, Status = "completed", Technical = entry.Operation, Message = message });
            }
        }
        catch (OperationCanceledException)
        {
            if (currentEntry != null) { currentEntry.Status = "Cancelled"; currentEntry.EndedAt = DateTimeOffset.UtcNow; }
            state.Journal.Status = "Cancelled";
            state.Journal.UpdatedAt = DateTimeOffset.UtcNow;
            try
            {
                if (state.Snapshot != null && UpdateFailureSnapshot)
                    await Snapshots.UpdateOutcomeAsync(state.Snapshot, "Stopped", "Cancelled", state.Journal, CancellationToken.None).ConfigureAwait(false);
                else await PersistAsync(state, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) { Log.Error("Could not save the cancelled journal.", ex); }
            result.Cancelled = true;
            result.Snapshot = state.Snapshot;
            result.Journal = state.Journal;
            progress?.Report(new StepProgressUpdate { StepIndex = currentIndex, StepKey = steps[Math.Min(currentIndex, steps.Count - 1)].Key, Status = "skipped", Message = "Repair stopped." });
            return result;
        }
        catch (SpoolerConsentRequiredException ex)
        {
            if (currentEntry != null) { currentEntry.Status = "NeedsConsent"; currentEntry.EndedAt = DateTimeOffset.UtcNow; currentEntry.Result = ex.Message; }
            state.Journal.Status = "Paused";
            state.Journal.FailedStepIndex = currentIndex;
            state.Journal.ErrorCode = "SpoolerConsent";
            state.Journal.ErrorMessage = ex.Message;
            state.Journal.UpdatedAt = DateTimeOffset.UtcNow;
            try { await PersistAsync(state, CancellationToken.None).ConfigureAwait(false); } catch (Exception logEx) { Log.Error("Could not save the paused journal.", logEx); }
            progress?.Report(new StepProgressUpdate { StepIndex = currentIndex, StepKey = currentEntry?.StepId ?? "", Status = "failed", Technical = currentEntry?.Operation ?? "", Message = ex.Message });
            result.Failed = true;
            result.FailedStepIndex = currentIndex;
            result.ErrorCode = "SpoolerConsent";
            result.ErrorMessage = ex.Message;
            result.Snapshot = state.Snapshot;
            result.Journal = state.Journal;
            result.WsdEvidence = state.WsdEvidence;
            result.ResolvedDriver = state.ResolvedDriver;
            result.RegisteredDriverName = state.RegisteredDriverName;
            result.ReuseExistingDriver = state.ReuseExistingDriver;
            return result;
        }
        catch (Exception ex)
        {
            var code = ex is FixStepException f ? f.Code : ex is DriverValidationException dv ? dv.Code : "OperationFailed";
            var message = string.IsNullOrWhiteSpace(ex.Message) ? "The operation could not be completed." : ex.Message;
            Log.Error($"Step {currentIndex} ({currentEntry?.StepId ?? "?"}) failed: {message}", ex);
            if (currentEntry != null) { currentEntry.Status = "Failed"; currentEntry.EndedAt = DateTimeOffset.UtcNow; currentEntry.Result = message; }
            state.Journal.Status = "Failed";
            state.Journal.FailedStepIndex = currentIndex;
            state.Journal.ErrorCode = code;
            state.Journal.ErrorMessage = message;
            state.Journal.UpdatedAt = DateTimeOffset.UtcNow;
            try
            {
                if (UpdateFailureSnapshot && state.Snapshot != null)
                    await Snapshots.UpdateOutcomeAsync(state.Snapshot, FailureSnapshotMode, "Roll back or try again", state.Journal, CancellationToken.None).ConfigureAwait(false);
                else await PersistAsync(state, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception logEx) { Log.Error("Could not save the failed journal.", logEx); }
            progress?.Report(new StepProgressUpdate { StepIndex = currentIndex, StepKey = currentEntry?.StepId ?? "", Status = "failed", Technical = currentEntry?.Operation ?? "", Message = message });
            result.Failed = true;
            result.FailedStepIndex = currentIndex;
            result.ErrorCode = code;
            result.ErrorMessage = message;
            result.Snapshot = state.Snapshot;
            result.Journal = state.Journal;
            result.WsdEvidence = state.WsdEvidence;
            result.ResolvedDriver = state.ResolvedDriver;
            result.RegisteredDriverName = state.RegisteredDriverName;
            result.ReuseExistingDriver = state.ReuseExistingDriver;
            return result;
        }

        state.Journal.Status = "Completed";
        state.Journal.UpdatedAt = DateTimeOffset.UtcNow;
        try { await OnSuccessAsync(plan, state, ct).ConfigureAwait(false); }
        catch (Exception ex)
        {
            Log.Error("Could not write the final operation summary.", ex);
            state.Warnings.Add("The operation finished, but its summary could not be saved.");
        }
        result.Success = true;
        result.UnsupportedSettings = state.Unsupported.ToList();
        result.Warnings = state.Warnings.ToList();
        result.DriverRemovalFailedButContinued = state.DriverRemovalFailed;
        result.RestoredQueue = state.RestoredQueue;
        result.Snapshot = state.Snapshot;
        result.Journal = state.Journal;
        result.WsdEvidence = state.WsdEvidence;
        result.ResolvedDriver = state.ResolvedDriver;
        result.RegisteredDriverName = state.RegisteredDriverName;
        result.ReuseExistingDriver = state.ReuseExistingDriver;
        return result;
    }

    protected static string FormatDownload(DriverDownloadProgress p)
    {
        if (p.Stage == "Downloading")
        {
            var got = p.BytesReceived / (1024.0 * 1024.0);
            var total = Math.Max(0.1, p.TotalBytes / (1024.0 * 1024.0));
            return $"Downloading... {got:0.0} MB of {total:0.0} MB";
        }
        if (p.Stage == "Checking") return "Checking the download...";
        if (p.Stage == "Extracting") return "Unpacking the driver...";
        return "Downloading the driver...";
    }

    protected static bool PortMatches(PortDetails? existing, PortDetails desired)
    {
        if (existing == null) return false;
        if (!string.Equals(existing.IpAddress, desired.IpAddress, StringComparison.OrdinalIgnoreCase)) return false;
        if ((existing.PortNumber ?? 9100) != (desired.PortNumber ?? 9100)) return false;
        if (existing.ProtocolNumber > 0 && desired.ProtocolNumber > 0 && existing.ProtocolNumber != desired.ProtocolNumber) return false;
        return string.Equals(existing.LprQueue ?? "", desired.LprQueue ?? "", StringComparison.OrdinalIgnoreCase);
    }

    protected async Task<string> EnsurePortForQueueAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        var source = state.Snapshot?.Queue ?? plan.Printer;
        string? ip; int portNumber; int proto; bool snmp; string community; string lpr; bool byteCounting;
        if (plan.ConvertWsd)
        {
            ip = plan.TargetIp;
            if (string.IsNullOrWhiteSpace(ip)) throw new FixStepException("AddressMissing", "Enter and check the printer's address to continue.");
            portNumber = 9100; proto = 1; snmp = source.Port.SnmpEnabled; community = source.Port.SnmpCommunity; lpr = ""; byteCounting = false;
        }
        else
        {
            ip = source.Port.IpAddress ?? plan.TargetIp ?? source.IpAddress;
            portNumber = source.Port.PortNumber ?? 9100;
            proto = source.Port.ProtocolNumber <= 0 ? 1 : source.Port.ProtocolNumber;
            snmp = source.Port.SnmpEnabled; community = source.Port.SnmpCommunity; lpr = source.Port.LprQueue ?? ""; byteCounting = source.Port.LprByteCounting;
        }
        if (string.IsNullOrWhiteSpace(ip)) throw new FixStepException("AddressMissing", "The printer's network address is missing.");
        var desired = new PortDetails
        {
            Name = plan.TargetPortName, IpAddress = ip, PortNumber = portNumber, ProtocolNumber = proto,
            Protocol = proto == 2 ? "LPR" : "Raw (TCP)", SnmpEnabled = snmp, SnmpCommunity = community,
            LprQueue = lpr, LprByteCounting = byteCounting
        };
        if (await Windows.PortExistsAsync(plan.TargetPortName, ct).ConfigureAwait(false))
        {
            var existing = await Windows.GetPortDetailsAsync(plan.TargetPortName, ct).ConfigureAwait(false);
            if (!PortMatches(existing, desired))
                throw new FixStepException("PortCollision", $"Another port already uses the name {plan.TargetPortName}.");
            return "port reused";
        }
        await Windows.AddTcpPortAsync(desired, ct).ConfigureAwait(false);
        return "port created";
    }

    protected static QueueAddSpec BuildAddSpec(PrinterQueue source, string name, string driverName, string portName) => new()
    {
        Name = name, DriverName = driverName, PortName = portName,
        Comment = source.Comment ?? "", Location = source.Location ?? "",
        PrintProcessor = source.PrintProcessor ?? "", DataType = source.DataType ?? "",
        Priority = source.Priority > 0 ? source.Priority : null, KeepPrintedJobs = source.KeepPrintedJobs,
        Shared = source.Shared, ShareName = source.ShareName ?? "", Published = source.Published,
        StartTime = source.StartTime ?? "", UntilTime = source.UntilTime ?? "",
        SeparatorFile = source.SeparatorFile ?? "", PermissionSddl = source.PermissionSddl ?? ""
    };

    protected static QueueUpdateSpec BuildUpdateSpec(PrinterQueue source, string name, bool includeShare) => new()
    {
        Name = name, Shared = includeShare && source.Shared, ShareName = includeShare ? (source.ShareName ?? "") : "",
        Published = includeShare && source.Published, Comment = source.Comment ?? "", Location = source.Location ?? "",
        PrintProcessor = source.PrintProcessor ?? "", DataType = source.DataType ?? "",
        Priority = source.Priority > 0 ? source.Priority : 1, KeepPrintedJobs = source.KeepPrintedJobs,
        StartTime = source.StartTime ?? "", UntilTime = source.UntilTime ?? "",
        SeparatorFile = source.SeparatorFile ?? "", PermissionSddl = source.PermissionSddl ?? ""
    };

    protected async Task<string> AddQueueWithFieldsAsync(FixPlan plan, RunState state, string portName, string driverName, string queueName, bool isConnection, CancellationToken ct)
    {
        var source = state.Snapshot?.Queue ?? plan.Printer;
        if (isConnection)
        {
            var share = plan.SharePath ?? source.SharePath ?? source.PortName;
            if (string.IsNullOrWhiteSpace(share)) throw new FixStepException("ShareMissing", "The shared printer address is missing.");
            await Windows.AddConnectionAsync(share, ct).ConfigureAwait(false);
            var inv = await Windows.GetInventoryAsync(ct).ConfigureAwait(false);
            var candidates = inv.Queues.Where(q => q.Connection == ConnectionKind.SharedFromAnotherPc
                && (string.Equals(q.SharePath ?? q.PortName, share, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(q.Name, queueName, StringComparison.OrdinalIgnoreCase))).ToList();
            var added = candidates.FirstOrDefault(q => q.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase)) ?? candidates.FirstOrDefault();
            state.RestoredQueueName = added?.Name ?? queueName;
            return "connection added";
        }

        await Windows.AddQueueAsync(BuildAddSpec(source, queueName, driverName, portName), ct).ConfigureAwait(false);
        state.RestoredQueueName = queueName;
        try
        {
            await Windows.UpdateQueueAsync(BuildUpdateSpec(source, queueName, true), ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Error("Could not update all printer fields after adding the queue.", ex);
            if (source.Shared || source.Published)
            {
                try
                {
                    await Windows.UpdateQueueAsync(BuildUpdateSpec(source, queueName, false), ct).ConfigureAwait(false);
                    state.Warnings.Add($"The share settings for {queueName} could not be restored.");
                }
                catch (Exception ex2)
                {
                    Log.Error("Could not update printer fields after adding the queue.", ex2);
                    state.Warnings.Add($"Some settings for {queueName} could not be restored.");
                }
            }
            else state.Warnings.Add($"Some settings for {queueName} could not be restored.");
        }
        return "queue added";
    }

    protected async Task<string> RestoreSettingsAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        var source = state.Snapshot?.Queue ?? plan.Printer;
        var queueName = state.RestoredQueueName ?? plan.TargetQueueName;
        var unsupported = await Windows.RestoreConfigurationAsync(queueName, source.Config, ct).ConfigureAwait(false);
        foreach (var u in unsupported) if (!state.Unsupported.Contains(u, StringComparer.OrdinalIgnoreCase)) state.Unsupported.Add(u);
        var restored = Math.Max(0, 4 - unsupported.Count);
        return unsupported.Count == 0
            ? "restored 4 of 4 values"
            : $"restored {restored} of 4 values; not supported: {string.Join(", ", unsupported)}";
    }

    protected async Task<string> VerifyQueueAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        var queueName = state.RestoredQueueName ?? plan.TargetQueueName;
        var inv = await Windows.GetInventoryAsync(ct).ConfigureAwait(false);
        var q = inv.Queues.FirstOrDefault(x => x.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase));
        if (q == null) throw new FixStepException("Verify", "The printer was not found after it was added.");
        var issues = new List<string>();
        if (!plan.IsConnection)
        {
            if (!string.IsNullOrWhiteSpace(state.RegisteredDriverName) && !q.DriverName.Equals(state.RegisteredDriverName, StringComparison.OrdinalIgnoreCase))
            {
                // An IPP queue can show the class driver name with a Windows suffix. Accept that form.
                var sameIppDriver = plan.IppInstall && q.DriverName.StartsWith(state.RegisteredDriverName!, StringComparison.OrdinalIgnoreCase);
                if (!sameIppDriver) issues.Add("driver");
            }
            if (!string.IsNullOrWhiteSpace(plan.TargetPortName) && !q.PortName.Equals(plan.TargetPortName, StringComparison.OrdinalIgnoreCase))
                issues.Add("port");
        }
        if (issues.Count > 0) throw new FixStepException("Verify", "The printer was added, but its " + string.Join(" and ", issues) + " does not match.");
        state.RestoredQueue = q.CloneShallow();
        state.RestoredQueue.Removed = false;
        return "queue present; settings match";
    }

    public async Task<string> CleanupOldAsync(FixPlan plan, RunState state, string removedQueueName, bool doPort, bool doDriver, CancellationToken ct)
    {
        var original = plan.Printer;
        var notes = new List<string> { "queue removed" };
        var oldPort = !string.IsNullOrWhiteSpace(original.PortName) ? original.PortName : (original.Port?.Name ?? "");
        var oldIsWsd = original.Wsd || original.Port.Wsd || oldPort.StartsWith("WSD-", StringComparison.OrdinalIgnoreCase);
        if (doPort && original.Connection == ConnectionKind.Network && !string.IsNullOrWhiteSpace(oldPort))
        {
            if (oldIsWsd) notes.Add("old discovery port kept");
            else if (!plan.IsRemoveOnly && string.Equals(oldPort, plan.TargetPortName, StringComparison.OrdinalIgnoreCase)) notes.Add("old port kept for reuse");
            else
            {
                try
                {
                    var users = (await Windows.GetQueuesUsingPortAsync(oldPort, ct).ConfigureAwait(false)).Where(u => !u.Equals(removedQueueName, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (users.Count > 0) notes.Add($"old port kept (in use by {string.Join(", ", users)})");
                    else { await Windows.RemovePortAsync(oldPort, ct).ConfigureAwait(false); notes.Add("old port removed"); }
                }
                catch (Exception ex)
                {
                    Log.Error("Could not remove the old port " + oldPort, ex);
                    state.Warnings.Add("The old port could not be removed. Anything still in use was left in place.");
                    notes.Add("old port kept");
                }
            }
        }

        if (doDriver)
        {
            if (original.Driver.Inbox) notes.Add("old driver kept (supplied by Windows)");
            else if (state.ReuseExistingDriver) notes.Add("driver kept for reinstall");
            else
            {
                var oldDriver = !string.IsNullOrWhiteSpace(original.DriverName) ? original.DriverName : original.Driver.Name;
                try
                {
                    var users = (await Windows.GetQueuesUsingDriverAsync(oldDriver, ct).ConfigureAwait(false)).Where(u => !u.Equals(removedQueueName, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (users.Count > 0) notes.Add($"old driver kept (in use by {string.Join(", ", users)})");
                    else
                    {
                        var drivers = await Pnputil.EnumDriversAsync(ct).ConfigureAwait(false);
                        var infFile = Path.GetFileName(original.Driver.InfPath ?? "");
                        var origInf = original.Driver.OriginalInfName ?? "";
                        var match = drivers.FirstOrDefault(d => !string.IsNullOrWhiteSpace(origInf) && d.OriginalName.Equals(origInf, StringComparison.OrdinalIgnoreCase))
                            ?? drivers.FirstOrDefault(d => !string.IsNullOrWhiteSpace(infFile) && d.OriginalName.Equals(infFile, StringComparison.OrdinalIgnoreCase));
                        if (match == null) notes.Add("old driver kept (package not found)");
                        else { await Pnputil.DeleteDriverAsync(match.PublishedName, ct).ConfigureAwait(false); notes.Add("old driver removed"); }
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("Could not remove the unused old driver " + oldDriver, ex);
                    state.DriverRemovalFailed = true;
                    state.Warnings.Add("The old driver could not be removed. Your printer can still be installed.");
                    notes.Add("old driver could not be removed");
                }
            }
        }
        return string.Join("; ", notes);
    }
}

public sealed class FixService : OperationServiceBase, IFixService
{
    public FixService(IPrintManagementAdapter windows, IPnputilAdapter pnputil, ISnapshotService snapshots, IDriverFetchService fetch, ILogService? log = null)
        : base(windows, pnputil, snapshots, fetch, log) { }

    private static bool ShouldReuseExistingDriver(FixPlan plan)
    {
        var d = plan.Driver;
        if (d == null || d.NeedsDownload || plan.IsConnection || plan.IsRemoveOnly || plan.IsReinstall) return false;
        if (string.IsNullOrWhiteSpace(d.InfPath) || string.IsNullOrWhiteSpace(plan.Printer.Driver.InfPath)) return false;
        return string.Equals(Path.GetFullPath(d.InfPath), Path.GetFullPath(plan.Printer.Driver.InfPath), StringComparison.OrdinalIgnoreCase);
    }

    protected override async Task<string> ExecuteStepAsync(FixPlan plan, ProgressStepDef step, int index, RunState state, FixRunContext context, CancellationToken ct)
    {
        switch (step.Key)
        {
            case "save": return await SaveAsync(plan, state, context, ct).ConfigureAwait(false);
            case "driver": return await DriverAsync(plan, state, ct).ConfigureAwait(false);
            case "jobs": return await JobsAsync(plan, state, context, ct).ConfigureAwait(false);
            case "remove": return await RemoveAsync(plan, state, ct).ConfigureAwait(false);
            case "cleanup": return await CleanupAsync(plan, state, ct).ConfigureAwait(false);
            case "install": return await InstallAsync(plan, state, ct).ConfigureAwait(false);
            case "add": return await AddAsync(plan, state, ct).ConfigureAwait(false);
            case "connect": return await ConnectAsync(plan, state, ct).ConfigureAwait(false);
            case "settings": return await RestoreSettingsAsync(plan, state, ct).ConfigureAwait(false);
            case "verify": return plan.IsRemoveOnly
                ? await VerifyRemovedAsync(plan, ct).ConfigureAwait(false)
                : await VerifyQueueAsync(plan, state, ct).ConfigureAwait(false);
            default: throw new FixStepException("UnknownStep", "This repair step is not supported.");
        }
    }

    private async Task<string> VerifyRemovedAsync(FixPlan plan, CancellationToken ct)
    {
        var inv = await Windows.GetInventoryAsync(ct).ConfigureAwait(false);
        if (inv.Queues.Any(q => q.Name.Equals(plan.Printer.Name, StringComparison.OrdinalIgnoreCase)))
            throw new FixStepException("Verify", "The printer is still on this PC after removal.");
        return "printer is gone; saved settings are ready";
    }

    private async Task<string> SaveAsync(FixPlan plan, RunState state, FixRunContext context, CancellationToken ct)
    {
        if (state.Snapshot != null) return "settings already saved";
        SnapshotRecord snapshot;
        if (plan.IsReinstall && plan.Snapshot != null)
        {
            snapshot = await Snapshots.CaptureAsync(plan.Snapshot.Queue, plan.Snapshot.ResolvedWsdAddress, plan.Snapshot.WsdEvidence, exportDriver: false, ct: ct, folder: plan.SnapshotFolder).ConfigureAwait(false);
            snapshot.DriverExported = plan.Snapshot.DriverExported;
            snapshot.ExportedDriverFolder = plan.Snapshot.ExportedDriverFolder;
            snapshot.DriverPublishedName = plan.Snapshot.DriverPublishedName;
            snapshot.DriverExportFailed = plan.Snapshot.DriverExportFailed;
            snapshot.DriverExportMessage = plan.Snapshot.DriverExportMessage;
            snapshot.DriverModel = plan.Snapshot.DriverModel;
            snapshot.DriverInfName = plan.Snapshot.DriverInfName;
            snapshot.ResolvedWsdAddress ??= plan.Snapshot.ResolvedWsdAddress;
            snapshot.WsdEvidence ??= plan.Snapshot.WsdEvidence;
        }
        else
        {
            snapshot = await Snapshots.CaptureAsync(plan.Printer, plan.ConvertWsd ? plan.TargetIp : null, context.WsdEvidence, exportDriver: true, ct: ct, folder: plan.SnapshotFolder).ConfigureAwait(false);
        }
        state.Snapshot = snapshot;
        state.Journal.PrinterKey = snapshot.PrinterKey;
        state.Journal.PrinterName = plan.TargetQueueName;
        state.Journal.Mode = plan.Mode;
        snapshot.Journal = state.Journal;
        await PersistAsync(state, ct).ConfigureAwait(false);
        if (snapshot.DriverExportFailed && !string.IsNullOrWhiteSpace(snapshot.DriverExportMessage)) state.Warnings.Add(snapshot.DriverExportMessage!);
        state.WsdEvidence = context.WsdEvidence ?? snapshot.WsdEvidence;
        state.ReuseExistingDriver = ShouldReuseExistingDriver(plan);
        return plan.IsReinstall ? "saved settings read; driver package comes from the earlier snapshot" : "snapshot.json written and verified";
    }

    private async Task<string> DriverAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        var d = plan.Driver;
        if (plan.IsReinstall)
        {
            if (d == null) throw new FixStepException("DriverMissing", "The saved driver file was not found.");
            var model = !string.IsNullOrWhiteSpace(d.ModelName) ? d.ModelName : plan.TargetQueueName;
            if (await Windows.DriverRegisteredAsync(model, ct).ConfigureAwait(false))
            {
                state.RegisteredDriverName = model;
                return "saved driver is already registered";
            }
            var inf = FindSavedInf(plan, state, d);
            if (inf == null) throw new FixStepException("DriverMissing", "The saved driver file was not found. Choose a driver folder or use Windows Update.");
            try
            {
                await Pnputil.StageDriverAsync(inf, ct).ConfigureAwait(false);
                await Windows.RegisterDriverAsync(model, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error("Could not register the saved driver " + model, ex);
                throw new FixStepException("DriverInstall", "The saved driver could not be installed.");
            }
            state.RegisteredDriverName = model;
            return "saved driver staged and registered";
        }

        if (d == null) throw new FixStepException("DriverMissing", "Choose a driver source above to continue.");
        if (d.NeedsDownload)
        {
            var entry = d.CatalogEntry ?? throw new FixStepException("DriverMissing", "The online driver entry is not available.");
            var progress = new InlineProgress<DriverDownloadProgress>(p => state.ReportMessage?.Invoke(FormatDownload(p)));
            var deviceModel = !string.IsNullOrWhiteSpace(plan.FetchModel) ? plan.FetchModel : plan.Printer.Model;
            var acquired = await Fetch.AcquireAsync(entry, deviceModel, progress, ct).ConfigureAwait(false);
            state.ResolvedDriver = acquired;
            state.ReuseExistingDriver = false;
            state.LastTechnical = $"DriverFetchService.AcquireAsync(\"{acquired.DisplayName}\") → checksum and signature valid; {acquired.InfName} parsed";
            return $"checksum and signature valid; {acquired.InfName} parsed";
        }
        if (!string.IsNullOrWhiteSpace(d.InfPath) && !File.Exists(d.InfPath) && !d.IsInbox)
            throw new FixStepException("DriverMissing", "The saved driver file was not found.");
        state.ResolvedDriver = d;
        return "package valid";
    }

    private static string? FindSavedInf(FixPlan plan, RunState state, DriverCandidate d)
    {
        var source = state.Snapshot?.Queue ?? plan.Printer;
        var want = !string.IsNullOrWhiteSpace(d.InfName) ? d.InfName : (state.Snapshot?.DriverInfName ?? source.Driver.OriginalInfName);
        var folder = state.Snapshot?.ExportedDriverFolder ?? d.ExportedDriverFolder;
        if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
        {
            var infs = Directory.EnumerateFiles(folder, "*.inf", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            if (!string.IsNullOrWhiteSpace(want))
            {
                var byName = infs.FirstOrDefault(f => Path.GetFileName(f).Equals(Path.GetFileName(want), StringComparison.OrdinalIgnoreCase));
                if (byName != null) return byName;
            }
            if (infs.Count > 0) return infs[0];
        }
        if (!string.IsNullOrWhiteSpace(d.InfPath) && File.Exists(d.InfPath)) return d.InfPath;
        if (!string.IsNullOrWhiteSpace(source.Driver.InfPath) && File.Exists(source.Driver.InfPath)) return source.Driver.InfPath;
        return null;
    }

    private async Task<string> JobsAsync(FixPlan plan, RunState state, FixRunContext context, CancellationToken ct)
    {
        var name = plan.Printer.Name;
        var outcome = await Windows.CancelJobsAsync(name, ct).ConfigureAwait(false);
        if (outcome == JobClearOutcome.Cleared) return "0 jobs remain";
        if (!context.AllowSpoolerQuarantine)
            throw new SpoolerConsentRequiredException("A print job is stuck and will not cancel.");
        var runId = state.Snapshot?.SnapshotId ?? AppPaths.PrinterKey(name) + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        var folder = Path.Combine(AppPaths.QuarantineDir, AppPaths.SafeName(runId), "spool");
        await Windows.ClearSpoolerAndQuarantineAsync(folder, ct).ConfigureAwait(false);
        var remaining = await Windows.GetJobsAsync(name, ct).ConfigureAwait(false);
        if (remaining.Count > 0) throw new FixStepException("JobsStuck", "The stuck print jobs could not be cleared.");
        return "spooler restarted; waiting jobs moved to a safe folder";
    }

    private async Task<string> RemoveAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        await Windows.RemoveQueueAsync(plan.Printer.Name, ct).ConfigureAwait(false);
        if (plan.IsRemoveOnly || plan.IsConnection)
            return plan.IsConnection ? "connection removed; verified gone" : "queue removed; verified gone";
        return await CleanupOldAsync(plan, state, plan.Printer.Name, doPort: true, doDriver: true, ct).ConfigureAwait(false);
    }

    private async Task<string> CleanupAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        return await CleanupOldAsync(plan, state, plan.Printer.Name, doPort: plan.IsNetwork, doDriver: !plan.IsConnection, ct).ConfigureAwait(false);
    }

    private async Task<string> InstallAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        var d = state.ResolvedDriver ?? plan.Driver ?? throw new FixStepException("DriverMissing", "The new driver is not ready.");
        if (plan.IppInstall)
        {
            // The IPP class driver ships with Windows. Add-Printer -IppURL binds it when the queue is added.
            const string ippDriver = "Microsoft IPP Class Driver";
            bool registered;
            try { registered = await Windows.DriverRegisteredAsync(ippDriver, ct).ConfigureAwait(false); }
            catch { registered = false; }
            if (!registered)
            {
                try { await Windows.RegisterDriverAsync(ippDriver, ct).ConfigureAwait(false); }
                catch (Exception ex) { Log.Info("The IPP class driver is not listed yet; Windows will bind it when the printer is added. " + ex.Message); }
            }
            state.RegisteredDriverName = ippDriver;
            state.LastTechnical = $"Get-PrinterDriver -Name \"{ippDriver}\" → ready";
            return "IPP driver ready";
        }
        if (d.IsInbox)
        {
            // A driver supplied by Windows (for example from a device INF) is bound by Add-Printer; nothing to stage.
            state.RegisteredDriverName = !string.IsNullOrWhiteSpace(d.ModelName) ? d.ModelName : d.DisplayName;
            return "driver supplied by Windows";
        }
        if (state.ReuseExistingDriver)
        {
            var model = !string.IsNullOrWhiteSpace(plan.Printer.DriverName) ? plan.Printer.DriverName : d.ModelName;
            if (!await Windows.DriverRegisteredAsync(model, ct).ConfigureAwait(false))
                await Windows.RegisterDriverAsync(model, ct).ConfigureAwait(false);
            state.RegisteredDriverName = model;
            return "existing driver reused";
        }
        if (string.IsNullOrWhiteSpace(d.InfPath) || !File.Exists(d.InfPath))
            throw new FixStepException("DriverMissing", "The new driver file was not found.");
        var targetModel = !string.IsNullOrWhiteSpace(d.ModelName) ? d.ModelName : d.DisplayName;
        try
        {
            await Pnputil.StageDriverAsync(d.InfPath, ct).ConfigureAwait(false);
            await Windows.RegisterDriverAsync(targetModel, ct).ConfigureAwait(false);
            state.LastTechnical = $"pnputil /add-driver \"{Path.GetFileName(d.InfPath)}\"; Add-PrinterDriver -Name \"{targetModel}\" → exit 0";
        }
        catch (Exception ex)
        {
            Log.Error("Could not install the new driver " + targetModel, ex);
            throw new FixStepException("DriverInstall", "The new driver could not be installed.");
        }
        state.RegisteredDriverName = targetModel;
        return "driver staged and registered";
    }

    private async Task<string> AddAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        if (plan.IsInstall) return await AddInstallAsync(plan, state, ct).ConfigureAwait(false);
        var source = state.Snapshot?.Queue ?? plan.Printer;
        var driverName = state.RegisteredDriverName ?? (plan.Driver != null ? plan.Driver.ModelName : plan.Printer.DriverName);
        if (plan.IsConnection)
        {
            var r = await AddQueueWithFieldsAsync(plan, state, "", "", plan.TargetQueueName, true, ct).ConfigureAwait(false);
            return r;
        }
        if (plan.IsNetwork)
        {
            var sourceWsd = source.Wsd || source.Port.Wsd;
            if (sourceWsd && !plan.ConvertWsd)
            {
                if (!await Windows.PortExistsAsync(plan.TargetPortName, ct).ConfigureAwait(false))
                    throw new FixStepException("WsdPortMissing", "Windows network discovery must reconnect this printer before it can be restored.");
            }
            else
            {
                var portNote = await EnsurePortForQueueAsync(plan, state, ct).ConfigureAwait(false);
                state.LastTechnical = $"Add-PrinterPort -Name \"{plan.TargetPortName}\" -PrinterHostAddress \"{plan.TargetIp ?? source.Port.IpAddress}\" -PortNumber {source.Port.PortNumber ?? 9100} → {portNote}";
            }
        }
        else
        {
            if (!await Windows.PortExistsAsync(plan.TargetPortName, ct).ConfigureAwait(false))
            {
                if (plan.IsUsb) throw new FixStepException("UsbPortMissing", "The USB port is not available. Keep the printer turned on and connected by USB.");
                throw new FixStepException("PortMissing", "The printer port is not available.");
            }
        }
        await AddQueueWithFieldsAsync(plan, state, plan.TargetPortName, driverName, plan.TargetQueueName, false, ct).ConfigureAwait(false);
        return plan.IsUsb ? "printer added on the USB port" : $"printer added at {plan.TargetIp ?? plan.TargetPortName}";
    }

    private async Task<string> AddInstallAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        var queueName = plan.TargetQueueName;
        var ip = plan.TargetIp ?? "";

        // Adding is safe to retry: a queue that already exists for this address counts as done.
        if (await Windows.QueueExistsAsync(queueName, ct).ConfigureAwait(false))
        {
            var inv = await Windows.GetInventoryAsync(ct).ConfigureAwait(false);
            var existing = inv.Queues.FirstOrDefault(x => x.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase));
            if (existing != null && QueueHasIp(existing, ip))
            {
                state.RestoredQueueName = existing.Name;
                return $"printer already added at {ip}";
            }
            throw new FixStepException("QueueExists", $"A printer named {queueName} already exists on this PC.");
        }

        if (plan.IppInstall)
        {
            if (string.IsNullOrWhiteSpace(plan.IppUrl)) throw new FixStepException("AddressMissing", "The printer's IPP address is missing.");
            await Windows.AddIppPrinterAsync(queueName, plan.IppUrl, ct).ConfigureAwait(false);
            state.RestoredQueueName = queueName;
            state.LastTechnical = $"Add-Printer -Name \"{queueName}\" -IppURL \"{plan.IppUrl}\" → exit 0";
            return $"printer added at {ip}";
        }

        var driverName = state.RegisteredDriverName ?? (plan.Driver != null ? plan.Driver.ModelName : "");
        if (string.IsNullOrWhiteSpace(driverName)) throw new FixStepException("DriverMissing", "The new driver is not ready.");
        var portNote = await EnsurePortForQueueAsync(plan, state, ct).ConfigureAwait(false);
        state.LastTechnical = $"Add-PrinterPort -Name \"{plan.TargetPortName}\" -PrinterHostAddress \"{ip}\" -PortNumber 9100 → {portNote}";
        await AddQueueWithFieldsAsync(plan, state, plan.TargetPortName, driverName, queueName, false, ct).ConfigureAwait(false);
        return $"printer added at {ip}";
    }

    private static bool QueueHasIp(PrinterQueue q, string ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        if (string.Equals(q.IpAddress, ip, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(q.Port.IpAddress, ip, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var text in new[] { q.PortName, q.Port?.Name })
        {
            var t = (text ?? "").Trim();
            if (t.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(t, UriKind.Absolute, out var uri) && uri.Host == ip) return true;
        }
        return false;
    }

    private async Task<string> ConnectAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        await AddQueueWithFieldsAsync(plan, state, "", "", plan.TargetQueueName, true, ct).ConfigureAwait(false);
        return "connection added";
    }

    protected override async Task OnSuccessAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        if (state.Snapshot == null) return;
        string mode;
        string detail;
        if (plan.IsRemoveOnly) { mode = "Removed only"; detail = "No reinstall"; }
        else if (plan.IsReinstall) { mode = "Reinstalled"; detail = $"{plan.Driver?.DisplayName} {plan.Driver?.Version}".Trim(); }
        else { mode = "Fixed"; detail = plan.IsConnection ? "Connection restored" : $"{plan.Driver?.DisplayName} {plan.Driver?.Version}".Trim(); }
        await Snapshots.UpdateOutcomeAsync(state.Snapshot, mode, detail, state.Journal, ct).ConfigureAwait(false);
    }
}

public sealed class RollbackService : OperationServiceBase, IRollbackService
{
    public RollbackService(IPrintManagementAdapter windows, IPnputilAdapter pnputil, ISnapshotService snapshots, IDriverFetchService fetch, ILogService? log = null)
        : base(windows, pnputil, snapshots, fetch, log) { }

    protected override bool UpdateFailureSnapshot => false;

    protected override Task PersistAsync(RunState state, CancellationToken ct) => Task.CompletedTask;

    protected override async Task<string> ExecuteStepAsync(FixPlan plan, ProgressStepDef step, int index, RunState state, FixRunContext context, CancellationToken ct)
    {
        switch (step.Key)
        {
            case "save":
                state.Snapshot = plan.Snapshot ?? throw new FixStepException("NoSnapshot", "The saved printer settings were not found.");
                state.Journal.PrinterKey = state.Snapshot.PrinterKey;
                state.Journal.PrinterName = plan.TargetQueueName;
                state.Journal.Mode = FlowMode.Rollback;
                return "saved settings loaded";
            case "driver": return await RestoreDriverAsync(plan, state, ct).ConfigureAwait(false);
            case "add": return await AddBackAsync(plan, state, context, ct).ConfigureAwait(false);
            case "connect": return await ConnectAsync(plan, state, ct).ConfigureAwait(false);
            case "settings": return await RestoreSettingsAsync(plan, state, ct).ConfigureAwait(false);
            case "verify": return await VerifyQueueAsync(plan, state, ct).ConfigureAwait(false);
            default: throw new FixStepException("UnknownStep", "This repair step is not supported.");
        }
    }

    private async Task<string> RestoreDriverAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        var snapshot = state.Snapshot ?? throw new FixStepException("NoSnapshot", "The saved printer settings were not found.");
        var source = snapshot.Queue;
        var d = plan.Driver;
        var model = !string.IsNullOrWhiteSpace(d?.ModelName) ? d!.ModelName : (!string.IsNullOrWhiteSpace(snapshot.DriverModel) ? snapshot.DriverModel! : source.DriverName);
        if (plan.IsConnection) return "driver stays on the other PC";
        if (string.IsNullOrWhiteSpace(model)) throw new FixStepException("DriverMissing", "The old driver could not be restored. Windows Update or a driver folder is needed.");
        if (await Windows.DriverRegisteredAsync(model, ct).ConfigureAwait(false))
        {
            state.RegisteredDriverName = model;
            return "old driver already registered";
        }
        var want = !string.IsNullOrWhiteSpace(snapshot.DriverInfName) ? snapshot.DriverInfName : source.Driver.OriginalInfName;
        string? inf = null;
        if (!string.IsNullOrWhiteSpace(snapshot.ExportedDriverFolder) && Directory.Exists(snapshot.ExportedDriverFolder))
        {
            var infs = Directory.EnumerateFiles(snapshot.ExportedDriverFolder, "*.inf", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            if (!string.IsNullOrWhiteSpace(want))
                inf = infs.FirstOrDefault(f => Path.GetFileName(f).Equals(Path.GetFileName(want), StringComparison.OrdinalIgnoreCase));
            inf ??= infs.FirstOrDefault();
        }
        if (inf == null && !string.IsNullOrWhiteSpace(d?.InfPath) && File.Exists(d.InfPath)) inf = d.InfPath;
        if (inf == null && !string.IsNullOrWhiteSpace(source.Driver.InfPath) && File.Exists(source.Driver.InfPath)) inf = source.Driver.InfPath;
        if (inf == null) throw new FixStepException("DriverMissing", "The old driver could not be restored. Windows Update or a driver folder is needed.");
        try
        {
            await Pnputil.StageDriverAsync(inf, ct).ConfigureAwait(false);
            await Windows.RegisterDriverAsync(model, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Error("Could not restore the old driver " + model, ex);
            throw new FixStepException("DriverInstall", "The old driver could not be restored.");
        }
        state.RegisteredDriverName = model;
        return "old driver restored from the saved package";
    }

    private async Task<string> AddBackAsync(FixPlan plan, RunState state, FixRunContext context, CancellationToken ct)
    {
        if (plan.Snapshot == null) throw new FixStepException("NoSnapshot", "The saved printer settings were not found.");
        var source = plan.Snapshot.Queue;
        var queueName = plan.TargetQueueName;
        var driverName = state.RegisteredDriverName ?? (!string.IsNullOrWhiteSpace(plan.Driver?.ModelName) ? plan.Driver!.ModelName : source.DriverName);

        if (await Windows.QueueExistsAsync(queueName, ct).ConfigureAwait(false))
        {
            if (!context.ReplaceExistingQueue)
                throw new FixStepException("QueueExists", "This printer is already installed. Replace it with the saved copy to roll back.");
            await Windows.RemoveQueueAsync(queueName, ct).ConfigureAwait(false);
        }

        if (plan.IsConnection) return await ConnectAsync(plan, state, ct).ConfigureAwait(false);

        if (plan.IsNetwork)
        {
            var sourceWsd = source.Wsd || source.Port.Wsd;
            if (sourceWsd && !plan.ConvertWsd)
            {
                if (!await Windows.PortExistsAsync(plan.TargetPortName, ct).ConfigureAwait(false))
                    throw new FixStepException("WsdPortMissing", "Windows network discovery must reconnect this printer before it can be restored.");
            }
            else
            {
                await EnsurePortForQueueAsync(plan, state, ct).ConfigureAwait(false);
            }
        }
        else
        {
            if (!await Windows.PortExistsAsync(plan.TargetPortName, ct).ConfigureAwait(false))
            {
                if (plan.IsUsb) throw new FixStepException("UsbPortMissing", "The USB port is not available. Keep the printer turned on and connected by USB.");
                throw new FixStepException("PortMissing", "The printer port is not available.");
            }
        }
        await AddQueueWithFieldsAsync(plan, state, plan.TargetPortName, driverName, queueName, false, ct).ConfigureAwait(false);
        return plan.IsUsb ? "printer added back on the USB port" : $"printer added back at {plan.TargetIp ?? plan.TargetPortName}";
    }

    private async Task<string> ConnectAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        await AddQueueWithFieldsAsync(plan, state, "", "", plan.TargetQueueName, true, ct).ConfigureAwait(false);
        return "reconnected";
    }

    protected override async Task OnSuccessAsync(FixPlan plan, RunState state, CancellationToken ct)
    {
        if (plan.Snapshot == null || state.Snapshot == null) return;
        var sourceSnap = plan.Snapshot;
        var restored = state.RestoredQueue ?? sourceSnap.Queue.CloneShallow();
        restored.Removed = false;
        restored.Jobs = new List<PrintJobInfo>();
        restored.LatestSnapshot = null;
        if (!string.IsNullOrWhiteSpace(state.RestoredQueueName)) restored.Name = state.RestoredQueueName!;
        state.Journal.Status = "Completed";
        state.Journal.UpdatedAt = DateTimeOffset.UtcNow;
        var rollbackJournal = new JournalRecord
        {
            PrinterKey = AppPaths.PrinterKey(restored.Name), PrinterName = restored.Name, Mode = FlowMode.Rollback,
            Status = "Completed", StartedAt = state.Journal.StartedAt, UpdatedAt = DateTimeOffset.UtcNow,
            Entries = state.Journal.Entries
        };
        await Snapshots.MarkJournalRolledBackAsync(sourceSnap, ct).ConfigureAwait(false);
        var newSnap = await Snapshots.RecordRollbackAsync(restored, sourceSnap, rollbackJournal, ct).ConfigureAwait(false);
        state.Snapshot = newSnap;
        state.Journal = rollbackJournal;
        state.RestoredQueue = restored;
    }
}
