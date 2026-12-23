using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using PrinterTool.Core.Models;

namespace PrinterTool.App;

internal static class Pal
{
    public static readonly SolidColorBrush Ink = B("#18262C");
    public static readonly SolidColorBrush Body = B("#35474E");
    public static readonly SolidColorBrush BodyDark = B("#293B42");
    public static readonly SolidColorBrush Muted = B("#5E7077");
    public static readonly SolidColorBrush Faint = B("#89989D");
    public static readonly SolidColorBrush Line = B("#DCE3E5");
    public static readonly SolidColorBrush LineSoft = B("#EDF1F2");
    public static readonly SolidColorBrush LineStrong = B("#C7D2D5");
    public static readonly SolidColorBrush Window = B("#FAFBFB");
    public static readonly SolidColorBrush Surface = B("#FFFFFF");
    public static readonly SolidColorBrush SurfaceSoft = B("#F2F5F5");
    public static readonly SolidColorBrush Accent = B("#175D73");
    public static readonly SolidColorBrush AccentHover = B("#104B5E");
    public static readonly SolidColorBrush AccentStrong = B("#124F62");
    public static readonly SolidColorBrush AccentSoft = B("#E7F1F3");
    public static readonly SolidColorBrush Green = B("#23704B");
    public static readonly SolidColorBrush GreenInk = B("#1D6241");
    public static readonly SolidColorBrush GreenSoft = B("#E7F3EC");
    public static readonly SolidColorBrush Amber = B("#A86312");
    public static readonly SolidColorBrush AmberInk = B("#8A5010");
    public static readonly SolidColorBrush AmberSoft = B("#FBF1E3");
    public static readonly SolidColorBrush AmberLine = B("#EAD8BC");
    public static readonly SolidColorBrush Red = B("#A83B2F");
    public static readonly SolidColorBrush RedInk = B("#923327");
    public static readonly SolidColorBrush RedSoft = B("#FBEDEB");
    public static readonly SolidColorBrush RedLine = B("#EFD1CC");
    public static readonly SolidColorBrush SlateInk = B("#526A75");
    public static readonly SolidColorBrush GrayInk = B("#65757B");
    public static readonly SolidColorBrush Focus = B("#2C87A7");
    public static readonly SolidColorBrush Backdrop = B("#47101F25");
    public static readonly SolidColorBrush DarkBar = B("#17262C");

    public static SolidColorBrush B(string hex)
    {
        if (!hex.StartsWith('#')) hex = "#" + hex;
        var c = (Color)ColorConverter.ConvertFromString(hex);
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}

internal static class Ico
{
    public const string Printer = "\uE749";
    public const string Refresh = "\uE72C";
    public const string ChevronRight = "\uE76C";
    public const string ChevronDown = "\uE70D";
    public const string ChevronUp = "\uE70E";
    public const string Check = "\uE73E";
    public const string Warning = "\uE7BA";
    public const string Close = "\uE711";
    public const string Info = "\uE946";
    public const string Globe = "\uE774";
    public const string Usb = "\uE88E";
    public const string Share = "\uE72D";
    public const string Folder = "\uE8B7";
    public const string Download = "\uE896";
    public const string Back = "\uE72B";
    public const string List = "\uE8FD";
    public const string Undo = "\uE7A7";
    public const string Clock = "\uE823";
    public const string Shield = "\uE83D";
    public const string Monitor = "\uE7F4";
    public const string Wrench = "\uE90F";
    public const string Power = "\uE7E8";
    public const string Search = "\uE721";
    public const string Save = "\uE74E";
    public const string Network = "\uE968";
    public const string Add = "\uE710";
}

internal static class Ui
{
    public static readonly FontFamily Sans = new("Segoe UI");
    public static readonly FontFamily Mono = new("Consolas");
    public static readonly FontFamily Icons = new("Segoe MDL2 Assets");

