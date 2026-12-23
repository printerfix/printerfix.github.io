using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using PrinterTool.Core;
using PrinterTool.Core.Models;
using PrinterTool.Core.Services;

namespace PrinterTool.App;

public partial class MainWindow
{
    private string _lastProgressMessage = "";

    private static string BuildRollbackCopy(string name, SnapshotRecord? snapshot)
    {
        var from = snapshot != null ? $" from {Ui.FriendlyDate(snapshot)}" : "";
        return $"This printer is already installed. PrinterTool will replace it with the saved copy{from}, including the old driver, address, and settings.";
    }

    private static string FormatDuration(TimeSpan span)
    {
        var s = Math.Max(0, span.TotalSeconds);
        if (s < 0.05) return "0.1s";
        if (s < 10) return $"{s:0.0}s";
        if (s < 60) return $"{(int)s}s";
        return $"{(int)span.TotalMinutes}m {span.Seconds}s";
    }

    // ---------- Opening Check ----------

    private async Task OpenCheckFromMainAsync(PrinterQueue p, FlowMode mode)
    {
        if (_busy) return;
        _moreOpen = false;
        _drawer = null;
        _modal = null;
        _selectedId = p.Id;

        var f = new FlowState
        {
            PrinterId = p.Id,
            Mode = mode,
            ShowDriverHelp = p.Connection != ConnectionKind.SharedFromAnotherPc && p.CatalogMatch == null && (mode == FlowMode.Fix || mode == FlowMode.RemoveOnly)
        };
        if (mode == FlowMode.Reinstall) f.BaseSnapshot = p.LatestSnapshot;
        f.Folder = _rt.Snapshots.PrepareFolder(p);

        if (mode == FlowMode.Fix && p.Wsd && _rt.WsdRegistry is not null)
        {
            try
            {
                var candidates = await _rt.WsdRegistry.FindWsdCandidatesAsync(p);
                if (candidates.Count == 1 && IpAddressValidator.IsValid(candidates[0]))
                {
                    f.WsdInput = candidates[0];
                    f.WsdCheckedIp = candidates[0];
                    f.WsdState = "ok";
                    f.WsdEvidence = "Address found in Windows network discovery records.";
                }
            }
            catch (Exception ex) { _rt.Log.Info("WSD address lookup did not find an address: " + ex.Message); }
        }

        if ((mode == FlowMode.Fix || mode == FlowMode.RemoveOnly) && p.Connection != ConnectionKind.SharedFromAnotherPc)
        {
            try { f.BackupCheck = await _rt.Snapshots.CheckDriverBackupAsync(p); }
            catch (Exception ex)
            {
                _rt.Log.Error("Could not check whether the old driver can be saved.", ex);
                f.BackupCheck = new DriverBackupCheck { CanSave = false, Message = "The old driver cannot be saved. Rollback may need Windows Update or a driver folder." };
            }
        }

        await RebuildPlanAsync(f, p);
        _flow = f;
        _screen = Screen.Check;
        _focusNext = true;
        RenderAll();
    }

    // Back from the Check page: a new printer returns to the Add printer tab, an installed printer to the list.
    private async Task BackFromFlowAsync()
    {
        if (_busy) return;
        var f = _flow;
        if (f?.Mode == FlowMode.Install)
        {
            _flow = null;
            _modal = null;
            SyncAddInstalledState();
            _screen = Screen.AddPrinter;
            _focusNext = false;
            RenderAll();
            return;
        }
        await GoMainAsync(false);
    }

    private async Task RebuildPlanAndRenderAsync()
    {
        if (_flow == null) return;
        await RebuildPlanAsync(_flow);
        RenderAll();
    }

    private async Task RebuildPlanAsync(FlowState f, PrinterQueue? printer = null)
    {
        var p = printer ?? FindPrinter(f.PrinterId) ?? f.Plan?.Printer ?? f.DonePrinter;
        if (p == null) return;

        DriverCandidate? driver = null;
        if (f.Mode == FlowMode.Install)
        {
            if (f.DriverChoice == "catalog") driver = f.InstallCatalog;
            else if (f.DriverChoice == "ipp") driver = f.InstallIpp;
            else if (f.DriverChoice == "manual") driver = f.Driver;
        }
        else if (f.Mode == FlowMode.Fix)
        {
            if (f.ShowDriverHelp)
            {
                if (f.DriverChoice == "saved") driver = f.Driver ?? await MakeSavedCandidateAsync(p);
                else if (f.DriverChoice == "manual") driver = f.Driver;
                else driver = null;
            }
            else
            {
                driver = _rt.Catalog.Resolve(p);
            }
        }

        f.BackupUnavailable = (f.Mode == FlowMode.Fix || f.Mode == FlowMode.RemoveOnly)
                              && p.Connection != ConnectionKind.SharedFromAnotherPc
                              && f.BackupCheck != null && !f.BackupCheck.CanSave && !f.BackupCheck.IsInbox;

        var input = new FlowBuildInput
        {
            Printer = p,
            Mode = f.Mode,
            Snapshot = f.Mode == FlowMode.Reinstall || f.Mode == FlowMode.Rollback ? f.BaseSnapshot : null,
            Driver = driver,
            DriverHelp = f.ShowDriverHelp && (f.Mode == FlowMode.Fix || f.Mode == FlowMode.RemoveOnly),
            WsdAddress = f.WsdState == "ok" ? f.WsdCheckedIp : null,
            WsdEvidence = f.WsdState == "ok" ? f.WsdEvidence : null,
            OverrideOffline = f.OverrideOffline,
            DriverBackupUnavailable = f.BackupUnavailable,
            DriverBackupMessage = f.BackupCheck?.Message,
            Folder = f.Folder,
            Device = f.Mode == FlowMode.Install ? f.Device : null
        };

        try
        {
            f.Plan = await _rt.Planner.BuildAsync(input);
        }
        catch (Exception ex)
        {
            _rt.Log.Error("Could not prepare the repair plan.", ex);
            f.Plan = new FixPlan
            {
                Printer = p, Mode = f.Mode, Driver = driver, DriverHelp = input.DriverHelp,
                CanStart = false, Hint = "PrinterTool could not prepare this repair. Select Printers and try again.",
                SnapshotFolder = f.Folder
            };
            f.Plan.Steps.Add(new PlanStep { Text = "Check the printer and try again." });
        }
    }

