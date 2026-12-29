using Windows.ApplicationModel.DataTransfer;
using Microsoft.UI.Xaml.Shapes;

namespace Sift;

internal sealed partial class BrowserWindow
{
    BrowserTab? dragged;
    // Share the paint of the tab surfaces in this window only. Button
    // resource dictionaries must still own separate brush instances.
    readonly SolidColorBrush clearRow = Brush(0, 0);
    // A fine rim catches the edge of the selected row. Its small colour
    // indicator belongs to the same Space as the button above the tabs.
    readonly SolidColorBrush tabRim = new(), spaceInk = new();
    TextBlock? spaceTabCount;
    int shownTabCount = -1;
    // Search's sideRow / sideTitle, ported from Prefs.swift at 92ae8df.
    // Copyright (c) 2026 Office Commun, MIT. See LICENSE-Search.txt.
    double TabHeight => Quiet ? (state.CompactControls ? 28 : 36) : (state.CompactControls ? 30 : 35);
    double TabTitleSize => Quiet ? (state.CompactControls ? 12.5 : 14) : 13;
    double PinHeight => state.CompactControls ? 34 : 44;
    void SetCompactControls(bool compactControls)
    {
        if (state.CompactControls == compactControls) return;
        state.CompactControls = compactControls;
        ResizeBar();
        tabStyle = null;
        RenderTabs();
        if (overlay != null) PlaceOverlay();
        QueueToolbarInput();
        Dirty();
    }
    // Keep rows and keyboard focus in place during page loads, switches,
    // theme changes, and routine tab additions and removals.
    readonly record struct TabStyle(Space Space, string Name, int Tint, int Count, bool Top, bool Folded, double Width, bool Quiet);
    readonly record struct Badge(string Label, string Url, bool Muted, bool Playing, bool Sleeping,
        bool Loading, bool Split, object? Favicon);
    sealed record Cell(BrowserTab Tab, bool Pinned, Border Host, bool Small, bool Top)
    {
        public Badge? Last;
        public Button? Hit;
        public Button? Sound;
        public Button? Close;
        public TextBlock? Title;
        public Border Marker = new() { IsHitTestVisible = false, CornerRadius = new(2), Opacity = 0 };
        public BrushTransition? SelectionFade;
        public bool Selected;
        public bool Hovered;
    }
    TabStyle? tabStyle;
    readonly List<Cell> cells = [];
    Cell? lastActive;
    bool RefreshSelection(BrowserTab previous, BrowserTab current)
    {
        if (tabStyle != new TabStyle(Here, Here.Name, Here.Tint, state.Spaces.Count,
            state.TopTabs, Folded, Folded ? 74 : state.SideWidth, Quiet) || cells.Count != Here.Tabs.Count ||
            lastActive?.Tab != previous || lastActive.Last?.Split != false)
            return false;
        Cell? target = null;
        for (int i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            if (cell.Tab != Here.Tabs[i] || cell.Pinned != cell.Tab.Pinned) return false;
            if (cell.Tab == current) target = cell;
        }
        if (target == null || target.Selected) return false;
        RefreshCell(lastActive);
        RefreshCell(target);
        ScrollToCurrent();
        return true;
    }
    void RenderTabs()
    {
        if (!ready || quitting)
            return;
        bool top = state.TopTabs;
        side.Visible(!top && !full && !HiddenColumn);
        strip.Visible(top && !full);
        head.Visible(!full);
        if (HiddenColumn && tabStyle == null) return;
        side.Width = Folded ? 74 : state.SideWidth;
        var style = new TabStyle(Here, Here.Name, Here.Tint, state.Spaces.Count, top, Folded, side.Width, Quiet);
        if (Quiet)
        {
            var rim = Night ? Rgb(0xffffff, 24) : Rgb(0, 14);
            if (!tabRim.Color.Equals(rim)) tabRim.Color = rim;
            var tint = Rgb(Tints[Here.Tint]);
            if (!spaceInk.Color.Equals(tint)) spaceInk.Color = tint;
        }
        if (style == tabStyle)
        {
            int existing = cells.Count;
            RefreshSpaceCount();
            if (cells.Count > Here.Tabs.Count)
            {
                scrolledTo = Guid.Empty;
                var remaining = Here.Tabs.ToHashSet();
                for (int i = cells.Count - 1; i >= 0; i--)
                {
                    var cell = cells[i];
                    if (remaining.Contains(cell.Tab) || cell.Pinned && !top) continue;
                    if (ReferenceEquals(lastActive, cell)) lastActive = null;
                    (top ? tabRow : tabColumn).Children.Remove(cell.Host);
                    cells.RemoveAt(i);
                }
            }
            int prefix = 0;
            while (prefix < cells.Count && prefix < Here.Tabs.Count &&
                cells[prefix].Tab == Here.Tabs[prefix] && cells[prefix].Pinned == Here.Tabs[prefix].Pinned)
                prefix++;
            // A change to the pinned grid or tab order needs a full layout.
            if (prefix == cells.Count && (prefix == Here.Tabs.Count || !Here.Tabs[prefix].Pinned))
            {
                for (int i = 0; i < prefix; i++) RefreshCell(cells[i]);
                for (int i = prefix; i < Here.Tabs.Count; i++)
                {
                    var item = TabRow(Here.Tabs[i], !top && Folded, top);
                    if (top) tabRow.Children.Add(item);
                    else if (state.Layout.NewTab == "After") tabColumn.Children.Insert(tabColumn.Children.Count - 1, item);
                    else tabColumn.Children.Add(item);
                    if (existing > 0 && Here.Tabs.Count == existing + 1 && !full && (top || !HiddenColumn))
                        TabArrived(item);
                }
                ScrollToCurrent();
                return;
            }
        }
        // Reserve the four-pixel resize grip on the edge facing the page.
        side.Padding = state.Layout.SideRight
            ? Quiet ? new(6, 4, 10, 10) : new(4, 1, 8, 7)
            : Quiet ? new(10, 4, 6, 10) : new(8, 1, 4, 7);
        tabRow.Spacing = Quiet ? 2 : 3;
        bool newFooter = bottomTools.Child == null || tabStyle?.Folded != Folded || tabStyle?.Quiet != Quiet ||
            (state.Layout.NewTab == "Fixed" && tabStyle?.Width != side.Width);
        cells.Clear();
        tabStyle = style;
        tabColumn.Children.Clear();
        tabRow.Children.Clear();
        tabFocus = null;
        lastActive = null;
        scrolledTo = Guid.Empty;
        spaceButton.Child = null;
        spaceTabCount = null;
        shownTabCount = -1;
        if (strip.Child is Grid previous)
            previous.Children.Clear();
        if (top)
        {
            bool before = state.Layout.NewTab == "Before", end = state.Layout.NewTab == "Fixed";
            var line = GridOf(before ? [Auto, Auto, Star(), Auto, Auto] : [Auto, Star(), Auto, Auto, Auto]);
            line.Padding = new(6, 3, 7, 3);
            line.Add(SpaceSwitch(true));
            if (before) line.Add(AddTabButton(true), 1);
            if (!ReferenceEquals(acrossScroll.Content, tabRow))
                acrossScroll.Content = tabRow;
            line.Add(acrossScroll, before ? 2 : 1);
            foreach (var t in Here.Tabs)
                tabRow.Children.Add(TabRow(t, t.Pinned, true));
            if (!before && !end) line.Add(AddTabButton(true), 2);
            line.Add(Tool("\uE721", "Search tabs and tools  Ctrl+K", () => ShowAddress(true)), end ? 2 : 3);
            line.Add(TabLayoutButton(), end ? 3 : 4);
            if (end) line.Add(AddTabButton(true), 4);
            strip.Child = line;
            bottomTools.Child = null;
        }
        else
        {
            if ((Quiet || state.Spaces.Count > 1) && !Folded)
                spaceButton.Child = SpaceSwitch(false);
            if (state.Layout.NewTab == "Before")
                tabColumn.Children.Add(AddTabButton(false));
            if (Quiet && Here.Tabs.Any(t => t.Pinned))
                AddSearchPins();
            else if (Here.Tabs.Any(t => t.Pinned))
            {
                Grid? line = null;
                int pos = 0, perLine = Folded ? 1 : Math.Max(2, (int)((side.Width - 12) / 64));
                foreach (var t in Here.Tabs.Where(t => t.Pinned))
                {
                    if (pos % perLine == 0)
                    {
                        // Let XAML distribute spare pixels evenly at any display scaling.
                        line = GridOf(Enumerable.Repeat(Star(), perLine).ToArray());
                        line.ColumnSpacing = 4;
                        tabColumn.Children.Add(line);
                    }
                    line!.Add(TabRow(t, true, false), pos++ % perLine);
                }
                tabColumn.Children.Add(Rule());
            }
            foreach (var t in Here.Tabs.Where(t => !t.Pinned))
                tabColumn.Children.Add(TabRow(t, Folded, false));
            if (state.Layout.NewTab == "After")
                tabColumn.Children.Add(AddTabButton(false));
            if (newFooter)
            {
                var tools = SidebarTools(Folded);
                if (state.Layout.NewTab == "Fixed")
                {
                    var footer = Stack();
                    footer.Children.Add(AddTabButton(false));
                    footer.Children.Add(tools);
                    bottomTools.Child = footer;
                }
                else bottomTools.Child = tools;
            }
        }
        ScrollToCurrent();
    }
    // Side.swift pinRows / pinCells. Keep short groups at least three slots
    // wide when they fit. Balance longer groups so no pin is stranded below.
    // The Windows port keeps two distinct targets inside every tile.
    static IEnumerable<(int Count, int Slots)> PinRows(int count, double room, double square)
    {
        if (count <= 0) yield break;
        int fits = Math.Clamp((int)((room + 4) / (Math.Max(49, square) + 4)), 1, 4);
        int rows = (count + fits - 1) / fits;
        for (int i = 0; i < rows; i++)
        {
            int n = count / rows + (i < count % rows ? 1 : 0);
            yield return (n, rows == 1 ? Math.Max(n, Math.Min(3, fits)) : n);
        }
    }
    void AddSearchPins()
    {
        var pins = Here.Tabs.Where(t => t.Pinned).ToArray();
        double room = side.Width - 20 - side.BorderThickness.Left - side.BorderThickness.Right;
        var grid = Stack(4);
        int pos = 0;
        foreach (var (count, slots) in PinRows(pins.Length, room, PinHeight))
        {
            var line = GridOf(Enumerable.Repeat(Star(), slots).ToArray());
            line.ColumnSpacing = 4;
            for (int i = 0; i < count; i++) line.Add(TabRow(pins[pos++], true, false), i);
            grid.Children.Add(line);
        }
        tabColumn.Children.Add(grid);
        var rule = Rule();
        rule.Margin = new(0, 3, 0, 3);
        tabColumn.Children.Add(rule);
    }
    Button AddTabButton(bool top)
    {
        var add = top ? Tool("\uE710", "New tab  Ctrl+T", () => NewTab()) :
            Quiet ? QuietNewTab() : RowLink("\uE710", "New tab", "Ctrl+T", () => NewTab(), Folded);
        if (!top)
        {
            add.Height = TabHeight;
            add.Opacity = Quiet ? 1 : .85;
        }
        ToolTipService.SetToolTip(add, "New tab  Ctrl+T\nRight-click to move this button");
        void Placement()
        {
            var menu = new SiftMenu();
            void Position(string value, string label) =>
                menu.Option(label, () => SetNewTabPosition(value), state.Layout.NewTab == value ? "\uE73E" : null);
            Position("Before", "Before tabs");
            Position("After", "After tabs");
            Position("Fixed", top ? "At the far right" : "Pinned to the bottom");
            menu.Divider();
            menu.Option("Customize layout", () => CustomizeLayout("Tabs"), "\uE90C");
            OpenMenu(menu, add, "New tab button");
        }
        add.RightTapped += (_, e) => { e.Handled = true; Placement(); };
        add.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Application || (e.Key == Key.F10 && KeyboardModifiers() == VirtualKeyModifiers.Shift))
            {
                e.Handled = true;
                Placement();
            }
        };
        PressFeedback(add);
        return add;
    }
    Button QuietNewTab()
    {
        var content = GridOf(Folded ? [Star()] : [Px(15), Star(), Auto]);
        content.Add(Icon("\uE710", 11, Muted));
        if (!Folded)
        {
            content.Add(Text("New tab", TabTitleSize, Muted), 1).Margin = new(8, 0, 0, 0);
            if (side.Width >= 194)
                content.Add(Text("Ctrl+T", 11, Faint), 2).Margin = new(4, 0, 10, 0);
        }
        var add = Clickable(content, "New tab  Ctrl+T", () => NewTab(), TabHeight);
        add.Padding = new(Folded ? 0 : 10, 0, 0, 0);
        add.HorizontalContentAlignment = H.Stretch;
        add.CornerRadius = new(9);
        return add;
    }
    Button TabLayoutButton()
    {
        Button anchor = null!;
        anchor = Tool("\uE90C", "Tab layout", () => ShowLayouts(anchor), 32, 15);
        return anchor;
    }
    Grid SidebarTools(bool folded)
    {
        // The action pad always stays outside the tab scroller. An explicitly
        // empty pad should leave no unused divider or vertical padding.
        var custom = state.Layout.Footer;
        if (custom is { Count: 0 }) return GridOf();
        var buttons = custom == null ? DefaultSidebarButtons(folded) : custom.Select(LayoutAction).ToArray();
        var tools = folded
            ? GridOf([Star(), Star()], buttons.Length > 2 ? [Auto, Auto] : [Auto])
            : !Quiet && custom == null ? GridOf([Star(3), Star(), Star(), Star()])
            : GridOf(Enumerable.Repeat(Quiet ? Auto : Star(), buttons.Length).ToArray());
        tools.BorderBrush = Line;
        tools.BorderThickness = new(0, 1, 0, 0);
        if (Quiet) tools.ColumnSpacing = 2;
        tools.Margin = new(0, 5, 0, 0);
        tools.Padding = new(0, 5, 0, 0);
        for (int i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            button.Width = Quiet && !folded ? 28 : double.NaN;
            button.Height = Quiet ? 28 : 32;
            if (button.Content is FontIcon icon)
            {
                icon.Foreground = Muted;
                if (Quiet) icon.FontSize = 14;
            }
            tools.Add(button, folded ? i % 2 : i, folded ? i / 2 : 0);
        }
        return tools;
    }
    Button[] DefaultSidebarButtons(bool folded)
    {
        Button spaces = null!;
        spaces = Tool("\uE8F1", "Spaces", () => SpaceMenu(spaces));
        var search = Tool("\uE721", "Search tabs and tools  Ctrl+K", () => ShowAddress(true));
        var settings = Tool("\uE713", "Settings  Ctrl+,", () => ShowPanel("Settings"));
        if (!folded && !Quiet)
        {
            var label = GridOf([Px(16), Star()]);
            label.Add(Icon("\uE713", 15, Muted));
            label.Add(Text("Settings", 13, Ink), 1).Margin = new(6, 0, 0, 0);
            settings.Content = label;
            settings.Padding = new(5, 0, 0, 0);
            settings.HorizontalContentAlignment = H.Stretch;
        }
        return [settings, search, spaces, TabLayoutButton()];
    }

    void RefreshSpaceCount()
    {
        if (spaceTabCount == null || shownTabCount == Here.Tabs.Count) return;
        shownTabCount = Here.Tabs.Count;
        spaceTabCount.Text = shownTabCount.ToString();
        Name(spaceTabCount, shownTabCount == 1 ? "1 open tab" : shownTabCount + " open tabs", false);
    }
    bool scrollQueued;
    void ScrollToCurrent()
    {
        if (full || Here.Active == scrolledTo || tabFocus is not { } el)
            return;
        scrolledTo = Here.Active;
        void AfterLoad(object sender, RoutedEventArgs args)
        {
            el.Loaded -= AfterLoad;
            if (el == tabFocus) QueueTabScroll();
        }
        if (!el.IsLoaded) el.Loaded += AfterLoad;
        else QueueTabScroll();
    }
    void QueueTabScroll()
    {
        if (scrollQueued || quitting) return;
        scrollQueued = DispatcherQueue.TryEnqueue(() =>
        {
            scrollQueued = false;
            RevealCurrentTab();
        });
    }
    // At most one scroll for the last selected tab in an input burst. Keep
    // viewport measurements out of the selection/layout pass and leave some
    // room in the direction of travel so a held shortcut scrolls less often.
    void RevealCurrentTab()
    {
        if (quitting || full || tabFocus is not { IsLoaded: true } target) return;
        bool top = state.TopTabs;
        var viewport = top ? acrossScroll : tabsScroll;
        double limit = top ? viewport.ScrollableWidth : viewport.ScrollableHeight;
        if (limit <= .5) return;
        double size = top ? viewport.ViewportWidth : viewport.ViewportHeight;
        if (size <= 0) return;
        var pos = target.TransformToVisual(top ? tabRow : tabColumn).TransformPoint(default);
        double start = top ? pos.X : pos.Y;
        double length = top ? target.ActualWidth : target.ActualHeight;
        double end = start + length;
        double offset = top ? viewport.HorizontalOffset : viewport.VerticalOffset;
        if (start >= offset - .5 && end <= offset + size + .5) return;
        double room = Math.Clamp((size - length) * .25, 0, 4 * length);
        double next = Math.Clamp(start < offset ? start - room : Math.Min(start, end - size + room), 0, limit);
        if (Math.Abs(next - offset) <= .5) return;
        if (top) viewport.ChangeView(next, null, null, true);
        else viewport.ChangeView(null, next, null, true);
    }
    Border TabRow(BrowserTab t, bool small, bool top)
    {
        var cell = new Cell(t, t.Pinned, new Border(), small, top);
        cells.Add(cell);
        cell.Host.Child = BuildTab(cell, t, small, top);
        RefreshCell(cell);
        return cell.Host;
    }
    void RefreshCell(Cell cell)
    {
        var t = cell.Tab;
        var p = pages.GetValueOrDefault(t.Id);
        var badge = new Badge(t.Label, t.Url, t.Muted, p?.Playing == true, p?.Sleeping == true, p?.Loading == true, Here.Panes.Contains(t.Id), p?.Favicon);
        bool active = t.Id == Here.Active;
        bool changed = cell.Last != badge;
        if (changed)
        {
            var previous = cell.Last;
            cell.Last = badge;
            // Audio events can fire in bursts. Keep the title, favicon and their
            // pointer captures in place when only the speaker changes.
            if (cell.Small || previous is not Badge old || (old with { Playing = badge.Playing, Muted = badge.Muted }) != badge)
                UpdateTabContents(cell, t, p);
            if (!cell.Small && (cell.Sound != null || badge.Playing || badge.Muted))
                UpdateTabSound(cell, badge, previous);
        }
        if (!changed && active == cell.Selected)
            return;
        bool switched = cell.Selected != active;
        cell.Selected = active;
        if (cell.Title != null && (switched || active))
            cell.Title.FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        if (switched)
        {
            if (active && AnimateSelection(lastActive, cell))
                cell.Host.BackgroundTransition = cell.SelectionFade ??= new BrushTransition { Duration = TimeSpan.FromMilliseconds(60) };
            else if (cell.SelectionFade != null) cell.Host.BackgroundTransition = null;
            cell.Marker.Opacity = active ? 1 : 0;
        }
        cell.Host.BorderBrush = badge.Split ? Brush(Tints[Here.Tint], active ? (byte)150 : (byte)55) : active && !Quiet ? ShellEdge : clearRow;
        if (Quiet) UpdateQuietRow(cell);
        else
        {
            cell.Host.Background = active ? SelectedFill : t.Pinned ? Tile : clearRow;
            if (cell.Close?.Content is FontIcon icon) icon.Foreground = active ? Ink : Muted;
            if (cell.Title != null) cell.Title.Foreground = active ? Ink : Muted;
        }
        if (active)
        {
            tabFocus = cell.Host;
            lastActive = cell;
        }
    }
    void UpdateQuietRow(Cell cell)
    {
        // The live wash is the marker, underneath both buttons. Never
        // replace controls while a pointer has capture.
        cell.Host.Background = cell.Selected ? clearRow : cell.Hovered ? Wash : cell.Pinned ? Tile : clearRow;
        if (cell.Title != null)
            cell.Title.Foreground = cell.Selected || cell.Hovered ? Ink : Muted;
        var close = cell.Close!;
        bool reveal = cell.Selected || cell.Hovered || cell.Hit!.FocusState != FocusState.Unfocused ||
            close.FocusState != FocusState.Unfocused || cell.Sound is { FocusState: not FocusState.Unfocused };
        close.Opacity = reveal ? 1 : 0;
        close.IsHitTestVisible = reveal;
        // Unoccupied tiles show their mark in the centre. Revealing the
        // close button restores the two independent hit regions.
        if (cell.Small) Grid.SetColumnSpan(cell.Hit!, reveal ? 1 : 2);
    }
    void HoverTab(Cell cell, bool hovered)
    {
        if (cell.Hovered == hovered) return;
        cell.Hovered = hovered;
        if (!cell.Selected)
            cell.Host.BackgroundTransition = MotionEnabled
                ? cell.SelectionFade ??= new BrushTransition { Duration = TimeSpan.FromMilliseconds(60) } : null;
        UpdateQuietRow(cell);
    }
    FrameworkElement SpaceSwitch(bool small)
    {
        // Search Side.swift's SpaceHeading with a Windows menu target and
        // a live count. Preserve the same button when a tab opens or closes.
        if (Quiet && !small)
        {
            var header = GridOf([Auto, Star(), Auto, Auto]);
            header.Add(new Border
            {
                Width = 20, Height = 20, CornerRadius = new(6),
                Background = Brush(Tints[Here.Tint], 34), VerticalAlignment = V.Center,
                Child = Icon("\uE8F1", 12, spaceInk)
            });
            header.Add(Text(Here.Name, 12.5, Ink, true), 1).Margin = new(7, 0, 5, 0);
            spaceTabCount = Text("", 11, Muted, true);
            spaceTabCount.HorizontalAlignment = H.Center;
            header.Add(new Border
            {
                Child = spaceTabCount, Background = Tile, Padding = new(5, 0, 5, 1),
                MinWidth = 20, Height = 18, VerticalAlignment = V.Center, CornerRadius = new(9)
            }, 2);
            RefreshSpaceCount();
            header.Add(Icon("\uE70D", 9, Muted), 3).Margin = new(7, 0, 0, 0);
            Button picker = null!;
            picker = Clickable(header, "Spaces · " + Here.Name, () => SpaceMenu(picker), 32);
            picker.HorizontalContentAlignment = H.Stretch;
            picker.Padding = new(7, 0, 9, 0);
            picker.Margin = new(0, 0, 0, 5);
            return picker;
        }
        var content = GridOf([Auto, Star(), Auto]);
        if (state.Spaces.Count > 1)
            content.Add(new Ellipse { Width = 8, Height = 8, Fill = Brush(Tints[Here.Tint]), VerticalAlignment = V.Center, Margin = new(3, 0, 3, 0) });
        else
            content.Add(Icon("\uE8F1", 15, Muted));
        if (!small)
        {
            var n = content.Add(Text(Here.Name, 12, Muted, true), 1);
            n.Margin = new(9, 0, 5, 0);
            content.Add(Icon("\uE70D", 11, Muted), 2);
        }
        else if (state.Spaces.Count > 1)
            content.Add(Icon("\uE70D", 9, Muted), 2);
        Button b = null!;
        b = Clickable(content, "Spaces · " + Here.Name, () => SpaceMenu(b), 35);
        b.HorizontalContentAlignment = small ? H.Center : H.Stretch;
        b.Padding = new(small ? 3 : 9, 0, small ? 3 : 10, 0);
        b.MinWidth = 34;
        b.Margin = small ? new(0, 0, 3, 0) : new(0, 1, 0, 3);
        return b;
    }
    Button RowLink(string glyph, string title, string hint, Action action, bool small = false)
    {
        var content = GridOf([Px(22), Star(), Auto]);
        content.Add(Icon(glyph, 14, Muted));
        if (!small)
        {
            var label = content.Add(Text(title, 13, Ink), 1);
            label.Margin = new(7, 0, 0, 0);
            if (hint != "")
                content.Add(Text(hint, 12, Muted), 2);
        }
        var b = Clickable(content, title + "  " + hint, action, 34);
        b.HorizontalContentAlignment = small ? H.Center : H.Stretch;
        return b;
    }
    FrameworkElement Monogram(string label, double size, bool large = false)
    {
        var letter = Text(Initial(label), large ? 14 : 10.5, Muted, true);
        letter.HorizontalAlignment = H.Center;
        return new Border
        {
            Background = large ? Wash : MonogramFill,
            Width = size,
            Height = size,
            CornerRadius = new(large ? 10 : 4),
            Child = letter,
            VerticalAlignment = V.Center,
            HorizontalAlignment = H.Center
        };
    }
    FrameworkElement Mark(BrowserTab t, bool small)
    {
        var p = pages.GetValueOrDefault(t.Id);
        var size = small ? 18 : Quiet ? (state.CompactControls ? 15 : 17) : 16;
        if (t.Local)
            return Icon(FileGlyph(t.LocalPath!), 14, Muted);
        if (t.Private)
            return Icon("\uE72E", 13, Muted);
        if (p?.Sleeping == true)
            return Icon("\uE708", 14, Faint);
        if (p?.Loading == true)
            return new ProgressRing { IsActive = true, Width = 15, Height = 15 };
        if (p?.Favicon is { } image)
            return new Image { Width = size, Height = size, Source = image, Stretch = Stretch.Uniform };
        if (t.IsBlank)
            return new Image { Width = 16, Height = 16, Source = NewTabMark };
        return Monogram(t.Label, size);
    }
    void UpdateTabContents(Cell cell, BrowserTab t, PageState? p)
    {
        bool small = cell.Small;
        double markSize = Quiet ? (state.CompactControls ? 15 : 17) : 21;
        bool split = !small && Here.Panes.Contains(t.Id);
        var body = GridOf(small ? [Star()] : split ? [Px(markSize), Star(), Auto] : [Px(markSize), Star()]);
        body.Add(Mark(t, small));
        if (small && (t.Muted || p?.Playing == true))
            body.Add(new Ellipse
            {
                Width = 6, Height = 6, Fill = t.Muted ? Muted : Accent, Stroke = SideFill, StrokeThickness = 1,
                Margin = new(15, 0, 0, 14), HorizontalAlignment = H.Center, VerticalAlignment = V.Center,
                IsHitTestVisible = false
            });
        if (!small)
        {
            string title = t.IsBlank && !t.Private && t.Title.Length == 0
                ? (Quiet ? "New tab" : "Start page") : t.Label;
            var text = cell.Title = body.Add(Text(title, TabTitleSize, Muted), 1);
            text.Margin = new(Quiet ? 8 : 5, 0, 3, 0);
            if (split) body.Add(Icon("\uE8A9", 12, Accent), 2);
        }
        var b = cell.Hit!;
        b.Content = body;
        b.Opacity = p?.Sleeping == true ? .72 : 1;
        var sound = small ? t.Muted ? "Muted · " : p?.Playing == true ? "Playing audio · " : "" : "";
        Name(b, (t.Pinned ? "Pinned · " : "") + sound + t.Label + (t.IsBlank || t.Local ? "" : "\n" + t.Url));
        Name(cell.Close!, "Close " + t.Label + "    Ctrl+W");
    }
    bool HasTabSound(BrowserTab t) => t.Muted || pages.GetValueOrDefault(t.Id)?.Playing == true;
    void UpdateTabSound(Cell cell, Badge badge, Badge? previous)
    {
        if (!badge.Playing && !badge.Muted)
        {
            cell.Sound?.Visible(false);
            return;
        }
        var tab = cell.Tab;
        string label = (badge.Muted ? "Unmute " : "Mute ") + badge.Label;
        if (cell.Sound == null)
        {
            // Create the extra target only on first playback. Its column
            // collapses when silent and never occupies the close target.
            var row = (Grid)cell.Host.Child;
            var close = cell.Close!;
            row.ColumnDefinitions.Add(new() { Width = Auto });
            Grid.SetColumnSpan(cell.Marker, 3);
            Grid.SetColumn(close, 2);
            var speaker = cell.Sound = Tool("\uE767", label, () =>
            {
                if (quitting || !Here.Tabs.Contains(tab) || !HasTabSound(tab)) return;
                Mute(tab);
                RefreshCell(cell);
            }, 24, 13);
            speaker.Height = 24;
            speaker.CornerRadius = new(8);
            PressFeedback(speaker);
            Grid.SetColumn(speaker, 1);
            row.Children.Insert(row.Children.IndexOf(close), speaker);
        }
        var button = cell.Sound;
        button.Visible(true);
        Name(button, label);
        var glyph = (FontIcon)button.Content;
        glyph.Glyph = badge.Muted ? "\uE74F" : "\uE767";
        glyph.Foreground = badge.Muted ? Muted : Accent;
        if (previous?.Muted != badge.Muted || previous?.Playing != badge.Playing)
            OpacityIn(glyph, .45f, 90);
    }
    void AddTabAudio(SiftMenu menu, Space source)
    {
        bool privacy = Current.Private;
        bool Eligible(BrowserTab t) => t.Private == privacy && HasTabSound(t);
        if (!source.Tabs.Any(Eligible)) return;
        // Include pins and compact tabs without crowding their icon tiles.
        // An old menu must never toggle a different action or privacy context.
        menu.Group("Tab audio", "\uE767", list =>
        {
            foreach (var t in source.Tabs.Where(Eligible))
            {
                bool muted = t.Muted;
                var name = Navigation.Clean(t.Label, 64).Replace("    ", " ");
                list.Option((muted ? "Unmute " : "Mute ") + name, () =>
                {
                    if (quitting || source != Here || Current.Private != privacy || !source.Tabs.Contains(t) ||
                        muted != t.Muted || !Eligible(t)) return;
                    Mute(t);
                }, muted ? "\uE767" : "\uE74F");
            }
        });
    }
    FrameworkElement BuildTab(Cell cell, BrowserTab t, bool small, bool top)
    {
        // The select and close buttons occupy separate columns in every layout.
        // Only audible, full-width rows need a third button.
        var row = GridOf([Star(), Auto]);
        cell.Host.CornerRadius = new(Quiet ? 9 : 10);
        cell.Host.BorderThickness = new(1);
        // The accent is decorative. The text, hit area and close button stay still.
        var marker = row.Add(cell.Marker, 0, 0, 2);
        if (Quiet)
        {
            row.Background = Clear;
            marker.Background = SelectedFill;
            marker.CornerRadius = new(9);
            marker.Margin = new(-1);
            marker.BorderBrush = tabRim;
            marker.BorderThickness = new(1);
            marker.Child = new Border
            {
                IsHitTestVisible = false,
                Background = t.Private ? Accent : spaceInk,
                CornerRadius = new(2),
                HorizontalAlignment = top ? H.Center : H.Left,
                VerticalAlignment = top ? V.Bottom : V.Center,
                Width = top ? 18 : 2, Height = top ? 2 : 12,
                Margin = top ? new(0, 0, 0, 1) : new(2, 0, 0, 0)
            };
        }
        else
        {
            marker.Background = Accent;
            marker.Width = top ? 23 : 3;
            marker.Height = top ? 3 : 17;
            marker.HorizontalAlignment = top ? H.Center : H.Left;
            marker.VerticalAlignment = top ? V.Bottom : V.Center;
            Canvas.SetZIndex(marker, 1);
        }
        if (top)
            row.Width = small ? 62 : 184;
        double height = Quiet ? (small && !top ? PinHeight : TabHeight) - 2 : TabHeight;
        var b = cell.Hit = row.Add(Clickable("", t.Label, () => Select(t), height));
        b.HorizontalContentAlignment = H.Stretch;
        b.Padding = small ? new(1, 0, 0, 0) : Quiet ? new(9, 0, 0, 0) : new(6, 0, 3, 0);
        b.CornerRadius = new(9);
        PressFeedback(b);
        var close = cell.Close = row.Add(Tool("\uE711", "Close tab", () => CloseTab(t), small ? 24 : Quiet ? 30 : 28, 13), 1);
        close.Height = Quiet ? height : 28;
        close.Margin = Quiet ? new(0) : new(0, 0, small ? 1 : 2, 0);
        if (Quiet)
        {
            b.Resources["ButtonBackgroundPointerOver"] = Clear;
            close.Resources["ButtonBackgroundPointerOver"] = Clear;
            var glyph = Icon("\uE711", 8, Muted);
            var disc = new Border
            {
                Width = 15, Height = 15, CornerRadius = new(8), Background = Line,
                Child = glyph
            };
            close.Content = disc;
            close.PointerEntered += (_, _) => { disc.Background = FocusLine; glyph.Foreground = Ink; };
            close.PointerExited += (_, _) => { disc.Background = Line; glyph.Foreground = Muted; };
            row.PointerEntered += (_, _) => HoverTab(cell, true);
            row.PointerExited += (_, _) => HoverTab(cell, false);
            row.GotFocus += (_, _) => UpdateQuietRow(cell);
            row.LostFocus += (_, _) => UpdateQuietRow(cell);
        }
        PressFeedback(close);
        row.RightTapped += (_, e) => { e.Handled = true; TabMenu(b, t); };
        b.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Application || (e.Key == Key.F10 && KeyboardModifiers() == VirtualKeyModifiers.Shift))
            {
                e.Handled = true;
                TabMenu(b, t);
            }
        };
        row.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.GetCurrentPoint(row).Properties.IsMiddleButtonPressed)
            {
                e.Handled = true;
                DispatcherQueue.TryEnqueue(() => { if (!quitting) CloseTab(t); });
            }
        }), true);
        b.CanDrag = true;
        b.AllowDrop = true;
        b.DragStarting += (_, e) => { dragged = t; e.Data.RequestedOperation = DataPackageOperation.Move; e.Data.SetText("Sift tab"); };
        b.DragOver += (_, e) => { if (dragged != null && dragged.Pinned == t.Pinned) e.AcceptedOperation = DataPackageOperation.Move; };
        b.Drop += (_, e) => { if (dragged != null) { Here.Reorder(dragged, t); dragged = null; Changed(); e.Handled = true; } };
        b.DropCompleted += (_, _) => dragged = null;
        return row;
    }
    void TabMenu(Button b, BrowserTab t)
    {
        SiftMenu menu = new();
        if (!t.Private && !t.Local)
            menu.Option(t.Pinned ? "Unpin tab" : "Pin tab", () => { Here.Pin(t); Changed(); }, "\uE718");
        if (t.LocalPath is string path)
            menu.Option("Show in folder", () => RevealFile(path), "\uE838");
        menu.Option("Duplicate tab    Ctrl+Shift+K", () => DuplicateTab(t), "\uE8C8");
        menu.Option(t.Muted ? "Unmute tab" : "Mute tab", () => Mute(t), t.Muted ? "\uE767" : "\uE74F");
        if (t != Current && !Here.Panes.Contains(t.Id))
            menu.Option("Open beside current page", () => AddPane(t), "\uE8A9", Here.Panes.Count < 4);
        if (Here.Panes.Contains(t.Id))
            menu.Option("Show only this tab", () => { Here.Single(); Select(t); });
        if (!t.IsBlank && !t.Local)
        {
            menu.Option("Copy address", () => CopyText(t.Url), "\uE8C8");
            menu.Option(t.KeepAwake ? "Allow sleep" : "Keep awake", () => { t.KeepAwake = !t.KeepAwake; if (t.KeepAwake && pages.TryGetValue(t.Id, out var page)) Wake(page); Dirty(); });
            if (pages.TryGetValue(t.Id, out var p) && p.Core != null && !Here.Visible.Contains(t) && !p.Sleeping && !t.KeepAwake && !p.Playing && !t.Pinned)
                menu.Option("Put to sleep", () => _ = Suspend(p));
        }
        AddMoveOptions(menu, t);
        menu.Group("This Space", "\uE8F1", AddSpaceTools);
        menu.Divider();
        menu.Option("Close tab    Ctrl+W", () => CloseTab(t), "\uE711");
        AddTabActions(menu, t);
        OpenMenu(menu, b, "Tab options");
    }
    void AddMoveOptions(SiftMenu menu, BrowserTab tab)
    {
        var source = Here;
        if (!source.Tabs.Contains(tab)) return;
        var first = source.Tabs.First(t => t.Pinned == tab.Pinned);
        var last = source.Tabs.Last(t => t.Pinned == tab.Pinned);
        if (first == last && state.Spaces.Count == 1) return;
        void Move(BrowserTab edge)
        {
            if (source != Here || !source.Tabs.Contains(tab) || !source.Tabs.Contains(edge) || tab.Pinned != edge.Pinned)
                return;
            // Reorder only the tab list, leaving the controller, form data,
            // split panes, downloads and the active tab untouched.
            source.Reorder(tab, edge);
            RenderTabs();
            Dirty();
        }
        menu.Group("Move tab", "\uE8F1", sub =>
        {
            if (first != last)
            {
                sub.Option(tab.Pinned ? "First pinned position" : "First position", () => Move(first), "\uE74A", first != tab);
                sub.Option(tab.Pinned ? "Last pinned position" : "Last position", () => Move(last), "\uE74B", last != tab);
                if (state.Spaces.Count > 1) sub.Divider();
            }
            foreach (var destination in state.Spaces.Where(s => s != source))
                sub.Option("To " + destination.Name, () =>
                {
                    if (Here != source || !source.Tabs.Contains(tab) || !state.Spaces.Contains(destination)) return;
                    state.Move(tab, source, destination);
                    Rebuild();
                }, "\uE8F1");
        });
    }
    void DuplicateTab(BrowserTab tab)
    {
        if (tab.LocalPath is string path)
            OpenFiles([path], tab.Private);
        else
            NewTab(tab.Url, tab.Private);
    }
    BrowserTab? LastUsedTab()
    {
        // The sleep timer already tracks when a page left the screen. Only
        // inspect this Space on demand. Never replace a pane in a split.
        if (Here.Panes.Count != 0) return null;
        var active = Current;
        PageState? last = null;
        foreach (var tab in Here.Tabs)
            if (tab != active && tab.Private == active.Private && pages.TryGetValue(tab.Id, out var page) &&
                !page.Disposed && (last == null || page.LastHidden > last.LastHidden))
                last = page;
        return last?.Tab;
    }
    static string[] RegularTabLinks(Space space) => space.Tabs.Where(CanBookmarkTab)
        .Select(t => t.Url).Distinct(StringComparer.Ordinal).ToArray();
    void AddSpaceTools(SiftMenu menu)
    {
        var source = Here;
        var last = LastUsedTab();
        bool hasLinks = source.Tabs.Any(CanBookmarkTab);
        menu.Option("Back to last used tab", () =>
        {
            if (Here == source && last != null && last == LastUsedTab()) Select(last);
        }, "\uE72B", last != null);
        AddTabAudio(menu, source);
        menu.Option("Copy regular tab links", () =>
        {
            if (Here != source) return;
            var links = RegularTabLinks(source);
            if (links.Length == 0) { Notify("No regular tab links in this Space."); return; }
            CopyText(string.Join(Environment.NewLine, links), links.Length == 1 ? "1 link copied" : $"{links.Length} links copied");
        }, "\uE8C8", hasLinks);
        menu.Option("Bookmark regular tabs    Ctrl+Shift+D", BookmarkTabs, "\uE735", hasLinks);
    }
    void AddTabActions(SiftMenu menu, BrowserTab tab)
    {
        menu.Option("Close other tabs", () => CloseRelatedTabs(tab, false), null, RelatedTabs(tab, false).Any());
        menu.Option(state.TopTabs ? "Close tabs to the right" : "Close tabs below",
            () => CloseRelatedTabs(tab, true), null, RelatedTabs(tab, true).Any());
        menu.Option("Reopen closed tab    Ctrl+Shift+T", Undo, "\uE7A7", closed.Count > 0);
    }
    IEnumerable<BrowserTab> RelatedTabs(BrowserTab keep, bool after)
    {
        int index = Here.Tabs.IndexOf(keep);
        if (index < 0) yield break;
        for (int i = Here.Tabs.Count - 1; i >= (after ? index + 1 : 0); i--)
        {
            var t = Here.Tabs[i];
            if (t != keep && !t.Pinned && t.Private == keep.Private && pages.GetValueOrDefault(t.Id)?.Downloads is not > 0)
                yield return t;
        }
    }
    void CloseRelatedTabs(BrowserTab keep, bool after)
    {
        // Remove from the end so that the original indexes survive Ctrl+Shift+T.
        var others = RelatedTabs(keep, after).ToArray();
        if (others.Length == 0) return;
        if (others.Contains(Current)) Here.Select(keep);
        foreach (var other in others) RemovePage(Here, other);
        Rebuild();
    }
    void SpaceMenu(Button b)
    {
        var m = new SiftMenu();
        for (int i = 0; i < state.Spaces.Count; i++)
        {
            var s = state.Spaces[i];
            string hint = i < 9 ? $"    Alt+{i + 1}" : "";
            m.Option($"{s.Name}  ·  {s.Tabs.Count}{hint}", () => SwitchSpace(s), s == Here ? "\uE73E" : null);
        }
        m.Divider();
        m.Option("New Space", () => SpaceEditor(null), "\uE710");
        m.Option("Edit this Space", () => SpaceEditor(Here), "\uE70F");
        if (state.Spaces.Count > 1)
        {
            var dest = state.Spaces.First(s => s != Here);
            m.Option("Merge tabs into " + dest.Name, () => { state.MergeSpace(Here, dest); Rebuild(); });
        }
        OpenMenu(m, b, "Spaces");
    }
    void SplitMenu()
    {
        SiftMenu menu = new();
        if (Here.Panes.Count > 0)
        {
            menu.Option("Focus left    Ctrl+Alt+←", () => StepPane(-1), "\uE72B");
            menu.Option("Focus right    Ctrl+Alt+→", () => StepPane(1), "\uE72A");
            menu.Option("Exit split view", () => { Here.Single(); Rebuild(); }, "\uE711");
        }
        menu.Option("Add a new pane    Ctrl+Alt+N", () => AddPane(), "\uE710", Here.Panes.Count < 4);
        if (Here.Panes.Count < 4)
        {
            foreach (var t in Here.Tabs.Except(Here.Visible).Where(t => t.Private == Current.Private).Take(14))
                menu.Option(Navigation.Clean(t.Label, 50), () => AddPane(t));
        }
        OpenMenu(menu, more, "Split view");
    }
    void SiteMenu()
    {
        var host = Navigation.Host(Current.Url);
        if (host == "")
        {
            ShowExtensions();
            return;
        }
        SiftMenu m = new();
        m.Option(host, () => CopyText(Current.Url), "\uE8C8");
        m.Option((pages.GetValueOrDefault(Current.Id)?.Blocked ?? 0) + " blocked on this page", () => { }, null, false);
        var page = pages[Current.Id];
        var active = Protects(page, host);
        m.Option(page.TextMode ? "Text view uses no extension" : Current.Private ? "Private tab · Sift protection only" :
            installed?.IsEnabled == true ? installed.Name + " enabled in regular profile" : "Regular tab · extension unconfirmed", () => { }, null, false);
        if (Current.Private && !string.IsNullOrEmpty(state.ExtensionId) && !page.TextMode)
            m.Option("Open in regular tab with saved sign-ins", () => NewTab(Current.Url, false), "\uE77B");
        if (Shield.YouTubeHost(host) && active && !page.TextMode)
            m.Option(state.YouTubeProtection ? "YouTube ad controls on" : "YouTube ad controls off", () => ShowPanel("Settings"));
        m.Option(!state.ShieldOn ? "Protection disabled in Settings" : active ? "Pause on this site" : "Enable on this site", () =>
        {
            if (Current.Private)
                page.PausedHost = active ? host : "";
            else if (active)
                state.Exceptions.Add(host);
            else
                state.Exceptions.Remove(host);
            Dirty();
            RenderBar();
            Reload();
        }, "\uEA18", state.ShieldOn && !page.TextMode);
        m.Option("uBlock Origin", ShowExtensions, "\uEA18");
        m.Option("Settings", () => ShowPanel("Settings"), "\uE713");
        OpenMenu(m, shield, "Site protection");
    }
    const string LeftLayout = "Left", RightLayout = "Right", CompactLayout = "Compact", TopLayout = "Top";
    string ChosenLayout => state.TopTabs ? TopLayout : state.Folded ? CompactLayout : state.Layout.SideRight ? RightLayout : LeftLayout;
    void ChooseLayout(string mode)
    {
        bool changed = mode != ChosenLayout || HiddenColumn;
        state.SidebarHidden = false;
        state.TopTabs = mode == TopLayout;
        state.Folded = mode == CompactLayout;
        // Top and compact modes preserve the user's last sidebar edge.
        if (mode is LeftLayout or RightLayout && state.Layout.SideRight != (mode == RightLayout))
        {
            state.Layout.SideRight = mode == RightLayout;
            tabStyle = null;
            ApplySidebarSide();
        }
        ResizeBar();
        RenderTabs();
        LayoutPages();
        if (changed) AnimateLayout();
        Dirty();
        if (compact && mode is LeftLayout or RightLayout) Notify("Widen the window to see full tab titles.");
    }
    void ShowLayouts(Button anchor)
    {
        SiftMenu menu = new();
        foreach (var (mode, label, icon) in new[] {
            (LeftLayout, "Left sidebar", "\uE8A0"), (RightLayout, "Right sidebar", "\uE8A0"),
            (CompactLayout, "Compact sidebar", "\uE700"),
            (TopLayout, "Tabs on top", "\uE8A9") })
            menu.Option(label, () => ChooseLayout(mode), ChosenLayout == mode ? "\uE73E" : icon);
        menu.Divider();
        menu.Option("Customize layout", () => CustomizeLayout("Tabs"), "\uE90C");
        OpenMenu(menu, anchor, "Tab layout");
    }

    SiftMenu BrowserMenu()
    {
        SiftMenu m = new();
        m.Option("New tab    Ctrl+T", () => NewTab(), "\uE710");
        m.Option("Private tab    Ctrl+Shift+N", () => NewTab("", true), "\uE72E");
        m.Option("Open files    Ctrl+O", ChooseFiles, "\uE8E5");
        m.Option("Search tabs and tools    Ctrl+K", () => ShowAddress(true), "\uE721");
        m.Divider();
        m.Option("Bookmarks    Ctrl+Shift+B", () => ShowPanel("Bookmarks"), "\uE734");
        m.Option("History    Ctrl+H", () => ShowPanel("History"), "\uE81C");
        m.Option("Downloads    Ctrl+J", ShowDownloads, "\uE896");
        m.Divider();
        m.Group("Tabs and layout", "\uE8A9", group =>
        {
            if (Quiet && !state.TopTabs)
                group.Option(HiddenColumn ? "Show sidebar    Ctrl+S" : "Hide sidebar    Ctrl+S", ToggleLayout, "\uE8A0");
            group.Option("Tab layout    " + ChosenLayout, () => ShowLayouts(more), "\uE90C");
            group.Option("Spaces", () => SpaceMenu(more), "\uE8F1");
            group.Option("Split view", SplitMenu, "\uE8A9");
            group.Option("Full screen    F11", ToggleFull, "\uE740");
            group.Divider();
            group.Option("New regular tab    Ctrl+N", () => NewTab("", false), "\uE710");
            AddMoveOptions(group, Current);
            AddSpaceTools(group);
            group.Divider();
            group.Option("Close tab    Ctrl+W", () => CloseTab(Current), "\uE711");
            AddTabActions(group, Current);
        });
        if (!Current.IsBlank)
        {
            m.Group("Page tools", "\uE7C3", group =>
            {
                group.Option("Find on page    Ctrl+F", FindOnPage, "\uE721", CanFind);
                group.Option("Zoom in    Ctrl++", () => ChangeZoom(1), "\uE8A3", CanZoom);
                group.Option("Zoom out    Ctrl+−", () => ChangeZoom(-1), "\uE71F", CanZoom);
                group.Option("Reset zoom  ·  " + ZoomLabel + "    Ctrl+0", () => ChangeZoom(0), null, CanZoom);
                group.Option("Print    Ctrl+P", PrintPage, "\uE749", CanPrint);
                if (!Current.Local)
                {
                    group.Option("Copy address    Ctrl+Shift+L", CopyAddress, "\uE8C8");
                    group.Option("Reading mode    Ctrl+Shift+R", () => ToggleReader(Current), "\uE736");
                    group.Option(state.Bookmarks.Any(x => x.Url == Current.Url) ? "Remove bookmark    Ctrl+D" : "Bookmark page    Ctrl+D", ToggleBookmark, "\uE734");
                }
                group.Option("Home    Alt+Home", GoHome, "\uE80F");
                group.Option("Reload or stop    Ctrl+R", Reload, "\uE72C");
                group.Option("Back    Alt+Left", () => Travel(-1), "\uE72B", back.IsEnabled);
                group.Option("Forward    Alt+Right", () => Travel(1), "\uE72A", forward.IsEnabled);
            });
        }
        m.Group("Extensions", "\uEA86", group =>
        {
            group.Option("Manage extensions    Ctrl+Shift+E", ShowAddons, "\uEA86");
            group.Divider();
            group.Option("uBlock Origin", ShowExtensions, "\uEA18");
            group.Option("NoMusic    Ctrl+Alt+F", ShowNoMusic, "\uE767");
            group.Option("HaramBlur    Ctrl+Alt+B", ShowHaramBlur, "\uE890");
        });
        m.Option("Profiles    Ctrl+Shift+M", ShowProfiles, "\uE77B");
        m.Option("iCloud Passwords    Ctrl+Shift+P", OpenPasswords, "\uE72E");
        m.Divider();
        m.Group("Appearance", Night ? "\uE708" : "\uE706", options =>
        {
            foreach (var (mode, glyph) in ThemeModes)
                options.Option(mode == "System" ? "System (follow Windows)" : mode,
                    () => ChooseAppearance(mode), state.Theme == mode ? "\uE73E" : glyph);
        });
        m.Option("Customize layout", () => CustomizeLayout("Toolbar"), "\uE90C");
        m.Option("Settings    Ctrl+,", () => ShowPanel("Settings"), "\uE713");
        m.Option("Check for updates", OpenUpdates, "\uE895");
        return m;
    }
    bool CopyText(string text, string message = "Address copied")
    {
        try
        {
            var d = new DataPackage();
            d.SetText(text);
            Clipboard.SetContent(d);
            Notify(message);
            return true;
        }
        catch { Notify("Clipboard unavailable"); return false; }
    }
}