    public static TextBlock T(string text, double size = 14, Brush? color = null, FontWeight? weight = null, bool wrap = true,
        Thickness? margin = null, bool trim = false, bool mono = false, TextAlignment align = TextAlignment.Left, bool focusable = false)
    {
        var tb = new TextBlock
        {
            Text = text ?? "",
            FontFamily = mono ? Mono : Sans,
            FontSize = size,
            Foreground = color ?? Pal.Ink,
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = trim ? TextTrimming.CharacterEllipsis : TextTrimming.None,
            Margin = margin ?? new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = align,
            Focusable = focusable
        };
        if (focusable) tb.FocusVisualStyle = null;
        return tb;
    }

    public static Run R(string text, Brush? color = null, FontWeight? weight = null, double? size = null, bool mono = false, bool underline = false)
    {
        var run = new Run(text ?? "")
        {
            Foreground = color ?? Pal.Ink,
            FontWeight = weight ?? FontWeights.Normal,
            FontFamily = mono ? Mono : Sans
        };
        if (size.HasValue) run.FontSize = size.Value;
        if (underline) run.TextDecorations = TextDecorations.Underline;
        return run;
    }

    public static TextBlock Rich(double size, Brush color, FontWeight weight, params Inline[] inlines)
    {
        var tb = new TextBlock
        {
            FontFamily = Sans,
            FontSize = size,
            Foreground = color,
            FontWeight = weight,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var i in inlines) tb.Inlines.Add(i);
        return tb;
    }

    public static StackPanel V(double gap, params UIElement?[] items)
    {
        var panel = new StackPanel { Orientation = Orientation.Vertical };
        var first = true;
        foreach (var item in items)
        {
            if (item == null) continue;
            if (item is FrameworkElement fe && !first) fe.Margin = new Thickness(fe.Margin.Left, fe.Margin.Top + gap, fe.Margin.Right, fe.Margin.Bottom);
            panel.Children.Add(item);
            first = false;
        }
        return panel;
    }

    public static StackPanel H(double gap, params UIElement?[] items)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var first = true;
        foreach (var item in items)
        {
            if (item == null) continue;
            if (item is FrameworkElement fe && !first) fe.Margin = new Thickness(fe.Margin.Left + gap, fe.Margin.Top, fe.Margin.Right, fe.Margin.Bottom);
            panel.Children.Add(item);
            first = false;
        }
        return panel;
    }

