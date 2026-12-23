using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using PrinterTool.Core;
using PrinterTool.Core.Models;
using PrinterTool.Core.Tools;

namespace PrinterTool.App;

internal sealed class AddPrinterState
{
    public string Range { get; set; } = "";
    public bool Busy { get; set; }
    public string Phase { get; set; } = ""; // "scan" | "details"
    public int Done { get; set; }
    public int Total { get; set; }
    public string Message { get; set; } = "";
    public bool Error { get; set; }
    public NetworkScanResult? LastScan { get; set; }
    public List<DiscoveredPrinter> Printers { get; set; } = new();
    public Dictionary<string, IppPrinterInfo> IppByIp { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string SelectedIp { get; set; } = "";
    public bool AutoStarted { get; set; }
}

public partial class MainWindow
{
    private AddPrinterState _add = new();
    private CancellationTokenSource? _addCts;
    private TextBlock? _addProgressBlock;
    private ScrollViewer? _addScroll;
    private double _addScrollOffset;
    private FrameworkElement? _addResultsAnchor;

    // ---------- Add printer page ----------

    private void CancelAddScan()
    {
        try { _addCts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private async Task OpenAddPrinterAsync()
    {
        if (_busy || _screen == Screen.AddPrinter) return;
        CancelScan();
        CancelAddScan();
        if (string.IsNullOrWhiteSpace(_add.Range)) _add.Range = _rt.Tools.SuggestedRange();
        _moreOpen = false;
        _drawer = null;
        _modal = null;
        _addScrollOffset = 0;
        _screen = Screen.AddPrinter;
        _focusNext = false;
        if (_add.AutoStarted)
        {
            // The list can be old after a printer was added. Update which addresses are on this PC now.
            SyncAddInstalledState();
            RenderAll();
            return;
        }
        RenderAll();
        _add.AutoStarted = true;
        await StartAddScanAsync();
    }

    private FrameworkElement BuildAddPrinter()
    {
        var inner = new StackPanel { MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 6) };
        inner.Children.Add(Ui.T("Add printer", 27, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 10, 0, 4)));
        inner.Children.Add(Ui.T("Find printers on your network and add one to this PC.", 13, Pal.Muted, margin: new Thickness(0, 0, 0, 16)));
        inner.Children.Add(BuildFindCard());
        var results = BuildAddResults();
        if (results != null)
        {
            results.Margin = new Thickness(0, 16, 0, 0);
            inner.Children.Add(results);
        }
        var scroll = Ui.Scroll(inner, padding: new Thickness(24, 14, 24, 22));
        _addScroll = scroll;
        return scroll;
    }

    private FrameworkElement BuildFindCard()
    {
        var t = _add;
        var stack = new StackPanel();
        stack.Children.Add(ToolCardHeader(Ico.Search, "Find printers", "Look for printers on your local network that are not on this PC yet."));
        stack.Children.Add(Ui.T("Address range", 12.5, Pal.BodyDark, FontWeights.SemiBold, wrap: false, margin: new Thickness(0, 14, 0, 5)));
        var row = Ui.GridCols(Ui.Star(), Ui.Auto());
        var rangeBox = ToolInput("Address range", t.Range, v => t.Range = v, enabled: !t.Busy);
        Ui.Put(row, rangeBox, 0, 0);
        var scanButton = t.Busy
            ? Ui.Btn("Stop", "BtnSecondary", CancelAddScan, icon: Ico.Close)
            : Ui.Btn("Find printers", "BtnPrimary", () => _ = StartAddScanAsync(), icon: Ico.Search);
        scanButton.Margin = new Thickness(8, 0, 0, 0);
        Ui.Put(row, scanButton, 1, 0);
        stack.Children.Add(row);
        stack.Children.Add(Ui.T("Use a range like 192.168.1.1-254 or 192.168.1.0/24. PrinterTool checks up to 1024 addresses.", 11.5, Pal.Muted, margin: new Thickness(0, 5, 0, 0)));

        if (t.Busy)
        {
            var text = t.Phase == "details"
                ? "Reading printer names and models..."
                : t.Total > 0 ? $"Checked {t.Done} of {t.Total} addresses..." : "Starting scan...";
            _addProgressBlock = Ui.T(text, 12.5, Pal.AccentStrong, FontWeights.SemiBold, wrap: false);
            var spin = Ui.Spinner(15);
            spin.Margin = new Thickness(0, 0, 8, 0);
            spin.VerticalAlignment = VerticalAlignment.Center;
            var progressRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            progressRow.Children.Add(spin);
            progressRow.Children.Add(_addProgressBlock);
            stack.Children.Add(progressRow);
        }

        if (!string.IsNullOrWhiteSpace(t.Message))
        {
            var box = t.Error
                ? ResultBox(false, t.Message)
                : Ui.Box(Ui.T(t.Message, 12.5, Pal.BodyDark), Pal.SurfaceSoft, 10, new Thickness(11, 9, 11, 9), Pal.Line);
            box.Margin = new Thickness(0, 12, 0, 0);
            stack.Children.Add(box);
        }
        return ToolCard(stack);
    }

