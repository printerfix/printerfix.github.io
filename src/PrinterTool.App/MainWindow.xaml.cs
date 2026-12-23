using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PrinterTool.App.Demo;
using PrinterTool.App.Services;
using PrinterTool.Core;
using PrinterTool.Core.Models;

namespace PrinterTool.App;

internal enum Screen { Main, Check, Progress, Done, Help, Tools, AddPrinter }

internal sealed class StepRuntime
{
    public string Status { get; set; } = "pending";
    public string Technical { get; set; } = "";
    public string Message { get; set; } = "";
    public string Duration { get; set; } = "";
    public DateTime UtcStarted { get; set; }
}

internal sealed class FlowState
{
    public string PrinterId { get; set; } = "";
    public FlowMode Mode { get; set; }
    public SnapshotRecord? BaseSnapshot { get; set; }
    public DriverCandidate? Driver { get; set; }
    public string? DriverChoice { get; set; } // null, "saved", "manual"
    public bool ShowDriverHelp { get; set; }
    public string WsdInput { get; set; } = "";
    public string WsdCheckedIp { get; set; } = "";
    public string WsdState { get; set; } = "idle";
    public string WsdError { get; set; } = "";
    public string WsdEvidence { get; set; } = "";
    public bool OverrideOffline { get; set; }
    public bool WuNote { get; set; }
    public bool DetailsOpen { get; set; }
    public bool SupportOpen { get; set; }
    public string TestState { get; set; } = "idle";
    public string TestIssue { get; set; } = "";
    public string TestError { get; set; } = "";
    public FixPlan? Plan { get; set; }
    public FixPlan? FailedPlan { get; set; }
    public string Folder { get; set; } = "";
    public DriverBackupCheck? BackupCheck { get; set; }
    public bool BackupUnavailable { get; set; }
    public Dictionary<int, StepRuntime> Steps { get; } = new();
    public int CurrentStep { get; set; }
    private volatile bool _cancelRequested;
    public bool CancelRequested { get => _cancelRequested; set => _cancelRequested = value; }
    public bool CancelAllowed { get; set; }
    public string ActiveMessage { get; set; } = "";
    public int FailedAt { get; set; } = -1;
    public FixRunResult? LastResult { get; set; }
    public bool AllowSpoolerQuarantine { get; set; }
    public bool ReplaceExistingQueue { get; set; }
    public PrinterQueue? DonePrinter { get; set; }
    public string DoneTitleName { get; set; } = "";
    // FlowMode.Install only: the printer found on the network, the queue that will be added, and the driver options.
    public DiscoveredPrinter? Device { get; set; }
    public PrinterQueue? InstallQueue { get; set; }
    public DriverCandidate? InstallCatalog { get; set; }
    public DriverCandidate? InstallIpp { get; set; }
}

internal sealed class DrawerState
{
    public PrinterQueue Printer { get; set; } = new();
    public bool LogOpen { get; set; }
    public bool LoadingLog { get; set; }
    public string LogText { get; set; } = "";
    public string CatalogMessage { get; set; } = "";
}

internal sealed class FolderOption
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string InfPath { get; set; } = "";
    public string FolderPath { get; set; } = "";
}

internal sealed class ModalState
{
    public string Type { get; set; } = "";
    public bool Demo { get; set; }
    public bool NeedsPick { get; set; }
    public string Choice { get; set; } = "";
    public string Error { get; set; } = "";
    public string FolderPath { get; set; } = "";
    public List<FolderOption> Options { get; set; } = new();
    public string PrinterId { get; set; } = "";
    public bool Checked { get; set; }
    public SnapshotRecord? Snapshot { get; set; }
    public string RetryMode { get; set; } = "";
    public string Title { get; set; } = "";
    public string Copy { get; set; } = "";
    public string ConfirmLabel { get; set; } = "";
}

