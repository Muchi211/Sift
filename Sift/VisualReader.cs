using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // The scroll surface has the document's dimensions, but only the visible
    // sheets and their nearest neighbours have XAML elements and decoded pixels.
    internal sealed class VisualReader : IDisposable
    {
        sealed class Sheet(uint index)
        {
            internal readonly uint Index = index;
            internal readonly Canvas Layer = new() { IsHitTestVisible = false };
            internal readonly Image Image = new() { Stretch = Stretch.Uniform, RenderTransformOrigin = new(.5, .5) };
            internal TextBlock? Status;
            internal bool Failed;
            internal uint Quality;
        }
        readonly BrowserWindow window;
        readonly FileView view;
        BitmapImage? picture;
        readonly uint count;
        readonly ReaderLayout layout;
        readonly Canvas paper = new();
        readonly Dictionary<uint, Sheet> visible = [];
        readonly Button percent;
        readonly Button? previous, next;
        readonly TextBox? jump;
        readonly ScrollViewer scroll;
        ReaderFit fit;
        int turns;
        bool ready, arranging, closed, sharpen;
        bool queued, pendingView, settledView, dragging, pendingPan;
        float? pendingZoom;
        double panX, panY;
        uint firstVisible = uint.MaxValue, lastVisible, firstOnScreen, lastOnScreen;
        double qualityScale, displayedScale;
        Sheet? drawing;
        CancellationTokenSource? inFlight;
        Task? rendering;

        internal int Rotation => turns * 90;
        internal int Resident => visible.Count;
        internal bool Displayed => visible.TryGetValue(view.Page, out var sheet) && sheet.Image.Source != null;
        internal ReaderFit Fit => fit;
        internal ScrollViewer Viewport => scroll;

        internal VisualReader(BrowserWindow window, Grid area, FileView file, double w, double h, BitmapImage? source = null)
        {
            this.window = window;
            view = file;
            picture = source;
            count = file.Pdf?.PageCount ?? 1;
            layout = new ReaderLayout(count, w, h, picture != null);
            fit = ReaderFit.Automatic;
            area.Children.Clear();
            scroll = area.Add(new ScrollViewer
            {
                Content = paper, ZoomMode = ZoomMode.Enabled, MinZoomFactor = .35f, MaxZoomFactor = 8,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Enabled,
                HorizontalContentAlignment = H.Center, VerticalContentAlignment = V.Center,
                Background = window.Wash, IsTabStop = true
            });
            window.Name(scroll, picture == null ? "PDF document" : "Image", false);
            var tools = view.Tools.Children;
            if (picture == null)
            {
                jump = new TextBox { Width = 53, MinWidth = 36, MaxLength = 10, FontSize = 13, Padding = new(4, 4, 4, 4),
                    TextAlignment = TextAlignment.Center, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
                window.Name(jump, "Page number, press Enter");
                previous = window.Tool("\uE70E", "Previous page  Page Up", () => Step(-1), 30);
                next = window.Tool("\uE70D", "Next page  Page Down", () => Step(1), 30);
                tools.Add(previous);
                tools.Add(jump);
                tools.Add(window.Text("/ " + count, 13, window.Muted));
                tools.Add(next);
                tools.Add(window.FileDivider());
                jump.GotFocus += (_, _) => jump.SelectAll();
                jump.LostFocus += (_, _) => jump.Text = (view.Page + 1).ToString();
                jump.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key != Key.Enter) return;
                    e.Handled = true;
                    if (uint.TryParse(jump.Text, out var n) && n >= 1 && n <= count)
                    {
                        scroll.Focus(FocusState.Programmatic);
                        _ = Turn(n - 1);
                    }
                    else
                    {
                        jump.Text = (view.Page + 1).ToString();
                        jump.SelectAll();
                        window.Notify($"Enter a page from 1 to {count}.");
                    }
                };
                view.Turn = Turn;
            }
            percent = window.FileZoom(view, OpenZoomMenu, "Zoom and fit options");
            var divider = window.FileDivider();
            var fitPage = window.Tool("\uE9A6", picture == null ? "Fit page" : "Fit image", () => FitTo(ReaderFit.Page));
            var fitWidth = window.Tool("\uE799", "Fit width", () => FitTo(ReaderFit.Width));
            var rotate = window.Tool("\uE7AD", "Rotate clockwise  R", () => Rotate(1));
            tools.Add(divider);
            tools.Add(fitPage);
            tools.Add(fitWidth);
            tools.Add(rotate);
            view.ZoomBy = Zoom;
            view.Scale = () => layout.Scale * scroll.ZoomFactor;
            scroll.Loaded += (_, _) => Arrange();
            scroll.SizeChanged += (_, e) =>
            {
                // The percentage menu keeps these commands available in a split pane.
                double width = e.NewSize.Width;
                bool showFit = width >= (jump == null ? 280 : 480);
                bool showRotate = width >= (jump == null ? 205 : 365);
                fitPage.Visible(showFit);
                fitWidth.Visible(showFit);
                rotate.Visible(showRotate);
                divider.Visible(showRotate);
                previous?.Visible(width >= 310);
                next?.Visible(width >= 310);
                Arrange();
            };
            scroll.ViewChanged += (_, e) =>
            {
                if (!ready || arranging || closed) return;
                pendingView = true;
                settledView = !e.IsIntermediate;
                QueueView();
            };
            scroll.PreviewKeyDown += (_, e) =>
            {
                if (KeyboardModifiers() == 0 && HandleKey(e.Key)) e.Handled = true;
            };
            scroll.PointerWheelChanged += (_, e) =>
            {
                if (e.Handled || KeyboardModifiers() != VirtualKeyModifiers.Control) return;
                int delta = e.GetCurrentPoint(scroll).Properties.MouseWheelDelta;
                if (delta == 0) return;
                e.Handled = true;
                // High-resolution wheels can send several partial ticks in a frame.
                var step = MathF.Pow(1.25f, Math.Clamp(delta / 120f, -4f, 4f));
                pendingZoom = Math.Clamp((pendingZoom ?? scroll.ZoomFactor) * step, scroll.MinZoomFactor, scroll.MaxZoomFactor);
                QueueView();
            };
            scroll.DoubleTapped += (_, e) =>
            {
                if (IsBar(e.OriginalSource)) return;
                e.Handled = true;
                FitTo(Math.Abs(layout.Scale * scroll.ZoomFactor - 1) < .01 ? ReaderFit.Page : ReaderFit.Original);
            };
            EnableMousePan();
        }

        // At most one pending dispatcher callback. Always read the newest offsets
        // from the native scroll surface, including the final non-intermediate event.
        void QueueView()
        {
            if (queued || closed) return;
            queued = true;
            if (!scroll.DispatcherQueue.TryEnqueue(ApplyView)) queued = false;
        }
        void ApplyView()
        {
            queued = false;
            if (closed || !ready) return;
            var zoom = pendingZoom;
            bool pan = pendingPan, refresh = pendingView, settled = settledView;
            pendingZoom = null;
            pendingPan = pendingView = false;
            if (zoom.HasValue) ZoomTo(zoom.Value, false);
            else if (pan) scroll.ChangeView(panX, panY, null, true);
            if (refresh) Refresh(settled && !dragging);
        }
        void ClearPendingView()
        {
            pendingZoom = null;
            pendingPan = pendingView = false;
        }

        static bool IsBar(object source)
        {
            for (var current = source as DependencyObject; current != null && current is not ScrollViewer; current = VisualTreeHelper.GetParent(current))
                if (current is ScrollBar) return true;
            return false;
        }
        void EnableMousePan()
        {
            Windows.Foundation.Point origin = default;
            double x = 0, y = 0;
            uint? pointer = null;
            scroll.PointerPressed += (_, e) =>
            {
                if (closed || IsBar(e.OriginalSource)) return;
                scroll.Focus(FocusState.Pointer);
                if (e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse ||
                    scroll.ScrollableHeight + scroll.ScrollableWidth == 0) return;
                var point = e.GetCurrentPoint(scroll);
                if (!point.Properties.IsLeftButtonPressed || !scroll.CapturePointer(e.Pointer)) return;
                origin = point.Position;
                (x, y) = (scroll.HorizontalOffset, scroll.VerticalOffset);
                pointer = e.Pointer.PointerId;
                dragging = true;
            };
            scroll.PointerMoved += (_, e) =>
            {
                if (pointer != e.Pointer.PointerId || closed) return;
                var pos = e.GetCurrentPoint(scroll).Position;
                panX = Math.Max(0, x + origin.X - pos.X);
                panY = Math.Max(0, y + origin.Y - pos.Y);
                pendingPan = true;
                QueueView();
                e.Handled = true;
            };
            void EndPan()
            {
                if (pointer == null || closed) return;
                pointer = null;
                dragging = false;
                pendingView = settledView = true;
                QueueView();
            }
            scroll.PointerReleased += (_, e) =>
            {
                if (pointer != e.Pointer.PointerId) return;
                EndPan();
                scroll.ReleasePointerCapture(e.Pointer);
            };
            scroll.PointerCaptureLost += (_, _) => EndPan();
        }
        internal bool HandleKey(Key key)
        {
            switch (key)
            {
                case Key.PageUp when jump != null: Step(-1); break;
                case Key.PageDown when jump != null: Step(1); break;
                case Key.Home when jump != null: _ = Turn(0); break;
                case Key.End when jump != null: _ = Turn(count - 1); break;
                case Key.R: Rotate(1); break;
                default: return false;
            }
            return true;
        }
        void Step(int step)
        {
            if (step < 0 && view.Page > 0) _ = Turn(view.Page - 1);
            if (step > 0 && view.Page + 1 < count) _ = Turn(view.Page + 1);
        }

        void OpenZoomMenu()
        {
            var menu = new SiftMenu();
            void Option(string title, ReaderFit choice) =>
                menu.Option(title, () => FitTo(choice), fit == choice && scroll.ZoomFactor == 1 ? "\uE73E" : null);
            Option(picture == null ? "Automatic width" : "Fit without enlarging", ReaderFit.Automatic);
            Option(picture == null ? "Fit page" : "Fit image", ReaderFit.Page);
            Option("Fit width", ReaderFit.Width);
            Option("Actual size    100%", ReaderFit.Original);
            menu.Divider();
            menu.Option("Rotate left", () => Rotate(-1), "\uE7A7");
            menu.Option("Rotate right    R", () => Rotate(1), "\uE7AD");
            if (jump != null)
            {
                menu.Divider();
                menu.Option("First page    Home", () => _ = Turn(0), enabled: view.Page > 0);
                menu.Option("Last page    End", () => _ = Turn(count - 1), enabled: view.Page + 1 < count);
            }
            window.OpenMenu(menu, percent, "View options");
        }
        void Rotate(int step)
        {
            turns = (turns + step + 4) % 4;
            Arrange(true);
        }
        void FitTo(ReaderFit mode)
        {
            fit = mode;
            Arrange(true);
        }
        void Zoom(int direction)
        {
            if (closed || !ready) return;
            if (direction == 0) { FitTo(ReaderFit.Automatic); return; }
            float factor = Math.Clamp((pendingZoom ?? scroll.ZoomFactor) * (direction > 0 ? 1.25f : .8f), scroll.MinZoomFactor, scroll.MaxZoomFactor);
            pendingZoom = null;
            ZoomTo(factor, window.MotionEnabled);
        }
        void ZoomTo(float factor, bool animate)
        {
            if (factor == scroll.ZoomFactor) return;
            double Next(double offset, double length, double extent) =>
                Math.Max(0, (offset + Math.Min(length, extent * scroll.ZoomFactor) / 2) * factor / scroll.ZoomFactor - length / 2);
            scroll.ChangeView(Next(scroll.HorizontalOffset, scroll.ViewportWidth, layout.Width),
                Next(scroll.VerticalOffset, scroll.ViewportHeight, layout.Height), factor, !animate);
        }

        internal async Task Start()
        {
            scroll.UpdateLayout();
            if (!ready) Arrange();
            if (rendering != null) await rendering;
        }
        void Arrange(bool reset = false)
        {
            if (closed || arranging || scroll.ActualWidth < 2 || scroll.ActualHeight < 2) return;
            ClearPendingView();
            uint page = view.Page;
            var zoom = scroll.ZoomFactor;
            double relative = ready && !reset
                ? (scroll.VerticalOffset / zoom - layout.Offset(page)) / (layout.Offset(page + 1) - layout.Offset(page)) : 0;
            arranging = true;
            try
            {
                layout.Arrange(scroll.ActualWidth, scroll.ActualHeight, fit, turns % 2 != 0);
                paper.Width = layout.Width;
                paper.Height = layout.Height;
                scroll.UpdateLayout();
                ready = true;
                if (reset) zoom = 1;
                double top = layout.Offset(page) + relative * (layout.Offset(page + 1) - layout.Offset(page));
                scroll.ChangeView(Math.Max(0, (layout.Width * zoom - scroll.ViewportWidth) / 2), Math.Max(0, top * zoom), zoom, true);
            }
            finally { arranging = false; }
            firstVisible = uint.MaxValue;
            Refresh(true, page);
        }
        async Task Turn(uint index)
        {
            if (closed || !ready || index >= count) return;
            ClearPendingView();
            scroll.ChangeView(null, layout.Offset(index) * scroll.ZoomFactor, null, true);
            Refresh(true, index);
            if (rendering != null) await rendering;
        }
        void Refresh(bool settled, uint? target = null)
        {
            var scale = Math.Round(layout.Scale * scroll.ZoomFactor * 100);
            if (displayedScale != scale)
            {
                displayedScale = scale;
                percent.Content = $"{scale}%";
            }
            // A decoded image already moves and scales in the compositor.
            bool reflow = firstVisible == uint.MaxValue;
            if (picture != null && !reflow) return;
            double offset = scroll.VerticalOffset / scroll.ZoomFactor;
            double height = scroll.ViewportHeight / scroll.ZoomFactor;
            uint first = layout.PageAt(offset), last = layout.PageAt(offset + height);
            // ScrollViewer raises ViewChanged asynchronously. A jump can arrive
            // in the same dispatcher turn as a resize or rotation, before the
            // reported offset catches up. Materialize the requested range now.
            if (target is uint requested && (requested < first || requested > last))
            {
                offset = layout.Offset(requested);
                first = requested;
                last = layout.PageAt(offset + height);
            }
            uint active = target ?? layout.PageAt(offset + Math.Min(height * .35, 180));
            if (target == null && scroll.ScrollableHeight > 0 && scroll.VerticalOffset >= scroll.ScrollableHeight - 1) active = count - 1;
            if (jump != null && (view.Page != active || target != null))
            {
                if (jump.FocusState == FocusState.Unfocused) jump.Text = (active + 1).ToString();
                previous!.IsEnabled = active > 0;
                next!.IsEnabled = active + 1 < count;
            }
            view.Page = active;
            bool moved = first != firstOnScreen || last != lastOnScreen;
            firstOnScreen = first;
            lastOnScreen = last;
            if (first > 0) first--;
            if (last + 1 < count) last++;
            double raster = scroll.ZoomFactor * (scroll.XamlRoot?.RasterizationScale ?? 1);
            bool refine = settled && (!sharpen || qualityScale != raster);
            sharpen = settled;
            if (settled) qualityScale = raster;
            if (first != firstVisible || last != lastVisible) UpdateSheets(first, last, reflow);
            else if (!moved && !refine) return;
            if (picture == null && rendering is not { IsCompleted: false } && NextSheet() != null)
                rendering = Render();
        }
        void UpdateSheets(uint first, uint last, bool reflow)
        {
            firstVisible = first;
            lastVisible = last;
            // .NET Dictionary permits removal while enumerating its keys.
            foreach (var key in visible.Keys)
            {
                if (key >= first && key <= last) continue;
                var old = visible[key];
                old.Image.Source = null;
                paper.Children.Remove(old.Layer);
                visible.Remove(key);
            }
            for (var i = first; i <= last; ++i)
            {
                if (!visible.TryGetValue(i, out var item))
                {
                    item = new(i);
                    visible[i] = item;
                    paper.Children.Add(item.Layer);
                    if (picture == null)
                    {
                        item.Layer.Background = Brush(0xffffff);
                        item.Status = window.Text("Loading page " + (i + 1) + "…", 13, Brush(0x61656f));
                        Canvas.SetTop(item.Status, 18);
                        Canvas.SetLeft(item.Status, 18);
                        item.Layer.Children.Add(item.Status);
                    }
                    else item.Image.Source = picture;
                    item.Layer.Children.Add(item.Image);
                }
                else if (!reflow) continue;
                Place(item);
            }
            if (drawing != null && visible.GetValueOrDefault(drawing.Index) != drawing)
                inFlight?.Cancel();
        }
        void Place(Sheet item)
        {
            var box = layout.Bounds(item.Index);
            Canvas.SetLeft(item.Layer, box.Left);
            Canvas.SetTop(item.Layer, box.Top);
            item.Layer.Width = box.Width;
            item.Layer.Height = box.Height;
            var image = item.Image;
            bool sideways = turns % 2 != 0;
            image.Width = sideways ? box.Height : box.Width;
            image.Height = sideways ? box.Width : box.Height;
            Canvas.SetLeft(image, (box.Width - image.Width) / 2);
            Canvas.SetTop(image, (box.Height - image.Height) / 2);
            if (image.RenderTransform is not RotateTransform rotate || rotate.Angle != Rotation)
                image.RenderTransform = new RotateTransform { Angle = Rotation };
        }
        (uint Width, uint Height) Target(Sheet sheet)
        {
            double scale = scroll.ZoomFactor * (scroll.XamlRoot?.RasterizationScale ?? 1) * 1.25;
            // During a fling, show a quick first pass. Existing full-resolution
            // images stay in place until the final zoom calls for sharper pixels.
            if (!sharpen) scale = Math.Min(scale, 1100 / Math.Max(sheet.Image.Width, sheet.Image.Height));
            return ReaderLayout.Raster(sheet.Image.Width, sheet.Image.Height, scale, visible.Count);
        }
        Sheet? NextSheet()
        {
            Sheet? best = null;
            int priority = int.MaxValue;
            long distance = long.MaxValue;
            foreach (var sheet in visible.Values)
            {
                if (sheet.Failed) continue;
                bool onScreen = sheet.Index >= firstOnScreen && sheet.Index <= lastOnScreen;
                if (!sharpen && (!onScreen || sheet.Quality != 0)) continue;
                if (sheet.Quality != 0 && Target(sheet).Width <= sheet.Quality * 1.15) continue;
                int rank = !onScreen ? 2 : sheet.Quality == 0 ? 0 : 1;
                long gap = Math.Abs((long)view.Page - sheet.Index);
                if (rank > priority || rank == priority && gap >= distance) continue;
                best = sheet;
                priority = rank;
                distance = gap;
            }
            return best;
        }

        // One renderer per file. Re-evaluate the viewport after each await so
        // fast scrolling or a jump never leaves a queue of off-screen pages.
        async Task Render()
        {
            // Publish the task before a page-size correction can trigger ViewChanged.
            await Task.Yield();
            while (!closed && NextSheet() is { } sheet)
            {
                using var job = new CancellationTokenSource();
                drawing = sheet;
                inFlight = job;
                var token = job.Token;
                try
                {
                    using var page = view.Pdf!.GetPage(sheet.Index);
                    var before = layout.RowTop(view.Page);
                    if (layout.Measure(sheet.Index, page.Size.Width, page.Size.Height))
                    {
                        var delta = (layout.RowTop(view.Page) - before) * scroll.ZoomFactor;
                        paper.Height = layout.Height;
                        foreach (var item in visible.Values) Place(item);
                        if (Math.Abs(delta) >= 1)
                        {
                            scroll.UpdateLayout();
                            scroll.ChangeView(null, Math.Max(0, scroll.VerticalOffset + delta), null, true);
                        }
                        Refresh(sharpen, view.Page);
                        if (visible.GetValueOrDefault(sheet.Index) != sheet) continue;
                    }
                    var (w, h) = Target(sheet);
                    using var dest = new InMemoryRandomAccessStream();
                    await page.RenderToStreamAsync(dest, new PdfPageRenderOptions { DestinationWidth = w, DestinationHeight = h })
                        .AsTask(token);
                    if (closed || visible.GetValueOrDefault(sheet.Index) != sheet) continue;
                    dest.Seek(0);
                    var bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(dest).AsTask(token);
                    if (closed || visible.GetValueOrDefault(sheet.Index) != sheet) continue;
                    sheet.Quality = w;
                    sheet.Image.Source = bitmap;
                    sheet.Status?.Visible(false);
                }
                catch when (token.IsCancellationRequested) { }
                catch when (!closed)
                {
                    sheet.Failed = true;
                    if (sheet.Status != null) sheet.Status.Text = "Could not display page " + (sheet.Index + 1) + ".";
                }
                catch { return; }
                finally
                {
                    drawing = null;
                    inFlight = null;
                }
            }
        }
        public void Dispose()
        {
            if (closed) return;
            closed = true;
            inFlight?.Cancel();
            foreach (var sheet in visible.Values) sheet.Image.Source = null;
            visible.Clear();
            paper.Children.Clear();
            picture = null;
            scroll.Content = null;
        }
    }
}
