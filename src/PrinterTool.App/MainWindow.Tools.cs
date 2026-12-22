using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PrinterTool.Core;
using PrinterTool.Core.Models;
using PrinterTool.Core.Tools;

namespace PrinterTool.App;

internal sealed class ToolsState
{
    public string WakeMac { get; set; } = "";
    public string WakeAddress { get; set; } = WakeOnLan.DefaultAddress;
    public string WakeMessage { get; set; } = "";
    public bool WakeOk { get; set; }
    public bool WakeBusy { get; set; }
    public string ScanRange { get; set; } = "";
    public bool ScanBusy { get; set; }
    public int ScanDone { get; set; }
    public int ScanTotal { get; set; }
    public string ScanMessage { get; set; } = "";
    public bool ScanError { get; set; }
    public NetworkScanResult? LastScan { get; set; }
    public string ExportMessage { get; set; } = "";
    public bool ExportOk { get; set; }
}

public partial class MainWindow
{
    private ToolsState _tools = new();
    private CancellationTokenSource? _scanCts;
    private TextBlock? _scanProgressBlock;
    private ScrollViewer? _toolsScroll;
    private double _toolsScrollOffset;
    private FrameworkElement? _scanResultsAnchor;

    // ---------- Tools page ----------

    private void OpenTools()
    {
        if (_screen != Screen.Main || _busy) return;
        if (string.IsNullOrWhiteSpace(_tools.ScanRange)) _tools.ScanRange = _rt.Tools.SuggestedRange();
        _moreOpen = false;
        _drawer = null;
        _toolsScrollOffset = 0;
        _screen = Screen.Tools;
        _focusNext = false;
        RenderAll();
    }

    private Task LeaveToolsAsync()
    {
        CancelScan();
        return GoMainAsync(false);
    }

    private void CancelScan()
    {
        try { _scanCts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private FrameworkElement BuildTools()
    {
        var inner = new StackPanel { MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 6) };

        var back = Ui.Btn("Printers", "BtnBack", () => _ = LeaveToolsAsync(), icon: Ico.Back);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        inner.Children.Add(back);

        inner.Children.Add(Ui.T("Tools", 27, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 7, 0, 4)));
        inner.Children.Add(Ui.T("Wake a printer or find devices on your local network.", 13, Pal.Muted, margin: new Thickness(0, 0, 0, 16)));

        inner.Children.Add(BuildWakeCard());
        var scan = BuildScanCard();
        scan.Margin = new Thickness(0, 16, 0, 0);
        inner.Children.Add(scan);

        var scroll = Ui.Scroll(inner, padding: new Thickness(24, 14, 24, 22));
        _toolsScroll = scroll;
        return scroll;
    }

    private static Border ToolCard(FrameworkElement child) =>
        Ui.Card(child, Pal.Surface, Pal.Line, new Thickness(20, 18, 20, 20), 14);