    private static string CountWord(int n, string one) => n == 1 ? $"1 {one}" : $"{n} {one}s";

    private FrameworkElement? BuildAddResults()
    {
        var t = _add;
        var scan = t.LastScan;
        if (scan == null)
        {
            if (t.Busy) return null;
            var emptyGrid = Ui.GridCols(Ui.Auto(), Ui.Star());
            Ui.Put(emptyGrid, Ui.Icon(Ico.Network, 16, Pal.Muted), 0, 0);
            Ui.Put(emptyGrid, Ui.T("No scan yet. Select Find printers to look for printers on your network.", 12.5, Pal.Muted), 1, 0, margin: new Thickness(9, 0, 0, 0));
            return Ui.Box(emptyGrid, Pal.SurfaceSoft, 10, new Thickness(12, 11, 12, 11), Pal.Line);
        }

        var results = new StackPanel();
        _addResultsAnchor = results;
        var newOnes = t.Printers.Where(p => !p.IsInstalled).ToList();
        var installed = t.Printers.Where(p => p.IsInstalled).ToList();
        var summary = scan.Cancelled
            ? $"Scan stopped early. {scan.ScannedCount} of {scan.AddressCount} addresses checked. Results are partial."
            : $"{CountWord(newOnes.Count, "new printer")} found" + (installed.Count > 0 ? $", {installed.Count} already on this PC" : "") + $". Checked {scan.ScannedCount} addresses at {scan.FinishedAt:HH:mm}.";
        results.Children.Add(Ui.T(summary, 13, Pal.BodyDark, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 10)));

        if (newOnes.Count == 0)
        {
            var none = Ui.V(2,
                Ui.T("No new printers were found on this range.", 13, Pal.Ink, FontWeights.SemiBold),
                Ui.T("Check that the printer is turned on and on the same network as this PC. Then try again or use another address range. A printer that does not answer on the network cannot be found.", 12.5, Pal.Muted, wrap: true));
            results.Children.Add(Ui.Box(none, Pal.SurfaceSoft, 10, new Thickness(13, 11, 13, 11), Pal.Line));
        }
        else
        {
            results.Children.Add(Ui.T(newOnes.Count == 1 ? "New printer" : "New printers", 12.5, Pal.BodyDark, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 7)));
            results.Children.Add(BuildNewPrinterList(newOnes, t.SelectedIp));
            var selected = newOnes.FirstOrDefault(p => p.IpAddress.Equals(t.SelectedIp, StringComparison.OrdinalIgnoreCase));
            if (selected != null)
            {
                var detail = BuildAddPrinterDetail(selected);
                detail.Margin = new Thickness(0, 12, 0, 0);
                results.Children.Add(detail);
            }
        }