public partial class MainWindow : Window
{
    private AppRuntime _rt;
    private InventoryResult _inv = new();
    private string _selectedId = "";
    private string _search = "";
    private bool _loading = true;
    private bool _refreshing;
    private bool _busy;
    private bool _testBusy;
    private bool _failNextDemo;
    private bool _focusNext;
    private bool _focusWsd;
    private bool _wasNarrow;
    private bool _online = true;
    private string _loadError = "";
    private Screen _screen = Screen.Main;
    private FlowState? _flow;
    private bool _moreOpen;
    private DrawerState? _drawer;
    private string? _toast;
    private FrameworkElement? _toastElement;
    private ModalState? _modal;
    private FrameworkElement? _focusTarget;
    private TextBox? _listSearchBox;
    private StackPanel? _listRowsPanel;
    private TextBlock? _listCountBlock;
    private readonly DispatcherTimer _toastTimer;
    private DateTime _lastProgressRenderUtc = DateTime.MinValue;

    private static readonly string[] DemoOrder =
    {
        "Office Canon iR-ADV", "Back Office Kyocera TASKalfa", "Upstairs Canon imageRUNNER", "Repair Room Xerox VersaLink",
        "Reception Brother HL-L2370DW", "Accounts HP LaserJet", "Store Room HP LaserJet", "Front Desk HP LaserJet", "Print Room HP Color LaserJet", "Studio Kyocera ECOSYS"
    };

