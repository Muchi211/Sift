using Microsoft.UI.Input;
using Windows.Graphics;

namespace Sift;

internal sealed partial class BrowserWindow
{
    InputNonClientPointerSource? captionInput;
    RectInt32[] clickableRegions = [];
    bool inputQueued;

    void SetupToolbarInput()
    {
        // A custom title bar can intercept pointer input before WinUI sees it.
        // Keep dragging in empty space and pass button bounds to the XAML tree.
        if (!customBar) return;
        try
        {
            SetTitleBar(drag);
            captionInput = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            foreach (var control in head.Children.OfType<Button>().Append(location).Append(copyLink))
                WatchToolbarInput(control);
            head.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => QueueToolbarInput());
            head.SizeChanged += (_, _) => QueueToolbarInput();
            root.Loaded += (_, _) =>
            {
                root.XamlRoot.Changed += (_, _) => QueueToolbarInput();
                QueueToolbarInput();
            };
        }
        catch { UseStandardCaption(); }
    }
    void WatchToolbarInput(Button control)
    {
        if (captionInput == null) return;
        control.SizeChanged += (_, _) => QueueToolbarInput();
        control.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => QueueToolbarInput());
    }
    void UseStandardCaption()
    {
        if (!customBar) return;
        customBar = false;
        try { captionInput?.ClearRegionRects(NonClientRegionKind.Passthrough); } catch { }
        captionInput = null;
        clickableRegions = [];
        SetTitleBar(null);
        ExtendsContentIntoTitleBar = false;
        ResizeBar();
    }
    void QueueToolbarInput()
    {
        if (!customBar || inputQueued || quitting) return;
        inputQueued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, RefreshToolbarInput);
    }
    void RefreshToolbarInput()
    {
        inputQueued = false;
        if (quitting || captionInput == null || !head.IsLoaded || root.XamlRoot == null) return;
        try
        {
            head.UpdateLayout();
            double scale = root.XamlRoot.RasterizationScale;
            List<RectInt32> regions = [];
            foreach (var control in head.Children.OfType<Button>().Append(location).Append(copyLink))
            {
                if (full || control.Visibility != Visibility.Visible || control.ActualWidth <= 0) continue;
                var pos = control.TransformToVisual(root).TransformPoint(default);
                int x = (int)Math.Floor(pos.X * scale);
                int y = (int)Math.Floor(pos.Y * scale);
                int right = (int)Math.Ceiling((pos.X + control.ActualWidth) * scale);
                int bottom = (int)Math.Ceiling((pos.Y + control.ActualHeight) * scale);
                regions.Add(new RectInt32(x, y, right - x, bottom - y));
            }
            if (regions.SequenceEqual(clickableRegions)) return;
            if (regions.Count == 0) captionInput.ClearRegionRects(NonClientRegionKind.Passthrough);
            else captionInput.SetRegionRects(NonClientRegionKind.Passthrough, regions.ToArray());
            clickableRegions = regions.ToArray();
        }
        catch { UseStandardCaption(); }
    }
}