    private Task<DriverCandidate> MakeSavedCandidateAsync(PrinterQueue p, SnapshotRecord? snapshot = null)
    {
        var savedQueue = snapshot?.Queue ?? p.LatestSnapshot?.Queue ?? p;
        var source = !p.Removed ? p.Driver : savedQueue.Driver;
        var infPath = source.InfPath;
        if (_rt.IsDemo)
        {
            var infName = string.IsNullOrWhiteSpace(source.OriginalInfName) ? "driver.inf" : source.OriginalInfName;
            infPath = _rt.Demo!.Adapter.EnsureDummyInf(infName, source.Name);
        }
        var brand = p.Brand;
        if (string.IsNullOrWhiteSpace(brand) || brand.Equals("Other", StringComparison.OrdinalIgnoreCase))
            brand = p.Name.Contains("Xerox", StringComparison.OrdinalIgnoreCase) ? "Xerox" : "";
        var candidate = new DriverCandidate
        {
            Source = DriverSourceKind.Saved,
            Brand = brand,
            DisplayName = source.Name,
            Version = source.Version,
            DriverDateText = source.DisplayDate,
            InfName = string.IsNullOrWhiteSpace(source.OriginalInfName) ? Path.GetFileName(source.InfPath) : source.OriginalInfName,
            ModelName = source.Name,
            InfPath = infPath,
            InstalledPath = source.InfPath,
            NeedsDownload = false,
            IsInbox = source.Inbox,
            ShortSource = "Kept from this PC. Ready now.",
            FooterSource = "Your saved driver, kept on this PC"
        };
        return Task.FromResult(candidate);
    }

    // ---------- Check page actions ----------

    private async Task OnOfflineOverrideAsync(CheckBox cb)
    {
        var f = _flow;
        if (f == null) return;
        f.OverrideOffline = cb.IsChecked == true;
        await RebuildPlanAsync(f);
        RenderAll();
    }

    private async Task CheckAddressAsync()
    {
        var f = _flow;
        if (f == null || f.WsdState == "checking") return;
        var value = (f.WsdInput ?? "").Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            f.WsdState = "error";
            f.WsdError = "Enter the printer's network address.";
            _focusWsd = true;
            RenderAll();
            return;
        }
        if (!IpAddressValidator.IsValid(value))
        {
            f.WsdState = "error";
            f.WsdError = "That does not look like a network address. Use a form like 192.168.1.44.";
            _focusWsd = true;
            RenderAll();
            return;
        }

        f.WsdState = "checking";
        f.WsdError = "";
        RenderAll();

        var found = false;
        try
        {
            if (_rt.IsDemo && _rt.Demo != null)
            {
                found = await _rt.Demo.Probe.ProbePrinterAsync(value);
            }
            else
            {
                foreach (var port in new[] { 9100, 631, 515 })
                {
                    if (await _rt.Probe.ProbeTcpAsync(value, port, 700)) { found = true; break; }
                }
            }
        }
        catch (Exception ex) { _rt.Log.Info("Address check failed: " + ex.Message); }

