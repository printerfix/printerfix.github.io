using System.Text.RegularExpressions;
using PrinterTool.Core.Adapters;
using PrinterTool.Core.Models;
using PrinterTool.Core.Services;

namespace PrinterTool.Core.Services;

public sealed class InventoryService : IInventoryService
{
    private readonly IPrintManagementAdapter _windows;
    private readonly ISnapshotService _snapshots;
    private readonly INetworkProbe _probe;
    private readonly IDriverCatalogService _catalog;
    private readonly ILogService _log;

    public InventoryService(IPrintManagementAdapter windows, ISnapshotService snapshots, INetworkProbe probe, IDriverCatalogService catalog, ILogService? log = null)
    {
        _windows = windows; _snapshots = snapshots; _probe = probe; _catalog = catalog; _log = log ?? new FileLogService();
    }

    public async Task<InventoryResult> GetInventoryAsync(CancellationToken ct = default)
    {
        var result = new InventoryResult();
        try
        {
            try { await _catalog.LoadAsync(ct).ConfigureAwait(false); }
            catch (Exception ex) { _log.Error("The driver list could not be loaded.", ex); }

            var raw = await _windows.GetInventoryAsync(ct).ConfigureAwait(false);
            var live = new List<PrinterQueue>();
            foreach (var q in raw.Queues)
            {
                Classify(q);
                q.CatalogMatch = _catalog.Match(q);
                q.ScannerCheckOk = raw.ScannerCheckOk;
                q.Scanners = raw.ScannerCheckOk
                    ? ScannerSupport.Match(q, raw.Scanners)
                    : new List<ScanDeviceInfo>();
                await EvaluateAsync(q, _probe, ct).ConfigureAwait(false);
                live.Add(q);
            }

            var snapshots = await _snapshots.ListLatestPerPrinterAsync(ct).ConfigureAwait(false);
            var usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var q in live)
            {
                var key = AppPaths.PrinterKey(q.Name);
                var snap = snapshots.FirstOrDefault(s => s.PrinterKey.Equals(key, StringComparison.OrdinalIgnoreCase))
                           ?? snapshots.FirstOrDefault(s => s.Queue.Name.Equals(q.Name, StringComparison.OrdinalIgnoreCase) && !usedKeys.Contains(s.PrinterKey));
                if (snap != null)
                {
                    q.LatestSnapshot = snap;
                    usedKeys.Add(snap.PrinterKey);
                }
            }

            foreach (var snap in snapshots)
            {
                if (usedKeys.Contains(snap.PrinterKey)) continue;
                if (snap.Mode.Equals("In progress", StringComparison.OrdinalIgnoreCase) && snap.Journal?.Status == "Running") continue;
                var removed = BuildRemovedQueue(snap);
                live.Add(removed);
            }

            result.Printers = live
                .OrderBy(p => StatusGroup(p.Status))
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            result.Unfinished = (await _snapshots.FindUnfinishedAsync(ct).ConfigureAwait(false)).ToList();
        }
        catch (OperationCanceledException) { throw; }
        catch (PowerShellScriptException ex) when (ex.Code == "PolicyBlocked")
        {
            result.LoadError = "Windows policy blocks PrinterTool. Ask your administrator.";
            _log.Error("PowerShell policy blocked inventory.", ex);
        }
        catch (Exception ex)
        {
            result.LoadError = "PrinterTool could not read the printer list. Check Windows printing, then select Refresh.";
            _log.Error("Inventory failed.", ex);
        }
        return result;
    }

    private static int StatusGroup(QueueStatus s) => s switch
    {
        QueueStatus.Attention => 0,
        QueueStatus.Stuck => 1,
        QueueStatus.Offline => 2,
        QueueStatus.Ready => 3,
        QueueStatus.Removed => 4,
        _ => 5
    };

    public static void Classify(PrinterQueue q)
    {
        var portName = q.PortName ?? "";
        var monitor = q.Port.Monitor ?? "";
        q.Port.Wsd = q.Port.Wsd || portName.StartsWith("WSD-", StringComparison.OrdinalIgnoreCase) || monitor.Contains("WSD", StringComparison.OrdinalIgnoreCase);
        if (portName.StartsWith("\\\\") || monitor.Equals("Shared printer", StringComparison.OrdinalIgnoreCase))
        {
            q.Connection = ConnectionKind.SharedFromAnotherPc;
            q.SharePath = portName;
            q.SharedFrom = portName.TrimStart('\\').Split('\\').FirstOrDefault() ?? "";
            q.Port.Protocol = "Shared printer";
        }
        else if (portName.StartsWith("USB", StringComparison.OrdinalIgnoreCase) || q.Port.Protocol.Equals("USB", StringComparison.OrdinalIgnoreCase))
        {
            q.Connection = ConnectionKind.Usb;
            q.Port.Protocol = "USB";
        }
        else if (q.Port.Wsd)
        {
            q.Connection = ConnectionKind.Network;
            q.IpAddress = q.Port.IpAddress;
            q.Port.Protocol = "Windows network discovery (WSD)";
        }
        else if (!string.IsNullOrWhiteSpace(q.Port.IpAddress) || q.Port.ProtocolNumber > 0
                 || q.Port.Protocol.StartsWith("Raw", StringComparison.OrdinalIgnoreCase)
                 || q.Port.Protocol.StartsWith("LPR", StringComparison.OrdinalIgnoreCase)
                 || monitor.Contains("TCP/IP", StringComparison.OrdinalIgnoreCase))
        {
            q.Connection = ConnectionKind.Network;
            q.IpAddress = q.Port.IpAddress;
        }
        else
        {
            q.Connection = ConnectionKind.Local;
        }

        q.Wsd = q.Port.Wsd;
        DetectBrandAndModel(q);
        // Shared connections use the scanner on the host PC; local scanner detection does not apply.
        q.Multifunction = q.Connection != ConnectionKind.SharedFromAnotherPc && ScannerSupport.IsMultifunction(q);
        q.Driver.Old = q.Driver.DriverDate.HasValue && q.Driver.DriverDate.Value < new DateTime(2018, 1, 1);
        q.Driver.Generic = q.Driver.Generic || PrintManagementAdapter.IsGenericDriver(q.DriverName) || PrintManagementAdapter.IsGenericDriver(q.Driver.Manufacturer);
    }

    private static void DetectBrandAndModel(PrinterQueue q)
    {
        var hay = $"{q.DriverName} {q.Driver.Manufacturer} {q.Name}".ToLowerInvariant();
        var brands = new (string Name, string Pattern)[]
        {
            ("HP", @"\bhp\b|hewlett[- ]packard|laserjet|officejet|pagewide|deskjet|envy"),
            ("Canon", @"canon|imagerunner|pixma|imageclass|maxify|i-?sensys|\blbp\b|selphy"),
            ("Kyocera", @"kyocera|taskalfa|ecosys"),
            ("Xerox", @"xerox|versalink|altalink|workcentre|phaser"),
            ("Brother", @"brother|\bhl-|\bmfc-|\bdcp-"),
            ("Epson", @"epson|workforce|ecotank"),
            ("Ricoh", @"ricoh|imagistics|lanier|savin"),
            ("Lexmark", @"lexmark"),
            ("Samsung", @"samsung|scx-|clx-"),
            ("Sharp", @"sharp"),
            ("Konica Minolta", @"konica|bizhub"),
            ("Dell", @"dell"),
        };
        q.Brand = brands.FirstOrDefault(b => Regex.IsMatch(hay, b.Pattern, RegexOptions.IgnoreCase)).Name ?? "Other";
        if (string.IsNullOrWhiteSpace(q.Model) || q.Model.Equals(q.Name, StringComparison.OrdinalIgnoreCase))
        {
            q.Model = q.Name;
            q.ModelEvidence = "driver, manufacturer, and queue name";
        }
        else if (string.IsNullOrWhiteSpace(q.ModelEvidence))
        {
            q.ModelEvidence = "existing device information";
        }
    }

    public static async Task EvaluateAsync(PrinterQueue q, INetworkProbe probe, CancellationToken ct = default)
    {
        var probeFailed = false;
        if (q.Connection == ConnectionKind.Network && !q.Wsd && IpAddressValidator.IsValid(q.IpAddress))
        {
            if (!q.Offline)
            {
                // Do not let a slow or unreachable address hold up the list for long.
                probeFailed = !await probe.ProbeTcpAsync(q.IpAddress!, q.Port.PortNumber ?? 9100, 450, ct).ConfigureAwait(false);
            }
            else probeFailed = true;
        }
        var offline = q.Offline || probeFailed;
        q.Offline = offline;

        var stuckJobs = q.Jobs.Where(j => j.IsStuck).ToList();
        var stuckCount = stuckJobs.Count;
        var oldestMinutes = stuckJobs.Count > 0 ? (int)Math.Max(0, stuckJobs.Max(j => j.Age.TotalMinutes)) : 0;

        q.Flag = "";
        if (stuckCount > 0)
        {
            q.Status = QueueStatus.Stuck;
            q.Flag = stuckCount == 1 ? $"1 job stuck for {Math.Max(oldestMinutes, 1)} min" : $"{stuckCount} jobs stuck";
            q.Description = stuckCount == 1
                ? $"One print job has been stuck for {Math.Max(oldestMinutes, 1)} minutes. PrinterTool can clear it before reinstalling the printer."
                : $"{stuckCount} print jobs are stuck. PrinterTool can clear them before reinstalling the printer.";
        }
        else if (offline && q.Connection == ConnectionKind.Network)
        {
            q.Status = QueueStatus.Offline;
            q.Flag = probeFailed ? "Did not answer last check" : "Windows reports this printer offline";
            q.Description = PlainText.ConnectionDescription(q, true);
        }
        else if (q.Driver.Old)
        {
            q.Status = QueueStatus.Attention;
            q.Flag = $"Driver is from {q.Driver.DriverDate!.Value.Year}";
            q.Description = q.Connection == ConnectionKind.Network && !q.Wsd && q.IpAddress != null
                ? $"Windows finds this printer at {q.IpAddress}. It uses an old {q.Brand} driver. Windows cannot update it in place, so PrinterTool can install it again for you."
                : $"This printer uses an old driver from {q.Driver.DriverDate!.Value.Year}. PrinterTool can install a recent driver and put your settings back.";
        }
        else if (q.Driver.Generic)
        {
            q.Status = QueueStatus.Attention;
            q.Flag = "Uses a generic driver";
            var target = q.CatalogMatch?.Driver.DisplayName;
            q.Description = "Windows is using a generic driver for this printer. Some printer features may not work. "
                            + (target != null ? $"PrinterTool can install the {target} instead." : "PrinterTool can reinstall the printer and driver for you.");
        }
        else if (q.Wsd)
        {
            q.Status = QueueStatus.Attention;
            q.Flag = "Uses Windows network discovery";
            q.Description = PlainText.ConnectionDescription(q, false);
        }
        else if (q.Brand != "Other" && q.Connection != ConnectionKind.SharedFromAnotherPc && q.CatalogMatch == null && !q.Driver.Inbox)
        {
            q.Status = QueueStatus.Attention;
            q.Flag = "No recent driver listed";
            q.Description = "PrinterTool does not have a recent driver for this printer. You can use the saved driver, choose a driver folder, or open Windows Update.";
        }
        else
        {
            q.Status = QueueStatus.Ready;
            q.Description = PlainText.HealthyDescription(q);
        }
    }

    private static PrinterQueue BuildRemovedQueue(SnapshotRecord snap)
    {
        var q = snap.Queue.CloneShallow();
        q.Id = snap.PrinterKey;
        q.Removed = true;
        q.Status = QueueStatus.Removed;
        q.Flag = "";
        q.Jobs = new List<PrintJobInfo>();
        q.LatestSnapshot = snap;
        Classify(q);
        q.Status = QueueStatus.Removed;
        q.Description = PlainText.ConnectionDescription(q, false);
        return q;
    }
}