        if (installed.Count > 0)
        {
            results.Children.Add(Ui.T("Already on this PC", 12.5, Pal.BodyDark, FontWeights.SemiBold, margin: new Thickness(0, 16, 0, 7)));
            results.Children.Add(BuildInstalledPrinterList(installed));
        }
        return results;
    }

    private static string DiscoveredMeta(DiscoveredPrinter d, bool installed)
    {
        var parts = new List<string>();
        if (installed) parts.Add(d.IpAddress);
        if (d.HasModel && !d.Model.Equals(d.Name, StringComparison.OrdinalIgnoreCase)) parts.Add(d.Model);
        if (!installed) parts.Add(d.IpAddress);
        if (!string.IsNullOrWhiteSpace(d.HostName) && !d.HostName.Equals(d.Name, StringComparison.OrdinalIgnoreCase)) parts.Add(d.HostName);
        return string.Join(" · ", parts);
    }

    private FrameworkElement BuildNewPrinterList(List<DiscoveredPrinter> list, string selectedIp)
    {
        var panel = new StackPanel();
        for (var i = 0; i < list.Count; i++)
        {
            var row = BuildNewPrinterRow(list[i], list[i].IpAddress.Equals(selectedIp, StringComparison.OrdinalIgnoreCase));
            if (i < list.Count - 1)
                panel.Children.Add(new Border { BorderBrush = Pal.LineSoft, BorderThickness = new Thickness(0, 0, 0, 1), Child = row });
            else panel.Children.Add(row);
        }
        return new Border { Background = Pal.Surface, BorderBrush = Pal.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = panel };
    }

    private Button BuildNewPrinterRow(DiscoveredPrinter d, bool selected)
    {
        var accent = new Border
        {
            Width = 3, Background = selected ? Pal.Accent : Brushes.Transparent,
            CornerRadius = new CornerRadius(0, 3, 3, 0), Margin = new Thickness(0, 10, 0, 10)
        };
        var meta = DiscoveredMeta(d, installed: false);
        var main = Ui.V(2,
            Ui.T(d.Name, 14, Pal.Ink, FontWeights.SemiBold, wrap: false, trim: true),
            Ui.T(meta, 12, Pal.Muted, wrap: false, trim: true));
        Grid.SetColumn(main, 1);

        var pill = new Border
        {
            Background = Pal.AccentSoft, CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 3, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.T("New", 11.5, Pal.AccentStrong, FontWeights.SemiBold, wrap: false)
        };
        var side = Ui.H(5, pill, Ui.Icon(Ico.ChevronRight, 13, Pal.B("9AA9AE")));
        side.VerticalAlignment = VerticalAlignment.Top;
        side.Margin = new Thickness(0, 12, 12, 11);

        var g = Ui.GridCols(Ui.Px(3), Ui.Star(), Ui.Auto());
        Ui.Put(g, accent, 0, 0);
        Ui.Put(g, main, 1, 0, margin: new Thickness(13, 11, 10, 11));
        Ui.Put(g, side, 2, 0);

        var btn = new Button
        {
            Style = (Style)Application.Current.FindResource("BtnRow"),
            Content = g,
            ToolTip = $"{d.Name}\n{meta}"
        };
        AutomationProperties.SetName(btn, $"{d.Name}, new printer, {d.IpAddress}");
        if (selected) btn.Background = Pal.B("EAF3F4");
        btn.Click += (_, _) => OnSelectDiscoveredPrinter(d.IpAddress);
        return btn;
    }

    private FrameworkElement BuildInstalledPrinterList(List<DiscoveredPrinter> list)
    {
        var panel = new StackPanel();
        for (var i = 0; i < list.Count; i++)
        {
            var d = list[i];
            var main = Ui.V(2,
                Ui.T(string.IsNullOrWhiteSpace(d.InstalledQueueName) ? d.Name : d.InstalledQueueName, 13.5, Pal.B("35484F"), FontWeights.SemiBold, wrap: false, trim: true),
                Ui.T(DiscoveredMeta(d, installed: true), 12, Pal.Muted, wrap: false, trim: true));
            var pill = new Border
            {
                Background = Pal.B("EDF1F2"), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 3, 8, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.T("Installed", 11.5, Pal.B("63747A"), FontWeights.SemiBold, wrap: false)
            };
            var g = Ui.GridCols(Ui.Star(), Ui.Auto());
            Ui.Put(g, main, 0, 0, margin: new Thickness(14, 9, 10, 9));
            Ui.Put(g, pill, 1, 0, margin: new Thickness(0, 0, 13, 0));
            if (i < list.Count - 1)
                panel.Children.Add(new Border { BorderBrush = Pal.LineSoft, BorderThickness = new Thickness(0, 0, 0, 1), Child = g });
            else panel.Children.Add(g);
        }
        return new Border { Background = Pal.Surface, BorderBrush = Pal.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = panel };
    }

    private void OnSelectDiscoveredPrinter(string ip)
    {
        if (_screen != Screen.AddPrinter || _add.Busy) return;
        _add.SelectedIp = ip;
        RenderAll();
    }

    private static DriverCandidate MakeIppCandidate() => new()
    {
        Source = DriverSourceKind.Ipp,
        Brand = "Microsoft",
        DisplayName = "Microsoft IPP Class Driver",
        Version = "",
        ModelName = "Microsoft IPP Class Driver",
        InfName = "",
        InfPath = "",
        IsInbox = true,
        NeedsDownload = false,
        ShortSource = "Built into Windows. No download.",
        FooterSource = "Windows built-in IPP driver",
        Catalog = new Catalog()
    };

    private (DriverCandidate? Catalog, DriverCandidate? Ipp) ResolveInstallOptions(DiscoveredPrinter d)
    {
        DriverCandidate? catalog = null;
        try { catalog = _rt.Catalog.ResolveDevice(d.Brand, d.Model, d.Name); }
        catch (Exception ex) { _rt.Log.Info("Driver match for the new printer failed: " + ex.Message); }
        var ipp = d.IppSupported && !string.IsNullOrWhiteSpace(d.IppUri) ? MakeIppCandidate() : null;
        return (catalog, ipp);
    }

    private FrameworkElement BuildAddPrinterDetail(DiscoveredPrinter d)
    {
        var options = ResolveInstallOptions(d);
        var catalog = options.Catalog;
        var ipp = options.Ipp;

        var rows = new StackPanel { Orientation = Orientation.Vertical };
        void AddRow(string label, UIElement value, bool last = false)
        {
            var rg = Ui.GridCols(Ui.Px(112), Ui.Star());
            var l = Ui.T(label, 12, Pal.Muted, wrap: true);
            l.VerticalAlignment = VerticalAlignment.Top;
            l.Margin = new Thickness(0, 1, 10, 0);
            Ui.Put(rg, l, 0, 0);
            Ui.Put(rg, value, 1, 0);
            rows.Children.Add(new Border { Padding = new Thickness(0, 8, 0, 8), BorderBrush = Pal.LineSoft, BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1), Child = rg });
        }

        var addrInlines = new List<Inline> { Ui.R(d.IpAddress, Pal.Ink, FontWeights.SemiBold, mono: true) };
        if (!string.IsNullOrWhiteSpace(d.HostName)) addrInlines.Add(Ui.R($" · {d.HostName}", Pal.Muted));
        AddRow("Network address", Ui.Rich(13, Pal.Ink, FontWeights.SemiBold, addrInlines.ToArray()));

        if (d.HasModel)
        {
            AddRow("Model", Ui.Rich(13, Pal.Ink, FontWeights.SemiBold,
                Ui.R(d.Model, Pal.Ink, FontWeights.SemiBold),
                Ui.R(d.IppSupported ? " · Read from the printer" : "", Pal.Muted, FontWeights.Normal)));
        }
        else
        {
            AddRow("Model", Ui.T("Not identified. The printer did not report its model.", 13, Pal.Body, wrap: true));
        }

        UIElement driverValue;
        if (catalog != null)
        {
            var extra = new List<string>();
            if (!string.IsNullOrWhiteSpace(catalog.Version)) extra.Add($"Version {catalog.Version}");
            if (!string.IsNullOrWhiteSpace(catalog.SizeLabel)) extra.Add($"{catalog.SizeLabel} download");
            driverValue = Ui.Rich(13, Pal.Ink, FontWeights.SemiBold,
                Ui.R(catalog.DisplayName, Pal.Ink, FontWeights.SemiBold),
                Ui.R(extra.Count > 0 ? " · " + string.Join(" · ", extra) : "", Pal.Muted, FontWeights.Normal));
        }
        else if (ipp != null)
        {
            driverValue = Ui.Rich(13, Pal.Ink, FontWeights.SemiBold,
                Ui.R("Windows IPP driver", Pal.Ink, FontWeights.SemiBold),
                Ui.R(" · Microsoft IPP Class Driver, built into Windows. No download.", Pal.Muted, FontWeights.Normal));
        }
        else
        {
            driverValue = Ui.Rich(13, Pal.Ink, FontWeights.SemiBold,
                Ui.R("No driver listed", Pal.Ink, FontWeights.SemiBold),
                Ui.R(" · Choose a driver folder on the next step.", Pal.Muted, FontWeights.Normal));
        }
        AddRow("Driver", driverValue, last: true);

        var titleRow = Ui.GridCols(Ui.Star(), Ui.Auto());
        var title = Ui.T(d.Name, 21, Pal.Ink, FontWeights.SemiBold, wrap: true, focusable: true);
        if (_focusNext) _focusTarget = title;
        Ui.Put(titleRow, title, 0, 0);
        var pill = new Border
        {
            Background = Pal.AccentSoft, CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 4, 10, 4),
            VerticalAlignment = VerticalAlignment.Top,
            Child = Ui.T("New printer", 12, Pal.AccentStrong, FontWeights.SemiBold, wrap: false)
        };
        Ui.Put(titleRow, pill, 1, 0, margin: new Thickness(12, 5, 0, 0));

        var desc = d.HasModel
            ? $"{d.Model} at {d.IpAddress}. It is not on this PC yet."
            : $"A printer at {d.IpAddress}. It is not on this PC yet.";

        var add = Ui.Btn("Add printer", "BtnPrimary", () => _ = OpenInstallCheckAsync(d), icon: Ico.Add, minHeight: 44, fontSize: 14, padding: new Thickness(20, 0, 20, 0));
        var hint = Ui.T("You can change the driver on the next step. Nothing changes until you select Add printer.", 12, Pal.Muted, wrap: true);
        hint.VerticalAlignment = VerticalAlignment.Center;
        var actionRow = Ui.GridCols(Ui.Auto(), Ui.Star());
        Ui.Put(actionRow, add, 0, 0);
        Ui.Put(actionRow, hint, 1, 0, margin: new Thickness(12, 0, 0, 0));

        var stack = new StackPanel();
        stack.Children.Add(titleRow);
        stack.Children.Add(Ui.T(desc, 13, Pal.Body, wrap: true, margin: new Thickness(0, 8, 0, 0)));
        stack.Children.Add(new Border { BorderBrush = Pal.Line, BorderThickness = new Thickness(0, 1, 0, 1), Margin = new Thickness(0, 14, 0, 0), Child = rows });
        actionRow.Margin = new Thickness(0, 16, 0, 0);
        stack.Children.Add(actionRow);
        return Ui.Card(stack, padding: new Thickness(22, 19, 22, 19));
    }

    // ---------- Add printer actions ----------

    private async Task OpenInstallCheckAsync(DiscoveredPrinter d)
    {
        if (_busy) return;
        _modal = null;
        _drawer = null;
        _moreOpen = false;
        var f = new FlowState { Mode = FlowMode.Install, Device = d, PrinterId = "new:" + d.IpAddress };
        var queue = BuildInstallQueue(d);
        f.InstallQueue = queue;
        f.Folder = "";
        var options = ResolveInstallOptions(d);
        f.InstallCatalog = options.Catalog;
        f.InstallIpp = options.Ipp;
        if (options.Catalog != null) { f.DriverChoice = "catalog"; f.Driver = options.Catalog; }
        else if (options.Ipp != null) { f.DriverChoice = "ipp"; f.Driver = options.Ipp; }
        else { f.DriverChoice = ""; f.Driver = null; }
        await RebuildPlanAsync(f, queue);
        _flow = f;
        _screen = Screen.Check;
        _focusNext = true;
        RenderAll();
    }

    private static PrinterQueue BuildInstallQueue(DiscoveredPrinter d) => new()
    {
        Id = "new:" + d.IpAddress,
        Name = d.Name,
        PortName = $"IP_{d.IpAddress}",
        DriverName = "",
        Connection = ConnectionKind.Network,
        IpAddress = d.IpAddress,
        Brand = d.Brand,
        Model = d.Model,
        ModelEvidence = d.IppSupported ? "IPP" : "network scan",
        Port = new PortDetails
        {
            Name = $"IP_{d.IpAddress}", IpAddress = d.IpAddress, PortNumber = 9100, ProtocolNumber = 1,
            Protocol = "Raw (TCP)", Monitor = "TCP/IP Port", SnmpEnabled = true, SnmpCommunity = "public"
        },
        Driver = new DriverDetails(),
        Config = new PrintConfiguration(),
        Jobs = new List<PrintJobInfo>()
    };

    private Dictionary<string, string> InstalledNetworkQueuesByIp()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _inv.Printers)
        {
            if (p.Removed || p.Connection != ConnectionKind.Network || p.Wsd || !IpAddressValidator.IsValid(p.IpAddress)) continue;
            if (!map.ContainsKey(p.IpAddress!)) map[p.IpAddress!] = p.Name;
        }
        return map;
    }

    // Rebuild the last scan list with the printers that are installed on this PC now.
    private void SyncAddInstalledState()
    {
        var t = _add;
        if (t.LastScan == null) return;
        var map = InstalledNetworkQueuesByIp();
        t.Printers = PrinterDiscovery.FromScan(t.LastScan, map, ip => t.IppByIp.TryGetValue(ip, out var info) ? info : null);
        if (!t.Printers.Any(p => !p.IsInstalled && p.IpAddress.Equals(t.SelectedIp, StringComparison.OrdinalIgnoreCase)))
            t.SelectedIp = t.Printers.FirstOrDefault(p => !p.IsInstalled)?.IpAddress ?? "";
    }

    private async Task StartAddScanAsync()
    {
        var t = _add;
        if (t.Busy) return;
        var rangeText = (t.Range ?? "").Trim();
        if (!IpRange.TryParse(rangeText, out var range, out var error))
        {
            t.Error = true;
            t.Message = error;
            if (_screen == Screen.AddPrinter) RenderAll();
            return;
        }

        var map = InstalledNetworkQueuesByIp();
        var cts = new CancellationTokenSource();
        _addCts = cts;
        t.Busy = true;
        t.Phase = "scan";
        t.Error = false;
        t.Message = "";
        t.Done = 0;
        t.Total = range.Count;
        t.LastScan = null;
        t.Printers = new List<DiscoveredPrinter>();
        t.IppByIp = new Dictionary<string, IppPrinterInfo>(StringComparer.OrdinalIgnoreCase);
        t.SelectedIp = "";
        if (_screen == Screen.AddPrinter) RenderAll();

        var progress = new Progress<ScanProgress>(pr =>
        {
            t.Done = pr.Done;
            t.Total = pr.Total;
            if (_addProgressBlock != null) _addProgressBlock.Text = $"Checked {pr.Done} of {pr.Total} addresses...";
        });

        var ippByIp = new ConcurrentDictionary<string, IppPrinterInfo>(StringComparer.OrdinalIgnoreCase);
        var gotResults = false;
        try
        {
            var scan = await _rt.Tools.ScanAsync(rangeText, map, progress, cts.Token);
            var printerHosts = scan.Hosts.Where(h => h.IsPrinter && h.OpenPorts.Contains(IppProbe.DefaultPort)).ToList();
            if (!scan.Cancelled && printerHosts.Count > 0 && !cts.IsCancellationRequested)
            {
                t.Phase = "details";
                if (_screen == Screen.AddPrinter && ReferenceEquals(_add, t))
                {
                    RenderAll();
                    if (_addProgressBlock != null) _addProgressBlock.Text = "Reading printer names and models...";
                }
                try
                {
                    await Parallel.ForEachAsync(printerHosts, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cts.Token }, async (host, token) =>
                    {
                        try
                        {
                            var info = await _rt.Tools.ProbeIppAsync(host.IpAddress, token).ConfigureAwait(false);
                            if (info.Success) ippByIp[host.IpAddress] = info;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch
                        {
                            // A printer that does not answer IPP keeps its host name and address.
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    scan.Cancelled = true;
                }
            }
            t.IppByIp = new Dictionary<string, IppPrinterInfo>(ippByIp, StringComparer.OrdinalIgnoreCase);
            t.LastScan = scan;
            t.Printers = PrinterDiscovery.FromScan(scan, map, ip => t.IppByIp.TryGetValue(ip, out var info) ? info : null);
            t.SelectedIp = t.Printers.FirstOrDefault(p => !p.IsInstalled)?.IpAddress ?? "";
            t.Message = scan.Cancelled ? "Scan stopped. The results below are partial." : "";
            t.Error = false;
            gotResults = true;
        }
        catch (OperationCanceledException)
        {
            t.Message = "Scan stopped.";
            t.Error = false;
        }
        catch (Exception ex)
        {
            _rt.Log.Error("Printer discovery scan failed.", ex);
            t.Message = "The scan could not run. Check the address range and try again.";
            t.Error = true;
        }
        finally
        {
            if (ReferenceEquals(_addCts, cts)) _addCts = null;
            cts.Dispose();
            t.Busy = false;
            t.Phase = "";
            if (_screen == Screen.AddPrinter && ReferenceEquals(_add, t))
            {
                RenderAll();
                if (gotResults) ScrollAddResultsIntoView();
            }
        }
    }

    private void ScrollAddResultsIntoView()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            try { _addResultsAnchor?.BringIntoView(); } catch { }
        }));
    }
}
