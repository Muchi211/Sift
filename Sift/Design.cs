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
    public static SolidColorBrush Brush(uint rgb, byte alpha = 255) => new(Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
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
    public static void Option(this MenuFlyout menu, string title, Action action, string? glyph = null, bool enabled = true)
    {
        MenuFlyoutItem item = new()
        {
            Text = title,
            IsEnabled = enabled
        };
        if (glyph != null)
            item.Icon = new FontIcon { Glyph = glyph, FontSize = 15 };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }
    public static void Divider(this MenuFlyout menu) => menu.Items.Add(new MenuFlyoutSeparator());
    public static void ShowMenu(this MenuFlyout menu, FrameworkElement at) => menu.ShowAt(at, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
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
    // Palette, wash, hover and hairline follow the neutral pairs in Design.swift.
    SolidColorBrush Ground => Brush(Night ? 0x1c1c1cu : 0xffffffu);
    SolidColorBrush Ink => Brush(Night ? 0xedededu : 0x171717u);
    SolidColorBrush Muted => Brush(Night ? 0xaeaeaeu : 0x66666au);
    SolidColorBrush Faint => Brush(Night ? 0x88888eu : 0x79797fu);
    SolidColorBrush Line => Brush(Night ? 0x333333u : 0xe8e8e8u);
    SolidColorBrush Wash => Brush(Night ? 0x2d2d2du : 0xefefefu);
    SolidColorBrush Tile => Brush(Night ? 0x262626u : 0xf6f6f6u);
    SolidColorBrush Accent => Brush(Night ? 0x91b6ffu : 0x305dbdu);
    SolidColorBrush Good => Brush(Night ? 0x56d49cu : 0x187853u);
    SolidColorBrush Warning => Brush(Night ? 0xfbb873u : 0xb45309u);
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
    FontIcon Icon(string glyph, double size = 15, Brush? ink = null) => new()
    {
        Glyph = glyph,
        FontSize = size,
        Foreground = ink ?? Ink,
        VerticalAlignment = V.Center,
        HorizontalAlignment = H.Center,
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")
    };
    void Name(FrameworkElement element, string label, bool tooltip = true)
    {
        AutomationProperties.SetName(element, label);
        if (tooltip)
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
