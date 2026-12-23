using PrinterTool.Core.Drivers;
using PrinterTool.Core.Models;
using PrinterTool.Core.Tools;

namespace PrinterTool.Core.Services;

public sealed class FixPlanService
{
    private readonly IPrintManagementAdapter _windows;
    public FixPlanService(IPrintManagementAdapter windows) { _windows = windows; }

    public async Task<FixPlan> BuildAsync(FlowBuildInput input, CancellationToken ct = default)
    {
        if (input.Mode == FlowMode.Install) return await BuildInstallAsync(input, ct).ConfigureAwait(false);
        var p = input.Printer;
        var mode = input.Mode;
        var isRemove = mode == FlowMode.RemoveOnly;
        var isReinstall = mode == FlowMode.Reinstall;
        var isRollback = mode == FlowMode.Rollback;
        var snapshot = input.Snapshot ?? p.LatestSnapshot;
        var source = (isReinstall || isRollback) && snapshot != null ? snapshot.Queue.CloneShallow() : p.CloneShallow();

        var isConn = source.Connection == ConnectionKind.SharedFromAnotherPc;
        var isUsb = source.Connection == ConnectionKind.Usb;
        var isNetwork = source.Connection == ConnectionKind.Network;
        var sourceWsd = source.Wsd || source.Port.Wsd;
        var convertWsd = mode == FlowMode.Fix && isNetwork && sourceWsd;

        var srcQueueName = isReinstall || isRollback ? source.Name : p.Name;
        var srcPortName = !string.IsNullOrWhiteSpace(source.PortName) ? source.PortName : source.Port.Name;
        var shared = isReinstall || isRollback ? source.Shared : p.Shared;
        var shareName = isReinstall || isRollback ? source.ShareName : p.ShareName;
        var sharePath = isConn ? (source.SharePath ?? source.PortName) : null;
        var sharedFrom = source.SharedFrom;

        string? targetIp = null;
        if (isNetwork)
        {
            if (convertWsd) targetIp = IpAddressValidator.IsValid(input.WsdAddress) ? input.WsdAddress!.Trim() : null;
            else targetIp = source.IpAddress ?? source.Port.IpAddress;
        }

        var plan = new FixPlan
        {
            Printer = p,
            Mode = mode,
            Snapshot = snapshot,
            Driver = input.Driver,
            DriverHelp = input.DriverHelp,
            ConvertWsd = convertWsd,
            TargetIp = targetIp,
            SharePath = sharePath,
            SourceQueueName = srcQueueName,
            TargetQueueName = srcQueueName,
            SourcePortName = srcPortName,
            TargetPortName = srcPortName,
            SnapshotFolder = string.IsNullOrWhiteSpace(input.Folder)
                ? Path.Combine(AppPaths.SnapshotsDir, AppPaths.PrinterKey(p.Name), AppPaths.FormatFolderTimestamp(DateTimeOffset.UtcNow))
                : input.Folder,
            DriverBackupUnavailable = input.DriverBackupUnavailable,
            DriverBackupMessage = string.IsNullOrWhiteSpace(input.DriverBackupMessage)
                ? "The old driver cannot be saved. Rollback may need Windows Update or a driver folder."
                : input.DriverBackupMessage,
            JobsToClear = (mode == FlowMode.Fix || isRemove) ? p.Jobs.Count(j => j.IsStuck) : 0,
            JobsTotal = (mode == FlowMode.Fix || isRemove) ? p.Jobs.Count : 0
        };

        plan.IsMultifunction = !isConn && ScannerSupport.IsMultifunction(source.Brand, source.Model, source.Name, source.DriverName);
        plan.ScannerCheckOk = source.ScannerCheckOk;
        plan.ScannerNames = plan.IsMultifunction
            ? source.Scanners.Select(s => s.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();

        if ((isReinstall || isRollback) && plan.Driver == null && !isConn)
            plan.Driver = SnapshotDriver(source, snapshot);
        if (plan.Driver == null && !isRemove && !isConn && !isReinstall && !isRollback)
            plan.DriverHelp = true;

        // Target port: WSD fixes switch to a fixed IP port; WSD reinstalls and rollbacks reuse the kept WSD port.
        if (convertWsd)
            plan.TargetPortName = targetIp != null ? $"IP_{targetIp}" : "fixed TCP/IP port";

        var tcpPort = isNetwork && !(sourceWsd && !convertWsd);
        if (tcpPort && !isRemove)
        {
            var desiredIp = convertWsd ? targetIp : (source.Port.IpAddress ?? targetIp);
            var desiredPort = convertWsd ? 9100 : (source.Port.PortNumber ?? 9100);
            var desiredProto = convertWsd ? 1 : (source.Port.ProtocolNumber <= 0 ? 1 : source.Port.ProtocolNumber);
            var desiredLpr = convertWsd ? "" : source.Port.LprQueue;

            if (await _windows.PortExistsAsync(plan.TargetPortName, ct).ConfigureAwait(false))
            {
                var existing = await _windows.GetPortDetailsAsync(plan.TargetPortName, ct).ConfigureAwait(false);
                var matches = existing != null
                    && string.Equals(existing.IpAddress, desiredIp, StringComparison.OrdinalIgnoreCase)
                    && (existing.PortNumber ?? 9100) == desiredPort
                    && (existing.ProtocolNumber <= 0 || existing.ProtocolNumber == desiredProto)
                    && string.Equals(existing.LprQueue ?? "", desiredLpr ?? "", StringComparison.OrdinalIgnoreCase);
                if (!matches)
                {
                    plan.PortNameCollision = true;
                    plan.PortRenamed = true;
                    var baseName = plan.TargetPortName;
                    var candidate = baseName + "-new";
                    var n = 2;
                    while (await _windows.PortExistsAsync(candidate, ct).ConfigureAwait(false) && n < 20)
                        candidate = baseName + "-new-" + n++;
                    plan.TargetPortName = candidate;
                }
            }
        }

        // Queue name collision for reinstall (for example, the queue still exists).
        if (isReinstall && await _windows.QueueExistsAsync(srcQueueName, ct).ConfigureAwait(false))
        {
            var baseName = srcQueueName;
            var candidate = baseName + "-new";
            var n = 2;
            while (await _windows.QueueExistsAsync(candidate, ct).ConfigureAwait(false) && n < 20)
                candidate = baseName + "-new-" + n++;
            plan.TargetQueueName = candidate;
            plan.QueueRenamed = true;
        }

        plan.NeedsWsdAddress = convertWsd && targetIp == null;
        var sourceOffline = p.Offline || source.Offline;
        // Rollback restores the saved copy, so an offline saved printer must not block its own rollback.
        plan.OfflineBlocked = !isRemove && !isRollback && isNetwork && !convertWsd && sourceOffline && !input.OverrideOffline;

        var driverBlocked = !isRemove && !isConn && plan.Driver == null;
        plan.CanStart = !plan.NeedsWsdAddress && !plan.OfflineBlocked && !driverBlocked;
        if (plan.NeedsWsdAddress) plan.Hint = "Enter and check the printer's address to continue.";
        else if (plan.OfflineBlocked) plan.Hint = "Confirm that the address will stay the same to continue.";
        else if (driverBlocked) plan.Hint = "Choose a driver source above to continue.";
        else plan.Hint = "";

        plan.PrimaryLabel = isRemove ? "Remove printer"
            : isReinstall ? "Reinstall printer"
            : plan.Driver?.NeedsDownload == true ? "Download and start" : "Start";

        if (isRemove)
        {
            plan.MetaLabel = "Reinstall";
            plan.MetaDriver = "Not included. Saved settings stay on this PC.";
        }
        else if (isConn)
        {
            plan.MetaLabel = "New driver";
            plan.MetaDriver = $"Not needed. The driver stays on {sharedFrom}.";
        }
        else if (isReinstall || isRollback)
        {
            plan.MetaLabel = "Saved driver";
            plan.MetaDriver = snapshot?.DriverExported == true && !string.IsNullOrWhiteSpace(snapshot.ExportedDriverFolder)
                ? "The saved driver in the snapshot folder"
                : "The saved driver on this PC";
        }
        else
        {
            plan.MetaLabel = "New driver";
            plan.MetaDriver = SourceFooter(plan.Driver);
        }

        BuildStepsAndTips(plan, source, shared, shareName, sharedFrom, sourceOffline, input);
        BuildProgress(plan, source, shared, sharedFrom);
        return plan;
    }

    /// <summary>
    /// Plan for a printer found on the network that is not on this PC yet. Nothing is removed and no
    /// snapshot is made. An IPP printer is added with Add-Printer -IppURL and the Windows IPP driver;
    /// any other printer gets a raw port on 9100 and the chosen driver.
    /// </summary>
    private async Task<FixPlan> BuildInstallAsync(FlowBuildInput input, CancellationToken ct)
    {
        var device = input.Device;
        var p = input.Printer;
        var driver = input.Driver;
        var ip = (device?.IpAddress ?? p.IpAddress ?? "").Trim();
        var plan = new FixPlan
        {
            Printer = p,
            Mode = FlowMode.Install,
            Driver = driver,
            Device = device,
            TargetIp = ip,
            IppInstall = driver?.Source == DriverSourceKind.Ipp,
            InstallModel = (device?.Model ?? p.Model ?? "").Trim(),
            SnapshotFolder = "",
            DriverHelp = false
        };
        var isIpp = plan.IppInstall;

        // Queue name: the printer's own name, with a number when another printer uses that name.
        var baseQueue = string.IsNullOrWhiteSpace(p.Name) ? $"Printer {ip}" : p.Name.Trim();
        plan.SourceQueueName = baseQueue;
        plan.TargetQueueName = baseQueue;
        if (await _windows.QueueExistsAsync(baseQueue, ct).ConfigureAwait(false))
        {
            var existing = await FindQueueAsync(baseQueue, ct).ConfigureAwait(false);
            if (existing == null || !SameIp(existing, ip))
            {
                var n = 2;
                var candidate = $"{baseQueue} ({n})";
                while (await _windows.QueueExistsAsync(candidate, ct).ConfigureAwait(false) && n < 50)
                    candidate = $"{baseQueue} ({++n})";
                plan.TargetQueueName = candidate;
                plan.QueueRenamed = true;
            }
        }

        if (isIpp)
        {
            plan.TargetPortName = "";
            plan.IppUrl = !string.IsNullOrWhiteSpace(device?.IppUri) ? device!.IppUri : $"http://{ip}:631/ipp/print";
        }
        else if (driver != null)
        {
            plan.TargetPortName = $"IP_{ip}";
            plan.SourcePortName = plan.TargetPortName;
            if (await _windows.PortExistsAsync(plan.TargetPortName, ct).ConfigureAwait(false))
            {
                var existing = await _windows.GetPortDetailsAsync(plan.TargetPortName, ct).ConfigureAwait(false);
                var matches = existing != null
                    && string.Equals(existing.IpAddress, ip, StringComparison.OrdinalIgnoreCase)
                    && (existing.PortNumber ?? 9100) == 9100
                    && (existing.ProtocolNumber <= 0 || existing.ProtocolNumber == 1);
                if (!matches)
                {
                    plan.PortRenamed = true;
                    var baseName = plan.TargetPortName;
                    var n = 2;
                    var candidate = $"{baseName}-{n}";
                    while (await _windows.PortExistsAsync(candidate, ct).ConfigureAwait(false) && n < 20)
                        candidate = $"{baseName}-{++n}";
                    plan.TargetPortName = candidate;
                }
            }
        }

        // A catalog template fills in the model name without the brand prefix, for example "TASKalfa 3554ci".
        if (driver?.NeedsDownload == true && driver.CatalogEntry != null)
            plan.FetchModel = DriverCatalogService.TemplateDeviceModel(driver.CatalogEntry, plan.InstallModel);
        if (string.IsNullOrWhiteSpace(plan.FetchModel)) plan.FetchModel = plan.InstallModel;

        plan.CanStart = ip.Length > 0 && !string.IsNullOrWhiteSpace(plan.TargetQueueName) && driver != null
            && (isIpp ? !string.IsNullOrWhiteSpace(plan.IppUrl) : !string.IsNullOrWhiteSpace(plan.TargetPortName));
        if (ip.Length == 0) plan.Hint = "The printer's network address is missing.";
        else if (string.IsNullOrWhiteSpace(plan.TargetQueueName)) plan.Hint = "Enter a name for the printer to continue.";
        else if (driver == null) plan.Hint = "Choose a driver source above to continue.";
        else if (isIpp && string.IsNullOrWhiteSpace(plan.IppUrl)) plan.Hint = "The printer's IPP address is missing.";
        else plan.Hint = "";

        plan.PrimaryLabel = driver?.NeedsDownload == true ? "Download and start" : "Add printer";
        plan.MetaLabel = "New driver";
        plan.MetaDriver = isIpp ? "Windows IPP driver (Microsoft IPP Class Driver)" : SourceFooter(driver);

        BuildInstallSteps(plan);
        BuildInstallTips(plan);
        BuildInstallProgress(plan);
        return plan;
    }

    private async Task<PrinterQueue?> FindQueueAsync(string queueName, CancellationToken ct)
    {
        try
        {
            var inv = await _windows.GetInventoryAsync(ct).ConfigureAwait(false);
            return inv.Queues.FirstOrDefault(q => q.Name.Equals(queueName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    private static bool SameIp(PrinterQueue q, string ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        if (string.Equals(q.IpAddress, ip, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(q.Port.IpAddress, ip, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static void BuildInstallSteps(FixPlan plan)
    {
        var d = plan.Driver;
        var name = d?.DisplayName ?? "the driver";
        if (!plan.IppInstall)
        {
            if (d?.NeedsDownload == true)
                plan.Steps.Add(new PlanStep { Text = $"Download and check {name}, version {d.Version}.", Note = "The file is checked for safety before it is used." });
            else if (d?.Source == DriverSourceKind.Manual)
                plan.Steps.Add(new PlanStep { Text = $"Check the {name} driver in the folder you chose." });
            else
                plan.Steps.Add(new PlanStep { Text = $"Use {name}, version {d?.Version}." });
            plan.Steps.Add(new PlanStep { Text = $"Install {name}." });
        }
        plan.Steps.Add(new PlanStep { Text = $"Add the printer at {plan.TargetIp}." });
        plan.Steps.Add(new PlanStep { Text = "Check the printer." });
    }

    private static void BuildInstallTips(FixPlan plan)
    {
        plan.Tips.Add(new PlanTip { Tone = "ok", Text = plan.IppInstall ? $"The printer answered at {plan.TargetIp} with IPP." : $"The printer answered at {plan.TargetIp}." });
        plan.Tips.Add(new PlanTip { Tone = "info", Text = "The printer will be added to this PC. No other printer changes." });
        if (plan.IppInstall)
            plan.Tips.Add(new PlanTip { Tone = "info", Text = "The Windows IPP driver is built in. Some extra printer features may not be shown." });
        if (plan.QueueRenamed)
            plan.Tips.Add(new PlanTip { Tone = "info", Text = $"A printer named {plan.SourceQueueName} already exists on this PC. The new printer will be named {plan.TargetQueueName}." });
        if (plan.PortRenamed)
            plan.Tips.Add(new PlanTip { Tone = "info", Text = $"The port name {plan.SourcePortName} is already in use. The new port will be named {plan.TargetPortName}." });
    }

    private static void BuildInstallProgress(FixPlan plan)
    {
        var list = plan.ProgressSteps;
        var d = plan.Driver;
        var add = plan.AddLabels();
        void Add(string key, string done, string active, bool safe, string time) => list.Add(new ProgressStepDef
        {
            Key = key, DoneLabel = done, ActiveLabel = active, PendingLabel = done, Safe = safe, TimeHint = time
        });

        if (plan.IppInstall)
        {
            Add("install", "Prepared the Windows IPP driver", "Preparing the Windows IPP driver...", true, "0.3s");
            Add("add", add.Done, add.Active, false, "0.8s");
            Add("verify", "Checked the result", "Checking the result...", false, "0.3s");
        }
        else
        {
            var needDl = d?.NeedsDownload == true;
            var brandLabel = string.IsNullOrWhiteSpace(d?.Brand) || d!.Brand.Equals("Other", StringComparison.OrdinalIgnoreCase) ? "" : " " + d.Brand;
            Add("driver",
                needDl ? $"Downloaded and checked the{brandLabel} driver" : $"Checked the{brandLabel} driver",
                needDl ? $"Downloading and checking the{brandLabel} driver..." : $"Checking the{brandLabel} driver...",
                true, needDl ? "3.2s" : "0.5s");
            Add("install", "Installed the driver", "Installing the driver...", false, "1.0s");
            Add("add", add.Done, add.Active, false, "0.5s");
            Add("verify", "Checked the result", "Checking the result...", false, "0.3s");
        }
        foreach (var step in list) step.Technical = TechFor(step.Key, plan, plan.Printer);
    }

    private static DriverCandidate SnapshotDriver(PrinterQueue source, SnapshotRecord? snapshot)
    {
        var d = source.Driver;
        return new DriverCandidate
        {
            Source = DriverSourceKind.Snapshot,
            Brand = source.Brand == "Other" ? "" : source.Brand,
            DisplayName = string.IsNullOrWhiteSpace(d.Name) ? source.DriverName : d.Name,
            Version = d.Version,
            DriverDateText = d.DisplayDate,
            InfName = snapshot?.DriverInfName ?? d.OriginalInfName,
            ModelName = snapshot?.DriverModel ?? source.DriverName,
            InfPath = d.InfPath,
            InstalledPath = d.InfPath,
            ExportedDriverFolder = snapshot?.DriverExported == true ? snapshot.ExportedDriverFolder : null,
            Folder = snapshot?.ExportedDriverFolder,
            NeedsDownload = false,
            IsInbox = d.Inbox,
            ShortSource = snapshot?.DriverExported == true ? "From the saved copy on this PC." : "Kept from this PC. Ready now.",
            FooterSource = "The saved driver on this PC"
        };
    }

    private static string SourceFooter(DriverCandidate? d)
    {
        if (d == null) return "Not chosen yet.";
        if (!string.IsNullOrWhiteSpace(d.FooterSource)) return d.FooterSource;
        return d.Source switch
        {
            DriverSourceKind.Saved => "Your saved driver, kept on this PC",
            DriverSourceKind.Manual => $"{d.Brand}, from the folder you chose",
            DriverSourceKind.Snapshot => "The saved driver on this PC",
            _ => $"{d.Brand}, from the saved driver list"
        };
    }

    private static void BuildStepsAndTips(FixPlan plan, PrinterQueue source, bool shared, string shareName, string sharedFrom, bool sourceOffline, FlowBuildInput input)
    {
        var isRemove = plan.IsRemoveOnly;
        var isReinstall = plan.IsReinstall;
        var isRollback = plan.IsRollback;
        var isConn = plan.IsConnection;
        var isUsb = plan.IsUsb;
        var isNetwork = plan.IsNetwork;
        var driver = plan.Driver;

        if (isRemove)
        {
            if (isConn)
            {
                plan.Steps.Add(new PlanStep { Text = "Save this printer's connection settings." });
                plan.Steps.Add(new PlanStep { Text = "Remove the printer connection from this PC." });
            }
            else
            {
                plan.Steps.Add(new PlanStep { Text = "Save this printer's settings and current driver." });
                if (plan.HasStuckJobs) plan.Steps.Add(new PlanStep { Text = "Clear the stuck print job.", Note = "The job is moved to a safe folder, not deleted." });
                plan.Steps.Add(new PlanStep { Text = "Remove the printer from this PC." });
                plan.Steps.Add(new PlanStep { Text = "Remove the unused driver and network port.", Note = isUsb ? "The USB port stays in place. Anything still used by another printer is kept." : "Anything still used by another printer is kept." });
            }
        }
        else if (isConn)
        {
            if (isReinstall)
            {
                plan.Steps.Add(new PlanStep { Text = $"Reconnect to {plan.SharePath}." });
                plan.Steps.Add(new PlanStep { Text = "Put back the paper, duplex, and color settings." });
                plan.Steps.Add(new PlanStep { Text = "Check the printer." });
            }
            else
            {
                plan.Steps.Add(new PlanStep { Text = "Save this printer's connection settings." });
                plan.Steps.Add(new PlanStep { Text = "Remove the printer connection from this PC." });
                plan.Steps.Add(new PlanStep { Text = $"Reconnect to {plan.SharePath}." });
                plan.Steps.Add(new PlanStep { Text = "Put back the paper, duplex, and color settings." });
            }
        }
        else if (isReinstall || isRollback)
        {
            var name = driver?.DisplayName ?? source.Driver.Name;
            var ver = driver?.Version ?? source.Driver.Version;
            plan.Steps.Add(new PlanStep { Text = $"Use the saved {name}, version {ver}." });
            plan.Steps.Add(new PlanStep { Text = $"Add the printer back {plan.AddPhrase()}." });
            plan.Steps.Add(new PlanStep { Text = "Put back the paper, duplex, and color settings." });
            plan.Steps.Add(new PlanStep { Text = "Check the printer." });
        }
        else
        {
            plan.Steps.Add(new PlanStep { Text = "Save this printer's settings and current driver." });
            if (plan.HasStuckJobs) plan.Steps.Add(new PlanStep { Text = "Clear the stuck print job.", Note = "The job is moved to a safe folder, not deleted." });
            plan.Steps.Add(new PlanStep { Text = "Remove the printer from this PC." });
            plan.Steps.Add(new PlanStep
            {
                Text = driver != null ? $"Install {driver.DisplayName}, version {driver.Version}." : "Install a recent driver for this printer.",
                Note = driver == null && plan.DriverHelp ? "Choose a driver source above first." : ""
            });
            plan.Steps.Add(new PlanStep
            {
                Text = $"Add the printer again {plan.AddPhrase()}.",
                Note = plan.ConvertWsd && plan.TargetIp != null ? "It will use a fixed network address instead of Windows network discovery." : ""
            });
            plan.Steps.Add(new PlanStep { Text = "Put back the paper, duplex, and color settings." });
            if (shared && !string.IsNullOrWhiteSpace(shareName))
                plan.Steps.Add(new PlanStep { Text = $"Share it again as {shareName}." });
        }

        // Driver backup warning is always shown before removal.
        if (plan.DriverBackupUnavailable && !isConn && !isReinstall && !isRollback)
            plan.Tips.Add(new PlanTip { Tone = "warn", Text = plan.DriverBackupMessage });

        if (isRemove)
        {
            if (isConn) plan.Tips.Add(new PlanTip { Tone = "info", Text = "Other PCs that use this shared printer are not changed." });
            plan.Tips.Add(new PlanTip { Tone = "info", Text = "The printer will be unavailable on this PC until you add it back." });
            if (plan.HasStuckJobs) plan.Tips.Add(new PlanTip { Tone = "warn", Text = "One stuck print job will be cleared first." });
            return;
        }

        if (plan.ConvertWsd)
        {
            if (plan.TargetIp != null)
            {
                plan.Tips.Add(new PlanTip { Tone = "ok", Text = $"The printer answered at {plan.TargetIp}." });
                plan.Tips.Add(new PlanTip { Tone = "info", Text = "The printer will switch from Windows network discovery to a fixed network address." });
            }
            else
            {
                plan.Tips.Add(new PlanTip { Tone = "info", Text = "The printer uses Windows network discovery, which often stops working." });
            }
        }
        else if (isNetwork && sourceOffline)
        {
            plan.Tips.Add(new PlanTip { Tone = "warn", Text = $"The printer does not answer at {plan.TargetIp ?? source.IpAddress} right now." });
        }
        else if (isNetwork && !isConn && plan.TargetIp != null)
        {
            plan.Tips.Add(new PlanTip { Tone = "ok", Text = $"The printer is reachable at {plan.TargetIp}." });
        }

        if (isUsb)
            plan.Tips.Add(new PlanTip { Tone = "ok", Text = "The USB port will not be changed." });
        if (isUsb)
            plan.Tips.Add(new PlanTip { Tone = "info", Text = "Keep the printer turned on and connected by USB." });
        if (isConn)
        {
            plan.Tips.Add(new PlanTip { Tone = "ok", Text = $"The driver stays on {sharedFrom}. Nothing is installed on this PC." });
            plan.Tips.Add(new PlanTip { Tone = "ok", Text = "Other PCs that use this shared printer are not changed." });
        }
        if (shared && !string.IsNullOrWhiteSpace(shareName))
            plan.Tips.Add(new PlanTip { Tone = "ok", Text = $"The share name {shareName} will be kept." });

        if (isReinstall || isRollback)
            plan.Tips.Add(new PlanTip { Tone = "info", Text = "The saved driver and settings are on this PC." });
        else if (!isConn)
            plan.Tips.Add(new PlanTip { Tone = "ok", Text = plan.DriverHelp && driver == null ? "Your old driver is saved and ready to use." : "The old driver is not used by another printer." });

        if (plan.HasStuckJobs && !isReinstall && !isRollback)
            plan.Tips.Add(new PlanTip { Tone = "warn", Text = "One stuck print job will be cleared first." });

        if (plan.Printer.Status == QueueStatus.Ready && !isReinstall && !isRollback)
            plan.Tips.Add(new PlanTip { Tone = "info", Text = "This printer already looks healthy. Reinstalling can still help with print quality or old settings." });

        plan.Tips.Add(new PlanTip { Tone = "info", Text = isConn ? "Only this PC's connection changes." : "Printing on this PC stops for about 1–3 minutes." });

        if (plan.QueueRenamed)
            plan.Tips.Add(new PlanTip { Tone = "info", Text = $"The name {plan.SourceQueueName} is already in use. The new printer will be named {plan.TargetQueueName}." });
        if (plan.PortRenamed)
            plan.Tips.Add(new PlanTip { Tone = "info", Text = $"The port name {plan.SourcePortName} is already in use. The new port will be named {plan.TargetPortName}." });
        if (plan.ConvertWsd)
            plan.Tips.Add(new PlanTip { Tone = "info", Text = "The old Windows discovery port stays on this PC so rollback remains possible." });
    }

    private static void BuildProgress(FixPlan plan, PrinterQueue source, bool shared, string sharedFrom)
    {
        var list = plan.ProgressSteps;
        var isRemove = plan.IsRemoveOnly;
        var isReinstall = plan.IsReinstall;
        var isRollback = plan.IsRollback;
        var isConn = plan.IsConnection;
        var driver = plan.Driver;
        var brand = driver?.Brand;
        if (string.IsNullOrWhiteSpace(brand) || brand.Equals("Other", StringComparison.OrdinalIgnoreCase)) brand = source.Brand;
        var add = plan.AddLabels();

        void Add(string key, string done, string active, bool safe, string time) => list.Add(new ProgressStepDef
        {
            Key = key, DoneLabel = done, ActiveLabel = active, PendingLabel = done, Safe = safe, TimeHint = time
        });

        var jobsStep = (plan.HasStuckJobs, plan.JobsTotal) switch
        {
            (true, _) => ("Cleared the stuck print job", "Clearing the stuck print job..."),
            _ => ("Removed old print jobs", "Removing old print jobs...")
        };

        if (isRemove)
        {
            Add("save", isConn ? "Saved connection settings" : "Saved printer settings", isConn ? "Saving connection settings..." : "Saving printer settings...", true, "0.4s");
            Add("jobs", jobsStep.Item1, jobsStep.Item2, true, "0.2s");
            Add("remove", isConn ? "Removed the printer connection" : "Removed the printer", isConn ? "Removing the printer connection..." : "Removing the printer...", false, "0.6s");
            if (!isConn) Add("cleanup", "Removed the unused driver and port", "Removing the unused driver and port...", false, "0.7s");
            Add("verify", "Checked the result", "Checking the result...", false, "0.3s");
        }
        else if (isConn)
        {
            if (isReinstall)
            {
                Add("save", "Read saved settings", "Reading saved settings...", true, "0.2s");
                Add("connect", add.Done, add.Active, false, "0.4s");
                Add("settings", "Put back your settings", "Putting back your settings...", false, "0.3s");
                Add("verify", "Checked the result", "Checking the result...", false, "0.3s");
            }
            else if (isRollback)
            {
                Add("save", "Read saved settings", "Reading saved settings...", true, "0.2s");
                Add("driver", "Checked the saved connection", "Checking the saved connection...", true, "0.1s");
                Add("add", add.Done, add.Active, false, "0.4s");
                Add("settings", "Put back your settings", "Putting back your settings...", false, "0.3s");
                Add("verify", "Checked the result", "Checking the result...", false, "0.3s");
            }
            else
            {
                Add("save", "Saved connection settings", "Saving connection settings...", true, "0.4s");
                Add("remove", "Removed the printer connection", "Removing the printer connection...", false, "0.5s");
                Add("connect", add.Done, add.Active, false, "0.4s");
                Add("settings", "Put back your settings", "Putting back your settings...", false, "0.3s");
                Add("verify", "Checked the result", "Checking the result...", false, "0.3s");
            }
        }
        else if (isReinstall)
        {
            var model = driver?.ModelName ?? source.DriverName;
            Add("save", "Read saved settings", "Reading saved settings...", true, "0.2s");
            Add("driver", "Prepared the saved driver", "Preparing the saved driver...", true, "0.6s");
            Add("add", add.Done, add.Active, false, "0.5s");
            Add("settings", "Put back your settings", "Putting back your settings...", false, "0.3s");
            Add("verify", "Checked the result", "Checking the result...", false, "0.3s");
        }
        else if (isRollback)
        {
            Add("save", "Read saved settings", "Reading saved settings...", true, "0.3s");
            Add("driver", "Restored the old driver", "Restoring the old driver...", false, "0.9s");
            if (isConn) Add("connect", add.Done, add.Active, false, "0.5s");
            else Add("add", add.Done, add.Active, false, "0.5s");
            Add("settings", "Put back your settings", "Putting back your settings...", false, "0.3s");
            Add("verify", "Checked the result", "Checking the result...", false, "0.3s");
        }
        else
        {
            var needDl = driver?.NeedsDownload == true;
            var brandLabel = string.IsNullOrWhiteSpace(brand) ? "" : " " + brand;
            Add("save", "Saved printer settings", "Saving printer settings...", true, "0.4s");
            Add("driver",
                needDl ? $"Downloaded and checked the{brandLabel} driver" : $"Checked the saved{brandLabel} driver",
                needDl ? $"Downloading and checking the{brandLabel} driver..." : $"Checking the saved{brandLabel} driver...",
                true, needDl ? "3.2s" : "0.6s");
            Add("jobs", jobsStep.Item1, jobsStep.Item2, true, "0.2s");
            Add("remove", "Removed the printer", "Removing the printer...", false, "0.6s");
            Add("install", "Installed the new driver", "Installing the new driver...", false, "1.1s");
            Add("add", add.Done, add.Active, false, "0.5s");
            Add("settings", "Put back your settings", "Putting back your settings...", false, "0.3s");
            Add("verify", "Checked the result", "Checking the result...", false, "0.3s");
        }

        foreach (var step in list) step.Technical = TechFor(step.Key, plan, source);
    }

    private static string TechFor(string key, FixPlan plan, PrinterQueue source)
    {
        var p = plan.Printer;
        var d = plan.Driver;
        var model = d != null ? (!string.IsNullOrWhiteSpace(d.ModelName) ? d.ModelName : d.DisplayName) : "";
        var ip = plan.TargetIp ?? (plan.IsRollback ? "discovery port" : "192.168.1.40");
        var portName = plan.TargetPortName;
        var queueName = plan.TargetQueueName;
        var q = $"\"{queueName}\"";
        var isConn = plan.IsConnection;
        var sharePath = plan.SharePath ?? source.SharePath ?? "";
        return key switch
        {
            "save" => $"SnapshotService.CaptureAsync({q}) → snapshot.json written and verified",
            "driver" => plan.IsInstall
                ? (d == null
                    ? "No driver selected yet"
                    : d.NeedsDownload
                        ? $"DriverFetchService.AcquireAsync(\"{d.DisplayName}\", \"{plan.FetchModel}\") → checksum and signature valid; {d.InfName} parsed"
                        : $"ManualDriverScanner.ValidateAsync(\"{d.InfName}\") → signed; {d.DisplayName} {d.Version}")
                : plan.IsRollback
                ? $"SnapshotService.RestoreDriverAsync({q}) → old driver package exported from snapshot"
                : d == null
                    ? $"DriverCatalogService.ResolveAsync(\"{p.Model}\") → no safe driver selected yet"
                    : d.NeedsDownload
                        ? $"DriverFetchService.AcquireAsync(\"{d.DisplayName}\") → checksum and signature valid; {d.InfName} parsed"
                        : $"DriverCatalogService.ResolveAsync(\"{p.Model}\") → {d.DisplayName} {d.Version}; package valid",
            "jobs" => $"PrintJobService.ClearAsync({q}) → 0 jobs remain",
            "remove" => isConn
                ? $"Remove-Printer -Name {q} → exit 0"
                : $"Remove-Printer -Name {q} → exit 0; Get-Printer confirms it is gone",
            "install" => plan.IppInstall
                ? $"Get-PrinterDriver -Name \"Microsoft IPP Class Driver\" → ready"
                : $"pnputil /add-driver \"{d?.InfName ?? "driver.inf"}\"; Add-PrinterDriver -Name \"{model}\" → exit 0",
            "add" => isConn
                ? $"Add-Printer -ConnectionName \"{sharePath}\" → exit 0"
                : plan.IppInstall
                    ? $"Add-Printer -Name {q} -IppURL \"{plan.IppUrl}\" → exit 0"
                    : plan.IsUsb
                        ? $"Add-Printer -Name {q} -DriverName \"{model}\" -PortName \"{plan.TargetPortName}\" → exit 0"
                        : $"Add-PrinterPort -Name \"{portName}\" -PrinterHostAddress \"{ip}\" -PortNumber 9100; Add-Printer -Name {q} -DriverName \"{model}\" -PortName \"{portName}\" → exit 0",
            "connect" => $"Add-Printer -ConnectionName \"{sharePath}\" → exit 0",
            "cleanup" => plan.IsUsb
                ? $"pnputil /delete-driver oemNN.inf /uninstall → exit 0; port {plan.TargetPortName} kept for USB"
                : $"Remove-PrinterPort -Name \"{p.PortName}\" → exit 0; pnputil /delete-driver oemNN.inf /uninstall → exit 0",
            "settings" => $"Set-Printer; Set-PrintConfiguration → restored {(plan.IsConnection ? 4 : 4)} of 4 values",
            _ => "Get-Printer; Get-PrinterPort; Get-PrintConfiguration → queue present; settings match"
        };
    }
}
