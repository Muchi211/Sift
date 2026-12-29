global using Microsoft.UI;
global using Microsoft.UI.Xaml;
global using Microsoft.UI.Xaml.Automation;
global using Microsoft.UI.Xaml.Controls;
global using Microsoft.UI.Xaml.Controls.Primitives;
global using Microsoft.UI.Xaml.Input;
global using Microsoft.UI.Xaml.Media;
global using Microsoft.UI.Xaml.Media.Animation;
global using Microsoft.Web.WebView2.Core;
global using Windows.System;
global using Windows.UI;
global using static Sift.Design;
global using H = Microsoft.UI.Xaml.HorizontalAlignment;
global using V = Microsoft.UI.Xaml.VerticalAlignment;
global using Key = Windows.System.VirtualKey;

namespace Sift;

internal static class Design
{
    public static readonly GridLength Auto = GridLength.Auto;
    public static GridLength Star(double n = 1) => new(n, GridUnitType.Star);
    public static GridLength Px(double n) => new(n);
    public static Color Rgb(uint rgb, byte alpha = 255) => Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    public static SolidColorBrush Brush(uint rgb, byte alpha = 255) => new(Rgb(rgb, alpha));
    public static SolidColorBrush Clear => Brush(0, 0);
    public static readonly uint[] Tints = [0x537cce, 0x25967d, 0xc48240, 0x996ec8, 0xc85d74, 0x6a7889];
    public static T Add<T>(this Grid parent, T child, int col = 0, int row = 0, int span = 1) where T : FrameworkElement
    {
        Grid.SetColumn(child, col);
        Grid.SetRow(child, row);
        if (span > 1)
            Grid.SetColumnSpan(child, span);
        parent.Children.Add(child);
        return child;
    }
    public static Grid GridOf(GridLength[]? cols = null, GridLength[]? rows = null)
    {
        var g = new Grid();
        if (cols != null)
            foreach (var n in cols)
                g.ColumnDefinitions.Add(new()
                {
                    Width = n
                });
        if (rows != null)
            foreach (var n in rows)
                g.RowDefinitions.Add(new()
                {
                    Height = n
                });
        return g;
    }
    public static StackPanel Stack(double gap = 0, bool horizontal = false) => new() { Spacing = gap, Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical };
    public static void Visible(this UIElement e, bool on) => e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    public static ScrollViewer Scroller(FrameworkElement e, bool horizontal = false) => new()
    {
        Content = e,
        HorizontalContentAlignment = H.Stretch,
        HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
        HorizontalScrollMode = horizontal ? ScrollMode.Enabled : ScrollMode.Disabled,
        VerticalScrollBarVisibility = horizontal ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
        VerticalScrollMode = horizontal ? ScrollMode.Disabled : ScrollMode.Enabled,
        ZoomMode = ZoomMode.Disabled
    };
    public static string Initial(string name) => string.IsNullOrWhiteSpace(name) ? "·" : System.Globalization.StringInfo.GetNextTextElement(name).ToUpperInvariant();
    public static bool Rtl(string text)
    {
        foreach (var ch in text)
            if (char.IsLetter(ch))
                return ch is >= '\u0590' and <= '\u08ff' or >= '\ufb50' and <= '\ufeff';
        return false;
    }
}

