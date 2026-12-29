using Windows.Foundation;
using Shape = Microsoft.UI.Xaml.Shapes.Path;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // A shared palette, three cubic silhouettes, no wallpaper files or background timers.
    // Defer geometry until a blank page is actually visible. The input is already live.
    readonly Dictionary<string, LinearGradientBrush[]> landscapes = [];
    Windows.UI.ViewManagement.AccessibilitySettings? accessibility;
    bool RibbonEnabled => EffectiveStartColor != "Plain" && !state.SimpleStart &&
        (state.ShowRibbons ?? !state.CustomStartColor) && !(accessibility ??= new()).HighContrast;

    void PlaceRibbons(Grid page, PageState p)
    {
        if (state.SimpleStart || EffectiveStartColor == "Plain" || state.ShowRibbons == false) return;
        page.Loaded += Defer;
        void Defer(object sender, RoutedEventArgs args)
        {
            page.Loaded -= Defer;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (quitting || p.Disposed || !p.Tab.IsBlank || p.Surface.Child != page ||
                    !page.IsLoaded || !RibbonEnabled) return;
                var host = GridOf(null, [Star(64), Star(36)]);
                Grid.SetRowSpan(host, Math.Max(1, page.RowDefinitions.Count));
                host.IsHitTestVisible = false;
                page.Children.Insert(0, host);
                var art = host.Add(RibbonDrawing(p.Tab.Private), 0, 1);
                if (p.Tab == Current) OpacityIn(art, .60f, 145);
            });
        }
    }

    void UpdateRibbons()
    {
        foreach (var (key, brushes) in landscapes)
        {
            var name = key == "private" ? "Lilac" : EffectiveStartColor;
            var (haze, sky, near) = name switch
            {
                "Sage" => (0x70d7c0u, 0x4eaea1u, 0x68a998u),
                "Sand" => (0xffbe83u, 0xf79272u, 0xca795au),
                "Lilac" => (0xdb9cffu, 0x9485f8u, 0x8069dfu),
                _ => (0x77dcefu, 0x689df8u, 0x5a7dedu)
            };
            void Stop(int layer, uint color, byte amount, double at) =>
                brushes[layer].GradientStops.Add(new() { Color = Rgb(color, amount), Offset = at });
            foreach (var brush in brushes) brush.GradientStops.Clear();
            if (!RibbonEnabled) continue;
            // Fine translucent edges stay below the shortcuts and never obscure text.
            Stop(0, sky, 18, 0);
            Stop(0, haze, 67, .56);
            Stop(0, sky, 42, 1);
            Stop(1, haze, 68, 0);
            Stop(1, sky, 32, .45);
            Stop(1, near, 67, 1);
            Stop(2, near, 44, 0);
            Stop(2, sky, 70, .56);
            Stop(2, haze, 48, 1);
        }
    }

    Viewbox RibbonDrawing(bool priv)
    {
        var canvas = new Grid { Width = 1200, Height = 340, IsHitTestVisible = false };
        string key = priv ? "private" : "normal";
        if (!landscapes.TryGetValue(key, out var brushes))
        {
            brushes = [new(), new(), new()];
            landscapes[key] = brushes;
            foreach (var brush in brushes)
            {
                brush.StartPoint = new(0, .15);
                brush.EndPoint = new(1, .85);
            }
            UpdateRibbons();
        }
        void Sweep(int layer, double y, Point a, Point b, Point c, Point d, Point e, Point end)
        {
            var path = new PathFigure { StartPoint = new(0, y), IsClosed = true };
            path.Segments.Add(new BezierSegment { Point1 = a, Point2 = b, Point3 = c });
            path.Segments.Add(new BezierSegment { Point1 = d, Point2 = e, Point3 = end });
            path.Segments.Add(new LineSegment { Point = new(1200, 340) });
            path.Segments.Add(new LineSegment { Point = new(0, 340) });
            var geometry = new PathGeometry();
            geometry.Figures.Add(path);
            canvas.Add(new Shape { Data = geometry, Fill = brushes[layer] });
        }
        Sweep(0, 54, new(240, 176), new(479, 254), new(767, 142), new(968, 63), new(1034, 22), new(1200, 17));
        Sweep(1, 165, new(274, 68), new(489, 193), new(746, 215), new(946, 232), new(1057, 126), new(1200, 81));
        Sweep(2, 225, new(212, 311), new(345, 306), new(637, 219), new(865, 151), new(998, 113), new(1200, 197));
        return new Viewbox { Stretch = Stretch.Fill, Child = canvas, IsHitTestVisible = false };
    }

    StackPanel SwitchKeys()
    {
        var keys = Stack(3, true);
        foreach (var label in new[] { "Ctrl", "K" })
            keys.Children.Add(new Border
            {
                Child = Text(label, 11, Muted, true), CornerRadius = new(5),
                BorderThickness = new(1), BorderBrush = Line, Background = Tile,
                Padding = new(5, 1, 5, 2)
            });
        return keys;
    }
}
