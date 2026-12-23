using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using PrinterTool.Core;
using PrinterTool.Core.Models;

namespace PrinterTool.App;

public partial class MainWindow
{
    // ---------- Step 1: Check ----------

    private FrameworkElement BuildCheck()
    {
        var f = _flow;
        var p = FindPrinter(f?.PrinterId) ?? f?.Plan?.Printer ?? f?.InstallQueue;
        var plan = f?.Plan;
        if (f == null || p == null || plan == null) return new Grid();

        var inner = new StackPanel { MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Stretch };

        var top = Ui.GridCols(Ui.Auto(), Ui.Star());
        var back = Ui.Btn(plan.IsInstall ? "Add printer" : "Printers", "BtnBack", () => _ = BackFromFlowAsync(), icon: Ico.Back);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        Ui.Put(top, back, 0, 0);
        var kicker = Ui.T("Step 1 of 3 · Check", 12, Pal.Muted, FontWeights.SemiBold, wrap: false);
        kicker.HorizontalAlignment = HorizontalAlignment.Right;
        Ui.Put(top, kicker, 1, 0);
        inner.Children.Add(top);

        var heading = Ui.GridCols(Ui.Star(), Ui.Auto());
        var title = Ui.T(p.Name, 27, Pal.Ink, FontWeights.SemiBold, wrap: true, focusable: true);
        if (_focusNext) _focusTarget = title;
        Ui.Put(heading, title, 0, 0);
        FrameworkElement headingPill;
        if (plan.IsInstall)
        {
            headingPill = new Border
            {
                Background = Pal.AccentSoft, CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 4, 10, 4),
                VerticalAlignment = VerticalAlignment.Top,
                Child = Ui.H(6, new Ellipse { Width = 7, Height = 7, Fill = Pal.AccentStrong, VerticalAlignment = VerticalAlignment.Center }, Ui.T("New printer", 12, Pal.AccentStrong, FontWeights.SemiBold, wrap: false))
            };
        }
        else
        {
            headingPill = Ui.Pill(p.Status, p.StatusLabel);
            headingPill.VerticalAlignment = VerticalAlignment.Top;
        }
        Ui.Put(heading, headingPill, 1, 0, margin: new Thickness(14, 4, 0, 0));
        heading.Margin = new Thickness(0, 7, 0, 15);
        inner.Children.Add(heading);

        if (plan.ConvertWsd) inner.Children.Add(BuildWsdCard(f));