    private static FrameworkElement ToolCardHeader(string glyph, string title, string subtitle)
    {
        var badge = new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Background = Pal.AccentSoft,
            VerticalAlignment = VerticalAlignment.Top,
            Child = Ui.Icon(glyph, 18, Pal.Accent)
        };
        var g = Ui.GridCols(Ui.Auto(), Ui.Star());
        Ui.Put(g, badge, 0, 0);
        Ui.Put(g, Ui.V(2, Ui.T(title, 15.5, Pal.Ink, FontWeights.SemiBold), Ui.T(subtitle, 12.5, Pal.Muted)), 1, 0, margin: new Thickness(12, 0, 0, 0));
        return g;
    }

    private static Border ResultBox(bool ok, string message, string? hint = null)
    {
        var fg = ok ? Pal.GreenInk : Pal.RedInk;
        var bg = ok ? Pal.GreenSoft : Pal.RedSoft;
        var border = ok ? Pal.B("CFE5D7") : Pal.RedLine;
        var grid = Ui.GridCols(Ui.Auto(), Ui.Star());
        var icon = Ui.Icon(ok ? Ico.Check : Ico.Warning, 15, fg);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 2, 0, 0);
        Ui.Put(grid, icon, 0, 0);
        Ui.Put(grid, Ui.T(message, 12.5, fg), 1, 0, margin: new Thickness(8, 0, 0, 0));
        if (!string.IsNullOrWhiteSpace(hint))
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var hintBlock = Ui.T(hint, 11.5, fg);
            hintBlock.Opacity = 0.85;
            Ui.Put(grid, hintBlock, 1, 1, margin: new Thickness(8, 3, 0, 0));
        }
        return Ui.Box(grid, bg, 10, new Thickness(11, 9, 11, 9), border);
    }

    private static TextBox ToolInput(string name, string value, Action<string> onChanged, bool enabled = true, bool monospace = false)
    {
        var box = new TextBox
        {
            Style = (Style)Application.Current.FindResource("Input"),
            Text = value ?? "",
            IsEnabled = enabled
        };
        if (monospace) box.FontFamily = Ui.Mono;
        AutomationProperties.SetName(box, name);
        box.TextChanged += (_, _) => onChanged(box.Text ?? "");
        return box;
    }

    private FrameworkElement BuildWakeCard()
    {
        var t = _tools;
        var stack = new StackPanel();
        stack.Children.Add(ToolCardHeader(Ico.Power, "Wake on LAN", "Send a wake packet to a printer that supports Wake on LAN."));

        var printers = OrderedPrinters()
            .Where(p => p.Connection == ConnectionKind.Network && !p.Wsd && !p.Removed && IpAddressValidator.IsValid(p.IpAddress))
            .ToList();
        if (printers.Count > 0)
        {
            stack.Children.Add(Ui.T("Use a printer on this PC", 12.5, Pal.BodyDark, FontWeights.SemiBold, wrap: false, margin: new Thickness(0, 14, 0, 6)));
            var chips = new List<UIElement>();
            foreach (var p in printers)
            {
                var printer = p;
                var chip = Ui.Btn($"{printer.Name} · {printer.IpAddress}", "BtnOption", () => _ = PickWakePrinterAsync(printer),
                    enabled: !t.WakeBusy, icon: Ico.Printer, fontSize: 12, padding: new Thickness(10, 6, 10, 6), minHeight: 32);
                AutomationProperties.SetName(chip, $"Use {printer.Name} at {printer.IpAddress}");
                chips.Add(chip);
            }
            stack.Children.Add(Ui.Wrap(4, chips.ToArray()));
        }

        var fields = Ui.GridCols(Ui.Star(), Ui.Px(14), Ui.Star());
        var macBox = ToolInput("MAC address", t.WakeMac, v => t.WakeMac = v, enabled: !t.WakeBusy, monospace: true);
        var macCol = Ui.V(5,
            Ui.T("MAC address", 12.5, Pal.BodyDark, FontWeights.SemiBold, wrap: false),
            macBox,
            Ui.T("12 hex digits. Example: AA:BB:CC:DD:EE:FF.", 11.5, Pal.Muted));
        var addressBox = ToolInput("Send to address", t.WakeAddress, v => t.WakeAddress = v, enabled: !t.WakeBusy, monospace: true);
        var addressCol = Ui.V(5,
            Ui.T("Send to address", 12.5, Pal.BodyDark, FontWeights.SemiBold, wrap: false),
            addressBox,
            Ui.T("Use 255.255.255.255 for a device on your local network.", 11.5, Pal.Muted));
        Ui.Put(fields, macCol, 0, 0);
        Ui.Put(fields, addressCol, 2, 0);
        fields.Margin = new Thickness(0, 12, 0, 0);
        stack.Children.Add(fields);

        var actionRow = Ui.GridCols(Ui.Auto(), Ui.Star());
        var send = Ui.Btn("Send wake packet", "BtnPrimary", () => _ = SendWakeAsync(), enabled: !t.WakeBusy, icon: Ico.Power);
        Ui.Put(actionRow, send, 0, 0);
        var hint = Ui.T("Wake on LAN must also be turned on in the printer. A printer can take up to a minute to answer.", 12, Pal.Muted);
        Ui.Put(actionRow, hint, 1, 0, margin: new Thickness(12, 0, 0, 0));
        actionRow.Margin = new Thickness(0, 14, 0, 0);
        stack.Children.Add(actionRow);

        if (!string.IsNullOrWhiteSpace(t.WakeMessage))
        {
            var box = ResultBox(t.WakeOk, t.WakeMessage, t.WakeOk ? "A printer may take up to a minute to answer after it wakes." : null);
            box.Margin = new Thickness(0, 12, 0, 0);
            stack.Children.Add(box);
        }
        return ToolCard(stack);
    }

    private FrameworkElement BuildScanCard()
    {
        var t = _tools;
        var stack = new StackPanel();
        stack.Children.Add(ToolCardHeader(Ico.Network, "Network scanner", "Find devices and printers on your local network. Export the list to a PDF file."));

        stack.Children.Add(Ui.T("Address range", 12.5, Pal.BodyDark, FontWeights.SemiBold, wrap: false, margin: new Thickness(0, 14, 0, 5)));
        var row = Ui.GridCols(Ui.Star(), Ui.Auto());
        var rangeBox = ToolInput("Address range", t.ScanRange, v => t.ScanRange = v, enabled: !t.ScanBusy);
        Ui.Put(row, rangeBox, 0, 0);
        var scanButton = t.ScanBusy
            ? Ui.Btn("Stop", "BtnSecondary", CancelScan, icon: Ico.Close)
            : Ui.Btn("Scan", "BtnPrimary", () => _ = StartScanAsync(), icon: Ico.Search);
        scanButton.Margin = new Thickness(8, 0, 0, 0);
        Ui.Put(row, scanButton, 1, 0);
        stack.Children.Add(row);
        stack.Children.Add(Ui.T("Use a range like 192.168.1.1-254 or 192.168.1.0/24. PrinterTool checks up to 1024 addresses.", 11.5, Pal.Muted, margin: new Thickness(0, 5, 0, 0)));

        if (t.ScanBusy)
        {
            _scanProgressBlock = Ui.T(t.ScanTotal > 0 ? $"Scanned {t.ScanDone} of {t.ScanTotal} addresses..." : "Starting scan...", 12.5, Pal.AccentStrong, FontWeights.SemiBold, wrap: false);
            var spin = Ui.Spinner(15);
            spin.Margin = new Thickness(0, 0, 8, 0);
            spin.VerticalAlignment = VerticalAlignment.Center;
            var progressRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            progressRow.Children.Add(spin);
            progressRow.Children.Add(_scanProgressBlock);
            stack.Children.Add(progressRow);
        }

        if (!string.IsNullOrWhiteSpace(t.ScanMessage))
        {
            var box = t.ScanError
                ? ResultBox(false, t.ScanMessage)
                : Ui.Box(Ui.T(t.ScanMessage, 12.5, Pal.BodyDark), Pal.SurfaceSoft, 10, new Thickness(11, 9, 11, 9), Pal.Line);
            box.Margin = new Thickness(0, 12, 0, 0);
            stack.Children.Add(box);
        }

        var scan = t.LastScan;
        if (scan != null)
        {
            var results = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
            _scanResultsAnchor = results;
            var summary = scan.Cancelled
                ? $"Scan stopped early. {scan.ScannedCount} of {scan.AddressCount} addresses checked. {scan.Hosts.Count} devices found, {scan.PrinterCount} printers. Results are partial."
                : $"{scan.Hosts.Count} devices found, {scan.PrinterCount} printers. Scanned {scan.ScannedCount} addresses at {scan.FinishedAt:HH:mm}.";
            results.Children.Add(Ui.T(summary, 12.5, Pal.BodyDark, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 8)));

            if (scan.Hosts.Count == 0)
            {
                results.Children.Add(Ui.Box(Ui.T("No devices answered on this range. Check that the devices are on and on the same network.", 12.5, Pal.Muted), Pal.SurfaceSoft, 10, new Thickness(12, 10, 12, 10), Pal.Line));
            }
            else
            {
                results.Children.Add(BuildScanResultsTable(scan));
            }

            var exportRow = Ui.GridCols(Ui.Auto(), Ui.Star());
            var export = Ui.Btn("Export PDF", "BtnSecondary", ExportScanPdf, enabled: scan.Hosts.Count > 0, icon: Ico.Save);
            Ui.Put(exportRow, export, 0, 0);
            var exportText = string.IsNullOrWhiteSpace(t.ExportMessage)
                ? (scan.Hosts.Count > 0 ? "Save the device list as a PDF report." : "")
                : t.ExportMessage;
            var exportColor = t.ExportOk ? Pal.GreenInk : (string.IsNullOrWhiteSpace(t.ExportMessage) ? Pal.Muted : Pal.RedInk);
            var exportLabel = Ui.T(exportText, 12, exportColor);
            exportLabel.VerticalAlignment = VerticalAlignment.Center;
            Ui.Put(exportRow, exportLabel, 1, 0, margin: new Thickness(12, 0, 0, 0));
            exportRow.Margin = new Thickness(0, 12, 0, 0);
            results.Children.Add(exportRow);
            stack.Children.Add(results);
        }
        else if (!t.ScanBusy)
        {
            var emptyGrid = Ui.GridCols(Ui.Auto(), Ui.Star());
            Ui.Put(emptyGrid, Ui.Icon(Ico.Network, 16, Pal.Muted), 0, 0);
            Ui.Put(emptyGrid, Ui.T("No scan yet. Select Scan to find devices on your network.", 12.5, Pal.Muted), 1, 0, margin: new Thickness(9, 0, 0, 0));
            var empty = Ui.Box(emptyGrid, Pal.SurfaceSoft, 10, new Thickness(12, 11, 12, 11), Pal.Line);
            empty.Margin = new Thickness(0, 14, 0, 0);
            stack.Children.Add(empty);
        }
        return ToolCard(stack);
    }

    private static FrameworkElement BuildScanResultsTable(NetworkScanResult scan)
    {
        var table = new StackPanel();
        var header = Ui.GridCols(Ui.Px(118), Ui.Star(), Ui.Px(74), Ui.Px(150));
        Ui.Put(header, Ui.T("IP ADDRESS", 10.5, Pal.Muted, FontWeights.SemiBold, wrap: false), 0, 0);
        Ui.Put(header, Ui.T("NAME / PRINTER QUEUE", 10.5, Pal.Muted, FontWeights.SemiBold, wrap: false), 1, 0);
        Ui.Put(header, Ui.T("STATE", 10.5, Pal.Muted, FontWeights.SemiBold, wrap: false), 2, 0);
        Ui.Put(header, Ui.T("OPEN PORTS", 10.5, Pal.Muted, FontWeights.SemiBold, wrap: false), 3, 0);
        header.Margin = new Thickness(12, 0, 12, 6);
        table.Children.Add(header);

        foreach (var h in scan.Hosts)
        {
            var row = Ui.GridCols(Ui.Px(118), Ui.Star(), Ui.Px(74), Ui.Px(150));
            Ui.Put(row, Ui.T(h.IpAddress, 12.5, Pal.Ink, FontWeights.SemiBold, wrap: false, mono: true), 0, 0);
            var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            nameStack.Children.Add(Ui.T(string.IsNullOrWhiteSpace(h.HostName) ? "Unknown device" : h.HostName, 12.5, Pal.Ink));
            if (!string.IsNullOrWhiteSpace(h.QueueName))
                nameStack.Children.Add(Ui.T($"Queue: {h.QueueName}", 11.5, Pal.AccentStrong, FontWeights.SemiBold, margin: new Thickness(0, 1, 0, 0)));
            Ui.Put(row, nameStack, 1, 0, margin: new Thickness(0, 0, 8, 0));

            var statePill = new Border
            {
                Background = h.IsPrinter ? Pal.GreenSoft : Pal.B("EEF2F3"),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 3, 8, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.T(h.IsPrinter ? "Printer" : "Online", 11.5, h.IsPrinter ? Pal.GreenInk : Pal.SlateInk, FontWeights.SemiBold, wrap: false)
            };
            Ui.Put(row, statePill, 2, 0);
            Ui.Put(row, Ui.T(h.OpenPorts.Count > 0 ? string.Join(", ", h.OpenPorts) : "-", 12, Pal.Body), 3, 0);

            table.Children.Add(new Border
            {
                BorderBrush = Pal.LineSoft,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(12, 8, 12, 8),
                Child = row
            });
        }

        return new Border
        {
            Background = Pal.Surface,
            BorderBrush = Pal.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(0, 8, 0, 2),
            Child = table
        };
    }

    // ---------- Tools actions ----------

    private void FailWake(ToolsState t, string message)
    {
        t.WakeOk = false;
        t.WakeMessage = message;
        if (_screen == Screen.Tools && ReferenceEquals(_tools, t)) RenderAll();
    }

    private async Task PickWakePrinterAsync(PrinterQueue printer)
    {
        var t = _tools;
        if (t.WakeBusy) return;
        var ip = (printer.IpAddress ?? "").Trim();
        if (!IpAddressValidator.IsValid(ip))
        {
            FailWake(t, $"{printer.Name} has no IPv4 address to look up.");
            return;
        }
        t.WakeBusy = true;
        t.WakeMessage = "";
        if (ReferenceEquals(_tools, t)) RenderAll();
        string? mac = null;
        try { mac = await _rt.Tools.ResolveMacAsync(ip); }
        catch (Exception ex) { _rt.Log.Error("MAC address lookup failed.", ex); }
        t.WakeBusy = false;
        if (!string.IsNullOrWhiteSpace(mac))
        {
            t.WakeMac = mac;
            t.WakeOk = true;
            t.WakeMessage = $"MAC address for {printer.Name} filled in from Windows. Select Send wake packet.";
        }
        else
        {
            t.WakeOk = false;
            t.WakeMessage = $"Windows did not have the MAC address for {printer.Name}. Type the MAC address from the printer label.";
        }
        if (_screen == Screen.Tools && ReferenceEquals(_tools, t)) RenderAll();
    }

    private async Task SendWakeAsync()
    {
        var t = _tools;
        if (t.WakeBusy) return;
        var mac = (t.WakeMac ?? "").Trim();
        var address = string.IsNullOrWhiteSpace(t.WakeAddress) ? WakeOnLan.DefaultAddress : t.WakeAddress.Trim();
        if (!WakeOnLan.TryParseMac(mac, out _))
        {
            FailWake(t, WakeOnLan.MacFormatHint);
            return;
        }
        if (!WakeOnLan.TryValidateAddress(address, out var target, out var addressError))
        {
            FailWake(t, addressError);
            return;
        }
        t.WakeBusy = true;
        t.WakeMessage = "";
        RenderAll();
        try
        {
            var result = await _rt.Tools.WakeAsync(mac, target);
            t.WakeOk = result.Success;
            t.WakeMessage = string.IsNullOrWhiteSpace(result.Message)
                ? (result.Success ? "Wake packet sent." : "The wake packet could not be sent. Check the MAC address and the send address.")
                : result.Message;
        }
        catch (Exception ex)
        {
            _rt.Log.Error("Wake on LAN failed.", ex);
            t.WakeOk = false;
            t.WakeMessage = "The wake packet could not be sent. Check the MAC address and the send address.";
        }
        finally
        {
            t.WakeBusy = false;
            if (_screen == Screen.Tools && ReferenceEquals(_tools, t)) RenderAll();
        }
    }

    private async Task StartScanAsync()
    {
        var t = _tools;
        if (t.ScanBusy) return;
        var rangeText = (t.ScanRange ?? "").Trim();
        if (!IpRange.TryParse(rangeText, out var range, out var error))
        {
            t.ScanError = true;
            t.ScanMessage = error;
            RenderAll();
            return;
        }

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _inv.Printers)
        {
            if (p.Removed || p.Connection != ConnectionKind.Network || p.Wsd || !IpAddressValidator.IsValid(p.IpAddress)) continue;
            if (!map.ContainsKey(p.IpAddress!)) map[p.IpAddress!] = p.Name;
        }

        var cts = new CancellationTokenSource();
        _scanCts = cts;
        t.ScanBusy = true;
        t.ScanError = false;
        t.ScanMessage = "";
        t.ScanDone = 0;
        t.ScanTotal = range.Count;
        t.LastScan = null;
        t.ExportMessage = "";
        t.ExportOk = false;
        RenderAll();

        var progress = new Progress<ScanProgress>(pr =>
        {
            t.ScanDone = pr.Done;
            t.ScanTotal = pr.Total;
            if (_scanProgressBlock != null) _scanProgressBlock.Text = $"Scanned {pr.Done} of {pr.Total} addresses...";
        });

        var gotResults = false;
        try
        {
            var result = await _rt.Tools.ScanAsync(rangeText, map, progress, cts.Token);
            t.LastScan = result;
            gotResults = true;
            t.ScanMessage = result.Cancelled ? "Scan stopped. The results below are partial." : "";
            t.ScanError = false;
        }
        catch (OperationCanceledException)
        {
            t.ScanMessage = "Scan stopped.";
            t.ScanError = false;
        }
        catch (Exception ex)
        {
            _rt.Log.Error("Network scan failed.", ex);
            t.ScanMessage = "The scan could not run. Check the address range and try again.";
            t.ScanError = true;
        }
        finally
        {
            if (ReferenceEquals(_scanCts, cts)) _scanCts = null;
            cts.Dispose();
            t.ScanBusy = false;
            if (_screen == Screen.Tools && ReferenceEquals(_tools, t))
            {
                RenderAll();
                if (gotResults) ScrollScanResultsIntoView();
            }
        }
    }

    private void ScrollScanResultsIntoView()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            try { _scanResultsAnchor?.BringIntoView(); } catch { }
        }));
    }

    private void ExportScanPdf()
    {
        var t = _tools;
        var scan = t.LastScan;
        if (scan == null || scan.Hosts.Count == 0) return;
        var dlg = new SaveFileDialog
        {
            Title = "Export scan results",
            Filter = "PDF file (*.pdf)|*.pdf",
            FileName = $"PrinterTool-network-scan-{DateTime.Now:yyyyMMdd-HHmm}.pdf",
            AddExtension = true,
            DefaultExt = ".pdf"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllBytes(dlg.FileName, ScanPdfReport.Build(scan));
            t.ExportOk = true;
            t.ExportMessage = $"PDF saved to {dlg.FileName}";
        }
        catch (Exception ex)
        {
            _rt.Log.Error("Could not export the scan PDF.", ex);
            t.ExportOk = false;
            t.ExportMessage = "The PDF file could not be saved. Check the folder and try again.";
        }
        if (_screen == Screen.Tools && ReferenceEquals(_tools, t)) RenderAll();
    }
}