    public MainWindow(AppRuntime runtime)
    {
        InitializeComponent();
        _rt = runtime;
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(4800) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            _toast = null;
            RenderToast();
        };
        ApplySavedPlacement();
        _online = SafeIsOnline();
        Loaded += MainWindow_Loaded;
        SizeChanged += MainWindow_SizeChanged;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        RootHost.PreviewMouseDown += RootHost_PreviewMouseDown;
        Deactivated += (_, _) => { if (_moreOpen && _modal == null) { _moreOpen = false; RenderAll(); } };
        Closing += MainWindow_Closing;
        RenderAll();
    }

    private bool IsNarrow => ActualWidth > 0 && ActualWidth < 1000;

    private bool SafeIsOnline()
    {
        try { return _rt.Probe.IsInternetAvailable(); }
        catch { return true; }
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

    // Window placement: remember size and position, never remember the selected printer.
    private sealed class Placement
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
    }

    private static string UiStateFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrinterTool", "ui.json");

    private void ApplySavedPlacement()
    {
        try
        {
            if (!File.Exists(UiStateFile)) return;
            var p = JsonSerializer.Deserialize<Placement>(File.ReadAllText(UiStateFile));
            if (p == null) return;
            var w = Math.Max(MinWidth, p.Width);
            var h = Math.Max(MinHeight, p.Height);
            Width = w;
            Height = h;
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (p.Left >= vs.Left - 40 && p.Top >= vs.Top - 40 && p.Left < vs.Right - 120 && p.Top < vs.Bottom - 120)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = p.Left;
                Top = p.Top;
            }
        }
        catch { /* A missing or invalid placement file falls back to the default size. */ }
    }

    private void SavePlacement()
    {
        try
        {
            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            var p = new Placement { Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height };
            Directory.CreateDirectory(Path.GetDirectoryName(UiStateFile)!);
            File.WriteAllText(UiStateFile, JsonSerializer.Serialize(p));
        }
        catch { }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _wasNarrow = IsNarrow;
        await LoadInventoryCoreAsync();
        if (string.IsNullOrEmpty(_selectedId)) _selectedId = ChooseDefaultSelection();
        RenderAll();
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = IsNarrow;
        if (narrow != _wasNarrow)
        {
            _wasNarrow = narrow;
            RenderAll();
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_busy && _screen == Screen.Progress)
        {
            e.Cancel = true;
            ShowToast("Wait for the current step to finish before closing PrinterTool.");
            return;
        }
        SavePlacement();
        CloseMorePopup();
        try { if (_rt.IsDemo) _rt.Demo?.Cleanup(); } catch { }
    }

    private static bool IsDescendant(DependencyObject? node, DependencyObject ancestor)
    {
        while (node != null)
        {
            if (ReferenceEquals(node, ancestor)) return true;
            try { node = VisualTreeHelper.GetParent(node); }
            catch { node = LogicalTreeHelper.GetParent(node); }
        }
        return false;
    }

    private void RootHost_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_moreOpen && e.OriginalSource is DependencyObject d && (_moreButton == null || !IsDescendant(d, _moreButton)))
        {
            _moreOpen = false;
            e.Handled = true;
            RenderAll();
        }
    }

    private async void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5)
        {
            e.Handled = true;
            if (_screen == Screen.Main && !_busy) await RefreshFromButtonAsync();
            return;
        }
        if (e.Key != Key.Escape) return;
        if (_modal != null)
        {
            CloseModal();
            e.Handled = true;
            return;
        }
        if (_drawer != null)
        {
            _drawer = null;
            e.Handled = true;
            RenderAll();
            return;
        }
        if (_moreOpen)
        {
            _moreOpen = false;
            e.Handled = true;
            RenderAll();
            return;
        }
        if (_screen == Screen.Check && !_busy)
        {
            e.Handled = true;
            var home = _flow?.Mode == FlowMode.Install ? Screen.AddPrinter : Screen.Main;
            _flow = null;
            _screen = home;
            _focusNext = true;
            RenderAll();
            return;
        }
        if (_screen == Screen.Tools || _screen == Screen.AddPrinter)
        {
            e.Handled = true;
            CancelScan();
            CancelAddScan();
            _screen = Screen.Main;
            _focusNext = true;
            RenderAll();
        }
    }

    private async Task LoadInventoryCoreAsync()
    {
        try
        {
            var inv = await _rt.Inventory.GetInventoryAsync();
            _inv = inv;
            _loadError = inv.LoadError ?? "";
            _loading = false;
            _online = SafeIsOnline();
            if (_screen == Screen.Main)
            {
                if (string.IsNullOrEmpty(_selectedId) || !_inv.Printers.Any(p => p.Id == _selectedId))
                    _selectedId = ChooseDefaultSelection();
            }
        }
        catch (Exception ex)
        {
            _rt.Log.Error("Inventory refresh failed in the window.", ex);
            _loadError = "PrinterTool could not read the printer list. Check Windows printing, then select Refresh.";
            _loading = false;
        }
    }

    private string ChooseDefaultSelection()
    {
        if (_inv.Printers.Count == 0) return "";
        if (_rt.IsDemo)
        {
            var office = _inv.Printers.FirstOrDefault(p => p.Name == "Office Canon iR-ADV");
            if (office != null) return office.Id;
        }
        return _inv.Printers[0].Id;
    }

    private List<PrinterQueue> OrderedPrinters()
    {
        if (!_rt.IsDemo) return _inv.Printers.ToList();
        return _inv.Printers
            .OrderBy(p => StatusGroup(p.Status))
            .ThenBy(p => { var i = Array.IndexOf(DemoOrder, p.Name); return i < 0 ? 999 : i; })
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private PrinterQueue? FindPrinter(string? id) =>
        string.IsNullOrEmpty(id) ? null : _inv.Printers.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private PrinterQueue? CurrentSelectedPrinter()
    {
        if (_screen == Screen.Done && _flow?.DonePrinter != null) return _flow.DonePrinter;
        return FindPrinter(_selectedId) ?? OrderedPrinters().FirstOrDefault();
    }

    private void ShowToast(string message)
    {
        _toast = message;
        _toastTimer.Stop();
        _toastTimer.Start();
        RenderToast();
    }

    private async Task RefreshFromButtonAsync()
    {
        if (_refreshing || _busy) return;
        _refreshing = true;
        RenderAll();
        await LoadInventoryCoreAsync();
        _refreshing = false;
        if (_screen == Screen.AddPrinter) SyncAddInstalledState();
        RenderAll();
        if (_screen == Screen.Main) ShowToast("Printer list is up to date.");
    }

    private async Task GoMainAsync(bool refresh = true)
    {
        CancelScan();
        CancelAddScan();
        _modal = null;
        _drawer = null;
        _moreOpen = false;
        _flow = null;
        _screen = Screen.Main;
        _focusNext = true;
        if (refresh)
        {
            await LoadInventoryCoreAsync();
            if (string.IsNullOrEmpty(_selectedId) || !_inv.Printers.Any(p => p.Id == _selectedId))
                _selectedId = ChooseDefaultSelection();
        }
        RenderAll();
    }

    private async Task ResetDemoAsync()
    {
        if (!_rt.IsDemo || _busy || _refreshing) return;
        try { if (_toastTimer.IsEnabled) _toastTimer.Stop(); } catch { }
        _failNextDemo = false;
        CancelScan();
        CancelAddScan();
        _tools = new ToolsState();
        _scanProgressBlock = null;
        _add = new AddPrinterState();
        _addCts = null;
        _addProgressBlock = null;
        _addScroll = null;
        _addScrollOffset = 0;
        _addResultsAnchor = null;
        _flow = null;
        _screen = Screen.Main;
        _moreOpen = false;
        _drawer = null;
        _modal = null;
        _toast = null;
        try { _rt.Demo?.Cleanup(); } catch { }
        _rt = AppRuntime.CreateDemo();
        await LoadInventoryCoreAsync();
        _selectedId = _inv.Printers.FirstOrDefault(p => p.Name == "Office Canon iR-ADV")?.Id ?? ChooseDefaultSelection();
        _loading = false;
        RenderAll();
        ShowToast("Mockup reset to its starting state.");
    }

    private void CloseModal()
    {
        _modal = null;
        RenderAll();
    }

    private async Task ToggleDrawerLogAsync()
    {
        if (_drawer == null) return;
        _drawer.LogOpen = !_drawer.LogOpen;
        if (!_drawer.LogOpen)
        {
            RenderAll();
            return;
        }
        _drawer.LoadingLog = true;
        _drawer.LogText = "";
        RenderAll();
        var snap = _drawer.Printer.LatestSnapshot;
        var text = "";
        if (snap != null)
        {
            try { text = await _rt.Snapshots.ReadLogAsync(snap); } catch { }
            if (string.IsNullOrWhiteSpace(text)) text = BuildFallbackSnapshotLog(snap);
        }
        if (_drawer != null && _drawer.LogOpen)
        {
            _drawer.LoadingLog = false;
            _drawer.LogText = text;
            RenderAll();
        }
    }

    private static string BuildFallbackSnapshotLog(SnapshotRecord snap)
    {
        var lines = new List<string>();
        lines.Add($"[{snap.CapturedAt.ToLocalTime():HH:mm:ss}] Snapshot {snap.Mode}: {snap.Folder}");
        if (snap.Journal != null)
        {
            foreach (var e in snap.Journal.Entries)
            {
                var time = e.StartedAt.ToLocalTime().ToString("HH:mm:ss");
                lines.Add($"[{time}] {e.StepId} · {e.Operation} → {(string.IsNullOrWhiteSpace(e.Result) ? e.Status : e.Result)}");
            }
            if (!string.IsNullOrWhiteSpace(snap.Journal.ErrorMessage))
                lines.Add($"[{snap.Journal.UpdatedAt.ToLocalTime():HH:mm:ss}] Error {snap.Journal.ErrorCode}: {snap.Journal.ErrorMessage}");
        }
        return string.Join("\n", lines);
    }

    private async Task DrawerUpdateAsync()
    {
        if (_drawer == null) return;
        _drawer.CatalogMessage = "Checking...";
        RenderAll();
        CatalogUpdateResult result;
        try { result = await _rt.Catalog.UpdateAsync(); }
        catch (Exception ex)
        {
            _rt.Log.Error("Driver list update failed.", ex);
            result = new CatalogUpdateResult { Updated = false, Message = "Could not check for updates. The saved driver list is still in use." };
        }
        if (_drawer == null) return;
        _drawer.CatalogMessage = string.IsNullOrWhiteSpace(result.Message) ? "Up to date. Checked just now." : result.Message;
        try { await LoadInventoryCoreAsync(); } catch { }
        if (_drawer != null)
        {
            var refreshed = FindPrinter(_drawer.Printer.Id);
            if (refreshed != null) _drawer.Printer = refreshed;
        }
        RenderAll();
    }

    private static string FriendlyCatalogDate(IDriverCatalogService catalog)
    {
        try
        {
            var c = catalog.Catalog;
            return c.GeneratedAt == default ? "Driver list loaded" : $"Driver list updated {c.GeneratedAt.ToLocalTime():yyyy-MM-dd}";
        }
        catch { return "Driver list loaded"; }
    }

    private static string Redact(string text)
    {
        var clean = Regex.Replace(text, @"(?i)(SNMPCommunity\s*[:=]\s*)\S+", "$1***");
        clean = Regex.Replace(clean, @"(?i)(SnmpCommunity"":\s*"")[^""]*("")", "$1***$2");
        return clean;
    }

    private static void AddZipText(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(text);
    }

    private async Task SaveSupportFileAsync()
    {
        var f = _flow;
        if (f == null) return;
        var dlg = new SaveFileDialog
        {
            Title = "Save support file",
            Filter = "Zip file (*.zip)|*.zip",
            FileName = $"PrinterTool-support-{DateTime.Now:yyyyMMdd-HHmmss}.zip",
            AddExtension = true,
            DefaultExt = ".zip"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var snap = f.LastResult?.Snapshot ?? f.BaseSnapshot ?? f.Plan?.Snapshot;
            using (var zip = ZipFile.Open(dlg.FileName, ZipArchiveMode.Create))
            {
                if (snap != null)
                {
                    var clean = JsonSerializer.Deserialize<SnapshotRecord>(JsonSerializer.Serialize(snap, Json.Options), Json.Options) ?? snap;
                    clean.Queue.Port.SnmpCommunity = "";
                    clean.Journal = null;
                    AddZipText(zip, "snapshot.json", JsonSerializer.Serialize(clean, Json.Options));
                    var journal = f.LastResult?.Journal ?? snap.Journal;
                    if (journal != null) AddZipText(zip, "journal.json", JsonSerializer.Serialize(journal, Json.Options));
                    try
                    {
                        var snapLog = await _rt.Snapshots.ReadLogAsync(snap);
                        if (!string.IsNullOrWhiteSpace(snapLog)) AddZipText(zip, "snapshot.log", Redact(snapLog));
                    }
                    catch { }
                }
                try
                {
                    var dir = _rt.Log.LogDirectory;
                    if (Directory.Exists(dir))
                    {
                        var latest = new DirectoryInfo(dir).GetFiles("printertool-*.log").OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault();
                        if (latest != null) AddZipText(zip, "printertool.log", Redact(await File.ReadAllTextAsync(latest.FullName)));
                    }
                }
                catch { }
                AddZipText(zip, "support.txt",
                    $"PrinterTool support file\nCreated: {DateTimeOffset.Now:O}\nMode: {f.Mode}\nPrinter: {f.Plan?.Printer.Name}\nError: {f.LastResult?.ErrorCode} {f.LastResult?.ErrorMessage}\n");
            }
            ShowToast("Support file saved.");
        }
        catch (Exception ex)
        {
            _rt.Log.Error("Could not save the support file.", ex);
            ShowToast("The support file could not be saved.");
        }
    }
}
