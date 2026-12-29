using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Graphics;
using Microsoft.UI.Xaml.Automation.Peers;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // Capture stays inside the sheet. This also works on desktops where the OS
    // drag service cannot start. Clicks and keyboard actions still go to Button.
    sealed record LayoutGesture(Action<Point, bool> Track, Action Cancel, Action<Point>? PrimeClick);

    [DllImport("user32.dll")] static extern bool GetCursorPos(out PointInt32 point);
    [DllImport("user32.dll")] static extern bool ScreenToClient(nint hwnd, ref PointInt32 point);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern short GetKeyState(int key);

    // An editor operates on a draft. Timed profile saves, Escape and closing
    // the window cannot commit half of a rearrangement.
    sealed record LayoutDraft(BrowserLayout Data, bool Top, bool Folded, bool Compact, bool Simple, bool Hidden);
    LayoutDraft CurrentDraft() => new(state.Layout, state.TopTabs, state.Folded, state.CompactControls,
        state.SimpleStart, state.SidebarHidden);

    void CommitLayout(LayoutDraft draft)
    {
        var before = CurrentDraft();
        if (before == draft) return;
        state.Layout = draft.Data;
        state.TopTabs = draft.Top;
        state.Folded = draft.Folded;
        state.CompactControls = draft.Compact;
        state.SimpleStart = draft.Simple;
        state.SidebarHidden = draft.Hidden;
        returnToCompact = draft.Folded;
        tabStyle = null;
        mainMenuView = null;
        Paint();
        if (before.Data.Start != draft.Data.Start || before.Simple != draft.Simple ||
            before.Data.StartPosition != draft.Data.StartPosition || before.Data.StartIcons != draft.Data.StartIcons)
            RefreshBlanks();
        LayoutPages();
        if (before.Top != draft.Top || before.Folded != draft.Folded || before.Data.SideRight != draft.Data.SideRight)
            AnimateLayout();
        Save();
    }

    void CustomizeLayout(string first = "Toolbar")
    {
        if (quitting || overlay == "Customize layout") return;
        var original = CurrentDraft();
        var draft = original;
        var undo = new Stack<LayoutDraft>();
        var redo = new Stack<LayoutDraft>();
        string area = first, selected = "", message = "";
        var panel = GridOf(null, [Auto, Auto, Star(), Auto]);
        bool Active() => overlay == "Customize layout" && ReferenceEquals(sheet.Child, panel) && !quitting;
        var title = panel.Add(GridOf([Auto, Star(), Auto, Auto, Auto]));
        title.Margin = new(22, 15, 14, 12);
        title.Add(Icon("\uE90C", 18, Accent));
        title.Add(Text("Customize layout", 20, Ink, true), 1).Margin = new(11, 0, 0, 0);
        Button undoButton = null!, redoButton = null!, save = null!;
        Grid tabs = null!;
        StackPanel body = null!;
        ScrollViewer scroll = null!;
        Canvas floating = null!;
        int revision = 0;
        long lastScroll = 0;
        undoButton = title.Add(Tool("\uE7A7", "Undo layout change  Ctrl+Z", () => History(false)), 2);
        redoButton = title.Add(Tool("\uE7A6", "Redo layout change  Ctrl+Y", () => History(true)), 3);
        var close = title.Add(Tool("\uE711", "Close without saving", () => { if (Active()) Dismiss(); }), 4);
        close.Margin = new(10, 0, 0, 0);
        tabs = panel.Add(GridOf([Star(), Star(), Star()]), 0, 1);
        tabs.Margin = new(22, 0, 22, 0);
        tabs.CornerRadius = new(10);
        tabs.Background = Tile;
        tabs.Padding = new(3);
        tabs.ColumnSpacing = 3;
        body = Stack(12);
        body.Margin = new(22, 16, 22, 16);
        scroll = panel.Add(Scroller(body), 0, 2);
        var foot = panel.Add(GridOf([Auto, Star(), Auto, Auto]), 0, 3);
        foot.BorderBrush = Line;
        foot.BorderThickness = new(0, 1, 0, 0);
        foot.Padding = new(16, 12, 20, 14);
        foot.ColumnSpacing = 8;
        var reset = foot.Add(Clickable(Text("Restore defaults", 13, Muted, true), "Restore layout defaults",
            () => Change(new(new(), false, false, true, false, false)), 34, false));
        var cancel = foot.Add(LabelButton("Cancel", () => { if (Active()) Dismiss(); }), 2);
        save = foot.Add(LabelButton("Save layout", () =>
        {
            if (!Active()) return;
            Dismiss(false);
            CommitLayout(draft);
            if (pages.TryGetValue(Current.Id, out var page)) FocusPage(page);
        }, true), 3);

        floating = panel.Add(new Canvas { IsHitTestVisible = false });
        Grid.SetRowSpan(floating, 4);
        save.Resources["ButtonBackgroundDisabled"] = Brush(0x315fbe);
        void Change(LayoutDraft next, string pick = "")
        {
            if (!Active() || next == draft) return;
            undo.Push(draft);
            redo.Clear();
            draft = next;
            selected = pick;
            message = "";
            Render();
        }
        void History(bool forward)
        {
            if (!Active() || !(forward ? redo : undo).TryPop(out var next)) return;
            (forward ? undo : redo).Push(draft);
            draft = next;
            message = selected = "";
            Render();
            (forward ? undoButton : redoButton).Focus(FocusState.Keyboard);
        }
        panel.PreviewKeyDown += (_, e) =>
        {
            if (KeyboardModifiers() != VirtualKeyModifiers.Control || e.Key is not (Key.Z or Key.Y)) return;
            e.Handled = true;
            History(e.Key == Key.Y);
        };
        panel.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < 435;
            reset.Padding = new(narrow ? 3 : 9, 0, narrow ? 3 : 9, 0);
            reset.Content = Text(narrow ? "Reset" : "Restore defaults", 13, Muted, true);
            cancel.Visible(!narrow);
        };
        void SelectButton(Button b, bool yes)
        {
            b.Background = yes ? SelectedFill : Clear;
            b.BorderBrush = yes ? ShellEdge : Clear;
            b.BorderThickness = new(1);
            if (!b.IsLoaded)
            {
                b.Resources["ButtonBackgroundPointerOver"] = new SolidColorBrush(Wash.Color);
                b.Resources["ButtonBorderBrushPointerOver"] = new SolidColorBrush(FocusLine.Color);
            }
            AutomationProperties.SetItemStatus(b, yes ? "Selected" : "");
        }
        foreach (var (id, label, col) in new[] { ("Toolbar", "Toolbar", 0), ("Tabs", "Tabs & sidebar", 1), ("Start", "New tab page", 2) })
        {
            var choice = tabs.Add(Clickable(Text(label, 13, Ink, true), label, () =>
            {
                if (area == id || !Active()) return;
                area = id;
                message = selected = "";
                scroll.ChangeView(null, 0, null, true);
                Render();
                RevealField(body);
            }, 33, false), col);
            choice.Tag = id;
        }

        // Buttons remain operable with a keyboard or a single click. Dragging
        // uses the same transition and never exports a page title or URL.
        void Render()
        {
            undoButton.IsEnabled = undo.Count > 0;
            redoButton.IsEnabled = redo.Count > 0;
            save.IsEnabled = draft != original;
            save.Opacity = save.IsEnabled ? 1 : .5;
            undoButton.Opacity = undo.Count > 0 ? 1 : .35;
            redoButton.Opacity = redo.Count > 0 ? 1 : .35;
            foreach (var b in tabs.Children.OfType<Button>()) SelectButton(b, (string)b.Tag == area);
            body.Children.Clear();
            var data = draft.Data;
            var items = data.Items(area, Quiet).ToList();
            int capacity = BrowserLayout.Limit(area);
            floating.Children.Clear();
            Grid? positions = null;
            Button? plus = null;
            Button? dragging = null;
            uint? pointer = null;
            Func<bool>? finishMouseDrag = null;
            bool IgnoreClick() => finishMouseDrag?.Invoke() == true || dragging != null;
            int view = ++revision;
            bool IsCurrent() => Active() && view == revision;
            Grid Options(string name, string current, (string Key, string Label)[] options, Action<string> apply)
            {
                var row = GridOf([Px(134), Star()]);
                row.Add(Text(name, 13, Ink, true));
                var picker = row.Add(GridOf(options.Select(_ => Star()).ToArray()), 1);
                picker.Background = Tile;
                picker.CornerRadius = new(9);
                picker.Padding = new(3);
                picker.ColumnSpacing = 2;
                foreach (var (key, label) in options)
                {
                    var b = picker.Add(Clickable(Text(label, 12.5, key == current ? Accent : Muted, key == current),
                        name + " · " + label, () => { if (key != current && IsCurrent()) apply(key); }, 30, false), picker.Children.Count);
                    b.Padding = new(3, 0, 3, 0);
                    SelectButton(b, key == current);
                }
                row.SizeChanged += (_, e) =>
                {
                    bool small = e.NewSize.Width < 480;
                    if (row.RowDefinitions.Count == 0) { row.RowDefinitions.Add(new() { Height = Auto }); row.RowDefinitions.Add(new() { Height = Auto }); }
                    Grid.SetColumn(picker, small ? 0 : 1);
                    Grid.SetRow(picker, small ? 1 : 0);
                    Grid.SetColumnSpan(picker, small ? 2 : 1);
                    row.RowSpacing = small ? 5 : 0;
                };
                body.Children.Add(row);
                return picker;
            }

            if (area == "Toolbar")
            {
                string preset = data.Toolbar == null ? "Auto" :
                    data.Toolbar.SequenceEqual(FocusBar) ? "Focus" : data.Toolbar.SequenceEqual(WorkBar) ? "Work" : "";
                Options("Toolbar style", preset, [("Auto", "Automatic"), ("Focus", "Minimal"), ("Work", "Workspace")],
                    key => Change(draft with { Data = data with { Toolbar = key switch { "Focus" => [.. FocusBar], "Work" => [.. WorkBar], _ => null } } }));
                Options("Button size", draft.Compact ? "Small" : "Roomy", [("Small", "Compact"), ("Roomy", "Comfortable")],
                    key => Change(draft with { Compact = key == "Small" }, selected));
            }
            else if (area == "Tabs")
            {
                Options("Tab position", draft.Hidden ? "" : draft.Top ? "Top" : draft.Folded ? "Compact" : data.SideRight ? "Right" : "Left",
                    [("Left", "Left"), ("Right", "Right"), ("Top", "Top"), ("Compact", "Compact")],
                    key => Change(draft with { Top = key == "Top", Folded = key == "Compact", Hidden = false,
                        Data = data with { SideRight = key == "Right" || key is ("Top" or "Compact") && data.SideRight } }));
                var pick = Options("New tab button", data.NewTab,
                    [("Before", "Before tabs"), ("After", "After tabs"), ("Fixed", draft.Top ? "Far right" : "Pin to bottom")],
                    key => Change(draft with { Data = data with { NewTab = key } }));
                positions = pick;
                foreach (var b in pick.Children.OfType<Button>())
                {
                    string position = new[] { "Before", "After", "Fixed" }[Grid.GetColumn(b)];
                    if (position == data.NewTab)
                    {
                        var content = Stack(6, true);
                        content.Children.Add(Icon("\uE710", 12, Accent));
                        content.Children.Add(Text(((TextBlock)b.Content).Text, 12.5, Accent, true));
                        b.Content = content;
                        plus = b;
                    }
                }
            }
            else
            {
                Options("Search position", data.StartPosition, [("Upper", "Upper"), ("Center", "Center"), ("Lower", "Lower")],
                    key => Change(draft with { Data = data with { StartPosition = key } }, selected));
                Options("Show below", draft.Simple ? "Off" : data.StartIcons ? "Icons" : "All",
                    [("All", "Icons & labels"), ("Icons", "Icons only"), ("Off", "Search only")],
                    key => Change(draft with { Simple = key == "Off", Data = data with { StartIcons = key == "Icons" } }, selected));
            }

            string heading = area switch { "Toolbar" => "Toolbar preview", "Tabs" => "Sidebar shortcuts", _ => "New tab shortcuts" };
            var info = GridOf([Star(), Auto, Auto]);
            info.Add(Text(heading, 14, Ink, true));
            string count = $"{items.Count} of {capacity}";
            info.Add(Text(count, 12, Muted), 1);
            var restore = info.Add(Clickable(Text("Reset row", 12.5, Accent, true), "Reset " + heading.ToLowerInvariant(),
                () => { if (IsCurrent()) Change(draft with { Data = data.WithItems(area, null) }); }, 26, false), 2);
            restore.Margin = new(10, 0, 0, 0);
            restore.IsEnabled = area switch { "Toolbar" => data.Toolbar != null, "Tabs" => data.Footer != null, _ => data.Start != null };
            body.Children.Add(info);

            var preview = GridOf(null, [Auto, Auto]);
            preview.CornerRadius = new(12);
            preview.Margin = new(0, -7, 0, 0);
            preview.Background = SideFill;
            preview.BorderBrush = Line;
            preview.BorderThickness = new(1);
            var lane = GridOf([Star(), Auto]);
            var rowView = preview.Add(Scroller(lane, true));
            lane.MinWidth = area == "Toolbar" ? 32 * items.Count + 112 : 32 * items.Count + 24;
            rowView.SizeChanged += (_, e) => lane.Width = Math.Max(lane.MinWidth, e.NewSize.Width);
            lane.Padding = new(12, 10, 12, 10);
            var slots = lane.Add(GridOf(items.Select(id => Star(id == "address" ? 3.2 : 1)).ToArray()));
            slots.ColumnSpacing = 4;
            slots.Height = 42;
            var controls = new List<Button>();
            if (area == "Toolbar") lane.Add(Icon("\uE712", 17, Muted), 1).Margin = new(10, 0, 1, 0);
            if (items.Count == 0) slots.Add(Text("Drop a button here", 13, Accent, true)).HorizontalAlignment = H.Center;
            var marker = lane.Add(new Border { Width = 3, Height = 33, CornerRadius = new(2), Background = Accent,
                HorizontalAlignment = H.Left, IsHitTestVisible = false, Visibility = Visibility.Collapsed });
            var operations = preview.Add(GridOf([Star(), Auto, Auto, Auto]), 0, 1);
            operations.Background = Tile;
            operations.BorderThickness = new(0, 1, 0, 0);
            operations.BorderBrush = Line;
            operations.Padding = new(13, 5, 9, 5);
            operations.ColumnSpacing = 3;
            var hint = operations.Add(Text("", 12.5, Muted));
            AutomationProperties.SetLiveSetting(hint, AutomationLiveSetting.Polite);
            Button left = null!, right = null!, remove = null!;
            left = operations.Add(Tool("\uE76B", "Move left", () => Move(-1)), 1);
            right = operations.Add(Tool("\uE76C", "Move right", () => Move(1)), 2);
            remove = operations.Add(Tool("\uE74D", "Remove from row", () => Place(selected, -1)), 3);

            void SelectItem(string id, bool focus = false)
            {
                selected = id;
                int index = items.IndexOf(id);
                for (int i = 0; i < controls.Count; i++)
                {
                    bool chosen = index == i;
                    var button = controls[i];
                    button.Background = chosen || items[i] == "address" ? Ground : Clear;
                    button.BorderBrush = chosen ? Accent : items[i] == "address" ? ShellEdge : Clear;
                    AutomationProperties.SetItemStatus(button, chosen ? "Selected" : "");
                    if (chosen && focus) button.Focus(FocusState.Keyboard);
                }
                left.IsEnabled = index > 0;
                right.IsEnabled = index >= 0 && index + 1 < items.Count;
                remove.IsEnabled = index >= 0 && id != "address";
                left.Opacity = left.IsEnabled ? 1 : .35;
                right.Opacity = right.IsEnabled ? 1 : .35;
                remove.Opacity = remove.IsEnabled ? 1 : .35;
                hint.Foreground = message == "" ? Muted : Accent;
                hint.Text = message != "" ? message : index < 0 ? "Drag to arrange or select a button to move it." :
                    id == "address" ? "Address  ·  Always available on pages" : $"{LayoutInfo(id).Label}  ·  {index + 1} of {items.Count}";
            }
            void Swap(string id, string target)
            {
                var next = data.Replace(area, Quiet, id, target);
                if (next == data)
                {
                    message = "Select a button to replace or drag onto one.";
                    SelectItem(selected);
                }
                else Change(draft with { Data = next, Simple = area == "Start" ? false : draft.Simple }, id);
            }
            void Place(string id, int gap)
            {
                if (!IsCurrent() || id == "") return;
                var next = data.Place(area, Quiet, id, gap);
                if (next == data)
                {
                    if (!items.Contains(id) && items.Count == capacity)
                    {
                        Swap(id, selected);
                    }
                    else SelectItem(id);
                    return;
                }
                string pick = gap < 0 ? "" : id;
                Change(draft with { Data = next, Simple = area == "Start" ? false : draft.Simple }, pick);
            }
            void Move(int offset)
            {
                int index = items.IndexOf(selected);
                if (index < 0 || index + offset < 0 || index + offset >= items.Count) return;
                Place(selected, index + (offset > 0 ? 2 : -1));
            }

            var available = Stack(8);
            available.Background = Clear;
            Point At(FrameworkElement element, Point p) => root.TransformToVisual(element).TransformPoint(p);
            bool Inside(FrameworkElement element, Point p)
            {
                var local = At(element, p);
                return local.X >= 0 && local.X < element.ActualWidth && local.Y >= 0 && local.Y < element.ActualHeight;
            }

            void DragSource(Button b, string id)
            {
                Point origin = default;
                bool ownsPointer = false;
                Border? chip = null;
                DispatcherTimer? frame = null;
                nint window = 0;
                void Finish()
                {
                    frame?.Stop();
                    frame = null;
                    finishMouseDrag = null;
                    ownsPointer = false;
                    pointer = null;
                    if (dragging != b) return;
                    dragging = null;
                    b.Opacity = 1;
                    if (!IsCurrent()) return;
                    floating.Children.Clear();
                    chip = null;
                    marker.Visible(false);
                    preview.BorderBrush = Line;
                    remove.Background = Clear;
                    if (positions != null)
                        foreach (var target in positions.Children.OfType<Button>()) SelectButton(target, target == plus);
                    message = "";
                    SelectItem(selected);
                }
                void Track(Point p, bool released)
                {
                    if (!IsCurrent()) return;
                    if (dragging == null)
                    {
                        dragging = b;
                        b.Opacity = .48;
                        var (label, glyph) = LayoutInfo(id == "placement" ? "new" : id);
                        var row = Stack(7, true);
                        row.Children.Add(Icon(glyph, 13, Accent));
                        row.Children.Add(Text(label, 12.5, Ink, true));
                        chip = new Border { Child = row, Background = Ground, BorderBrush = Accent,
                            BorderThickness = new(1), Padding = new(10, 6, 10, 6), CornerRadius = new(9) };
                        floating.Children.Add(chip);
                        if (id != "placement")
                        {
                            message = items.Contains(id) && id != "address" ? "Drop below to remove" : "Drop in the preview to place";
                            SelectItem(items.Contains(id) ? id : "");
                        }
                        if (App.Testing) App.TraceCheck("GESTURE drag " + id);
                    }
                    if (dragging != b || chip == null) return;
                    Point local = At(panel, p);
                    Canvas.SetLeft(chip, Math.Clamp(local.X + 12, 0, Math.Max(0, panel.ActualWidth - chip.ActualWidth)));
                    Canvas.SetTop(chip, Math.Max(0, local.Y - 41));
                    if (released)
                    {
                        if (App.Testing) App.TraceCheck($"GESTURE release {id} {p.X} {p.Y} over row {Inside(rowView, p)}");
                        Finish();
                    }
                    Target(id, p, released);
                }
                bool Moved(Point p) => dragging == b || Math.Abs(p.X - origin.X) >= 5 || Math.Abs(p.Y - origin.Y) >= 5;
                // A captured WinUI Button can coalesce movement or emit Click
                // before PointerReleased. Sample only during this mouse press.
                bool ReadMouse(out Point point)
                {
                    point = default;
                    if (!ownsPointer || !IsCurrent() || !b.IsLoaded || GetForegroundWindow() != window ||
                        !GetCursorPos(out var pixel) || !ScreenToClient(window, ref pixel)) return false;
                    double scale = root.XamlRoot.RasterizationScale;
                    point = new Point(pixel.X / scale, pixel.Y / scale);
                    return true;
                }
                bool MouseDrop()
                {
                    if (!ReadMouse(out var p)) { Finish(); return true; }
                    return DropAt(p);
                }
                bool DropAt(Point p)
                {
                    if (!Moved(p)) return false;
                    Track(p, true);
                    return true;
                }
                void StartMouse()
                {
                    window = WinRT.Interop.WindowNative.GetWindowHandle(this);
                    finishMouseDrag = MouseDrop;
                    frame = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
                    frame.Tick += (_, _) =>
                    {
                        if (!ReadMouse(out var p)) { Finish(); return; }
                        if (Moved(p)) Track(p, false);
                    };
                    frame.Start();
                }
                b.Tag = new LayoutGesture(Track, Finish, App.Testing ? end =>
                {
                    origin = b.TransformToVisual(root).TransformPoint(new Point(b.ActualWidth / 2, b.ActualHeight / 2));
                    finishMouseDrag = () => DropAt(end);
                } : null);
                b.ManipulationMode = ManipulationModes.None;
                b.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
                {
                    if (pointer != null || !IsCurrent()) return;
                    var point = e.GetCurrentPoint(root);
                    if (!point.Properties.IsLeftButtonPressed) return;
                    origin = point.Position;
                    pointer = e.Pointer.PointerId;
                    ownsPointer = true;
                    if (b.PointerCaptures?.Any(p => p.PointerId == pointer) != true) b.CapturePointer(e.Pointer);
                    if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse) StartMouse();
                    if (App.Testing) App.TraceCheck($"GESTURE down {id} {origin.X} {origin.Y}");
                }), true);
                b.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
                {
                    if (!ownsPointer || e.Pointer.PointerId != pointer || !IsCurrent()) return;
                    var p = e.GetCurrentPoint(root).Position;
                    if (Moved(p)) Track(p, false);
                }), true);
                b.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) =>
                {
                    if (!ownsPointer || e.Pointer.PointerId != pointer) return;
                    var p = e.GetCurrentPoint(root).Position;
                    if (frame != null) { if (!MouseDrop()) Finish(); }
                    else if (Moved(p)) Track(p, true);
                    else Finish();
                    b.ReleasePointerCapture(e.Pointer);
                }), true);
                b.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, e) =>
                {
                    if (ownsPointer && pointer == e.Pointer.PointerId) Finish();
                }), true);
                b.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, e) =>
                {
                    if (!ownsPointer || pointer != e.Pointer.PointerId) return;
                    // A button releases capture in its own PointerReleased handler.
                    // Let the routed release finish before treating this as a cancel.
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (!ownsPointer) return;
                        if (frame != null && GetKeyState(1) >= 0 && MouseDrop()) return;
                        Finish();
                    });
                }), true);
            }
            if (plus != null) DragSource(plus, "placement");

            for (int i = 0; i < items.Count; i++)
            {
                string id = items[i];
                var (label, glyph) = LayoutInfo(id);
                var group = Stack(7, true);
                group.Children.Add(Icon(glyph, 15, id == "address" ? Muted : Ink));
                var caption = Text(label, 12.5, Muted, id == "address");
                group.Children.Add(caption);
                var b = slots.Add(Clickable(group, "Arrange " + label, () => { if (IsCurrent() && !IgnoreClick()) { message = ""; SelectItem(id); } }, 38), i);
                b.BorderThickness = new(1.5);
                b.Resources["ButtonBorderBrushPointerOver"] = new SolidColorBrush(FocusLine.Color);
                b.Padding = new(0);
                b.CornerRadius = new(9);
                caption.Visible(false);
                b.SizeChanged += (_, e) => caption.Visible((area != "Toolbar" || id == "address") &&
                    e.NewSize.Width >= (label.Length * 7 + 39));
                b.PreviewKeyDown += (_, e) =>
                {
                    if (!IsCurrent()) return;
                    if (e.Key == Key.Delete && id != "address") { e.Handled = true; Place(id, -1); }
                    else if (e.Key is Key.Left or Key.Right && KeyboardModifiers() == VirtualKeyModifiers.Control)
                    {
                        e.Handled = true;
                        selected = id;
                        Move(e.Key == Key.Left ? -1 : 1);
                    }
                };
                controls.Add(b);
                DragSource(b, id);
            }
            SelectItem(selected);
            body.Children.Add(preview);
            int FindGap(Point p)
            {
                double x = At(slots, p).X;
                for (int i = 0; i < controls.Count; i++)
                {
                    var b = controls[i];
                    if (x < b.TransformToVisual(slots).TransformPoint(default).X + b.ActualWidth / 2) return i;
                }
                return controls.Count;
            }
            string UnderPointer(Point p)
            {
                for (int i = 0; i < controls.Count; i++)
                {
                    var b = controls[i];
                    var point = At(b, p);
                    if (items[i] != "address" && point.X >= 0 && point.X <= b.ActualWidth &&
                        point.Y >= 0 && point.Y <= b.ActualHeight) return items[i];
                }
                return "";
            }
            void Target(string id, Point p, bool released)
            {
                if (!released && scroll.ScrollableHeight > 0 && Environment.TickCount64 - lastScroll > 30)
                {
                    double y = At(scroll, p).Y;
                    double delta = y < 28 ? -20 : y > scroll.ActualHeight - 28 ? 20 : 0;
                    if (delta != 0)
                    {
                        lastScroll = Environment.TickCount64;
                        scroll.ChangeView(null, Math.Clamp(scroll.VerticalOffset + delta, 0, scroll.ScrollableHeight), null, true);
                    }
                }
                if (id == "placement")
                {
                    foreach (var target in positions!.Children.OfType<Button>())
                    {
                        bool over = Inside(scroll, p) && Inside(target, p);
                        if (!released) target.BorderBrush = over ? Accent : target == plus ? ShellEdge : Clear;
                        else if (over)
                        {
                            string key = new[] { "Before", "After", "Fixed" }[Grid.GetColumn(target)];
                            if (key != data.NewTab) Change(draft with { Data = data with { NewTab = key } });
                            return;
                        }
                    }
                    return;
                }
                bool visible = Inside(scroll, p);
                bool inRow = visible && Inside(rowView, p);
                bool deleting = visible && items.Contains(id) && id != "address" &&
                    (Inside(available, p) || Inside(operations, p));
                bool full = items.Count >= capacity && !items.Contains(id);
                if (released)
                {
                    if (deleting) Place(id, -1);
                    else if (inRow && full) Swap(id, UnderPointer(p));
                    else if (inRow) Place(id, FindGap(p));
                    return;
                }
                remove.Background = deleting ? SelectedFill : Clear;
                marker.Visible(inRow && !full);
                preview.BorderBrush = inRow ? Accent : Line;
                if (!inRow) return;
                if (rowView.ScrollableWidth > 0 && Environment.TickCount64 - lastScroll > 30)
                {
                    double mx = At(rowView, p).X;
                    double dx = mx < 22 ? -15 : mx > rowView.ActualWidth - 22 ? 15 : 0;
                    if (dx != 0)
                    {
                        lastScroll = Environment.TickCount64;
                        rowView.ChangeView(Math.Clamp(rowView.HorizontalOffset + dx, 0, rowView.ScrollableWidth), null, null, true);
                    }
                }
                if (full)
                {
                    string target = UnderPointer(p);
                    if (target != selected || message.Length == 0)
                    {
                        message = target == "" ? "Drop on a button to replace it." : "Replace " + LayoutInfo(target).Label;
                        SelectItem(target);
                    }
                    return;
                }
                int gap = FindGap(p);
                double x = gap == controls.Count && gap > 0 ? slots.ActualWidth - 3 :
                    gap == 0 ? 0 : controls[gap].TransformToVisual(slots).TransformPoint(default).X - 3;
                marker.Margin = new(Math.Max(0, x), 0, 0, 0);
            }
            var header = GridOf([Auto, Star()]);
            header.Add(Text("Available buttons", 14, Ink, true));
            var help = header.Add(Text(items.Count == capacity ? "Drop on a button to replace it" :
                "Click to add or drag into the preview", 12, Muted), 1);
            help.HorizontalAlignment = H.Right;
            header.SizeChanged += (_, e) => help.Visible(e.NewSize.Width >= 410);
            available.Children.Add(header);
            var pool = GridOf();
            pool.ColumnSpacing = pool.RowSpacing = 6;
            void ArrangePool(int cols)
            {
                if (pool.ColumnDefinitions.Count == cols) return;
                pool.ColumnDefinitions.Clear();
                pool.RowDefinitions.Clear();
                for (int i = 0; i < cols; i++) pool.ColumnDefinitions.Add(new() { Width = Star() });
                for (int i = 0; i < pool.Children.Count; i++)
                {
                    if (i % cols == 0) pool.RowDefinitions.Add(new() { Height = Auto });
                    Grid.SetColumn((FrameworkElement)pool.Children[i], i % cols);
                    Grid.SetRow((FrameworkElement)pool.Children[i], i / cols);
                }
            }
            foreach (string id in BrowserLayout.Allowed(area).Except(items))
            {
                var (label, glyph) = LayoutInfo(id);
                var content = GridOf([Px(20), Star(), Auto]);
                content.ColumnSpacing = 7;
                content.Add(Icon(glyph, 14, Muted));
                content.Add(Text(label, 12.5), 1);
                content.Add(Icon("\uE700", 10, Faint), 2);
                var b = Clickable(content, "Add " + label, () => { if (!IgnoreClick()) Place(id, items.Count); }, 37, false);
                b.Padding = new(7, 0, 7, 0);
                b.Background = Ground;
                b.HorizontalContentAlignment = H.Stretch;
                b.BorderThickness = new(1);
                b.BorderBrush = Line;
                b.CornerRadius = new(9);
                b.Resources["ButtonBackgroundPointerOver"] = new SolidColorBrush(Tile.Color);
                b.Resources["ButtonBorderBrushPointerOver"] = new SolidColorBrush(FocusLine.Color);
                DragSource(b, id);
                pool.Children.Add(b);
            }
            ArrangePool(5);
            pool.SizeChanged += (_, e) => ArrangePool(Math.Clamp((int)(e.NewSize.Width / 138), 1, 5));
            available.Children.Add(pool);
            body.Children.Add(available);
            string note = area switch
            {
                "Toolbar" => "Page controls appear when browsing. The menu stays on the right, even in a narrow window.",
                "Tabs" => "Drag the + between positions or choose one. Sidebar shortcuts appear in the left and right layouts.",
                _ => "Private tabs hide bookmarks and history. Narrow windows use icons to keep the search field clear."
            };
            body.Children.Add(Prose(note, 12));
            if (selected.Length > 0 && items.Contains(selected))
            {
                var moved = controls[items.IndexOf(selected)];
                if (MotionEnabled) OpacityIn(moved, .68f, 100);
                DispatcherQueue.TryEnqueue(() => { if (IsCurrent() && moved.IsLoaded) moved.Focus(FocusState.Programmatic); });
            }
        }
        Render();
        Pop("Customize layout", panel, tabs.Children.OfType<Button>().First(b => (string)b.Tag == area));
    }

    static readonly string[] FocusBar = ["sidebar", "back", "address", "new"];
    static readonly string[] WorkBar = ["sidebar", "back", "forward", "reload", "new", "address", "split",
        "search", "bookmark", "downloads", "extensions", "profiles"];
}