        if (!ReferenceEquals(_flow, f) || _screen != Screen.Check) return;
        if (found)
        {
            f.WsdCheckedIp = value;
            f.WsdState = "ok";
            f.WsdError = "";
            f.WsdEvidence = $"Printer answered at {value}.";
        }
        else
        {
            f.WsdCheckedIp = "";
            f.WsdState = "error";
            f.WsdError = $"The printer did not answer at {value}. Check the address and try again.";
            _focusWsd = true;
        }
        await RebuildPlanAsync(f);
        RenderAll();
    }

    private async Task ChooseDriverOptionAsync(string choice, PrinterQueue p)
    {
        var f = _flow;
        if (f == null) return;
        switch (choice)
        {
            case "manual":
                await OpenFolderModalAsync(p);
                return;
            case "wu":
                f.WuNote = true;
                if (!_rt.IsDemo)
                {
                    try { Process.Start(new ProcessStartInfo("ms-settings:windowsupdate") { UseShellExecute = true }); }
                    catch (Exception ex) { _rt.Log.Info("Could not open Windows Update: " + ex.Message); }
                }
                RenderAll();
                return;
            case "remove":
                f.Mode = FlowMode.RemoveOnly;
                f.DriverChoice = null;
                f.Driver = null;
                f.WuNote = false;
                await RebuildPlanAsync(f);
                RenderAll();
                return;
            case "saved":
                f.Mode = FlowMode.Fix;
                f.DriverChoice = "saved";
                f.WuNote = false;
                f.Driver = await MakeSavedCandidateAsync(p);
                await RebuildPlanAsync(f);
                RenderAll();
                return;
        }
    }

    private async Task ChooseInstallDriverAsync(string choice)
    {
        var f = _flow;
        if (f == null || f.Mode != FlowMode.Install || f.Device == null) return;
        if (choice == "manual")
        {
            var queue = f.InstallQueue ?? f.Plan?.Printer;
            if (queue == null) return;
            await OpenFolderModalAsync(queue);
            return;
        }
        if (choice == "ipp")
        {
            if (f.InstallIpp == null) return;
            f.DriverChoice = "ipp";
            f.Driver = f.InstallIpp;
        }
        else if (choice == "catalog")
        {
            if (f.InstallCatalog == null) return;
            f.DriverChoice = "catalog";
            f.Driver = f.InstallCatalog;
        }
        else return;
        f.WuNote = false;
        await RebuildPlanAsync(f);
        RenderAll();
    }

    private async Task OpenFolderModalAsync(PrinterQueue p)
    {
        var f = _flow;
        if (f == null) return;
        if (_rt.IsDemo)
        {
            if (f.Mode == FlowMode.Install && f.Device != null)
            {
                var dev = f.Device;
                var brandName = string.IsNullOrWhiteSpace(dev.Brand) || dev.Brand.Equals("Other", StringComparison.OrdinalIgnoreCase) ? "Printer" : dev.Brand;
                var modelText = string.IsNullOrWhiteSpace(dev.Model) ? dev.Name : dev.Model;
                var folder = $@"C:\Drivers\{brandName}\{modelText.Replace(' ', '_')}";
                _modal = new ModalState
                {
                    Type = "folder",
                    Demo = true,
                    Choice = "device",
                    Options = new List<FolderOption>
                    {
                        new() { Key = "device", Title = folder, FolderPath = folder, Description = $"Contains a {brandName} driver file for the {modelText}. Signed by {brandName}." },
                        new() { Key = "scans", Title = @"C:\Drivers\Scans", FolderPath = @"C:\Drivers\Scans", Description = "No printer driver file found in this folder." }
                    }
                };
                RenderAll();
                return;
            }
            _modal = new ModalState
            {
                Type = "folder",
                Demo = true,
                Choice = "xerox",
                Options = new List<FolderOption>
                {
                    new() { Key = "xerox", Title = @"C:\Drivers\Xerox\VersaLink_C405", Description = "Contains a Xerox VersaLink C405 driver file. Signed by Xerox." },
                    new() { Key = "scans", Title = @"C:\Drivers\Scans", Description = "No printer driver file found in this folder." }
                }
            };
            RenderAll();
            return;
        }

        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a driver folder", Multiselect = false };
        if (dlg.ShowDialog(this) != true) return;
        ManualDriverScanResult scan;
        try
        {
            scan = await _rt.Manual!.ScanAsync(dlg.FolderName);
        }
        catch (Exception ex)
        {
            _rt.Log.Error("Scanning the driver folder failed.", ex);
            scan = new ManualDriverScanResult { Folder = dlg.FolderName, Message = "PrinterTool could not read that folder. Choose a different folder or use the saved driver." };
        }
        var opts = scan.Files.Select(fi => new FolderOption
        {
            Key = fi.InfPath,
            Title = fi.DisplayName,
            Description = $"{fi.FileName} · {(fi.SignatureValid ? "Signed driver package" : fi.SignatureMessage)}",
            InfPath = fi.InfPath,
            FolderPath = scan.Folder
        }).ToList();
        _modal = new ModalState
        {
            Type = "folder",
            Demo = false,
            FolderPath = scan.Folder,
            Options = opts,
            Choice = opts.FirstOrDefault()?.Key ?? "",
            Error = opts.Count == 0 ? scan.Message : ""
        };
        RenderAll();
    }

    private async Task ConfirmFolderAsync()
    {
        var m = _modal;
        var f = _flow;
        if (m == null || f == null || m.Type != "folder") return;
        var opt = m.Options.FirstOrDefault(o => string.Equals(o.Key, m.Choice, StringComparison.Ordinal));
        if (opt == null)
        {
            m.Error = "No printer driver file was found in this folder. Choose a different folder or use the saved driver.";
            RenderAll();
            return;
        }

        if (m.Demo)
        {
            if (opt.Key == "scans")
            {
                m.Error = "No printer driver file was found in this folder. Choose a different folder or use the saved driver.";
                RenderAll();
                return;
            }
            if (f.Mode == FlowMode.Install)
            {
                var dev = f.Device;
                if (dev == null) return;
                var brandName = string.IsNullOrWhiteSpace(dev.Brand) || dev.Brand.Equals("Other", StringComparison.OrdinalIgnoreCase) ? "Printer" : dev.Brand;
                var modelText = string.IsNullOrWhiteSpace(dev.Model) ? dev.Name : dev.Model;
                var display = $"{modelText} GPD";
                var letters = new string(brandName.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
                var infName = (letters.Length > 0 ? letters : "printer") + ".inf";
                var dummyInf = _rt.Demo!.Adapter.EnsureDummyInf(infName, display);
                var folder = string.IsNullOrWhiteSpace(opt.FolderPath) ? opt.Title : opt.FolderPath;
                f.DriverChoice = "manual";
                f.WuNote = false;
                f.Driver = new DriverCandidate
                {
                    Source = DriverSourceKind.Manual,
                    Brand = brandName,
                    DisplayName = display,
                    Version = "1.0",
                    DriverDateText = "18 March 2024",
                    InfName = infName,
                    ModelName = display,
                    InfPath = dummyInf,
                    InstalledPath = $@"C:\Windows\System32\DriverStore\FileRepository\{infName}_amd64_demo\{infName}",
                    Folder = folder,
                    NeedsDownload = false,
                    ShortSource = $"Chosen folder: {folder}",
                    FooterSource = $"{brandName}, from the folder you chose"
                };
                _modal = null;
                await RebuildPlanAsync(f);
                RenderAll();
                return;
            }
            var inf = _rt.Demo!.Adapter.EnsureDummyInf("xrxv405.inf", "Xerox VersaLink C405 GPD");
            f.Mode = FlowMode.Fix;
            f.DriverChoice = "manual";
            f.WuNote = false;
            f.Driver = new DriverCandidate
            {
                Source = DriverSourceKind.Manual,
                Brand = "Xerox",
                DisplayName = "Xerox VersaLink C405 GPD",
                Version = "5.0",
                DriverDateText = "18 March 2024",
                InfName = "xrxv405.inf",
                ModelName = "Xerox VersaLink C405 GPD",
                InfPath = inf,
                InstalledPath = @"C:\Windows\System32\DriverStore\FileRepository\xrxv405.inf_amd64_2c91\xrxv405.inf",
                Folder = @"C:\Drivers\Xerox\VersaLink_C405",
                NeedsDownload = false,
                ShortSource = @"Chosen folder: C:\Drivers\Xerox\VersaLink_C405",
                FooterSource = "Xerox, from the folder you chose"
            };
            _modal = null;
            await RebuildPlanAsync(f);
            RenderAll();
            return;
        }

        var p = FindPrinter(f.PrinterId) ?? (f.Mode == FlowMode.Install ? f.InstallQueue : null);
        if (p == null) return;
        try
        {
            var cand = await _rt.Manual!.ValidateAsync(opt.InfPath, null, p.Model, acceptUnsigned: false);
            cand.Folder ??= opt.FolderPath;
            cand.ShortSource = $"Chosen folder: {cand.Folder}";
            cand.FooterSource = $"{cand.Brand}, from the folder you chose";
            if (f.Mode != FlowMode.Install) f.Mode = FlowMode.Fix;
            f.DriverChoice = "manual";
            f.WuNote = false;
            f.Driver = cand;
            _modal = null;
            await RebuildPlanAsync(f);
            RenderAll();
        }
        catch (DriverValidationException ex)
        {
            _rt.Log.Error("The chosen driver file was rejected: " + ex.Message);
            m.Error = ex.Code == "Signature"
                ? "Windows cannot verify this driver package. Choose a signed driver or use the saved driver."
                : ex.Message;
            RenderAll();
        }
        catch (Exception ex)
        {
            _rt.Log.Error("Could not read the chosen driver file.", ex);
            m.Error = "PrinterTool could not read that driver file. Choose a different folder or use the saved driver.";
            RenderAll();
        }
    }

    // ---------- Running the flow ----------

    private static string MapFailOperation(FixPlan plan)
    {
        if (plan.IsInstall) return plan.IppInstall ? "add-ipp" : "add-queue";
        if (plan.IsConnection) return plan.IsRemoveOnly ? "remove-queue" : "add-connection";
        if (plan.IsRemoveOnly) return "remove-queue";
        if (plan.IsReinstall) return "add-queue";
        return "register-driver";
    }

    private async Task StartFlowFromCheckAsync()
    {
        var f = _flow;
        if (f == null || _busy || f.Plan == null) return;
        await RebuildPlanAsync(f);
        if (f.Plan == null || !f.Plan.CanStart) { RenderAll(); return; }
        if (f.BackupUnavailable)
        {
            _modal = new ModalState { Type = "no-backup", Copy = f.Plan.DriverBackupMessage };
            RenderAll();
            return;
        }
        await StartRunAsync();
    }

    private async Task ConfirmNoBackupAsync()
    {
        if (_modal?.Type != "no-backup") return;
        _modal = null;
        await StartRunAsync();
    }

    private async Task StartRunAsync()
    {
        var f = _flow;
        if (f == null || f.Plan == null) return;

        f.CurrentStep = 0;
        f.CancelRequested = false;
        f.CancelAllowed = false;
        f.ActiveMessage = "";
        f.FailedAt = -1;
        f.Steps.Clear();
        f.SupportOpen = false;
        f.FailedPlan = null;
        f.TestState = "idle";
        f.TestIssue = "";
        f.TestError = "";
        f.AllowSpoolerQuarantine = false;
        f.LastResult = null;

        if (_rt.IsDemo && _failNextDemo && f.Mode != FlowMode.Rollback)
        {
            _rt.Demo!.Adapter.FailNextOperation = MapFailOperation(f.Plan);
            _failNextDemo = false;
        }
        else if (_rt.IsDemo)
        {
            _rt.Demo!.Adapter.FailNextOperation = null;
        }

        var ctx = new FixRunContext
        {
            Plan = f.Plan,
            AllowSpoolerQuarantine = false,
            StartAtStep = 0,
            ReplaceExistingQueue = f.ReplaceExistingQueue,
            WsdEvidence = f.Mode == FlowMode.Rollback ? f.BaseSnapshot?.WsdEvidence : (f.WsdState == "ok" ? f.WsdEvidence : null)
        };

        _busy = true;
        _modal = null;
        _moreOpen = false;
        _drawer = null;
        _screen = Screen.Progress;
        _focusNext = true;
        _lastProgressRenderUtc = DateTime.MinValue;
        _lastProgressMessage = "";
        RenderAll();
        await ExecuteRunAsync(ctx, f.Mode == FlowMode.Rollback);
    }

    private async Task ExecuteRunAsync(FixRunContext ctx, bool isRollback)
    {
        var f = _flow;
        if (f == null) return;
        try
        {
            var progress = new Progress<StepProgressUpdate>(u => OnStepUpdate(f, u));
            Func<bool> cancel = () => f.CancelRequested;
            var result = isRollback
                ? await _rt.Rollback.RunAsync(ctx, progress, cancel)
                : await _rt.Fix.RunAsync(ctx, progress, cancel);
            f.LastResult = result;
            _busy = false;
            await HandleRunCompletedAsync(f, result, isRollback);
        }
        catch (Exception ex)
        {
            _rt.Log.Error("The repair run failed unexpectedly.", ex);
            _busy = false;
            var result = new FixRunResult
            {
                Failed = true, ErrorCode = "Unexpected",
                ErrorMessage = "PrinterTool hit an unexpected problem. Your saved settings are safe.",
                FailedStepIndex = ctx.StartAtStep, Snapshot = ctx.ExistingSnapshot, Journal = ctx.ExistingJournal
            };
            f.LastResult = result;
            await HandleRunCompletedAsync(f, result, isRollback);
        }
    }

    private void OnStepUpdate(FlowState f, StepProgressUpdate u)
    {
        if (!ReferenceEquals(_flow, f) || _screen != Screen.Progress) return;
        if (!f.Steps.TryGetValue(u.StepIndex, out var rt))
        {
            rt = new StepRuntime();
            f.Steps[u.StepIndex] = rt;
        }
        var always = false;
        switch (u.Status)
        {
            case "started":
                rt.Status = "active"; rt.Technical = u.Technical; rt.UtcStarted = DateTime.UtcNow; rt.Message = "";
                f.CurrentStep = u.StepIndex; f.CancelAllowed = u.CancelAllowed; f.ActiveMessage = "";
                _lastProgressMessage = "";
                always = true;
                break;
            case "running":
                rt.Status = "active"; rt.Technical = u.Technical; rt.Message = u.Message;
                if (u.Message == _lastProgressMessage) return;
                _lastProgressMessage = u.Message;
                f.ActiveMessage = u.Message;
                break;
            case "completed":
                rt.Status = "done"; rt.Technical = u.Technical; rt.Message = u.Message;
                rt.Duration = rt.UtcStarted == default ? "" : FormatDuration(DateTime.UtcNow - rt.UtcStarted);
                f.ActiveMessage = ""; f.CancelAllowed = false; _lastProgressMessage = "";
                always = true;
                break;
            case "failed":
                rt.Status = "failed"; rt.Technical = u.Technical; rt.Message = u.Message;
                f.FailedAt = u.StepIndex; f.CancelAllowed = false; f.ActiveMessage = "";
                always = true;
                break;
            case "skipped":
                rt.Status = "skipped";
                always = true;
                break;
        }
        var now = DateTime.UtcNow;
        if (!always && (now - _lastProgressRenderUtc).TotalMilliseconds < 90) return;
        _lastProgressRenderUtc = now;
        RenderAll();
    }

    private void OnCancelFlow()
    {
        var f = _flow;
        if (f == null || !f.CancelAllowed || f.CancelRequested) return;
        f.CancelRequested = true;
        f.CancelAllowed = false;
        RenderAll();
    }

    private async Task HandleRunCompletedAsync(FlowState f, FixRunResult result, bool isRollback)
    {
        var plan = f.Plan!;
        f.CancelAllowed = false;
        f.CancelRequested = false;

        if (result.Cancelled)
        {
            _flow = null;
            await LoadInventoryCoreAsync();
            if (plan.IsInstall)
            {
                SyncAddInstalledState();
                _screen = Screen.AddPrinter;
                _focusNext = false;
                RenderAll();
                ShowToast("Install stopped. Nothing was added.");
                return;
            }
            if (string.IsNullOrEmpty(_selectedId) || !_inv.Printers.Any(p => p.Id == _selectedId)) _selectedId = ChooseDefaultSelection();
            _screen = Screen.Main;
            _focusNext = true;
            RenderAll();
            ShowToast(isRollback ? "Rollback stopped. Nothing else was changed." : "Repair stopped. Your printer is still installed.");
            return;
        }

        if (result.Success)
        {
            if (isRollback)
            {
                await LoadInventoryCoreAsync();
                var targetName = plan.TargetQueueName;
                var restored = _inv.Printers.FirstOrDefault(q => !q.Removed && q.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase))
                               ?? _inv.Printers.FirstOrDefault(q => !q.Removed && q.Name.Equals(plan.Printer.Name, StringComparison.OrdinalIgnoreCase))
                               ?? _inv.Printers.FirstOrDefault(q => !q.Removed && q.Name.Equals(plan.Snapshot?.Queue.Name ?? "", StringComparison.OrdinalIgnoreCase));
                if (restored != null) _selectedId = restored.Id;
                _flow = null;
                _screen = Screen.Main;
                _focusNext = true;
                RenderAll();
                ShowToast("Old printer settings restored.");
                return;
            }

            if (f.Mode == FlowMode.RemoveOnly)
            {
                var name = plan.Printer.Name;
                await LoadInventoryCoreAsync();
                var removed = _inv.Printers.FirstOrDefault(q => q.Removed && q.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                              ?? FindPrinter(f.PrinterId);
                if (removed != null) _selectedId = removed.Id;
                _flow = null;
                _screen = Screen.Main;
                _focusNext = true;
                RenderAll();
                ShowToast($"{name} was removed. Saved settings are kept.");
                return;
            }

            await LoadInventoryCoreAsync();
            var wanted = plan.TargetQueueName;
            PrinterQueue? done = _inv.Printers.FirstOrDefault(q => !q.Removed && q.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase));
            done ??= FindPrinter(f.PrinterId) ?? plan.Printer;
            f.DonePrinter = done;
            f.DoneTitleName = plan.QueueRenamed ? wanted : plan.Printer.Name;
            f.CurrentStep = plan.ProgressSteps.Count;
            f.TestState = "idle";
            f.TestIssue = "";
            f.TestError = "";
            f.SupportOpen = false;
            f.FailedAt = -1;
            _selectedId = done.Id;
            _screen = Screen.Done;
            _focusNext = true;
            RenderAll();
            return;
        }

        if (result.ErrorCode == "SpoolerConsent")
        {
            f.AllowSpoolerQuarantine = false;
            _modal = new ModalState
            {
                Type = "spooler",
                Title = "Stop all printing briefly to clear the stuck job",
                Copy = "A print job is stuck and will not cancel. PrinterTool can stop the Print Spooler for a moment, move waiting print files to a safe folder, and start it again. Other printers on this PC will pause briefly. Print files are not deleted.",
                ConfirmLabel = "Stop all printing briefly"
            };
            RenderAll();
            return;
        }

        f.FailedAt = result.FailedStepIndex >= 0 ? result.FailedStepIndex : Math.Max(0, f.Steps.Count - 1);
        if (plan.ProgressSteps.Count > 0)
        {
            f.FailedAt = Math.Clamp(f.FailedAt, 0, plan.ProgressSteps.Count - 1);
            if (!f.Steps.TryGetValue(f.FailedAt, out var rt))
            {
                rt = new StepRuntime();
                f.Steps[f.FailedAt] = rt;
            }
            rt.Status = "failed";
            if (string.IsNullOrWhiteSpace(rt.Technical)) rt.Technical = plan.ProgressSteps[f.FailedAt].Technical;
            rt.Message = result.ErrorMessage;
            f.CurrentStep = f.FailedAt;
        }
        f.FailedPlan = plan;
        f.CancelAllowed = false;
        f.ActiveMessage = "";
        f.SupportOpen = false;
        _screen = Screen.Help;
        _focusNext = true;
        RenderAll();
    }

    private async Task RetryFromStepAsync(FlowState f, int startAt, bool allowSpooler)
    {
        if (_busy || f.Plan == null) return;
        var plan = f.Plan;
        var result = f.LastResult;
        startAt = Math.Clamp(startAt, 0, Math.Max(0, plan.ProgressSteps.Count - 1));
        foreach (var key in f.Steps.Keys.Where(k => k >= startAt).ToList()) f.Steps.Remove(key);

        f.CurrentStep = startAt;
        f.FailedAt = -1;
        f.CancelRequested = false;
        f.CancelAllowed = false;
        f.ActiveMessage = "";
        f.AllowSpoolerQuarantine = allowSpooler;
        f.SupportOpen = false;
        f.LastResult = null;

        var ctx = new FixRunContext
        {
            Plan = plan,
            AllowSpoolerQuarantine = allowSpooler,
            StartAtStep = startAt,
            ExistingSnapshot = result?.Snapshot ?? (plan.Mode == FlowMode.Rollback ? plan.Snapshot : null),
            ExistingJournal = result?.Journal,
            ReplaceExistingQueue = f.ReplaceExistingQueue,
            WsdEvidence = f.Mode == FlowMode.Rollback ? f.BaseSnapshot?.WsdEvidence : (f.WsdState == "ok" ? f.WsdEvidence : null),
            ResolvedDriver = result?.ResolvedDriver,
            RegisteredDriverName = result?.RegisteredDriverName,
            ReuseExistingDriver = result?.ReuseExistingDriver ?? false
        };

        _busy = true;
        _modal = null;
        _screen = Screen.Progress;
        _focusNext = true;
        _lastProgressRenderUtc = DateTime.MinValue;
        _lastProgressMessage = "";
        RenderAll();
        await ExecuteRunAsync(ctx, f.Mode == FlowMode.Rollback);
    }

    private async Task ConfirmSpoolerAsync(bool confirm)
    {
        var f = _flow;
        if (f == null) return;
        _modal = null;
        if (!confirm)
        {
            _screen = Screen.Help;
            _focusNext = true;
            RenderAll();
            return;
        }
        var idx = f.LastResult?.FailedStepIndex ?? f.FailedAt;
        if (idx < 0) idx = 0;
        f.AllowSpoolerQuarantine = true;
        await RetryFromStepAsync(f, idx, allowSpooler: true);
    }

    private async Task HelpRetryAsync()
    {
        var f = _flow;
        if (f == null || _busy) return;
        var result = f.LastResult;
        if (result == null || f.Plan == null) return;

        if (result.ErrorCode == "SpoolerConsent")
        {
            _modal = new ModalState
            {
                Type = "spooler",
                Title = "Stop all printing briefly to clear the stuck job",
                Copy = "A print job is stuck and will not cancel. PrinterTool can stop the Print Spooler for a moment, move waiting print files to a safe folder, and start it again. Other printers on this PC will pause briefly. Print files are not deleted.",
                ConfirmLabel = "Stop all printing briefly"
            };
            RenderAll();
            return;
        }
        if (result.ErrorCode == "QueueExists" && f.Mode == FlowMode.Rollback)
        {
            var name = f.Plan.Printer.Name;
            _modal = new ModalState
            {
                Type = "confirm-rollback", RetryMode = "retry-rollback", PrinterId = f.PrinterId, Snapshot = f.BaseSnapshot,
                Checked = false, Title = $"Roll back {name}?", Copy = BuildRollbackCopy(name, f.BaseSnapshot)
            };
            RenderAll();
            return;
        }

        var startAt = result.FailedStepIndex >= 0 ? result.FailedStepIndex : 0;
        await RetryFromStepAsync(f, startAt, f.AllowSpoolerQuarantine);
    }

    // ---------- Rollback ----------

    private async Task RequestRollbackAsync(string printerId, SnapshotRecord? snapshot = null, bool forceModal = false)
    {
        _moreOpen = false;
        if (_busy) return;
        var p = FindPrinter(printerId) ?? _flow?.DonePrinter;
        if (p == null) return;
        snapshot ??= p.LatestSnapshot;
        if (snapshot == null)
        {
            RenderAll();
            ShowToast("There are no saved settings for this printer yet.");
            return;
        }
        if (!forceModal && p.Removed)
        {
            await StartRollbackAsync(p, snapshot, replaceExisting: false);
            return;
        }
        _modal = new ModalState
        {
            Type = "confirm-rollback", PrinterId = p.Id, Snapshot = snapshot, Checked = false,
            Title = $"Roll back {p.Name}?", Copy = BuildRollbackCopy(p.Name, snapshot)
        };
        RenderAll();
    }

    private async Task RequestDoneRollbackAsync()
    {
        var f = _flow;
        if (f == null || _busy) return;
        var p = f.DonePrinter ?? FindPrinter(f.PrinterId) ?? f.Plan?.Printer;
        if (p == null) return;
        var snap = f.LastResult?.Snapshot ?? p.LatestSnapshot;
        if (snap == null)
        {
            ShowToast("There are no saved settings for this printer yet.");
            return;
        }
        _modal = new ModalState
        {
            Type = "confirm-rollback", PrinterId = p.Id, Snapshot = snap, Checked = false,
            Title = $"Roll back {p.Name}?", Copy = BuildRollbackCopy(p.Name, snap)
        };
        RenderAll();
    }

    private async Task ConfirmRollbackYesAsync()
    {
        var m = _modal;
        if (m == null || m.Type != "confirm-rollback" || !m.Checked) return;
        _modal = null;
        if (m.RetryMode == "retry-rollback")
        {
            var rf = _flow;
            if (rf == null) return;
            rf.ReplaceExistingQueue = true;
            await RetryFromStepAsync(rf, rf.LastResult?.FailedStepIndex ?? 0, rf.AllowSpoolerQuarantine);
            return;
        }
        var printer = FindPrinter(m.PrinterId) ?? _flow?.DonePrinter;
        if (printer == null)
        {
            ShowToast("The saved settings for this printer were not found.");
            return;
        }
        if (m.Snapshot == null)
        {
            ShowToast("There are no saved settings for this printer yet.");
            return;
        }
        var live = _inv.Printers.Any(q => !q.Removed && q.Name.Equals(printer.Name, StringComparison.OrdinalIgnoreCase));
        await StartRollbackAsync(printer, m.Snapshot, live);
    }

    private async Task StartRollbackAsync(PrinterQueue p, SnapshotRecord snapshot, bool replaceExisting)
    {
        if (_busy) return;
        var flow = new FlowState
        {
            PrinterId = p.Id,
            Mode = FlowMode.Rollback,
            BaseSnapshot = snapshot,
            ReplaceExistingQueue = replaceExisting,
            Folder = string.IsNullOrWhiteSpace(snapshot.Folder) ? _rt.Snapshots.PrepareFolder(p) : snapshot.Folder
        };
        await RebuildPlanAsync(flow, p);
        if (flow.Plan == null || !flow.Plan.CanStart || flow.Plan.ProgressSteps.Count == 0)
        {
            flow.LastResult = new FixRunResult
            {
                Failed = true, ErrorCode = "Blocked",
                ErrorMessage = flow.Plan?.Hint ?? "This rollback cannot start yet.",
                FailedStepIndex = -1, Snapshot = snapshot
            };
            _flow = flow;
            _screen = Screen.Help;
            _focusNext = true;
            RenderAll();
            return;
        }
        _flow = flow;
        _selectedId = p.Id;
        await StartRunAsync();
    }

    private async Task HelpRollbackAsync()
    {
        var f = _flow;
        if (f == null || _busy || f.Plan == null) return;
        var plan = f.Plan;
        var snap = f.LastResult?.Snapshot ?? f.BaseSnapshot ?? plan.Snapshot;
        if (snap == null)
        {
            ShowToast("There are no saved settings for this printer yet.");
            return;
        }

        await LoadInventoryCoreAsync();
        var names = new[] { plan.Printer.Name, plan.Snapshot?.Queue.Name ?? "", snap.Queue.Name };
        var livePrinter = _inv.Printers.FirstOrDefault(q => !q.Removed && names.Any(n => !string.IsNullOrWhiteSpace(n) && q.Name.Equals(n, StringComparison.OrdinalIgnoreCase)));
        if (livePrinter != null)
        {
            _modal = new ModalState
            {
                Type = "confirm-rollback", PrinterId = livePrinter.Id, Snapshot = snap, Checked = false,
                Title = $"Roll back {livePrinter.Name}?", Copy = BuildRollbackCopy(livePrinter.Name, snap)
            };
            RenderAll();
            return;
        }
        var removed = _inv.Printers.FirstOrDefault(q => q.Removed && names.Any(n => !string.IsNullOrWhiteSpace(n) && q.Name.Equals(n, StringComparison.OrdinalIgnoreCase)));
        var printer = removed ?? FindPrinter(f.PrinterId) ?? plan.Printer;
        await StartRollbackAsync(printer, snap, replaceExisting: false);
    }

    // ---------- Test page ----------

    private async Task PrintTestAsync()
    {
        var f = _flow;
        if (f == null || _testBusy) return;
        var queueName = f.DonePrinter?.Name ?? f.Plan?.TargetQueueName ?? f.Plan?.Printer.Name;
        if (string.IsNullOrWhiteSpace(queueName)) return;
        _testBusy = true;
        f.TestError = "";
        try
        {
            await _rt.Windows.PrintTestPageAsync(queueName);
            if (!ReferenceEquals(_flow, f) || _screen != Screen.Done) return;
            f.TestState = "asking";
            f.TestIssue = "";
            RenderAll();
        }
        catch (Exception ex)
        {
            _rt.Log.Error("The test page could not be sent.", ex);
            if (ReferenceEquals(_flow, f) && _screen == Screen.Done)
            {
                f.TestState = "failed";
                f.TestError = "Windows did not accept the test page. Check that the printer is still available, then try again.";
                RenderAll();
            }
        }
        finally { _testBusy = false; }
    }

    private async Task TestFeedbackAsync(string value)
    {
        var f = _flow;
        if (f == null) return;
        if (value == "came-out")
        {
            await GoMainAsync();
            ShowToast("Test page sent. Paper came out.");
            return;
        }
        f.TestState = "issue";
        f.TestIssue = value;
        RenderAll();
    }
}