internal sealed partial class BrowserWindow
{
    bool Night;
    // Keep each window's brushes alive. Recolor open panels, input fields and
    // reader pages in place so switching themes preserves focus and scroll offsets.
    readonly SolidColorBrush Ground = new(), Ink = new(), Muted = new(), Faint = new(),
        Line = new(), FocusLine = new(), SuggestionFill = new(), Wash = new(), Tile = new(), Accent = new(),
        Good = new(), Warning = new(), MonogramFill = new(), SideFill = new(), ActiveTab = new(), SelectedFill = new(), ShellEdge = new();
    void UpdatePalette()
    {
        Night = root.ActualTheme == ElementTheme.Dark;
        Ground.Color = Rgb(Night ? 0x202226u : 0xffffffu);
        SideFill.Color = Rgb(Night ? 0x191b20u : 0xf0f3f7u);
        ActiveTab.Color = Rgb(Night ? 0x303641u : 0xe6ebf5u);
        SelectedFill.Color = Rgb(Night ? 0x32353du : 0xffffffu);
        ShellEdge.Color = Rgb(Night ? 0x34373eu : 0xdce1e9u);
        Ink.Color = Rgb(Night ? 0xeff1f5u : 0x171d28u);
        Muted.Color = Rgb(Night ? 0xb4b9c4u : 0x566071u);
        Faint.Color = Rgb(Night ? 0x95959bu : 0x717177u);
        Line.Color = Rgb(Night ? 0x373a42u : 0xe1e6edu);
        FocusLine.Color = Rgb(Night ? 0x617797u : 0x9fb8dbu);
        Wash.Color = Rgb(Night ? 0x30333bu : 0xeceff5u);
        Tile.Color = Rgb(Night ? 0x26282du : 0xf4f5f7u);
        Accent.Color = Rgb(Night ? 0x91b6ffu : 0x305dbdu);
        Good.Color = Rgb(Night ? 0x56d49cu : 0x187853u);
        Warning.Color = Rgb(Night ? 0xfbb873u : 0xb45309u);
        SuggestionFill.Color = Rgb(Night ? 0x233b5bu : 0xe7f1ffu);
        UpdateStartColor();
        MonogramFill.Color = Rgb(Night ? 0x39393cu : 0xe8e8eau);
        if (!Quiet) return;
        // Port of Palette.NS (Search, Design.swift). Keep the foreground
        // of small command labels a little darker for Windows text sizes.
        Ground.Color = Rgb(Night ? 0x1e222du : 0xffffffu);
        SideFill.Color = Rgb(Night ? 0x161922u : 0xf4f6fau);
        Ink.Color = Rgb(Night ? 0xf1f5feu : 0x182137u);
        Muted.Color = Rgb(Night ? 0xb3bed2u : 0x515f78u);
        Faint.Color = Rgb(Night ? 0x99a6beu : 0x636f85u);
        Line.Color = ShellEdge.Color = Rgb(Night ? 0x333949u : 0xdfe5efu);
        ActiveTab.Color = SelectedFill.Color = Rgb(Night ? 0x303849u : 0xffffffu);
        FocusLine.Color = Rgb(Night ? 0x7b9febu : 0x7191cbu);
        Tile.Color = Rgb(Night ? 0x262c3au : 0xeef2f8u);
        Wash.Color = Rgb(Night ? 0x2c3445u : 0xe5ebf5u);
        MonogramFill.Color = Rgb(Night ? 0x333a4bu : 0xe7eef9u);
    }
    TextBlock Text(string value, double size = 13, Brush? ink = null, bool semibold = false) => new()
    {
        Text = value,
        FontSize = size,
        Foreground = ink ?? Ink,
        VerticalAlignment = V.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        FontWeight = semibold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal
    };
    TextBlock Prose(string content, double size = 13, Brush? color = null)
    {
        var t = Text(content, size, color ?? Muted);
        t.TextWrapping = TextWrapping.Wrap;
        t.TextTrimming = TextTrimming.None;
        return t;
    }
    readonly FontFamily symbolFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    FontIcon Icon(string glyph, double size = 15, Brush? ink = null) => new()
    {
        Glyph = glyph,
        FontSize = size,
        Foreground = ink ?? Ink,
        VerticalAlignment = V.Center,
        HorizontalAlignment = H.Center,
        FontFamily = symbolFont
    };
    void Name(FrameworkElement element, string label, bool tooltip = true)
    {
        if (AutomationProperties.GetName(element) != label) AutomationProperties.SetName(element, label);
        if (tooltip && ToolTipService.GetToolTip(element) as string != label)
            ToolTipService.SetToolTip(element, label);
    }
    Button Clickable(object body, string label, Action click, double height = 34, bool tip = true)
    {
        var b = new Button
        {
            Content = body,
            MinHeight = 0,
            MinWidth = 0,
            Height = height,
            Padding = new Thickness(7, 0, 7, 0),
            VerticalAlignment = V.Center,
            HorizontalAlignment = H.Stretch,
            HorizontalContentAlignment = H.Center,
            Background = Clear,
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(0),
            Foreground = Ink
        };
        b.Resources["ButtonBackgroundDisabled"] = Clear;
        b.Resources["ButtonBackgroundPointerOver"] = Wash;
        b.Resources["ButtonBackgroundPressed"] = SelectedFill;
        b.Resources["ButtonBorderBrushPointerOver"] = Clear;
        b.Resources["ButtonBorderBrushPressed"] = Clear;
        Name(b, label, tip);
        b.Click += (_, _) => click();
        return b;
    }
    Button Tool(string glyph, string label, Action click, double w = 32, double sz = 15)
    {
        var b = Clickable(Icon(glyph, sz), label, click, 31);
        b.Width = w;
        b.Padding = new(0);
        return b;
    }
    Button LabelButton(string value, Action click, bool primary = false)
    {
        var b = Clickable(Text(value, 13, primary ? Brush(0xffffff) : Ink, true), value, click, 34, false);
        b.Background = primary ? Brush(0x315fbe) : Wash;
        b.Padding = new(15, 0, 15, 0);
        if (primary)
        {
            b.Resources["ButtonBackgroundPointerOver"] = Brush(0x2957b0);
            b.Resources["ButtonBackgroundPressed"] = Brush(0x224992);
        }
        return b;
    }
    Border Rule() => new() { Background = Line, Height = 1, Margin = new(0, 6, 0, 6) };
}
