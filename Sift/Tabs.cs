using Windows.ApplicationModel.DataTransfer;
using Microsoft.UI.Xaml.Shapes;

namespace Sift;

internal sealed partial class BrowserWindow
{
    BrowserTab? dragged;
    // Keep rows and keyboard focus in place during page loads, switches,
    // theme changes, and routine tab additions and removals.
    readonly record struct TabStyle(Space Space, string Name, int Tint, int Count, bool Top, bool Folded, double Width);
    readonly record struct Badge(string Label, string Url, bool Muted, bool Playing, bool Sleeping,
        bool Loading, bool Split, object? Favicon);
    sealed record Cell(BrowserTab Tab, bool Pinned, Border Host, bool Small, bool Top)
    {
        public Badge? Last;
        public Button? Hit;
        public Button? Close;
        public TextBlock? Title;
        public bool Selected;
    }
    TabStyle? tabStyle;
    readonly List<Cell> cells = [];
    Guid lastActive;
    void RenderTabs()
    {
        if (!ready || quitting)
            return;
        bool top = state.TopTabs;
        side.Visible(!top && !full);
        strip.Visible(top && !full);
        head.Visible(!full);
        side.Width = Folded ? 74 : state.SideWidth;
        var style = new TabStyle(Here, Here.Name, Here.Tint, state.Spaces.Count, top, Folded, side.Width);
        if (style == tabStyle)
        {
            if (cells.Count > Here.Tabs.Count)
            {
                var remaining = Here.Tabs.ToHashSet();
                for (int i = cells.Count - 1; i >= 0; i--)
                {
                    var cell = cells[i];
                    if (remaining.Contains(cell.Tab) || cell.Pinned && !top) continue;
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
                    else tabColumn.Children.Insert(tabColumn.Children.Count - 1, item);
                }
                ScrollToCurrent();
                return;
            }
        }
        side.Padding = new(8, 4, 3, 6);
        cells.Clear();
        tabStyle = style;
        tabColumn.Children.Clear();
        tabRow.Children.Clear();
        tabFocus = null;
        scrolledTo = Guid.Empty;
        spaceButton.Child = null;
        bottomTools.Child = null;
        if (strip.Child is Grid previous)
            previous.Children.Clear();
        if (top)
        {
            var line = GridOf([Auto, Star(), Auto, Auto]);
            line.Padding = new(5, 1, 5, 2);
            line.Add(SpaceSwitch(true));
            acrossScroll.Content = tabRow;
            line.Add(acrossScroll, 1);
            foreach (var t in Here.Tabs)
                tabRow.Children.Add(TabRow(t, t.Pinned, true));
            line.Add(Tool("\uE710", "New tab  Ctrl+T", () => NewTab()), 2);
            line.Add(Tool("\uE70D", "Search tabs and tools  Ctrl+K", () => ShowAddress(true)), 3);
            strip.Child = line;
        }
        else
        {
            if (state.Spaces.Count > 1)
                spaceButton.Child = SpaceSwitch(Folded);
            if (Here.Tabs.Any(t => t.Pinned))
            {
                StackPanel? line = null;
                int pos = 0, perLine = Folded ? 1 : Math.Max(2, (int)((side.Width - 14) / 64));
                foreach (var t in Here.Tabs.Where(t => t.Pinned))
                {
                    if (pos++ % perLine == 0)
                    {
                        line = Stack(4, true);
                        line.Margin = new(2, 2, 0, 2);
                        tabColumn.Children.Add(line);
                    }
                    var item = TabRow(t, true, false);
                    item.Width = (side.Width - 20 - (perLine - 1) * 4) / perLine;
                    line!.Children.Add(item);
                }
                tabColumn.Children.Add(Rule());
            }
            foreach (var t in Here.Tabs.Where(t => !t.Pinned))
                tabColumn.Children.Add(TabRow(t, Folded, false));
            var add = RowLink("\uE710", "New tab", "", () => NewTab(), Folded);
            add.Height = 30;
            add.Opacity = .8;
            Name(add, "New tab  Ctrl+T");
            tabColumn.Children.Add(add);
            var foot = Stack(3, !Folded);
            foot.HorizontalAlignment = Folded ? H.Center : H.Left;
            foot.Margin = new(0, 4, 0, 0);
            foot.Children.Add(Tool("\uE9E9", "Settings  Ctrl+,", () => ShowPanel("Settings"), 31, 14));
            if (state.Spaces.Count == 1 && !Folded)
            {
                Button spaces = null!;
                spaces = Tool("\uE8F1", "Spaces", () => SpaceMenu(spaces), 30, 13);
                foot.Children.Add(spaces);
            }
            foot.Opacity = .78;
            bottomTools.Child = foot;
        }
        ScrollToCurrent();
    }
    void ScrollToCurrent()
    {
        if (Current.Id != scrolledTo && tabFocus != null)
        {
            scrolledTo = Current.Id;
            var el = tabFocus;
            DispatcherQueue.TryEnqueue(() => { if (el.IsLoaded && el == tabFocus) el.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false }); });
        }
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
            cell.Last = badge;
            // Preserve the two buttons (and their pointer captures) while a page,
            // favicon or media state is changing under the cursor.
            UpdateTabContents(cell, t, p);
        }
        if (!changed && active == cell.Selected)
            return;
        cell.Selected = active;
        cell.Host.Background = active ? ActiveTab : t.Pinned ? Tile : Clear;
        cell.Host.BorderBrush = badge.Split ? Brush(Tints[Here.Tint], active ? (byte)150 : (byte)55) : Clear;
        if (cell.Close?.Content is FontIcon icon)
            icon.Foreground = active ? Ink : Muted;
        if (cell.Title != null)
            cell.Title.Foreground = active ? Ink : Muted;
        if (active)
        {
            tabFocus = cell.Host;
            if (lastActive != Guid.Empty && lastActive != t.Id)
                Reveal(cell.Host, cell.Top ? 0 : 3, cell.Top ? 2 : 0, 140, .78f);
            lastActive = t.Id;
        }
    }
    FrameworkElement SpaceSwitch(bool small)
    {
        var content = GridOf([Auto, Star(), Auto]);
        content.Add(new Ellipse { Width = 9, Height = 9, Fill = Brush(Tints[Here.Tint]), VerticalAlignment = V.Center, Margin = new(3, 0, 3, 0) });
        if (!small)
        {
            var n = content.Add(Text(Here.Name, 12, Muted, true), 1);
            n.Margin = new(9, 0, 5, 0);
            content.Add(Icon("\uE70D", 11, Muted), 2);
        }
        else
            content.Add(Icon("\uE70D", 9, Muted), 2);
        Button b = null!;
        b = Clickable(content, "Spaces · " + Here.Name, () => SpaceMenu(b), 35);
        b.HorizontalContentAlignment = small ? H.Center : H.Stretch;
        b.Padding = new(small ? 3 : 9, 0, small ? 3 : 10, 0);
        b.Margin = new(0, 1, 0, 3);
        return b;
    }
    Button RowLink(string glyph, string title, string hint, Action action, bool small = false)
    {
        var content = GridOf([Px(22), Star(), Auto]);
        content.Add(Icon(glyph, 14, Muted));
        if (!small)
        {
            var label = content.Add(Text(title, 13, Muted), 1);
            label.Margin = new(7, 0, 0, 0);
            if (hint != "")
                content.Add(Text(hint, 11, Faint), 2);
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
        var size = small ? 18 : 16;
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
            return Icon("\uE721", 14, Muted);
        return Monogram(t.Label, size);
    }
    void UpdateTabContents(Cell cell, BrowserTab t, PageState? p)
    {
        bool small = cell.Small;
        var body = GridOf(small ? [Star()] : [Px(21), Star(), Auto]);
        body.Add(Mark(t, small));
        if (!small)
        {
            var text = cell.Title = body.Add(Text(t.Label, 13, Muted), 1);
            text.Margin = new(5, 0, 3, 0);
            if (t.Muted || p?.Playing == true)
                body.Add(Icon(t.Muted ? "\uE74F" : "\uE767", 12, Muted), 2);
            else if (Here.Panes.Contains(t.Id))
                body.Add(Icon("\uE8A9", 12, Accent), 2);
        }
        var b = cell.Hit!;
        b.Content = body;
        b.Opacity = p?.Sleeping == true ? .72 : 1;
        Name(b, t.Label + (t.IsBlank || t.Local ? "" : "\n" + t.Url));
        Name(cell.Close!, "Close " + t.Label + "    Ctrl+W");
    }
    FrameworkElement BuildTab(Cell cell, BrowserTab t, bool small, bool top)
    {
        // The select and close buttons occupy separate columns in every layout.
        // This also gives pinned, touch and compact tabs a real close target.
        var row = GridOf([Star(), Auto]);
        cell.Host.CornerRadius = new(8);
        cell.Host.BorderThickness = new(1);
        if (top)
            row.Width = small ? 62 : 184;
        var b = cell.Hit = row.Add(Clickable("", t.Label, () => Select(t), 32));
        b.HorizontalContentAlignment = H.Stretch;
        b.Padding = small ? new(1, 0, 0, 0) : new(6, 0, 3, 0);
        b.CornerRadius = new(7);
        PressFeedback(b);
        var close = cell.Close = row.Add(Tool("\uE711", "Close tab", () => CloseTab(t), small ? 24 : 28, 13), 1);
        close.Height = 28;
        close.Margin = new(0, 0, small ? 1 : 2, 0);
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
        MenuFlyout menu = new();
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
        if (state.Spaces.Count > 1)
        {
            var sub = new MenuFlyoutSubItem { Text = "Move to Space" };
            foreach (var destination in state.Spaces.Where(s => s != Here))
            {
                var entry = new MenuFlyoutItem { Text = destination.Name };
                entry.Click += (_, _) => { state.Move(t, Here, destination); Rebuild(); };
                sub.Items.Add(entry);
            }
            menu.Items.Add(sub);
        }
        menu.Divider();
        menu.Option("Close tab    Ctrl+W", () => CloseTab(t), "\uE711");
        AddTabActions(menu, t);
        menu.ShowMenu(b);
    }
    void DuplicateTab(BrowserTab tab)
    {
        if (tab.LocalPath is string path)
            OpenFiles([path], tab.Private);
        else
            NewTab(tab.Url, tab.Private);
    }
    void AddTabActions(MenuFlyout menu, BrowserTab tab)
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
        var m = new MenuFlyout();
        foreach (var s in state.Spaces)
            m.Option($"{s.Name}    {s.Tabs.Count}", () => SwitchSpace(s), s == Here ? "\uE73E" : null);
        m.Divider();
        m.Option("New Space", () => SpaceEditor(null), "\uE710");
        m.Option("Edit this Space", () => SpaceEditor(Here), "\uE70F");
        if (state.Spaces.Count > 1)
        {
            var dest = state.Spaces.First(s => s != Here);
            m.Option("Merge tabs into " + dest.Name, () => { state.MergeSpace(Here, dest); Rebuild(); });
        }
        m.ShowMenu(b);
    }
    void SplitMenu()
    {
        MenuFlyout menu = new();
        if (Here.Panes.Count > 0)
            menu.Option("Exit split view", () => { Here.Single(); Rebuild(); }, "\uE711");
        menu.Option("Add a new pane    Ctrl+Alt+N", () => AddPane(), "\uE710", Here.Panes.Count < 4);
        if (Here.Panes.Count < 4)
        {
            foreach (var t in Here.Tabs.Except(Here.Visible).Take(14))
                menu.Option(Navigation.Clean(t.Label, 50), () => AddPane(t));
        }
        menu.ShowMenu(more);
    }
    void SiteMenu()
    {
        var host = Navigation.Host(Current.Url);
        if (host == "")
        {
            ShowExtensions();
            return;
        }
        MenuFlyout m = new();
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
        m.ShowMenu(shield);
    }
    void MainMenu() => BrowserMenu().ShowMenu(more);
    MenuFlyout BrowserMenu()
    {
        MenuFlyout m = new();
        void Group(string name, string glyph, Action<MenuFlyout> fill)
        {
            var part = new MenuFlyout();
            fill(part);
            var sub = new MenuFlyoutSubItem { Text = name, Icon = new FontIcon { Glyph = glyph, FontSize = 15 } };
            foreach (var option in part.Items.ToArray())
            {
                part.Items.Remove(option);
                sub.Items.Add(option);
            }
            m.Items.Add(sub);
        }
        m.Option("New regular tab    Ctrl+N", () => NewTab("", false), "\uE710");
        m.Option("New private tab    Ctrl+Shift+N", () => NewTab("", true), "\uE72E");
        m.Option("Close tab    Ctrl+W", () => CloseTab(Current), "\uE711");
        Group("Tabs and layout", "\uE8A9", group =>
        {
            group.Option("Search tabs and tools    Ctrl+K", () => ShowAddress(true), "\uE721");
            group.Option(state.TopTabs ? "Vertical tabs" : "Horizontal tabs", () => { state.TopTabs = !state.TopTabs; Rebuild(); });
            group.Option("Spaces", () => DispatcherQueue.TryEnqueue(() => SpaceMenu(more)), "\uE8F1");
            group.Option("Split view", () => DispatcherQueue.TryEnqueue(SplitMenu), "\uE8A9");
            group.Option("Full screen    F11", ToggleFull, "\uE740");
            group.Divider();
            AddTabActions(group, Current);
        });
        m.Divider();
        m.Option("Open files    Ctrl+O", ChooseFiles, "\uE8E5");
        m.Option("Downloads    Ctrl+J", ShowDownloads, "\uE896");
        Group("Bookmarks", "\uE734", group =>
        {
            group.Option("Manage bookmarks    Ctrl+Shift+B", () => ShowPanel("Bookmarks"), "\uE8D5");
            group.Option("Add a bookmark", () => BookmarkEditor(null), "\uE710");
            if (!Current.IsBlank && !Current.Local)
                group.Option(state.Bookmarks.Any(x => x.Url == Current.Url) ? "Remove bookmark    Ctrl+D" : "Bookmark page    Ctrl+D", ToggleBookmark, "\uE734");
            group.Option("Bookmark regular tabs    Ctrl+Shift+D", BookmarkTabs, "\uE735", Here.Tabs.Any(CanBookmarkTab));
        });
        m.Option("History    Ctrl+H", () => ShowPanel("History"), "\uE81C");
        if (!Current.IsBlank)
        {
            Group("Page tools", "\uE721", group =>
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
                }
                group.Option("Home    Alt+Home", GoHome, "\uE80F");
                group.Option("Reload or stop    Ctrl+R", Reload, "\uE72C");
                group.Option("Back    Alt+Left", () => Travel(-1), "\uE72B", back.IsEnabled);
                group.Option("Forward    Alt+Right", () => Travel(1), "\uE72A", forward.IsEnabled);
            });
        }
        Group("Extensions", "\uEA18", group =>
        {
            group.Option("uBlock Origin", ShowExtensions, "\uEA18");
            group.Option("NoMusic    Ctrl+Alt+F", ShowNoMusic, "\uE767");
            group.Option("HaramBlur    Ctrl+Alt+B", ShowHaramBlur, "\uE890");
        });
        m.Option("Profiles    Ctrl+Shift+M", ShowProfiles, "\uE77B");
        m.Option("iCloud Passwords    Ctrl+Shift+P", OpenPasswords, "\uE72E");
        m.Divider();
        m.Option(Night ? "Switch to light mode    Ctrl+Shift+U" : "Switch to dark mode    Ctrl+Shift+U", ToggleAppearance, Night ? "\uE706" : "\uE708");
        m.Option("Settings    Ctrl+,", () => ShowPanel("Settings"), "\uE713");
        m.Option("Check for updates", OpenUpdates, "\uE895");
        return m;
    }
    void CopyText(string text)
    {
        try
        {
            var d = new DataPackage();
            d.SetText(text);
            Clipboard.SetContent(d);
            Notify("Address copied");
        }
        catch { Notify("Clipboard unavailable"); }
    }
}