    public static WrapPanel Wrap(double gap, params UIElement?[] items)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var item in items)
        {
            if (item == null) continue;
            if (item is FrameworkElement fe) fe.Margin = new Thickness(fe.Margin.Left, fe.Margin.Top, fe.Margin.Right + gap, fe.Margin.Bottom + 8);
            panel.Children.Add(item);
        }
        return panel;
    }

    public static GridLength Auto() => GridLength.Auto;
    public static GridLength Star(double weight = 1) => new(weight, GridUnitType.Star);
    public static GridLength Px(double px) => new(px, GridUnitType.Pixel);

    public static Grid GridCols(params GridLength[] cols)
    {
        var g = new Grid();
        foreach (var c in cols) g.ColumnDefinitions.Add(new ColumnDefinition { Width = c });
        return g;
    }

    public static Grid GridRows(params GridLength[] rows)
    {
        var g = new Grid();
        foreach (var r in rows) g.RowDefinitions.Add(new RowDefinition { Height = r });
        return g;
    }

    public static T Put<T>(T grid, UIElement child, int col, int row, int colSpan = 1, int rowSpan = 1, Thickness? margin = null) where T : Grid
    {
        Grid.SetColumn(child, col);
        Grid.SetRow(child, row);
        if (colSpan > 1) Grid.SetColumnSpan(child, colSpan);
        if (rowSpan > 1) Grid.SetRowSpan(child, rowSpan);
        if (margin.HasValue && child is FrameworkElement fe) fe.Margin = margin.Value;
        grid.Children.Add(child);
        return grid;
    }

    public static TextBlock Icon(string glyph, double size = 18, Brush? color = null)
    {
        return new TextBlock
        {
            Text = glyph,
            FontFamily = Icons,
            FontSize = size,
            Foreground = color ?? Pal.Body,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
    }

    public static Button Btn(string text, string styleKey, Action onClick, bool enabled = true, string? icon = null, bool iconRight = false,
        double? minHeight = null, double? fontSize = null, Thickness? padding = null, string? tip = null, Brush? foreground = null)
    {
        var btn = new Button { Style = (Style)Application.Current.FindResource(styleKey) };
        if (foreground != null) btn.Foreground = foreground;
        var fg = foreground ?? Pal.Ink;
        TextBlock BindForeground(TextBlock tb)
        {
            tb.ClearValue(TextBlock.ForegroundProperty);
            tb.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            return tb;
        }
        if (icon != null)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var ic = BindForeground(Icon(icon, 16, fg));
            ic.Margin = iconRight ? new Thickness(6, 0, 0, 0) : new Thickness(0, 0, 7, 0);
            var tx = BindForeground(T(text, fontSize ?? 13.5, fg, FontWeights.SemiBold, wrap: false));
            if (iconRight) { content.Children.Add(tx); content.Children.Add(ic); }
            else { content.Children.Add(ic); content.Children.Add(tx); }
            btn.Content = content;
        }
        else
        {
            btn.Content = BindForeground(T(text, fontSize ?? 13.5, fg, FontWeights.SemiBold, wrap: false));
        }
        AutomationProperties.SetName(btn, text);
        btn.IsEnabled = enabled;
        if (minHeight.HasValue) btn.MinHeight = minHeight.Value;
        if (padding.HasValue) btn.Padding = padding.Value;
        if (tip != null) btn.ToolTip = tip;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    public static Button IconButton(string glyph, Action onClick, string tip, double size = 32, double iconSize = 15, Brush? color = null)
    {
        var btn = new Button
        {
            Style = (Style)Application.Current.FindResource("BtnGhost"),
            Width = size, Height = size, MinHeight = 0, Padding = new Thickness(0),
            Content = Icon(glyph, iconSize, color ?? Pal.Muted),
            ToolTip = tip
        };
        AutomationProperties.SetName(btn, tip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    public static Button Link(string text, Action onClick, bool muted = false, double size = 13, bool enabled = true)
    {
        var style = (Style)Application.Current.FindResource(muted ? "BtnLinkMuted" : "BtnLink");
        var tb = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = muted ? FontWeights.Normal : FontWeights.SemiBold,
            TextDecorations = TextDecorations.Underline,
            TextWrapping = TextWrapping.Wrap
        };
        tb.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(Control.Foreground)) { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        tb.SetBinding(TextBlock.FontWeightProperty, new System.Windows.Data.Binding(nameof(Control.FontWeight)) { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        var btn = new Button { Style = style, Content = tb, IsEnabled = enabled, FontSize = size };
        AutomationProperties.SetName(btn, text);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    public static Border Card(UIElement? child, Brush? background = null, Brush? border = null, Thickness? padding = null, double radius = 14, Thickness? margin = null)
    {
        return new Border
        {
            Background = background ?? Pal.Surface,
            BorderBrush = border ?? Pal.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Padding = padding ?? new Thickness(0),
            Margin = margin ?? new Thickness(0),
            Child = child
        };
    }

    public static Border Box(UIElement? child, Brush background, double radius = 10, Thickness? padding = null, Brush? border = null, Thickness? margin = null)
    {
        return new Border
        {
            Background = background,
            BorderBrush = border,
            BorderThickness = border == null ? new Thickness(0) : new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Padding = padding ?? new Thickness(0),
            Child = child,
            Margin = margin ?? new Thickness(0)
        };
    }

    public static ScrollViewer Scroll(UIElement child, bool vertical = true, bool horizontal = false, Thickness? padding = null)
    {
        return new ScrollViewer
        {
            Content = child,
            VerticalScrollBarVisibility = vertical ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
            Padding = padding ?? new Thickness(0),
            Background = Brushes.Transparent,
            Focusable = false,
            CanContentScroll = false,
            PanningMode = PanningMode.VerticalOnly
        };
    }

    public static void Shadow(FrameworkElement el, double blur = 30, double opacity = 0.18, double depth = 6, double direction = 270)
    {
        el.Effect = new DropShadowEffect { BlurRadius = blur, ShadowDepth = depth, Opacity = opacity, Direction = direction, Color = Color.FromRgb(13, 27, 33) };
    }

    public static SolidColorBrush PillBackground(QueueStatus s) => s switch
    {
        QueueStatus.Attention => Pal.AmberSoft,
        QueueStatus.Stuck => Pal.RedSoft,
        QueueStatus.Offline => Pal.B("EAF0F2"),
        QueueStatus.Ready => Pal.GreenSoft,
        QueueStatus.Removed => Pal.B("EDF1F2"),
        _ => Pal.B("EDF1F2")
    };

    public static SolidColorBrush PillForeground(QueueStatus s) => s switch
    {
        QueueStatus.Attention => Pal.AmberInk,
        QueueStatus.Stuck => Pal.RedInk,
        QueueStatus.Offline => Pal.B("49636E"),
        QueueStatus.Ready => Pal.GreenInk,
        QueueStatus.Removed => Pal.B("63747A"),
        _ => Pal.B("63747A")
    };

    public static SolidColorBrush FlagBrush(QueueStatus s) => s switch
    {
        QueueStatus.Attention => Pal.AmberInk,
        QueueStatus.Stuck => Pal.RedInk,
        QueueStatus.Offline => Pal.B("4F6874"),
        QueueStatus.Ready => Pal.GreenInk,
        QueueStatus.Removed => Pal.Muted,
        _ => Pal.Muted
    };

    public static Border Pill(QueueStatus status, string label)
    {
        var fg = PillForeground(status);
        var panel = H(6, new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = fg, VerticalAlignment = VerticalAlignment.Center }, T(label, 12, fg, FontWeights.SemiBold, wrap: false));
        return new Border
        {
            Background = PillBackground(status),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(9, 4, 10, 4),
            Child = panel,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    public static FrameworkElement RadioDot(bool selected, double size = 15)
    {
        var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        g.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = size, Height = size, Fill = Brushes.White,
            Stroke = selected ? Pal.Accent : Pal.B("9FB0B5"), StrokeThickness = 1.5
        });
        if (selected)
            g.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = Pal.Accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return g;
    }

    public static FrameworkElement Spinner(double size = 15)
    {
        var g = new Grid { Width = size, Height = size };
        g.Children.Add(new System.Windows.Shapes.Ellipse { Width = size, Height = size, Stroke = Pal.B("CFE0E5"), StrokeThickness = 2 });
        var arc = new System.Windows.Shapes.Ellipse
        {
            Width = size, Height = size, Stroke = Pal.Accent, StrokeThickness = 2,
            StrokeDashArray = new DoubleCollection { 2.2, 6 }, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform()
        };
        arc.BeginAnimation(System.Windows.Shapes.Ellipse.RenderTransformProperty, null);
        var rot = (RotateTransform)arc.RenderTransform;
        rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(850)) { RepeatBehavior = RepeatBehavior.Forever });
        g.Children.Add(arc);
        return g;
    }

    public static string FriendlyDate(SnapshotRecord? snap)
    {
        if (snap == null) return "";
        var local = snap.CapturedAt.ToLocalTime();
        return local.Date == DateTime.Today ? $"Today, {local:HH:mm}" : local.ToString("d MMMM yyyy, HH:mm");
    }
}