        if (plan.OfflineBlocked)
        {
            var copy = Ui.T("Check that it is turned on and connected. PrinterTool will not remove it until you confirm the address will stay the same.", 12.5, Pal.B("485B62"), wrap: true, margin: new Thickness(0, 2, 0, 0));
            var chk = new CheckBox
            {
                Style = (Style)Application.Current.FindResource("Chk"),
                IsChecked = f.OverrideOffline,
                Margin = new Thickness(0, 10, 0, 0),
                Content = Ui.V(0,
                    Ui.T("Continue with this address", 12.5, Pal.B("3D5057")),
                    Ui.T($"Only use this if you know the printer will keep {p.IpAddress}.", 11.5, Pal.Muted, wrap: true, margin: new Thickness(0, 1, 0, 0)))
            };
            System.Windows.Automation.AutomationProperties.SetName(chk, "Continue with this address");
            chk.Checked += (_, _) => _ = OnOfflineOverrideAsync(chk);
            chk.Unchecked += (_, _) => _ = OnOfflineOverrideAsync(chk);
            var content = Ui.V(0,
                Ui.T($"The printer did not answer at {p.IpAddress}", 13.5, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 1, 0, 0)),
                copy, chk);
            inner.Children.Add(ContextCard("red", Ico.Warning, Pal.RedInk, content));
        }

        if (plan.IsInstall) inner.Children.Add(BuildInstallDriverCard(f));
        if (plan.DriverHelp) inner.Children.Add(BuildDriverHelpCard(p, f));

        var planCard = BuildPlanCard(plan);
        var side = Ui.V(12, BuildGoodCard(plan), BuildDriverCard(p, plan));
        if (plan.IsMultifunction) side.Children.Add(BuildScannerCard(plan));
        if (IsNarrow)
        {
            inner.Children.Add(Ui.V(14, planCard, side));
        }
        else
        {
            var grid = Ui.GridCols(Ui.Star(1.16), Ui.Px(16), Ui.Star(0.84));
            Ui.Put(grid, planCard, 0, 0);
            Ui.Put(grid, side, 2, 0);
            inner.Children.Add(grid);
        }

        var page = new Grid { Margin = new Thickness(24, 0, 24, 18) };
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Ui.Put(page, Ui.Scroll(inner, padding: new Thickness(6, 2, 6, 8)), 0, 0);
        Ui.Put(page, BuildCheckFooter(f, plan), 0, 1);
        return page;
    }

    private FrameworkElement ContextCard(string tone, string glyph, Brush iconColor, UIElement content)
    {
        var bg = tone == "amber" ? Pal.B("FCF6EC") : Pal.B("FDF2F0");
        var border = tone == "amber" ? Pal.AmberLine : Pal.RedLine;
        var badge = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(9),
            Background = Pal.B("F9FDFD"), BorderBrush = Pal.B("F0F4F4"), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            Child = Ui.Icon(glyph, 17, iconColor)
        };
        var g = Ui.GridCols(Ui.Auto(), Ui.Star());
        Ui.Put(g, badge, 0, 0);
        Ui.Put(g, content, 1, 0, margin: new Thickness(11, 0, 0, 0));
        return new Border
        {
            Background = bg, BorderBrush = border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(15, 13, 15, 13), Margin = new Thickness(0, 0, 0, 14), Child = g
        };
    }

    private FrameworkElement BuildWsdCard(FlowState f)
    {
        var ok = f.WsdState == "ok";
        var checking = f.WsdState == "checking";
        var copyText = "This printer uses Windows network discovery, which often stops working. " +
                       (ok ? $"PrinterTool will add it back at the fixed address {f.WsdCheckedIp}." : "Enter its network address so PrinterTool can add it back with a stable connection.");

        var box = new TextBox
        {
            Style = (Style)Application.Current.FindResource("Input"),
            Width = 178,
            Text = f.WsdInput,
            IsEnabled = !ok && !checking,
            ToolTip = "Printer network address"
        };
        var placeholder = Ui.T("192.168.1.44", 13, Pal.B("94A3A8"), wrap: false, margin: new Thickness(11, 0, 0, 0));
        placeholder.IsHitTestVisible = false;
        placeholder.Visibility = string.IsNullOrEmpty(f.WsdInput) ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) =>
        {
            f.WsdInput = box.Text;
            placeholder.Visibility = string.IsNullOrEmpty(box.Text) ? Visibility.Visible : Visibility.Collapsed;
        };
        var inputGrid = new Grid { Width = 178, Height = 37 };
        inputGrid.Children.Add(box);
        inputGrid.Children.Add(placeholder);
        if (_focusWsd)
        {
            _focusWsd = false;
            _focusTarget = box;
            _focusNext = true;
        }

        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 9, 0, -6) };
        inputGrid.Margin = new Thickness(0, 0, 8, 6);
        row.Children.Add(inputGrid);
        if (ok)
        {
            var change = Ui.Btn("Change address", "BtnSecondary", () =>
            {
                f.WsdState = "idle"; f.WsdCheckedIp = ""; f.WsdError = ""; f.WsdEvidence = "";
                _focusWsd = true;
                _ = RebuildPlanAndRenderAsync();
            }, minHeight: 34, fontSize: 12.5, padding: new Thickness(11, 0, 11, 0));
            change.Margin = new Thickness(0, 0, 8, 6);
            row.Children.Add(change);
            var status = Ui.H(4, Ui.Icon(Ico.Check, 13, Pal.GreenInk), Ui.T($"Printer found at {f.WsdCheckedIp}.", 12, Pal.GreenInk, FontWeights.SemiBold, wrap: false));
            status.Margin = new Thickness(0, 0, 8, 6);
            row.Children.Add(status);
        }
        else
        {
            var check = Ui.Btn(checking ? "Checking..." : "Check address", "BtnSecondary", () => _ = CheckAddressAsync(), enabled: !checking,
                minHeight: 34, fontSize: 12.5, padding: new Thickness(11, 0, 11, 0));
            check.Margin = new Thickness(0, 0, 8, 6);
            row.Children.Add(check);
            if (f.WsdState == "error")
            {
                var err = Ui.T(f.WsdError, 12, Pal.RedInk, FontWeights.SemiBold, wrap: true);
                err.Margin = new Thickness(0, 0, 8, 6);
                row.Children.Add(err);
            }
            else if (checking)
            {
                var wait = Ui.T("Checking address...", 12, Pal.Muted, FontWeights.SemiBold, wrap: false);
                wait.Margin = new Thickness(0, 0, 8, 6);
                row.Children.Add(wait);
            }
        }

        var content = Ui.V(0,
            Ui.T("Use a fixed network address", 13.5, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 1, 0, 0)),
            Ui.T(copyText, 12.5, Pal.B("485B62"), wrap: true, margin: new Thickness(0, 2, 0, 0)),
            row);
        return ContextCard("amber", Ico.Globe, Pal.AmberInk, content);
    }

    private FrameworkElement DriverOptionButton(string title, string desc, bool selected, Action onClick)
    {
        var grid = Ui.GridCols(Ui.Auto(), Ui.Star());
        Ui.Put(grid, Ui.RadioDot(selected), 0, 0);
        var body = Ui.V(0,
            Ui.T(title, 13, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 0)),
            Ui.T(desc, 11.5, Pal.Muted, wrap: true, margin: new Thickness(0, 1, 0, 0)));
        Ui.Put(grid, body, 1, 0, margin: new Thickness(9, 0, 0, 0));
        var btn = new Button
        {
            Style = (Style)Application.Current.FindResource("BtnOption"),
            Content = grid,
            Background = selected ? Pal.AccentSoft : Pal.B("F7F9F9"),
            BorderBrush = selected ? Pal.Accent : Pal.Line,
            BorderThickness = new Thickness(selected ? 1.5 : 1),
            Padding = new Thickness(11, 10, 11, 10)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private FrameworkElement BuildDriverHelpCard(PrinterQueue p, FlowState f)
    {
        var savedSel = f.Mode != FlowMode.RemoveOnly && f.DriverChoice == "saved";
        var manualSel = f.Mode != FlowMode.RemoveOnly && f.DriverChoice == "manual";
        var removeSel = f.Mode == FlowMode.RemoveOnly;

        var badge = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Background = Pal.AmberSoft,
            VerticalAlignment = VerticalAlignment.Top, Child = Ui.Icon(Ico.Warning, 17, Pal.AmberInk)
        };
        var head = Ui.V(0,
            Ui.T("We do not have a recent driver for this printer.", 14.5, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 2)),
            Ui.T($"The driver list has no safe match for {p.Model}. Choose what you want to do.", 12.5, Pal.B("485B62"), wrap: true));
        var hg = Ui.GridCols(Ui.Auto(), Ui.Star());
        Ui.Put(hg, badge, 0, 0);
        Ui.Put(hg, head, 1, 0, margin: new Thickness(10, 0, 0, 0));

        var manualDesc = manualSel && f.Driver != null
            ? $"Using {f.Driver.DisplayName} from the folder you chose."
            : "Pick a folder with a driver file.";

        var opts = new Grid();
        opts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        opts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        opts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        opts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var buttons = new (UIElement Btn, int Col, int Row)[]
        {
            (DriverOptionButton("Use the saved driver", $"Keeps {p.Driver.Name}, version {p.Driver.Version}. Ready now.", savedSel, () => _ = ChooseDriverOptionAsync("saved", p)), 0, 0),
            (DriverOptionButton("Open Windows Update", "Search for a newer driver from Microsoft.", false, () => _ = ChooseDriverOptionAsync("wu", p)), 1, 0),
            (DriverOptionButton("Choose driver folder...", manualDesc, manualSel, () => _ = ChooseDriverOptionAsync("manual", p)), 0, 1),
            (DriverOptionButton("Remove only", "No reinstall. Saved settings stay on this PC.", removeSel, () => _ = ChooseDriverOptionAsync("remove", p)), 1, 1)
        };
        foreach (var b in buttons)
        {
            b.Btn.SetValue(Grid.ColumnProperty, b.Col);
            b.Btn.SetValue(Grid.RowProperty, b.Row);
            if (b.Btn is FrameworkElement fe) fe.Margin = new Thickness(b.Col == 0 ? 0 : 4, b.Row == 0 ? 0 : 4, b.Col == 0 ? 4 : 0, 0);
            opts.Children.Add(b.Btn);
        }

        var body = Ui.V(0, hg, opts);
        if (f.WuNote)
        {
            var note = new Border
            {
                Background = Pal.B("F1F5F6"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 10, 0, 0),
                Child = Ui.H(7, Ui.Icon(Ico.Info, 14, Pal.B("49616B")), Ui.T("Windows Update would open on this PC. Choose another option here when you return.", 12, Pal.B("49616B"), wrap: true))
            };
            body.Children.Add(note);
        }
        return Ui.Card(body, padding: new Thickness(18, 16, 18, 16), margin: new Thickness(0, 0, 0, 14));
    }

    // Driver choices for a printer that is not installed yet: the catalog match, the Windows IPP driver, or a folder.
    private FrameworkElement BuildInstallDriverCard(FlowState f)
    {
        var body = new StackPanel { Orientation = Orientation.Vertical };
        body.Children.Add(Ui.T("Driver", 14.5, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 3)));
        body.Children.Add(Ui.T("Choose the driver to use for this printer.", 12.5, Pal.Muted, margin: new Thickness(0, 0, 0, 10)));

        var options = new StackPanel { Orientation = Orientation.Vertical };
        void AddOption(string title, string desc, bool selected, Action onClick)
        {
            var opt = DriverOptionButton(title, desc, selected, onClick);
            opt.Margin = new Thickness(0, 0, 0, 6);
            options.Children.Add(opt);
        }

        var catalog = f.InstallCatalog;
        if (catalog != null)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(catalog.Version)) parts.Add($"Version {catalog.Version}");
            if (!string.IsNullOrWhiteSpace(catalog.SizeLabel)) parts.Add($"{catalog.SizeLabel} download");
            parts.Add("From the saved driver list. Downloaded and checked for you.");
            AddOption(catalog.DisplayName, string.Join(" · ", parts), f.DriverChoice == "catalog", () => _ = ChooseInstallDriverAsync("catalog"));
        }
        if (f.InstallIpp != null)
        {
            AddOption("Windows IPP driver (Microsoft IPP Class Driver)",
                "Built into Windows. Uses the printer's IPP address. No download. Some extra printer features may not be shown.",
                f.DriverChoice == "ipp", () => _ = ChooseInstallDriverAsync("ipp"));
        }
        var manualDesc = f.DriverChoice == "manual" && f.Driver != null
            ? $"Using {f.Driver.DisplayName}, version {f.Driver.Version} from the folder you chose."
            : "Pick a folder with a signed driver file from the printer maker.";
        AddOption("Choose driver folder...", manualDesc, f.DriverChoice == "manual", () => _ = ChooseInstallDriverAsync("manual"));
        body.Children.Add(options);

        var hasChoice = f.DriverChoice == "catalog" || f.DriverChoice == "ipp" || (f.DriverChoice == "manual" && f.Driver != null);
        if (!hasChoice)
        {
            var note = Ui.H(7, Ui.Icon(Ico.Info, 14, Pal.AmberInk), Ui.T("The driver list has no safe match for this printer. Choose a driver folder to continue.", 12, Pal.AmberInk, wrap: true));
            note.Margin = new Thickness(0, 4, 0, 0);
            body.Children.Add(note);
        }
        return Ui.Card(body, padding: new Thickness(18, 16, 18, 12), margin: new Thickness(0, 0, 0, 14));
    }

    private FrameworkElement BuildPlanCard(FixPlan plan)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical };
        stack.Children.Add(Ui.T("What will happen", 14.5, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 9)));
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            var num = new Border
            {
                Width = 23, Height = 23, CornerRadius = new CornerRadius(12), Background = Pal.AccentSoft,
                VerticalAlignment = VerticalAlignment.Top,
                Child = Ui.T((i + 1).ToString(), 11.5, Pal.AccentStrong, FontWeights.Bold, wrap: false, align: TextAlignment.Center)
            };
            var textStack = Ui.V(0, Ui.T(step.Text, 13.5, Pal.B("293B42"), wrap: true));
            if (!string.IsNullOrWhiteSpace(step.Note))
                textStack.Children.Add(Ui.T(step.Note, 12, Pal.Muted, wrap: true, margin: new Thickness(0, 2, 0, 0)));
            var g = Ui.GridCols(Ui.Px(26), Ui.Star());
            Ui.Put(g, num, 0, 0);
            Ui.Put(g, textStack, 1, 0, margin: new Thickness(10, 0, 0, 0));
            var row = new Border
            {
                Padding = new Thickness(0, i == 0 ? 1 : 9, 0, i == plan.Steps.Count - 1 ? 1 : 9),
                BorderBrush = Pal.LineSoft,
                BorderThickness = new Thickness(0, 0, 0, i < plan.Steps.Count - 1 ? 1 : 0),
                Child = g
            };
            stack.Children.Add(row);
        }
        return Ui.Card(stack, padding: new Thickness(20, 18, 20, 18));
    }

    private FrameworkElement BuildGoodCard(FixPlan plan)
    {
        var tips = new StackPanel { Orientation = Orientation.Vertical };
        foreach (var tip in plan.Tips)
        {
            var glyph = tip.Tone == "ok" ? Ico.Check : tip.Tone == "warn" ? Ico.Warning : Ico.Info;
            var color = tip.Tone == "ok" ? Pal.Green : tip.Tone == "warn" ? Pal.Amber : Pal.Accent;
            var ic = Ui.Icon(glyph, 14, color);
            ic.VerticalAlignment = VerticalAlignment.Top;
            ic.Margin = new Thickness(0, 2, 0, 0);
            var g = Ui.GridCols(Ui.Px(17), Ui.Star());
            Ui.Put(g, ic, 0, 0);
            Ui.Put(g, Ui.T(tip.Text, 12.5, Pal.B("364950"), wrap: true), 1, 0, margin: new Thickness(8, 0, 0, 0));
            g.Margin = new Thickness(0, 0, 0, 8);
            tips.Children.Add(g);
        }
        if (tips.Children.Count > 0 && tips.Children[^1] is FrameworkElement last) last.Margin = new Thickness(0);
        var content = Ui.V(0, Ui.T("Good to know", 14.5, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 9)), tips);
        return Ui.Card(content, background: Pal.B("F1F5F5"), border: Pal.B("D9E3E5"), padding: new Thickness(18, 16, 18, 16));
    }

    private static string DriverLetter(string? brand)
    {
        if (string.IsNullOrWhiteSpace(brand) || brand.Equals("Other", StringComparison.OrdinalIgnoreCase)) return "?";
        return char.ToUpperInvariant(brand[0]).ToString();
    }

    private FrameworkElement DriverCardShell(string chipText, string? chipIcon, string name, string version, params string[] sources)
    {
        var chip = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Background = Pal.B("EEF3F4"),
            Child = chipIcon != null ? Ui.Icon(chipIcon, 15, Pal.B("294B58")) : Ui.T(chipText, 12.5, Pal.B("294B58"), FontWeights.Bold, wrap: false, align: TextAlignment.Center)
        };
        var head = Ui.H(10, chip, Ui.V(0, Ui.T(name, 13, Pal.Ink, FontWeights.SemiBold, wrap: true), Ui.T(version, 12, Pal.Muted, wrap: true, margin: new Thickness(0, 1, 0, 0))));
        head.Margin = new Thickness(0, 0, 0, 7);
        var stack = new StackPanel { Orientation = Orientation.Vertical };
        stack.Children.Add(head);
        var first = true;
        foreach (var src in sources)
        {
            if (string.IsNullOrWhiteSpace(src)) continue;
            stack.Children.Add(Ui.T(src, 11.5, Pal.Muted, wrap: true, margin: new Thickness(0, first ? 0 : 2, 0, 0)));
            first = false;
        }
        return Ui.Card(stack, padding: new Thickness(16, 14, 16, 14));
    }

    private FrameworkElement BuildDriverCard(PrinterQueue p, FixPlan plan)
    {
        if (plan.IsRemoveOnly || plan.IsConnection)
        {
            var title = plan.IsRemoveOnly ? "Reinstall later" : $"Shared from {p.SharedFrom}";
            var copy = plan.IsRemoveOnly
                ? "No driver will be installed. Saved settings and the old driver stay on this PC."
                : $"Uses the driver from {p.SharedFrom}. No local driver will be installed.";
            return DriverCardShell(plan.IsRemoveOnly ? "–" : "", plan.IsRemoveOnly ? null : Ico.Share, title, "No new driver needed", copy);
        }
        var d = plan.Driver;
        if (plan.IsInstall && d?.Source == DriverSourceKind.Ipp)
            return DriverCardShell("", Ico.Globe, "Microsoft IPP Class Driver", "Included with Windows", $"Uses the printer's IPP address: {plan.IppUrl}", "No download. Windows creates the IPP port and binds this driver.");
        if (d == null)
            return DriverCardShell("?", null, "Driver needed", "Not chosen yet", "Choose a driver source above to continue.");

        string version = string.IsNullOrWhiteSpace(d.Version) ? "" : $"Version {d.Version}";
        if (d.NeedsDownload && !string.IsNullOrWhiteSpace(d.SizeLabel)) version += $" · {d.SizeLabel} download";
        var sources = new List<string>();
        string shortSource = d.Source switch
        {
            DriverSourceKind.Saved => "Kept from this PC. Ready now.",
            DriverSourceKind.Manual => $"Chosen folder: {d.Folder}",
            DriverSourceKind.Snapshot => "From the saved copy on this PC.",
            _ => string.IsNullOrWhiteSpace(d.ShortSource) ? "From the saved driver list" : d.ShortSource
        };
        sources.Add(shortSource);
        if (d.NeedsDownload) sources.Add(plan.IsInstall ? "PrinterTool downloads and checks it before adding the printer." : "PrinterTool downloads and checks it before removing anything.");
        else if (d.Source == DriverSourceKind.Manual) sources.Add(plan.IsInstall ? "The driver file is checked before the printer is added." : "The driver file is checked before anything is removed.");
        var brand = string.IsNullOrWhiteSpace(d.Brand) ? p.Brand : d.Brand;
        return DriverCardShell(DriverLetter(brand), null, d.DisplayName, version, sources.ToArray());
    }

    private static string ScannerBrand(FixPlan plan)
    {
        var brand = plan.Driver?.Brand;
        if (string.IsNullOrWhiteSpace(brand) || brand.Equals("Other", StringComparison.OrdinalIgnoreCase)) brand = plan.Printer.Brand;
        if (string.IsNullOrWhiteSpace(brand) || brand.Equals("Other", StringComparison.OrdinalIgnoreCase)) return "";
        return brand.Trim();
    }

    private static string ScannerHint(FixPlan plan) => ScannerSupport.ScanPackageHint(ScannerBrand(plan), plan.Printer.Model);

    private static string ScannerDeviceLabel(ScanDeviceInfo s) =>
        string.IsNullOrWhiteSpace(s.Status) || s.Status.Equals("OK", StringComparison.OrdinalIgnoreCase) ? s.Name : $"{s.Name} ({s.Status})";

    private FrameworkElement BuildScannerCard(FixPlan plan)
    {
        var found = plan.ScannerNames.Count > 0;
        var warn = !found && plan.ScannerCheckOk;
        string title, sub, line1, line2;
        if (found)
        {
            title = "Scanner found";
            sub = string.Join(", ", plan.ScannerNames);
            line1 = "PrinterTool does not change scanner drivers or software.";
            line2 = "The scanner stays as it is.";
        }
        else if (!plan.ScannerCheckOk)
        {
            title = "Scanner not checked";
            sub = "Print driver only";
            line1 = "PrinterTool could not check for a scanner on this PC.";
            line2 = "Scanner drivers and software are not changed.";
        }
        else
        {
            title = "No matching scanner found";
            sub = "Print driver only";
            line1 = "PrinterTool installs a print driver only. It does not install scanner software.";
            line2 = ScannerHint(plan);
        }
        var chip = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(9),
            Background = warn ? Pal.AmberSoft : Pal.B("EEF3F4"),
            VerticalAlignment = VerticalAlignment.Top,
            Child = warn ? Ui.Icon(Ico.Warning, 15, Pal.AmberInk) : Ui.T("S", 12.5, Pal.B("294B58"), FontWeights.Bold, wrap: false, align: TextAlignment.Center)
        };
        var head = Ui.GridCols(Ui.Auto(), Ui.Star());
        Ui.Put(head, chip, 0, 0);
        Ui.Put(head, Ui.V(0, Ui.T(title, 13, Pal.Ink, FontWeights.SemiBold, wrap: true), Ui.T(sub, 12, Pal.Muted, wrap: true, margin: new Thickness(0, 1, 0, 0))), 1, 0, margin: new Thickness(10, 0, 0, 0));
        var body = Ui.V(0, head,
            Ui.T(line1, 11.5, warn ? Pal.AmberInk : Pal.Muted, wrap: true, margin: new Thickness(0, 8, 0, 0)),
            Ui.T(line2, 11.5, Pal.Muted, wrap: true, margin: new Thickness(0, 2, 0, 0)));
        return Ui.Card(body, background: warn ? Pal.B("FCF6EC") : null, border: warn ? Pal.AmberLine : null, padding: new Thickness(16, 14, 16, 14));
    }

    private FrameworkElement BuildCheckFooter(FlowState f, FixPlan plan)
    {
        var meta = new StackPanel { Orientation = Orientation.Vertical };
        TextBlock line1, line2;
        if (plan.IsInstall)
        {
            line1 = Ui.Rich(11.5, Pal.Muted, FontWeights.Normal,
                Ui.R("Network address: ", Pal.B("4C6068"), FontWeights.SemiBold),
                Ui.R(plan.TargetIp ?? "", Pal.B("4B5E65"), FontWeights.Normal, 11, mono: true));
            line2 = Ui.Rich(11.5, Pal.Muted, FontWeights.Normal,
                Ui.R("Printer name: ", Pal.B("4C6068"), FontWeights.SemiBold),
                Ui.R(plan.TargetQueueName, Pal.Muted, FontWeights.Normal));
        }
        else
        {
            line1 = Ui.Rich(11.5, Pal.Muted, FontWeights.Normal,
                Ui.R("Saved settings: ", Pal.B("4C6068"), FontWeights.SemiBold),
                Ui.R(plan.SnapshotFolder, Pal.B("4B5E65"), FontWeights.Normal, 11, mono: true));
            line2 = Ui.Rich(11.5, Pal.Muted, FontWeights.Normal,
                Ui.R($"{plan.MetaLabel}: ", Pal.B("4C6068"), FontWeights.SemiBold),
                Ui.R(plan.MetaDriver, Pal.Muted, FontWeights.Normal));
        }
        line1.Margin = new Thickness(0, 0, 0, 3);
        meta.Children.Add(line1);
        meta.Children.Add(line2);

        var end = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Right };
        if (!string.IsNullOrWhiteSpace(plan.Hint))
        {
            var hint = Ui.T(plan.Hint, 11.5, Pal.AmberInk, wrap: true, align: TextAlignment.Right, margin: new Thickness(0, 0, 0, 6));
            hint.HorizontalAlignment = HorizontalAlignment.Right;
            end.Children.Add(hint);
        }
        var actions = Ui.H(8,
            Ui.Btn("Cancel", "BtnGhost", () => _ = BackFromFlowAsync()),
            Ui.Btn(plan.PrimaryLabel, "BtnPrimary", () => _ = StartFlowFromCheckAsync(), enabled: plan.CanStart && !_busy, minHeight: 44, fontSize: 14, padding: new Thickness(20, 0, 20, 0)));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        end.Children.Add(actions);

        var g = Ui.GridCols(Ui.Star(), Ui.Auto());
        Ui.Put(g, meta, 0, 0);
        Ui.Put(g, end, 1, 0, margin: new Thickness(18, 0, 0, 0));

        return new Border
        {
            MaxWidth = 860,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            BorderBrush = Pal.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 12, 0, 4),
            Margin = new Thickness(6, 0, 6, 0),
            Child = g
        };
    }

    // ---------- Step 2: Progress ----------

    private FrameworkElement BuildProgress()
    {
        var f = _flow;
        var plan = f?.Plan;
        var p = FindPrinter(f?.PrinterId) ?? f?.DonePrinter ?? plan?.Printer;
        if (f == null || plan == null || p == null) return new Grid();

        var steps = plan.ProgressSteps;
        var total = Math.Max(1, steps.Count);
        var idx = Math.Clamp(f.CurrentStep, 0, total - 1);
        var kicker = f.Mode == FlowMode.Rollback ? "Rolling back" : "Step 2 of 3 · Progress";
        var titleText = f.Mode switch
        {
            FlowMode.Rollback => $"Restoring {plan.Printer.Name}",
            FlowMode.RemoveOnly => $"Removing {plan.Printer.Name}",
            FlowMode.Reinstall => $"Reinstalling {plan.Printer.Name}",
            FlowMode.Install => $"Adding {plan.Printer.Name}",
            _ => $"Fixing {plan.Printer.Name}"
        };

        var inner = new StackPanel { MaxWidth = 710, HorizontalAlignment = HorizontalAlignment.Stretch };

        var top = Ui.GridCols(Ui.Star(), Ui.Auto());
        Ui.Put(top, Ui.T(kicker, 12, Pal.Muted, FontWeights.SemiBold, wrap: false), 0, 0);
        Ui.Put(top, Ui.H(6, new Ellipse { Width = 7, Height = 7, Fill = Pal.Accent, VerticalAlignment = VerticalAlignment.Center }, Ui.T("Working...", 12, Pal.Muted, FontWeights.SemiBold, wrap: false)), 1, 0);
        top.Margin = new Thickness(0, 0, 0, 6);
        inner.Children.Add(top);

        var title = Ui.T(titleText, 27, Pal.Ink, FontWeights.SemiBold, wrap: true, focusable: true, margin: new Thickness(0, 0, 0, 13));
        if (_focusNext) _focusTarget = title;
        inner.Children.Add(title);

        // Progress card
        var pct = (int)Math.Round((double)f.CurrentStep / total * 100);
        pct = Math.Clamp(pct, 0, 100);
        var track = new Grid { Height = 3, Background = Pal.B("EDF2F3") };
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(pct, GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - pct, GridUnitType.Star) });
        if (pct > 0)
        {
            var fill = new Border { Background = Pal.Accent, CornerRadius = new CornerRadius(0, 3, 3, 0) };
            Grid.SetColumn(fill, 0);
            track.Children.Add(fill);
        }

        var list = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(8) };
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            f.Steps.TryGetValue(i, out var rt);
            var status = rt?.Status ?? "pending";
            if (status == "skipped") status = "pending";
            string label = status switch
            {
                "done" => step.DoneLabel,
                "active" => step.ActiveLabel,
                "failed" => step.DoneLabel,
                _ => string.IsNullOrWhiteSpace(step.PendingLabel) ? step.DoneLabel : step.PendingLabel
            };
            FrameworkElement marker;
            if (status == "done")
            {
                marker = new Border
                {
                    Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Pal.GreenSoft,
                    Child = Ui.Icon(Ico.Check, 12, Pal.Green)
                };
            }
            else if (status == "active") marker = Ui.Spinner(15);
            else if (status == "failed") marker = Ui.Icon(Ico.Warning, 15, Pal.RedInk);
            else marker = new Ellipse { Width = 9, Height = 9, Stroke = Pal.B("B8C5C9"), StrokeThickness = 1.5 };
            marker.VerticalAlignment = VerticalAlignment.Center;

            var labelColor = status switch { "done" => Pal.B("40545C"), "active" => Pal.Ink, "failed" => Pal.RedInk, _ => Pal.B("93A2A7") };
            var labelStack = Ui.V(0, Ui.T(label, 14, labelColor, status is "active" or "failed" ? FontWeights.SemiBold : FontWeights.Normal, wrap: true));
            if (status == "active" && !string.IsNullOrWhiteSpace(f.ActiveMessage))
                labelStack.Children.Add(Ui.T(f.ActiveMessage, 11.5, Pal.Muted, wrap: true, margin: new Thickness(0, 2, 0, 0)));

            var timeText = status == "done" ? (!string.IsNullOrWhiteSpace(rt?.Duration) ? rt!.Duration : step.TimeHint) : "";
            var rowGrid = Ui.GridCols(Ui.Px(26), Ui.Star(), Ui.Auto());
            Ui.Put(rowGrid, marker, 0, 0);
            Ui.Put(rowGrid, labelStack, 1, 0, margin: new Thickness(9, 0, 0, 0));
            if (!string.IsNullOrWhiteSpace(timeText))
                Ui.Put(rowGrid, Ui.T(timeText, 11, Pal.Faint, wrap: false, align: TextAlignment.Right), 2, 0);

            var rowBg = status == "active" ? Pal.AccentSoft : status == "failed" ? Pal.RedSoft : Brushes.Transparent;
            list.Children.Add(new Border { Background = rowBg, CornerRadius = new CornerRadius(9), Padding = new Thickness(11, 9, 11, 9), Child = rowGrid });
        }
        var progressCard = Ui.Card(Ui.V(0, track, list), padding: new Thickness(0), margin: new Thickness(0));
        inner.Children.Add(progressCard);

        // Foot
        var hint = Ui.H(7, Ui.Icon(Ico.Clock, 14, Pal.Accent), Ui.T("This can take 1–3 minutes. Keep the printer turned on.", 12.5, Pal.Muted, wrap: true));
        hint.VerticalAlignment = VerticalAlignment.Center;
        var detailsBtn = Ui.Btn(f.DetailsOpen ? "Hide details" : "Details", "BtnGhost", () => { f.DetailsOpen = !f.DetailsOpen; RenderAll(); },
            icon: Ico.List, minHeight: 34, fontSize: 12.5, padding: new Thickness(11, 0, 11, 0));
        var cancelBtn = Ui.Btn(f.CancelRequested ? "Stopping after this step..." : "Cancel", "BtnSecondary", OnCancelFlow,
            enabled: f.CancelAllowed && !f.CancelRequested, minHeight: 34, fontSize: 12.5, padding: new Thickness(11, 0, 11, 0),
            tip: !f.CancelAllowed && !f.CancelRequested ? "Windows cannot stop this step safely." : null);
        var footActions = Ui.H(7, detailsBtn, cancelBtn);
        var foot = Ui.GridCols(Ui.Star(), Ui.Auto());
        Ui.Put(foot, hint, 0, 0);
        Ui.Put(foot, footActions, 1, 0);
        foot.Margin = new Thickness(0, 12, 0, 0);
        inner.Children.Add(foot);

        if (f.DetailsOpen)
        {
            var log = new StackPanel { Orientation = Orientation.Vertical };
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                f.Steps.TryGetValue(i, out var rt);
                var status = rt?.Status ?? "pending";
                var tag = status switch { "done" => "OK", "active" => "RUN", "failed" => "FAIL", _ => "—" };
                var tagColor = status switch { "done" => Pal.GreenInk, "active" => Pal.AccentStrong, "failed" => Pal.RedInk, _ => Pal.B("96A5AA") };
                var techText = rt != null && !string.IsNullOrWhiteSpace(rt.Technical) ? rt.Technical : step.Technical;
                var g = Ui.GridCols(Ui.Px(56), Ui.Px(46), Ui.Star());
                Ui.Put(g, Ui.T($"12:04:{8 + i:00}", 11, Pal.B("8A9A9F"), wrap: false, mono: true), 0, 0);
                Ui.Put(g, Ui.T(tag, 11, tagColor, FontWeights.SemiBold, wrap: false, mono: true), 1, 0);
                Ui.Put(g, Ui.T(techText, 11, Pal.B("3A4E56"), wrap: true, mono: true), 2, 0);
                g.Margin = new Thickness(0, 0, 0, 1);
                log.Children.Add(g);
            }
            var logScroll = Ui.Scroll(log, padding: new Thickness(0, 0, 6, 0));
            logScroll.MaxHeight = 132;
            var logHead = Ui.GridCols(Ui.Star(), Ui.Auto());
            Ui.Put(logHead, Ui.T("Technical details", 11.5, Pal.B("4A5F67"), FontWeights.SemiBold, wrap: false), 0, 0);
            var modeName = f.Mode switch { FlowMode.Fix => "fix", FlowMode.RemoveOnly => "removeOnly", FlowMode.Reinstall => "reinstall", FlowMode.Install => "install", _ => "rollback" };
            Ui.Put(logHead, Ui.T($"{p.Id} · {modeName}", 10.5, Pal.Muted, wrap: false, mono: true), 1, 0);
            logHead.Margin = new Thickness(0, 0, 0, 7);
            var tech = new Border
            {
                Background = Pal.B("F1F4F5"), BorderBrush = Pal.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11),
                Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 12, 0, 0), Child = Ui.V(0, logHead, logScroll)
            };
            inner.Children.Add(tech);
        }

        var scroll = Ui.Scroll(inner, padding: new Thickness(6, 2, 6, 6));
        scroll.Margin = new Thickness(24, 0, 24, 18);
        return scroll;
    }

    // ---------- Step 3: Done ----------

    private static string UnsupportedMessage(string setting)
    {
        if (setting.Contains("Duplex", StringComparison.OrdinalIgnoreCase)) return "Duplex was not restored because the new driver does not offer it.";
        if (setting.Contains("Paper", StringComparison.OrdinalIgnoreCase)) return "Paper size was not restored because the new driver does not offer it.";
        if (setting.Contains("Color", StringComparison.OrdinalIgnoreCase)) return "Color was not restored because the new driver does not offer it.";
        if (setting.Contains("Collate", StringComparison.OrdinalIgnoreCase)) return "Collate was not restored because the new driver does not offer it.";
        return $"{setting} was not restored because the new driver does not offer it.";
    }

    private List<(string Text, string Note, string Tone)> BuildDoneRows(FixPlan plan, FlowState f)
    {
        var rows = new List<(string, string, string)>();
        var result = f.LastResult;
        if (plan.IsInstall)
        {
            rows.Add(($"Printer added at {plan.TargetIp}", plan.QueueRenamed ? $"Named {plan.TargetQueueName}." : "", "ok"));
            var actual = f.DonePrinter;
            var dName = plan.IppInstall
                ? (!string.IsNullOrWhiteSpace(actual?.Driver?.Name) ? actual!.Driver.Name : "Microsoft IPP Class Driver")
                : (!string.IsNullOrWhiteSpace(plan.Driver?.DisplayName) ? plan.Driver!.DisplayName : (actual?.Driver?.Name ?? ""));
            var dVer = plan.IppInstall ? (actual?.Driver?.Version ?? "") : (plan.Driver?.Version ?? "");
            var dNote = plan.IppInstall ? "The Windows IPP driver is built in. Some extra printer features may not be shown."
                : plan.Driver?.Source == DriverSourceKind.Manual ? "Installed from the folder you chose."
                : plan.Driver?.NeedsDownload == true ? "Downloaded from the online driver list and installed."
                : "";
            rows.Add((string.IsNullOrWhiteSpace(dVer) ? $"Driver: {dName}" : $"Driver: {dName}, version {dVer}", dNote, "ok"));
            rows.Add(("No other printer on this PC was changed", "", "ok"));
            return rows;
        }
        string addText;
        if (plan.IsConnection)
            addText = $"Printer connection restored to {plan.SharePath ?? plan.Printer.SharePath ?? ""}";
        else if (plan.IsUsb)
            addText = "Printer added again on the same USB port";
        else if (!string.IsNullOrWhiteSpace(plan.TargetIp))
            addText = $"Printer added at {plan.TargetIp}";
        else
            addText = "Printer added again";
        rows.Add((addText, "", "ok"));

        if (plan.IsConnection)
        {
            rows.Add(("Paper, duplex, and color settings restored", "", "ok"));
            rows.Add(($"Driver: stays on {plan.Printer.SharedFrom}. Nothing was installed on this PC.", "", "ok"));
            return rows;
        }

        var shared = plan.IsReinstall ? (plan.Snapshot?.Queue.Shared ?? false) : plan.Printer.Shared;
        var shareName = plan.IsReinstall ? (plan.Snapshot?.Queue.ShareName ?? "") : plan.Printer.ShareName;
        var note = shared ? $"Shared again as {shareName}." : "";
        if (result != null && result.UnsupportedSettings.Count > 0)
        {
            var unsupported = string.Join(" ", result.UnsupportedSettings.Select(UnsupportedMessage));
            note = string.IsNullOrWhiteSpace(note) ? unsupported : note + " " + unsupported;
        }
        rows.Add((shared ? "Duplex, paper size, color, and sharing restored" : "Duplex, paper size, and color settings restored", note, "ok"));

        var d = plan.Driver;
        var display = d?.DisplayName;
        var version = d?.Version;
        if (string.IsNullOrWhiteSpace(display)) display = plan.Printer.Driver.Name;
        if (string.IsNullOrWhiteSpace(version)) version = plan.Printer.Driver.Version;
        var dnote = d?.Source == DriverSourceKind.Saved ? "The saved driver was kept."
            : d?.Source == DriverSourceKind.Manual ? "Installed from the folder you chose."
            : "";
        rows.Add(($"Driver: {display}, version {version}", dnote, "ok"));
        if (plan.IsMultifunction)
        {
            if (plan.ScannerNames.Count > 0)
                rows.Add(($"Scanner: {string.Join(", ", plan.ScannerNames)} stays in place", "PrinterTool did not change scanner drivers or software.", "ok"));
            else if (!plan.ScannerCheckOk)
                rows.Add(("Scanner: not checked", "PrinterTool did not change scanner drivers or software.", "ok"));
            else
                rows.Add(("Scanner: no matching scanner was found", ScannerHint(plan), "warn"));
        }
        return rows;
    }

    private FrameworkElement DoneTestArea(FlowState f)
    {
        if (f.TestState == "asking")
        {
            var title = Ui.V(0,
                Ui.T("Did paper come out?", 14, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 2)),
                Ui.T("Windows sent a test page to the printer.", 12.5, Pal.Muted, wrap: true));
            var choices = Ui.H(8,
                Ui.Btn("Paper came out", "BtnPrimary", () => _ = TestFeedbackAsync("came-out")),
                Ui.Btn("Nothing came out", "BtnSecondary", () => _ = TestFeedbackAsync("nothing")),
                Ui.Btn("It printed wrong", "BtnSecondary", () => _ = TestFeedbackAsync("wrong")));
            choices.Margin = new Thickness(0, 11, 0, 0);
            return Ui.Card(Ui.V(0, title, choices), padding: new Thickness(17, 15, 17, 15), margin: new Thickness(0, 0, 0, 14));
        }
        if (f.TestState == "passed")
        {
            var passed = Ui.H(8, Ui.Icon(Ico.Check, 15, Pal.GreenInk), Ui.T("Test page sent. Paper came out.", 13, Pal.GreenInk, FontWeights.SemiBold, wrap: true));
            passed.HorizontalAlignment = HorizontalAlignment.Center;
            passed.Margin = new Thickness(0, 0, 0, 12);
            return passed;
        }
        if (f.TestState == "issue")
        {
            var nothing = f.TestIssue == "nothing";
            var copy = nothing
                ? "Check that the printer is turned on, has paper, and is connected to the network. Then try again."
                : "Check the paper size and color settings. The printer may still be using an old setting that the new driver does not support.";
            var title = Ui.V(0,
                Ui.T(nothing ? "Nothing came out" : "It printed wrong", 14, Pal.Ink, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 2)),
                Ui.T(copy, 12.5, Pal.Muted, wrap: true));
            var actions = Ui.H(8,
                Ui.Btn("Print again", "BtnSecondary", () => _ = PrintTestAsync(), minHeight: 34, fontSize: 12.5, padding: new Thickness(11, 0, 11, 0)),
                Ui.Btn("View details", "BtnSecondary", () => { if (f.DonePrinter != null) OpenDrawer(f.DonePrinter); }, minHeight: 34, fontSize: 12.5, padding: new Thickness(11, 0, 11, 0)),
                f.Plan?.IsInstall == true ? null : Ui.Link("Roll back if something is wrong", () => _ = RequestDoneRollbackAsync(), muted: true, size: 13));
            actions.Margin = new Thickness(0, 11, 0, 0);
            return Ui.Card(Ui.V(0, title, actions), background: Pal.B("FCF6EC"), border: Pal.AmberLine, padding: new Thickness(17, 15, 17, 15), margin: new Thickness(0, 0, 0, 14));
        }

        var stack = new StackPanel { Orientation = Orientation.Vertical };
        if (f.TestState == "failed" && !string.IsNullOrWhiteSpace(f.TestError))
        {
            var err = Ui.T(f.TestError, 12.5, Pal.RedInk, align: TextAlignment.Center, margin: new Thickness(0, 0, 0, 6));
            stack.Children.Add(err);
        }
        var t = Ui.T("Print a test page to check the printer.", 13, Pal.Muted, align: TextAlignment.Center, margin: new Thickness(0, 0, 0, 12));
        stack.Children.Add(t);
        return stack;
    }

    private FrameworkElement BuildDone()
    {
        var f = _flow;
        var plan = f?.Plan;
        if (f == null || plan == null) return new Grid();
        var p = plan.Printer;
        var titleName = string.IsNullOrWhiteSpace(f.DoneTitleName) ? p.Name : f.DoneTitleName;
        var titleText = plan.IsReinstall ? $"{titleName} is added again" : $"{titleName} is ready to use";
        var sub = plan.IsConnection ? "The printer connection is back in place."
            : plan.IsReinstall ? "Its saved driver and settings are back in place."
            : plan.IsInstall ? "The printer is added to this PC. Print a test page to check it."
            : "The printer is added and its settings are back in place.";

        var inner = new StackPanel { MaxWidth = 660, HorizontalAlignment = HorizontalAlignment.Stretch };

        // Hero
        var badgeGrid = new Grid { Width = 72, Height = 72, HorizontalAlignment = HorizontalAlignment.Center };
        badgeGrid.Children.Add(new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(36), Background = Pal.B("F0F7F2") });
        badgeGrid.Children.Add(new Border { Width = 58, Height = 58, CornerRadius = new CornerRadius(29), Background = Pal.GreenSoft, Child = Ui.Icon(Ico.Check, 26, Pal.Green) });
        var hero = Ui.V(0,
            badgeGrid,
            Ui.T(titleText, 26, Pal.Ink, FontWeights.SemiBold, align: TextAlignment.Center, focusable: true, margin: new Thickness(0, 12, 0, 0)),
            Ui.T(sub, 13, Pal.Muted, align: TextAlignment.Center, margin: new Thickness(0, 5, 0, 0)));
        if (_focusNext && hero.Children.Count > 1 && hero.Children[1] is TextBlock heroTitle) _focusTarget = heroTitle;
        inner.Children.Add(hero);

        // Done card
        var rows = BuildDoneRows(plan, f);
        var rowPanel = new StackPanel { Orientation = Orientation.Vertical };
        for (var i = 0; i < rows.Count; i++)
        {
            var warnRow = rows[i].Tone == "warn";
            var ic = Ui.Icon(warnRow ? Ico.Warning : Ico.Check, 17, warnRow ? Pal.Amber : Pal.Green);
            ic.VerticalAlignment = VerticalAlignment.Top;
            ic.Margin = new Thickness(0, 2, 0, 0);
            var textStack = Ui.V(0, Ui.T(rows[i].Text, 13.5, Pal.B("293B42"), wrap: true));
            if (!string.IsNullOrWhiteSpace(rows[i].Note))
                textStack.Children.Add(Ui.T(rows[i].Note, 12, Pal.Muted, wrap: true, margin: new Thickness(0, 1, 0, 0)));
            var g = Ui.GridCols(Ui.Px(22), Ui.Star());
            Ui.Put(g, ic, 0, 0);
            Ui.Put(g, textStack, 1, 0, margin: new Thickness(10, 0, 0, 0));
            rowPanel.Children.Add(new Border
            {
                Padding = new Thickness(0, 11, 0, 11), BorderBrush = Pal.LineSoft,
                BorderThickness = new Thickness(0, 0, 0, i < rows.Count - 1 ? 1 : 0), Child = g
            });
        }
        var card = Ui.Card(rowPanel, padding: new Thickness(19, 4, 19, 4), margin: new Thickness(0, 16, 0, 15));
        inner.Children.Add(card);

        inner.Children.Add(DoneTestArea(f));

        if (f.LastResult?.RebootNeeded == true)
        {
            var reboot = Ui.H(8,
                Ui.T("Windows needs a restart to finish.", 12.5, Pal.AmberInk, FontWeights.SemiBold, wrap: true),
                Ui.Btn("Restart later", "BtnSecondary", () => _ = GoMainAsync(), minHeight: 34, fontSize: 12.5, padding: new Thickness(11, 0, 11, 0)));
            reboot.HorizontalAlignment = HorizontalAlignment.Center;
            reboot.Margin = new Thickness(0, 0, 0, 12);
            inner.Children.Add(reboot);
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var showPrint = f.TestState is "idle" or "failed";
        if (showPrint)
        {
            var printBtn = Ui.Btn("Print test page", "BtnPrimary", () => _ = PrintTestAsync(), enabled: !_testBusy, icon: Ico.Printer,
                minHeight: 44, fontSize: 14, padding: new Thickness(20, 0, 20, 0));
            actions.Children.Add(printBtn);
        }
        var doneBtn = Ui.Btn("Done", f.TestState == "idle" || f.TestState == "failed" ? "BtnSecondary" : "BtnPrimary", () => _ = GoMainAsync(),
            minHeight: 44, fontSize: 14, padding: new Thickness(20, 0, 20, 0));
        if (actions.Children.Count > 0) doneBtn.Margin = new Thickness(9, 0, 0, 0);
        actions.Children.Add(doneBtn);
        inner.Children.Add(actions);

        if (!plan.IsInstall && f.TestState is "idle" or "passed")
        {
            var rb = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 11, 0, 0) };
            rb.Children.Add(Ui.Link("Roll back if something is wrong", () => _ = RequestDoneRollbackAsync(), muted: true));
            inner.Children.Add(rb);
        }

        var scroll = Ui.Scroll(inner, padding: new Thickness(6, 2, 6, 6));
        scroll.Margin = new Thickness(24, 0, 24, 18);
        return scroll;
    }

    // ---------- Step 4: Needs help ----------

    private static (string What, string State) HelpCopy(PrinterQueue p, FlowState f)
    {
        var code = f.LastResult?.ErrorCode ?? "";
        if (code == "SpoolerConsent") return ("A print job is stuck and will not cancel.", "Nothing else was changed on this PC.");
        if (f.Mode == FlowMode.Install)
        {
            if (code == "QueueExists") return ("A printer with this name already exists on this PC.", "Close and select Find printers to see the current list, or try again.");
            return ("The printer could not be added.", "The printer is not added on this PC right now.");
        }
        if (code == "QueueExists") return ("This printer is already installed.", "Use More options to roll back and replace it, or try again.");
        if (code == "WsdPortMissing") return ("Windows network discovery must reconnect this printer first.", "PrinterTool cannot recreate the discovery port by itself.");
        if (code == "UsbPortMissing") return ("The USB port is not available.", "Keep the printer turned on and connected by USB, then try again.");
        if (code == "Blocked") return ("This repair cannot start yet.", string.IsNullOrWhiteSpace(f.LastResult?.ErrorMessage) ? "Check the printer and try again." : f.LastResult!.ErrorMessage);
        if (f.Mode == FlowMode.RemoveOnly) return ("The printer could not be removed cleanly.", "Some printer items may still be on this PC.");
        if (f.Mode == FlowMode.Reinstall) return ("The saved driver could not be installed.", "The printer is not added on this PC right now.");
        if (f.Mode == FlowMode.Rollback) return ("The old printer settings could not be restored.", "The printer is still not ready.");
        if (p.Connection == ConnectionKind.SharedFromAnotherPc) return ("The printer connection could not be restored.", "The printer is not connected on this PC right now.");
        return ("The new driver could not be installed.", "The printer queue is not available right now.");
    }

    private FrameworkElement HelpLogLine(string time, string tag, string kind, string text)
    {
        var color = kind == "fail" ? Pal.RedInk : kind == "ok" ? Pal.GreenInk : Pal.AccentStrong;
        var g = Ui.GridCols(Ui.Px(56), Ui.Px(46), Ui.Star());
        Ui.Put(g, Ui.T(time, 11, Pal.B("8A9A9F"), wrap: false, mono: true), 0, 0);
        Ui.Put(g, Ui.T(tag, 11, color, FontWeights.SemiBold, wrap: false, mono: true), 1, 0);
        Ui.Put(g, Ui.T(text, 11, Pal.B("3A4E56"), wrap: true, mono: true), 2, 0);
        g.Margin = new Thickness(0, 0, 0, 1);
        return g;
    }

    private FrameworkElement BuildHelp()
    {
        var f = _flow;
        var plan = f?.Plan;
        if (f == null || plan == null) return new Grid();
        var p = FindPrinter(f.PrinterId) ?? plan.Printer;
        var copy = HelpCopy(p, f);
        var result = f.LastResult;

        var inner = new StackPanel { MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Stretch };

        var badge = new Border
        {
            Width = 48, Height = 48, CornerRadius = new CornerRadius(13), Background = Pal.RedSoft,
            VerticalAlignment = VerticalAlignment.Center, Child = Ui.Icon(Ico.Warning, 23, Pal.RedInk)
        };
        var heroText = Ui.V(0,
            Ui.T("PrinterTool could not finish", 26, Pal.Ink, FontWeights.SemiBold, focusable: true),
            Ui.T("Nothing else will change until you choose what to do.", 13, Pal.Muted, margin: new Thickness(0, 3, 0, 0)));
        if (_focusNext && heroText.Children.Count > 0 && heroText.Children[0] is TextBlock ht) _focusTarget = ht;
        var hero = Ui.H(13, badge, heroText);
        hero.Margin = new Thickness(0, 4, 0, 15);
        inner.Children.Add(hero);

        var helpRows = new StackPanel { Orientation = Orientation.Vertical };
        void AddRow(string label, string value, bool strong, bool last = false)
        {
            var lg = Ui.T(label, 12.5, Pal.Muted, wrap: true);
            lg.VerticalAlignment = VerticalAlignment.Top;
            lg.Margin = new Thickness(0, 1, 0, 0);
            var vg = Ui.T(value, 13.5, Pal.B("293B42"), strong ? FontWeights.SemiBold : FontWeights.Normal, wrap: true);
            var rg = Ui.GridCols(Ui.Px(116), Ui.Star());
            Ui.Put(rg, lg, 0, 0);
            Ui.Put(rg, vg, 1, 0, margin: new Thickness(14, 0, 0, 0));
            helpRows.Children.Add(new Border { Padding = new Thickness(0, 11, 0, 11), BorderBrush = Pal.LineSoft, BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1), Child = rg });
        }
        AddRow("What happened", copy.What, true);
        AddRow("Your printer", copy.State, false);
        if (f.Mode == FlowMode.Install) AddRow("This PC", "No other printer was changed.", true, last: true);
        else AddRow("Saved settings", "Safe in PrinterTool snapshots.", true, last: true);
        inner.Children.Add(Ui.Card(helpRows, padding: new Thickness(19, 4, 19, 4), margin: new Thickness(0, 0, 0, 14)));

        var actions = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
        void AddAction(UIElement el, double right = 9)
        {
            el.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, right, 8));
            actions.Children.Add(el);
        }
        if (f.Mode == FlowMode.Install)
        {
            AddAction(Ui.Btn("Try again", "BtnPrimary", () => _ = HelpRetryAsync(), minHeight: 44, fontSize: 14, padding: new Thickness(20, 0, 20, 0)));
        }
        else
        {
            AddAction(Ui.Btn("Roll back now", "BtnPrimary", () => _ = HelpRollbackAsync(), minHeight: 44, fontSize: 14, padding: new Thickness(20, 0, 20, 0)));
            AddAction(Ui.Btn("Try again", "BtnSecondary", () => _ = HelpRetryAsync(), minHeight: 44, fontSize: 14, padding: new Thickness(20, 0, 20, 0)));
            if (f.Mode == FlowMode.Rollback)
                AddAction(Ui.Btn("Save support file", "BtnSecondary", () => _ = SaveSupportFileAsync(), minHeight: 44, fontSize: 14, padding: new Thickness(20, 0, 20, 0)));
        }
        inner.Children.Add(actions);

        var secondary = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-3, 0, 0, 0) };
        void AddSecondary(UIElement el)
        {
            el.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 4, 6));
            secondary.Children.Add(el);
        }
        AddSecondary(Ui.Btn(f.SupportOpen ? "Hide details" : "View details", "BtnGhost", () => { f.SupportOpen = !f.SupportOpen; RenderAll(); }, minHeight: 34, fontSize: 12.5, padding: new Thickness(11, 0, 11, 0)));
        AddSecondary(Ui.Btn("Close", "BtnGhost", () => _ = (f.Mode == FlowMode.Install ? BackFromFlowAsync() : GoMainAsync()), minHeight: 34, fontSize: 12.5, padding: new Thickness(11, 0, 11, 0)));
        inner.Children.Add(secondary);

        if (f.SupportOpen)
        {
            var logPanel = new StackPanel { Orientation = Orientation.Vertical };
            var idx = f.FailedAt >= 0 ? f.FailedAt : Math.Max(0, result?.FailedStepIndex ?? 0);
            var entries = result?.Journal?.Entries ?? new List<JournalEntry>();
            foreach (var e in entries.Where(e => e.Index <= idx).OrderBy(e => e.Index))
            {
                var failed = e.Index == idx;
                var text = e.Operation;
                if (failed)
                {
                    if (!string.IsNullOrWhiteSpace(result?.ErrorMessage)) text += $" → {result!.ErrorMessage}";
                }
                else if (!string.IsNullOrWhiteSpace(e.Result)) text += $" → {e.Result}";
                logPanel.Children.Add(HelpLogLine(e.StartedAt.ToLocalTime().ToString("HH:mm:ss"), failed ? "FAIL" : "OK", failed ? "fail" : "ok", text));
            }
            if (logPanel.Children.Count == 0)
            {
                var stepDef = plan.ProgressSteps.ElementAtOrDefault(Math.Min(idx, Math.Max(0, plan.ProgressSteps.Count - 1)));
                var text = stepDef?.Technical ?? "Start";
                if (!string.IsNullOrWhiteSpace(result?.ErrorMessage)) text += $" → {result!.ErrorMessage}";
                logPanel.Children.Add(HelpLogLine("12:04:08", "FAIL", "fail", text));
            }
            var failedKey = entries.FirstOrDefault(e => e.Index == idx)?.StepId
                            ?? plan.ProgressSteps.ElementAtOrDefault(Math.Min(idx, Math.Max(0, plan.ProgressSteps.Count - 1)))?.Key
                            ?? "step";
            var installHelp = f.Mode == FlowMode.Install;
            logPanel.Children.Add(HelpLogLine($"12:04:{8 + idx + 1:00}", installHelp ? "STOP" : "KEEP", "fail", installHelp
                ? $"try again from the {failedKey} step; no other printer was changed"
                : $"journal.json → failed at {failedKey}; snapshot kept; no settings deleted"));

            var logHead = Ui.GridCols(Ui.Star(), Ui.Auto());
            Ui.Put(logHead, Ui.T("Technical details", 11.5, Pal.B("4A5F67"), FontWeights.SemiBold, wrap: false), 0, 0);
            Ui.Put(logHead, Ui.T(installHelp ? "install · no snapshot" : "journal.json · snapshot kept", 10.5, Pal.Muted, wrap: false, mono: true), 1, 0);
            logHead.Margin = new Thickness(0, 0, 0, 7);
            var logScroll = Ui.Scroll(logPanel);
            logScroll.MaxHeight = 132;
            inner.Children.Add(new Border
            {
                Background = Pal.B("F1F4F5"), BorderBrush = Pal.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11),
                Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 12, 0, 0), Child = Ui.V(0, logHead, logScroll)
            });
        }

        var scroll = Ui.Scroll(inner, padding: new Thickness(6, 2, 6, 6));
        scroll.Margin = new Thickness(24, 0, 24, 18);
        return scroll;
    }
}
