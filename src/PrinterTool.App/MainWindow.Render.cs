using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PrinterTool.Core;
using PrinterTool.Core.Models;

namespace PrinterTool.App;

public partial class MainWindow
{
    private Button? _moreButton;
    private Popup? _morePopup;

    private void CloseMorePopup()
    {
        var popup = _morePopup;
        _morePopup = null;
        if (popup == null) return;
        try { popup.IsOpen = false; } catch { }
    }

    private void RenderAll()
    {
        CloseMorePopup();
        RootHost.Children.Clear();
        _toastElement = null;
        _focusTarget = null;
        _moreButton = null;
        _listRowsPanel = null;
        _listCountBlock = null;
        _listSearchBox = null;
        _scanProgressBlock = null;
        _scanResultsAnchor = null;
        if (_toolsScroll != null) _toolsScrollOffset = _toolsScroll.VerticalOffset;
        _toolsScroll = null;
        if (_addScroll != null) _addScrollOffset = _addScroll.VerticalOffset;
        _addScroll = null;
        _addProgressBlock = null;
        _addResultsAnchor = null;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var headerRow = 0;
        if (_rt.IsDemo)
        {
            Ui.Put(root, BuildDemoBar(), 0, 0);
            headerRow = 1;
        }
        Ui.Put(root, BuildHeader(), 0, headerRow);
        Ui.Put(root, BuildBody(), 0, headerRow + 1);
        RootHost.Children.Add(root);

        RenderOverlays();
        RenderToast();
        UpdateWindowTitle();

        // Rebuilding the Tools page must not jump back to the top while the user reads or scans.
        if (_screen == Screen.Tools && _toolsScroll != null && _toolsScrollOffset > 0)
        {
            var offset = _toolsScrollOffset;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                try
                {
                    var sc = _toolsScroll;
                    if (sc == null) return;
                    sc.UpdateLayout();
                    sc.ScrollToVerticalOffset(offset);
                }
                catch { }
            }));
        }
        if (_screen == Screen.AddPrinter && _addScroll != null && _addScrollOffset > 0)
        {
            var offset = _addScrollOffset;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                try
                {
                    var sc = _addScroll;
                    if (sc == null) return;
                    sc.UpdateLayout();
                    sc.ScrollToVerticalOffset(offset);
                }
                catch { }
            }));
        }

        if (_focusNext)
        {
            _focusNext = false;
            var target = _focusTarget;
            if (target != null)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    try { target.Focus(); Keyboard.Focus(target); } catch { }
                }));
            }
        }
    }

    private void UpdateWindowTitle()
    {
        string? name = _screen switch
        {
            Screen.Done => _flow?.DoneTitleName,
            Screen.Tools => "Tools",
            Screen.AddPrinter => "Add printer",
            Screen.Check or Screen.Progress or Screen.Help => FindPrinter(_flow?.PrinterId)?.Name ?? _flow?.Plan?.Printer.Name ?? _flow?.DonePrinter?.Name,
            _ => CurrentSelectedPrinter()?.Name
        };
        Title = string.IsNullOrWhiteSpace(name) ? "PrinterTool" : $"PrinterTool — {name}";
    }

    private FrameworkElement BuildDemoBar()
    {
        var mark = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(8), Background = Pal.B("EEF5F6"),
            Child = Ui.T("PT", 11, Pal.B("174B5C"), FontWeights.Bold, wrap: false, align: TextAlignment.Center)
        };
        var brand = Ui.H(9, mark, Ui.V(0,
            Ui.T("Demo mode", 12.5, Pal.B("EFF5F6"), FontWeights.SemiBold, wrap: false),
            Ui.T("Sample printers. No real changes.", 11, Pal.B("A9BCC2"), wrap: false, margin: new Thickness(0, 1, 0, 0))));
        brand.VerticalAlignment = VerticalAlignment.Center;

        var fail = new CheckBox
        {
            Style = (Style)Application.Current.FindResource("Chk"),
            IsChecked = _failNextDemo,
            Content = Ui.T("Make next fix fail", 11.5, Pal.B("C8D6DA"), wrap: false),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        fail.Checked += (_, _) => _failNextDemo = true;
        fail.Unchecked += (_, _) => _failNextDemo = false;

        var reset = Ui.Btn("Reset demo", "BtnSecondary", () => _ = ResetDemoAsync(), minHeight: 30, fontSize: 11.5, padding: new Thickness(10, 0, 10, 0));

        var g = Ui.GridCols(Ui.Auto(), Ui.Star(), Ui.Auto(), Ui.Auto());
        Ui.Put(g, brand, 0, 0);
        Ui.Put(g, fail, 2, 0);
        Ui.Put(g, reset, 3, 0);

        return new Border
        {
            Background = Pal.DarkBar,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 6, 8, 6),
            Margin = new Thickness(10, 8, 10, 0),
            Child = g
        };
    }

    private FrameworkElement BuildHeader()
    {
        var mark = new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = Pal.Accent,
            Child = Ui.Icon(Ico.Printer, 19, Brushes.White)
        };
        var brand = Ui.H(12, mark, Ui.V(0,
            Ui.T("PrinterTool", 17.5, Pal.Ink, FontWeights.SemiBold, wrap: false),
            Ui.T("Fix one printer without changing its network address.", 12.5, Pal.Muted, wrap: false, margin: new Thickness(0, 2, 0, 0))));
        brand.VerticalAlignment = VerticalAlignment.Center;

        var g = Ui.GridCols(Ui.Star(), Ui.Auto(), Ui.Auto());
        Ui.Put(g, brand, 0, 0);
        if (_screen is Screen.Main or Screen.AddPrinter or Screen.Tools)
        {
            var tabs = BuildTabs();
            tabs.VerticalAlignment = VerticalAlignment.Center;
            Ui.Put(g, tabs, 1, 0);
            if (_screen == Screen.Main || _screen == Screen.AddPrinter)
            {
                var refresh = Ui.Btn("Refresh", "BtnGhost", () => _ = RefreshFromButtonAsync(), enabled: !_refreshing && !_busy,
                    icon: Ico.Refresh, minHeight: 34, fontSize: 12.5, padding: new Thickness(11, 0, 11, 0));
                refresh.VerticalAlignment = VerticalAlignment.Center;
                Ui.Put(g, refresh, 2, 0, margin: new Thickness(6, 0, 0, 0));
            }
        }
        return new Border { Padding = new Thickness(26, 11, 26, 9), Child = g };
    }

    // The three main pages share one tab strip: Printers, Add printer, and Tools.
    private FrameworkElement BuildTabs()
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal };
        strip.Children.Add(TabButton("Printers", Screen.Main));
        strip.Children.Add(TabButton("Add printer", Screen.AddPrinter));
        strip.Children.Add(TabButton("Tools", Screen.Tools));
        return new Border { Background = Pal.B("EEF3F4"), CornerRadius = new CornerRadius(11), Padding = new Thickness(3), Child = strip };
    }

    private Button TabButton(string label, Screen target)
    {
        var active = _screen == target;
        var btn = new Button
        {
            Style = (Style)Application.Current.FindResource("BtnGhost"),
            Content = Ui.T(label, 13, active ? Pal.AccentStrong : Pal.B("42565E"), FontWeights.SemiBold, wrap: false),
            MinHeight = 32,
            Padding = new Thickness(13, 0, 13, 0),
            Background = active ? Pal.Surface : Brushes.Transparent,
            ToolTip = target switch
            {
                Screen.Main => "Printers installed on this PC",
                Screen.AddPrinter => "Find and add network printers",
                _ => "Wake on LAN and network scanner"
            }
        };
        if (active)
        {
            btn.BorderBrush = Pal.Line;
            btn.BorderThickness = new Thickness(1);
        }
        System.Windows.Automation.AutomationProperties.SetName(btn, label);
        btn.Click += (_, _) => { if (_screen != target && !_busy) _ = NavigateTabAsync(target); };
        return btn;
    }

    private async Task NavigateTabAsync(Screen target)
    {
        if (target == Screen.Main) await GoMainAsync(false);
        else if (target == Screen.AddPrinter) await OpenAddPrinterAsync();
        else OpenTools();
    }

    private FrameworkElement BuildBody()
    {
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        if (!_online)
        {
            var banner = new Border
            {
                Background = Pal.AmberSoft, BorderBrush = Pal.AmberLine, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(24, 0, 24, 10),
                Child = Ui.H(8, Ui.Icon(Ico.Info, 15, Pal.AmberInk), Ui.T(_screen switch
                {
                    Screen.Tools => "No internet. Wake on LAN and network scanning still work on your local network.",
                    Screen.AddPrinter => "No internet. Printers on your local network can still be found. Driver downloads need internet.",
                    _ => "No internet. You can still reinstall using a saved driver."
                }, 12.5, Pal.AmberInk, wrap: true))
            };
            Ui.Put(body, banner, 0, 0);
        }
        var page = _screen switch
        {
            Screen.Check => BuildCheck(),
            Screen.Progress => BuildProgress(),
            Screen.Done => BuildDone(),
            Screen.Help => BuildHelp(),
            Screen.Tools => BuildTools(),
            Screen.AddPrinter => BuildAddPrinter(),
            _ => BuildMain()
        };
        // The page always sits in the Star row so it gets the window height. In an Auto row it grows past the window and hides the action row.
        Ui.Put(body, page, 0, 1);
        return body;
    }

    // ---------- Main screen ----------

    private FrameworkElement BuildMain()
    {
        var printers = OrderedPrinters();
        var selected = FindPrinter(_selectedId) ?? printers.FirstOrDefault();
        if (selected != null) _selectedId = selected.Id;

        if (IsNarrow)
        {
            var narrowGrid = Ui.GridRows(Ui.Auto(), Ui.Px(14), Ui.Star());
            Ui.Put(narrowGrid, BuildPrintersPanel(false, printers, selected), 0, 0);
            Ui.Put(narrowGrid, BuildSelectionPanel(true, selected), 0, 2);
            narrowGrid.Margin = new Thickness(24, 0, 24, 18);
            return narrowGrid;
        }

        var g = Ui.GridCols(Ui.Star(1.04), Ui.Px(20), Ui.Star(0.96));
        Ui.Put(g, BuildPrintersPanel(true, printers, selected), 0, 0);
        Ui.Put(g, BuildSelectionPanel(true, selected), 2, 0);
        g.Margin = new Thickness(24, 0, 24, 18);
        return g;
    }

    private List<PrinterQueue> FilteredPrinters(List<PrinterQueue> all)
    {
        if (string.IsNullOrWhiteSpace(_search)) return all;
        var q = _search.Trim();
        return all.Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                              || p.DriverName.Contains(q, StringComparison.OrdinalIgnoreCase)
                              || p.RowMeta.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private FrameworkElement BuildPrintersPanel(bool fill, List<PrinterQueue> all, PrinterQueue? selected)
    {
        var filtered = FilteredPrinters(all);
        var header = Ui.GridCols(Ui.Star(), Ui.Auto());
        _listCountBlock = Ui.T($"{filtered.Count} installed{(filtered.Any(x => x.Removed) ? " or saved" : "")}", 12, Pal.Muted, wrap: false);
        Ui.Put(header, Ui.T("Printers", 14.5, Pal.Ink, FontWeights.SemiBold, wrap: false), 0, 0);
        Ui.Put(header, _listCountBlock, 1, 0);
        header.Margin = new Thickness(2, 0, 2, 9);

        _listRowsPanel = new StackPanel { Orientation = Orientation.Vertical };
        var listScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            CanContentScroll = false,
            Content = _listRowsPanel
        };
        FillPrinterRows(filtered, selected);
        var listBorder = new Border
        {
            Background = Pal.Surface, BorderBrush = Pal.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Child = listScroll, ClipToBounds = true
        };
        if (!fill) listScroll.MaxHeight = 200;

        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = fill ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        Ui.Put(g, header, 0, 0);

        if (all.Count > 12)
        {
            var box = new TextBox
            {
                Style = (Style)Application.Current.FindResource("Input"),
                Text = _search, Margin = new Thickness(2, 0, 2, 8)
            };
            var placeholder = Ui.T("Search printers", 13, Pal.B("94A3A8"), wrap: false, margin: new Thickness(13, 0, 0, 0));
            placeholder.IsHitTestVisible = false;
            placeholder.Visibility = string.IsNullOrEmpty(_search) ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += (_, _) =>
            {
                _search = box.Text;
                placeholder.Visibility = string.IsNullOrEmpty(_search) ? Visibility.Visible : Visibility.Collapsed;
                var current = FilteredPrinters(OrderedPrinters());
                if (_listCountBlock != null)
                    _listCountBlock.Text = $"{current.Count} installed{(current.Any(x => x.Removed) ? " or saved" : "")}";
                FillPrinterRows(current, FindPrinter(_selectedId));
            };
            _listSearchBox = box;
            var sg = new Grid();
            sg.Children.Add(box);
            sg.Children.Add(placeholder);
            Ui.Put(g, sg, 0, 1);
        }

        Ui.Put(g, listBorder, 0, 2);
        return g;
    }

    private void FillPrinterRows(List<PrinterQueue> list, PrinterQueue? selected)
    {
        var panel = _listRowsPanel;
        if (panel == null) return;
        panel.Children.Clear();
        if (_loading)
        {
            panel.Children.Add(new Border { Padding = new Thickness(24, 36, 24, 36), Child = Ui.T("Reading printers...", 13, Pal.Muted, align: TextAlignment.Center) });
            return;
        }
        if (list.Count == 0)
        {
            var copy = string.IsNullOrWhiteSpace(_loadError)
                ? "Check that the printer is installed in Windows, then select Refresh."
                : _loadError;
            var empty = Ui.V(4, Ui.T("No printers found", 15, Pal.Ink, FontWeights.SemiBold, align: TextAlignment.Center), Ui.T(copy, 13, Pal.Muted, align: TextAlignment.Center));
            empty.Margin = new Thickness(24, 34, 24, 34);
            panel.Children.Add(empty);
            return;
        }
        for (var i = 0; i < list.Count; i++)
        {
            var row = BuildPrinterRow(list[i], list[i].Id == selected?.Id);
            if (i < list.Count - 1)
            {
                panel.Children.Add(new Border { BorderBrush = Pal.LineSoft, BorderThickness = new Thickness(0, 0, 0, 1), Child = row });
            }
            else panel.Children.Add(row);
        }
    }

    private Button BuildPrinterRow(PrinterQueue p, bool selected)
    {
        var accent = new Border
        {
            Width = 3,
            Background = selected ? Pal.Accent : Brushes.Transparent,
            CornerRadius = new CornerRadius(0, 3, 3, 0),
            Margin = new Thickness(0, 10, 0, 10)
        };

        var main = Ui.V(2,
            Ui.T(p.Name, 14, Pal.Ink, FontWeights.SemiBold, wrap: false, trim: true),
            Ui.T(p.RowMeta, 12, Pal.Muted, wrap: false, trim: true));
        var flag = p.RowFlag;
        if (!string.IsNullOrWhiteSpace(flag))
            main.Children.Add(Ui.T(flag, 12, Ui.FlagBrush(p.Status), FontWeights.SemiBold, wrap: false, trim: true, margin: new Thickness(0, 2, 0, 0)));
        Grid.SetColumn(main, 1);

        var statusText = Ui.T(p.StatusLabel, 11.5, Ui.PillForeground(p.Status), FontWeights.SemiBold, wrap: false);
        var status = Ui.H(6, new Ellipse { Width = 7, Height = 7, Fill = Ui.PillForeground(p.Status), VerticalAlignment = VerticalAlignment.Center }, statusText);
        status.VerticalAlignment = VerticalAlignment.Center;
        var side = Ui.H(5, status, Ui.Icon(Ico.ChevronRight, 13, Pal.B("9AA9AE")));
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
            ToolTip = $"{p.Name}\n{p.RowMeta}"
        };
        System.Windows.Automation.AutomationProperties.SetName(btn, $"{p.Name}, {p.StatusLabel}, {p.RowMeta}");
        if (selected) btn.Background = Pal.B("EAF3F4");
        btn.Click += (_, _) => OnSelectPrinter(p.Id);
        return btn;
    }

    private void OnSelectPrinter(string id)
    {
        if (_screen != Screen.Main) return;
        _selectedId = id;
        _moreOpen = false;
        _drawer = null;
        RenderAll();
    }

    private FrameworkElement BuildSelectionPanel(bool fill, PrinterQueue? p)
    {
        var border = new Border
        {
            Background = Pal.Surface, BorderBrush = Pal.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(24, 22, 24, 20)
        };
        if (p == null)
        {
            border.Child = Ui.V(0,
                Ui.T("Reading printers...", 14, Pal.Muted, align: TextAlignment.Center, margin: new Thickness(0, 50, 0, 0)));
            return border;
        }

        var summary = BuildMainSummary(p);
        var top = new StackPanel { Orientation = Orientation.Vertical };

        var topRow = Ui.GridCols(Ui.Star(), Ui.Auto());
        Ui.Put(topRow, Ui.Pill(p.Status, p.StatusLabel), 0, 0);
        Ui.Put(topRow, Ui.T("Selected printer", 12, Pal.Muted, wrap: false, align: TextAlignment.Right), 1, 0);
        top.Children.Add(topRow);

        var title = Ui.T(p.Name, 26, Pal.Ink, FontWeights.SemiBold, wrap: true, focusable: true, margin: new Thickness(0, 11, 0, 0));
        if (_focusNext) _focusTarget = title;
        top.Children.Add(title);

        top.Children.Add(Ui.T(summary.Desc, 14, Pal.Body, wrap: true, margin: new Thickness(0, 10, 0, 0)));

        var sheet = new StackPanel { Orientation = Orientation.Vertical };
        for (var i = 0; i < summary.Rows.Count; i++)
        {
            var row = summary.Rows[i];
            var rg = Ui.GridCols(Ui.Px(108), Ui.Star());
            var label = Ui.T(row.Label, 12, Pal.Muted, wrap: true);
            label.VerticalAlignment = VerticalAlignment.Top;
            Ui.Put(rg, label, 0, 0, margin: new Thickness(0, 1, 10, 0));
            Ui.Put(rg, row.Value, 1, 0);
            var rb = new Border
            {
                Padding = new Thickness(0, 9, 0, 9),
                BorderBrush = Pal.LineSoft,
                BorderThickness = new Thickness(0, 0, 0, i < summary.Rows.Count - 1 ? 1 : 0),
                Child = rg
            };
            sheet.Children.Add(rb);
        }
        var sheetBorder = new Border
        {
            BorderBrush = Pal.Line, BorderThickness = new Thickness(0, 1, 0, 1), Child = sheet,
            Margin = new Thickness(0, 18, 0, 0)
        };
        top.Children.Add(sheetBorder);

        var actions = BuildSelectionActions(p, summary.PrimaryLabel);

        if (fill)
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Ui.Put(g, Ui.Scroll(top), 0, 0);
            Ui.Put(g, actions, 0, 1, margin: new Thickness(0, 16, 0, 0));
            border.Child = g;
        }
        else
        {
            top.Children.Add(actions);
            actions.Margin = new Thickness(0, 18, 0, 0);
            border.Child = top;
        }
        return border;
    }

    private sealed record MainSummary(string Desc, List<(string Label, UIElement Value)> Rows, string PrimaryLabel);

    private MainSummary BuildMainSummary(PrinterQueue p)
    {
        var rows = new List<(string, UIElement)>();
        if (p.Removed)
        {
            rows.Add(("Saved settings", Ui.T("Ready to use", 13, Pal.Ink, FontWeights.SemiBold)));
            rows.Add(("Next step", Ui.T("Add the printer back", 13, Pal.Ink, FontWeights.SemiBold)));
            rows.Add(("Time", Ui.T("About 1–2 minutes", 13, Pal.Ink, FontWeights.SemiBold)));
            return new MainSummary("This printer was removed from this PC. Its settings and old driver are saved if you want to add it back.", rows, "Reinstall from saved settings");
        }

        string desc;
        if (p.Connection == ConnectionKind.SharedFromAnotherPc)
            desc = $"This printer is shared from {p.SharedFrom}. PrinterTool can reconnect it without changing the address.";
        else
            desc = p.Description;

        string addrVal, addrSub;
        if (p.Connection == ConnectionKind.SharedFromAnotherPc) { addrVal = p.SharePath ?? p.PortName; addrSub = "Stays the same"; }
        else if (p.Connection == ConnectionKind.Usb) { addrVal = p.PortName; addrSub = "Stays the same"; }
        else if (p.Connection == ConnectionKind.Network && p.Wsd && string.IsNullOrWhiteSpace(p.IpAddress)) { addrVal = "Needs your check"; addrSub = "Uses Windows network discovery"; }
        else if (p.Connection == ConnectionKind.Network) { addrVal = p.IpAddress ?? p.PortName; addrSub = p.Offline ? "Not answering right now" : "Stays the same"; }
        else { addrVal = p.PortName; addrSub = "Stays the same"; }

        var addrValue = Ui.Rich(13, Pal.Ink, FontWeights.SemiBold,
            Ui.R(addrVal, Pal.Ink, FontWeights.SemiBold),
            Ui.R($" · {addrSub}", Pal.Muted, FontWeights.Normal));

        UIElement driverValue;
        if (p.Connection == ConnectionKind.SharedFromAnotherPc)
        {
            driverValue = Ui.Rich(13, Pal.Ink, FontWeights.SemiBold,
                Ui.R($"From {p.SharedFrom}", Pal.Ink, FontWeights.SemiBold),
                Ui.R(" · No local driver needed", Pal.Muted, FontWeights.Normal));
        }
        else if (p.CatalogMatch != null)
        {
            var c = p.CatalogMatch.Driver;
            if (DriverVersions.Same(p.Driver.Version, c.Version))
            {
                driverValue = Ui.Rich(13, Pal.Ink, FontWeights.SemiBold,
                    Ui.R("Up to date", Pal.Ink, FontWeights.SemiBold),
                    Ui.R($" · {p.Driver.Name} {p.Driver.Version}", Pal.Muted, FontWeights.Normal));
            }
            else
            {
                driverValue = Ui.Rich(13, Pal.Ink, FontWeights.SemiBold,
                    Ui.R(p.Driver.Version, Pal.Ink, FontWeights.SemiBold),
                    Ui.R(" → ", Pal.Faint, FontWeights.Normal),
                    Ui.R(c.Version, Pal.AccentStrong, FontWeights.SemiBold),
                    Ui.R($" · {c.DisplayName}", Pal.Muted, FontWeights.Normal));
            }
        }
        else
        {
            driverValue = Ui.Rich(13, Pal.Ink, FontWeights.SemiBold,
                Ui.R(p.Driver.Name, Pal.Ink, FontWeights.SemiBold),
                Ui.R($" · {p.Driver.Version} · No recent driver", Pal.Muted, FontWeights.Normal));
        }

        var label = p.Connection == ConnectionKind.Network ? "Network address" : p.Connection == ConnectionKind.SharedFromAnotherPc ? "Shared from" : "Port";
        rows.Add((label, addrValue));
        rows.Add(("Driver", driverValue));
        rows.Add(("Time", Ui.T("About 1–3 minutes", 13, Pal.Ink, FontWeights.SemiBold)));
        return new MainSummary(desc, rows, "Fix printer");
    }

    private FrameworkElement BuildSelectionActions(PrinterQueue p, string primaryLabel)
    {
        var g = Ui.GridCols(Ui.Auto(), Ui.Auto(), Ui.Star(), Ui.Auto());

        var primary = Ui.Btn(primaryLabel, "BtnPrimary",
            () => _ = OpenCheckFromMainAsync(p, p.Removed ? FlowMode.Reinstall : FlowMode.Fix),
            minHeight: 44, fontSize: 14, padding: new Thickness(20, 0, 20, 0));
        primary.VerticalAlignment = VerticalAlignment.Center;
        Ui.Put(g, primary, 0, 0);

        var more = Ui.Btn("More options", "BtnGhost", () => { _moreOpen = !_moreOpen; RenderAll(); },
            icon: _moreOpen ? Ico.ChevronUp : Ico.ChevronDown, iconRight: true);
        more.VerticalAlignment = VerticalAlignment.Center;
        _moreButton = more;
        Ui.Put(g, more, 1, 0, margin: new Thickness(8, 0, 0, 0));

        if (_moreOpen)
        {
            var menu = BuildMoreMenu(p);
            menu.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                _moreOpen = false;
                CloseMorePopup();
                RenderAll();
                if (_moreButton != null) { _moreButton.Focus(); Keyboard.Focus(_moreButton); }
            };
            var popup = new Popup
            {
                PlacementTarget = more,
                Placement = PlacementMode.Top,
                VerticalOffset = -8,
                StaysOpen = true,
                AllowsTransparency = true,
                PopupAnimation = PopupAnimation.Fade,
                Child = menu
            };
            _morePopup = popup;
            popup.Closed += (_, _) => { if (ReferenceEquals(_morePopup, popup)) _morePopup = null; };
            popup.IsOpen = true;
        }

        var details = Ui.Btn("Details", "BtnGhost", () => OpenDrawer(p), icon: Ico.List);
        details.VerticalAlignment = VerticalAlignment.Center;
        Ui.Put(g, details, 3, 0);
        return g;
    }

    private FrameworkElement BuildMoreMenu(PrinterQueue p)
    {
        var hasSnap = p.LatestSnapshot != null;
        var panel = new StackPanel { Orientation = Orientation.Vertical };

        if (p.Removed)
        {
            panel.Children.Add(MenuItemButton("Reinstall from saved settings", "Add the printer back with its saved driver and address.", hasSnap,
                () => _ = OpenCheckFromMainAsync(p, FlowMode.Reinstall)));
            panel.Children.Add(MenuItemButton("Roll back to saved settings", "Restore the saved printer and its old settings.", hasSnap,
                () => _ = RequestRollbackAsync(p.Id)));
        }
        else
        {
            panel.Children.Add(MenuItemButton("Remove only", "Remove this printer without adding it back.", true,
                () => _ = OpenCheckFromMainAsync(p, FlowMode.RemoveOnly)));
            panel.Children.Add(MenuItemButton("Reinstall from saved settings",
                !hasSnap ? "No saved settings yet." : !p.Removed ? "Available after the printer is removed." : "Add the printer back with its saved driver and address.",
                hasSnap && p.Removed,
                () => _ = OpenCheckFromMainAsync(p, FlowMode.Reinstall)));
            panel.Children.Add(new Border { Height = 1, Background = Pal.LineSoft, Margin = new Thickness(6, 4, 6, 4) });
            panel.Children.Add(MenuItemButton("Roll back to saved settings",
                !hasSnap ? "No saved settings yet." : "Replace this printer with the saved copy.",
                hasSnap,
                () => _ = RequestRollbackAsync(p.Id)));
        }

        var border = new Border
        {
            Width = 306,
            Background = Pal.Surface,
            BorderBrush = Pal.LineStrong,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(6),
            Margin = new Thickness(8, 8, 14, 14),
            Child = panel
        };
        Ui.Shadow(border, 34, 0.18, 4);
        return border;
    }

    private Button MenuItemButton(string title, string sub, bool enabled, Action act)
    {
        var btn = new Button
        {
            Style = (Style)Application.Current.FindResource("BtnMenu"),
            IsEnabled = enabled,
            Content = Ui.V(1, Ui.T(title, 13, Pal.Ink, FontWeights.SemiBold, wrap: true), Ui.T(sub, 11.5, Pal.Muted, wrap: true))
        };
        System.Windows.Automation.AutomationProperties.SetName(btn, $"{title}. {sub}");
        btn.Click += (_, _) =>
        {
            _moreOpen = false;
            CloseMorePopup();
            act();
        };
        return btn;
    }

    // ---------- Overlays ----------

    private void RenderOverlays()
    {
        if (_drawer != null)
        {
            var layer = BuildDrawerLayer();
            Panel.SetZIndex(layer, 30);
            RootHost.Children.Add(layer);
        }
        if (_modal != null)
        {
            var layer = BuildModalLayer();
            Panel.SetZIndex(layer, 40);
            RootHost.Children.Add(layer);
        }
    }

    private void OpenDrawer(PrinterQueue p)
    {
        _moreOpen = false;
        _drawer = new DrawerState { Printer = p };
        RenderAll();
    }

    private FrameworkElement BuildDrawerLayer()
    {
        var d = _drawer!;
        var p = d.Printer;
        var layer = new Grid();

        var backdrop = new Border { Background = Pal.Backdrop };
        backdrop.MouseLeftButtonDown += (_, e) => { e.Handled = true; _drawer = null; RenderAll(); };
        layer.Children.Add(backdrop);

        var panel = new Border
        {
            Width = 438,
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = Pal.B("FBFCFC"),
            BorderBrush = Pal.LineStrong,
            BorderThickness = new Thickness(1, 0, 0, 0)
        };
        Ui.Shadow(panel, 36, 0.16, 6, 180);

        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Head
        var headGrid = Ui.GridCols(Ui.Star(), Ui.Auto());
        var kicker = Ui.T(p.StatusLabel, 11.5, Pal.Muted, FontWeights.SemiBold, wrap: true);
        var dTitle = Ui.T(p.Name, 19, Pal.Ink, FontWeights.SemiBold, wrap: true, margin: new Thickness(0, 2, 0, 0));
        Ui.Put(headGrid, Ui.V(0, kicker, dTitle), 0, 0);
        var close = Ui.IconButton(Ico.Close, () => { _drawer = null; RenderAll(); }, "Close details");
        close.VerticalAlignment = VerticalAlignment.Top;
        Ui.Put(headGrid, close, 1, 0);
        g.Children.Add(new Border { Padding = new Thickness(20, 17, 20, 13), BorderBrush = Pal.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = headGrid });

        // Body
        var sections = new StackPanel { Orientation = Orientation.Vertical };
        var isConn = p.Connection == ConnectionKind.SharedFromAnotherPc;
        var addr = isConn ? (p.SharePath ?? p.PortName) : (p.Connection == ConnectionKind.Network ? (string.IsNullOrWhiteSpace(p.IpAddress) ? "Not found" : p.IpAddress!) : p.PortName);
        var connRows = new List<(string, string, bool)>
        {
            ("Port name", p.PortName, true),
            ("Address", addr, false),
            ("Protocol", string.IsNullOrWhiteSpace(p.Port.Protocol) ? "—" : p.Port.Protocol, false),
            ("Port number", p.Port.PortNumber?.ToString() ?? "—", false),
            ("SNMP", p.Port.PortNumber.HasValue ? (p.Port.SnmpEnabled ? "On" : "Off") : "—", false),
            ("Print jobs", p.Jobs.Count.ToString(), false)
        };
        sections.Children.Add(DrawerSection("Connection", connRows, null, false));

        var driverRows = new List<(string, string, bool)>
        {
            ("Name", p.Driver.Name, false),
            ("Version", string.IsNullOrWhiteSpace(p.Driver.Version) ? "—" : p.Driver.Version, false),
            ("Driver date", string.IsNullOrWhiteSpace(p.Driver.DisplayDate) ? "—" : p.Driver.DisplayDate, false),
            ("File", string.IsNullOrWhiteSpace(p.Driver.InfPath) ? "—" : p.Driver.InfPath, true)
        };
        sections.Children.Add(DrawerSection("Driver", driverRows, null, false));

        if (p.Multifunction)
        {
            var scannerFound = p.Scanners.Count > 0;
            var scannerRows = new List<(string, string, bool)>
            {
                ("Status", scannerFound ? "Found" : (!p.ScannerCheckOk ? "Not checked" : "No match"), false),
                ("Device", scannerFound ? string.Join(", ", p.Scanners.Select(ScannerDeviceLabel)) : (p.ScannerCheckOk ? "—" : "Scanner check did not run"), false)
            };
            sections.Children.Add(DrawerSection("Scanner", scannerRows, null, false));
        }

        var printerRows = new List<(string, string, bool)>
        {
            ("Queue name", p.Name, false),
            ("Share name", p.Shared ? p.ShareName : "Not shared", false),
            ("Location", string.IsNullOrWhiteSpace(p.Location) ? "—" : p.Location, false),
            ("Comment", string.IsNullOrWhiteSpace(p.Comment) ? "—" : p.Comment, false),
            ("Defaults", p.Config.Summary, false)
        };
        UIElement? jobsBlock = null;
        if (p.Jobs.Count > 0)
        {
            var jobText = Ui.T(string.Join("\n", p.Jobs.Select(j => $"Job #{j.Id} · {j.Document} · {j.Status} · {j.AgeLabel}")), 10.5, Pal.B("3B4F57"), wrap: true, mono: true);
            jobsBlock = new Border
            {
                Background = Pal.B("EEF2F3"), BorderBrush = Pal.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 9, 10, 9), Margin = new Thickness(0, 10, 0, 0), Child = jobText
            };
        }
        sections.Children.Add(DrawerSection("Printer", printerRows, jobsBlock, false));

        // Saved operations
        var ops = new StackPanel { Orientation = Orientation.Vertical };
        var snap = p.LatestSnapshot;
        if (snap == null)
        {
            ops.Children.Add(Ui.T("No saved operations yet. PrinterTool saves settings before each change.", 12, Pal.Muted, wrap: true));
        }
        else
        {
            var opGrid = Ui.GridCols(Ui.Star(), Ui.Auto());
            Ui.Put(opGrid, Ui.V(0, Ui.T(snap.Mode, 12, Pal.Ink, FontWeights.SemiBold), Ui.T($"{Ui.FriendlyDate(snap)} · {snap.Detail}", 11.5, Pal.Muted, wrap: true, margin: new Thickness(0, 1, 0, 0))), 0, 0);
            var logLink = Ui.Link(d.LogOpen ? "Hide log" : "View log", () => _ = ToggleDrawerLogAsync());
            logLink.VerticalAlignment = VerticalAlignment.Center;
            Ui.Put(opGrid, logLink, 1, 0);
            ops.Children.Add(new Border { Padding = new Thickness(0, 8, 0, 8), BorderBrush = Pal.LineSoft, BorderThickness = new Thickness(0, 0, 0, 1), Child = opGrid });
        }
        if (d.LogOpen)
        {
            var logTb = Ui.T(d.LoadingLog ? "Reading log..." : string.IsNullOrWhiteSpace(d.LogText) ? "No log lines were saved for this operation." : d.LogText, 10.5, Pal.B("3B4F57"), wrap: true, mono: true);
            var logScroll = Ui.Scroll(logTb);
            logScroll.MaxHeight = 150;
            ops.Children.Add(new Border
            {
                Background = Pal.B("EEF2F3"), BorderBrush = Pal.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 9, 10, 9), Margin = new Thickness(0, 8, 0, 0), Child = logScroll
            });
        }
        var opsBorder = new Border { Padding = new Thickness(0, 14, 0, 14), Child = Ui.V(0, Ui.T("Saved operations", 12.5, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 7)), ops) };
        sections.Children.Add(opsBorder);

        var bodyScroll = Ui.Scroll(sections, padding: new Thickness(20, 0, 20, 16));
        Ui.Put(g, bodyScroll, 0, 1);

        // Foot
        var updateBtn = Ui.Btn("Update driver list", "BtnSecondary", () => _ = DrawerUpdateAsync(), icon: Ico.Refresh, minHeight: 34, fontSize: 12.5, padding: new Thickness(11, 0, 11, 0));
        var noteText = string.IsNullOrWhiteSpace(d.CatalogMessage) ? FriendlyCatalogDate(_rt.Catalog) : d.CatalogMessage;
        var footNote = Ui.T(noteText, 11, Pal.Muted, wrap: true);
        var foot = Ui.GridCols(Ui.Auto(), Ui.Star());
        Ui.Put(foot, updateBtn, 0, 0);
        Ui.Put(foot, footNote, 1, 0, margin: new Thickness(12, 0, 0, 0));
        g.Children.Add(new Border { Background = Pal.B("F6F8F8"), BorderBrush = Pal.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(20, 11, 20, 14), Child = foot });

        panel.Child = g;
        layer.Children.Add(panel);
        return layer;
    }

    private FrameworkElement DrawerSection(string title, List<(string Key, string Value, bool Mono)> rows, UIElement? extra, bool isLast)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var key = Ui.T(rows[i].Key, 12, Pal.Muted, wrap: true, margin: new Thickness(0, 0, 12, i < rows.Count - 1 ? 6 : 0));
            key.VerticalAlignment = VerticalAlignment.Top;
            var val = Ui.T(rows[i].Value, rows[i].Mono ? 11 : 12, Pal.B("2C3E45"), wrap: true, mono: rows[i].Mono, margin: new Thickness(0, 0, 0, i < rows.Count - 1 ? 6 : 0));
            val.VerticalAlignment = VerticalAlignment.Top;
            Ui.Put(grid, key, 0, i);
            Ui.Put(grid, val, 1, i);
        }
        var content = Ui.V(0, Ui.T(title, 12.5, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 7)), grid, extra);
        return new Border { Padding = new Thickness(0, 14, 0, 14), BorderBrush = Pal.Line, BorderThickness = new Thickness(0, 0, 0, isLast ? 0 : 1), Child = content };
    }

    private FrameworkElement BuildModalLayer()
    {
        var m = _modal!;
        var layer = new Grid();
        var backdrop = new Border { Background = Pal.Backdrop };
        backdrop.MouseLeftButtonDown += (_, e) => { e.Handled = true; CloseModal(); };
        layer.Children.Add(backdrop);

        UIElement content = m.Type switch
        {
            "folder" => BuildFolderModal(m),
            "confirm-rollback" => BuildConfirmRollbackModal(m),
            "no-backup" => BuildNoBackupModal(m),
            "spooler" => BuildSpoolerModal(m),
            _ => new StackPanel()
        };
        var card = new Border
        {
            Width = 500,
            MaxWidth = 500,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Pal.B("FBFCFC"),
            BorderBrush = Pal.LineStrong,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(22, 21, 22, 17),
            Child = content
        };
        Ui.Shadow(card, 56, 0.28, 10);
        layer.Children.Add(card);
        return layer;
    }

    private FrameworkElement BuildFolderModal(ModalState m)
    {
        var root = new StackPanel { Orientation = Orientation.Vertical };
        root.Children.Add(Ui.T("Choose a driver folder", 19, Pal.Ink, FontWeights.SemiBold));
        root.Children.Add(Ui.T(_flow?.Mode == FlowMode.Install
            ? "Pick the folder that holds the printer's driver file. PrinterTool checks the driver before the printer is added."
            : "Pick the folder that holds the printer's driver file. PrinterTool checks the driver before anything is removed.", 12.5, Pal.Muted, margin: new Thickness(0, 5, 0, 0)));
        if (!m.Demo && !string.IsNullOrWhiteSpace(m.FolderPath))
            root.Children.Add(Ui.T(m.FolderPath, 11.5, Pal.Muted, wrap: true, mono: true, margin: new Thickness(0, 8, 0, 0)));

        var list = new StackPanel { Orientation = Orientation.Vertical };
        foreach (var opt in m.Options)
        {
            var sel = string.Equals(m.Choice, opt.Key, StringComparison.Ordinal);
            var title = Ui.T(opt.Title, m.Demo ? 11.5 : 13, Pal.Ink, FontWeights.SemiBold, wrap: true, mono: m.Demo);
            var desc = Ui.T(opt.Description, 11.5, Pal.Muted, wrap: true, margin: new Thickness(0, 1, 0, 0));
            var body = Ui.V(0, title, desc);
            var grid = Ui.GridCols(Ui.Auto(), Ui.Star());
            Ui.Put(grid, Ui.RadioDot(sel), 0, 0);
            Ui.Put(grid, body, 1, 0, margin: new Thickness(9, 0, 0, 0));
            var btn = new Button
            {
                Style = (Style)Application.Current.FindResource("BtnOption"),
                Content = grid,
                Background = sel ? Pal.AccentSoft : Brushes.White,
                BorderBrush = sel ? Pal.Accent : Pal.Line,
                BorderThickness = new Thickness(sel ? 1.5 : 1),
                Padding = new Thickness(11, 10, 11, 10)
            };
            btn.Click += (_, _) => { m.Choice = opt.Key; m.Error = ""; RenderAll(); };
            list.Children.Add(btn);
        }
        var listWrap = new Border { Child = list, Margin = new Thickness(0, 13, 0, 4) };
        root.Children.Add(listWrap);

        root.Children.Add(Ui.T(
            string.IsNullOrWhiteSpace(m.Error) ? "Files are only read. Nothing is installed until you select Start." : m.Error,
            12, string.IsNullOrWhiteSpace(m.Error) ? Pal.B("3F555E") : Pal.RedInk,
            string.IsNullOrWhiteSpace(m.Error) ? FontWeights.Normal : FontWeights.SemiBold,
            wrap: true, margin: new Thickness(0, 9, 0, 0)));

        var actions = Ui.H(8,
            Ui.Btn("Cancel", "BtnGhost", CloseModal),
            Ui.Btn("Use this folder", "BtnPrimary", () => _ = ConfirmFolderAsync(), enabled: m.Options.Count > 0 && !string.IsNullOrEmpty(m.Choice)));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(actions);
        return root;
    }

    private FrameworkElement BuildConfirmRollbackModal(ModalState m)
    {
        var root = new StackPanel { Orientation = Orientation.Vertical };
        root.Children.Add(Ui.T(m.Title, 19, Pal.Ink, FontWeights.SemiBold, wrap: true));
        root.Children.Add(Ui.T(m.Copy, 12.5, Pal.Muted, wrap: true, margin: new Thickness(0, 5, 0, 0)));
        var chk = new CheckBox
        {
            Style = (Style)Application.Current.FindResource("Chk"),
            IsChecked = m.Checked,
            Content = Ui.T("Replace the current printer with the saved copy.", 12.5, Pal.B("3B4F57")),
            Margin = new Thickness(0, 13, 0, 0)
        };
        chk.Checked += (_, _) => { m.Checked = true; RenderAll(); };
        chk.Unchecked += (_, _) => { m.Checked = false; RenderAll(); };
        root.Children.Add(chk);
        var actions = Ui.H(8,
            Ui.Btn("Cancel", "BtnGhost", CloseModal),
            Ui.Btn("Replace printer", "BtnPrimary", () => _ = ConfirmRollbackYesAsync(), enabled: m.Checked));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(actions);
        return root;
    }

    private FrameworkElement BuildNoBackupModal(ModalState m)
    {
        var root = new StackPanel { Orientation = Orientation.Vertical };
        root.Children.Add(Ui.T("The old driver cannot be saved", 19, Pal.Ink, FontWeights.SemiBold));
        var copy = string.IsNullOrWhiteSpace(m.Copy) ? "The old driver cannot be saved. Rollback may need Windows Update or a driver folder." : m.Copy;
        root.Children.Add(Ui.T($"{copy} You can still continue, but rollback may need Windows Update or a driver folder.", 12.5, Pal.Muted, wrap: true, margin: new Thickness(0, 5, 0, 0)));
        var actions = Ui.H(8,
            Ui.Btn("Cancel", "BtnGhost", CloseModal),
            Ui.Btn("Continue", "BtnPrimary", () => _ = ConfirmNoBackupAsync()));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(actions);
        return root;
    }

    private FrameworkElement BuildSpoolerModal(ModalState m)
    {
        var root = new StackPanel { Orientation = Orientation.Vertical };
        root.Children.Add(Ui.T(m.Title, 19, Pal.Ink, FontWeights.SemiBold, wrap: true));
        root.Children.Add(Ui.T(m.Copy, 12.5, Pal.Muted, wrap: true, margin: new Thickness(0, 5, 0, 0)));
        var actions = Ui.H(8,
            Ui.Btn("Cancel", "BtnGhost", () => _ = ConfirmSpoolerAsync(false)),
            Ui.Btn("Stop all printing briefly", "BtnPrimary", () => _ = ConfirmSpoolerAsync(true)));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(actions);
        return root;
    }

    private void RenderToast()
    {
        if (_toastElement != null)
        {
            RootHost.Children.Remove(_toastElement);
            _toastElement = null;
        }
        if (string.IsNullOrWhiteSpace(_toast)) return;
        var toast = new Border
        {
            Background = Pal.B("1C2C32"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(13, 9, 13, 9),
            MaxWidth = 640,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 12),
            IsHitTestVisible = false,
            Child = Ui.H(9, Ui.Icon(Ico.Check, 15, Pal.B("8FD5AD")), Ui.T(_toast, 12.5, Pal.B("F4F8F8"), wrap: true))
        };
        Ui.Shadow(toast, 24, 0.25, 5);
        Panel.SetZIndex(toast, 60);
        _toastElement = toast;
        RootHost.Children.Add(toast);
    }
}
