namespace Sift;

internal sealed partial class BrowserWindow
{
    readonly Microsoft.UI.Xaml.Media.Imaging.BitmapImage NewTabMark = new(new Uri("ms-appx:///SiftMark.png"));
    void Blank(PageState p)
    {
        p.FirstBookmark = state.Bookmarks.FirstOrDefault();
        p.FirstVisit = state.History.FirstOrDefault();
        var wrap = GridOf(null, [Star(.86), Auto, Star(1.14)]);
        wrap.Background = p.Tab.Private ? privateFill : startFill;
        var center = Stack(9);
        center.MaxWidth = 606;
        center.Margin = new(20, 0, 20, 0);
        center.HorizontalAlignment = H.Stretch;
        var bar = GridOf([Auto, Star(), Auto]);
        bar.Padding = new(10, 4, 9, 4);
        Button engine = null!;
        engine = bar.Add(Tool(p.Tab.Private ? "\uE72E" : "\uE721", (p.Tab.Private ? "Private tab · " : "") + state.Engine + " · Search and display options", () =>
        {
            var menu = new SiftMenu();
            foreach (var provider in Navigation.Engines.Keys)
                menu.Option(provider, () => { state.Engine = provider; Dirty(); RefreshBlanks(); }, provider == state.Engine ? "\uE73E" : null);
            menu.Divider();
            menu.Option("Full pages", () => { state.TextFirst = false; Dirty(); RefreshBlanks(); }, !state.TextFirst ? "\uE73E" : null);
            menu.Option("Text view", () => { state.TextFirst = true; Dirty(); RefreshBlanks(); }, state.TextFirst ? "\uE73E" : null);
            menu.Divider();
            menu.Option(p.Tab.Private ? "New regular tab    Ctrl+N" : "New private tab    Ctrl+Shift+N", () => NewTab("", !p.Tab.Private));
            OpenMenu(menu, engine, "Search options");
        }, 31, 16));
        ((FontIcon)engine.Content).Foreground = Muted;
        var input = bar.Add(new TextBox
        {
            PlaceholderText = (state.TextFirst ? "Text view · " : "") + "Search " + state.Engine + " or enter an address",
            Text = p.Draft,
            FontSize = 15.5,
            Margin = new(1, 0, 4, 0),
            Padding = new(4, 6, 4, 6),
            MaxLength = 32768,
            BorderThickness = new(0),
            Background = Clear,
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
            VerticalAlignment = V.Center
        }, 1);
        foreach (string res in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBorderBrushFocused", "TextControlBorderBrushPointerOver", "TextControlBorderBrush" })
            input.Resources[res] = Clear;
        p.Input = input;
        Name(input, "Search or enter an address", false);
        var enter = bar.Add(Tool("\uE72A", "Open  Enter", () => { FocusPane(p.Tab); Go(input.Text); }, 32), 2);
        enter.Visible(input.Text.Trim().Length > 0);
        var box = new Border { Child = bar, Height = 56, CornerRadius = new(17), Background = Ground, BorderBrush = Line, BorderThickness = new(1) };
        var suggestions = Stack(1);
        suggestions.Visible(false);
        // Keep the field fixed while local matches appear below it.
        var wordmark = Stack(10, true);
        wordmark.HorizontalAlignment = H.Center;
        wordmark.Margin = new(0, 0, 0, 18);
        if (p.Tab.Private)
            wordmark.Children.Add(Icon("\uE72E", 21, Muted));
        else
            wordmark.Children.Add(new Image { Source = NewTabMark, Width = 38, Height = 38 });
        var brand = Text(p.Tab.Private ? "Private tab" : "Sift", p.Tab.Private ? 22 : 30, Ink, true);
        brand.CharacterSpacing = -22;
        wordmark.Children.Add(brand);
        center.Children.Add(wordmark);
        var field = GridOf();
        field.Add(Backdrop(17, 10));
        field.Add(box);
        center.Children.Add(field);
        var below = Stack(8);
        below.Margin = new(0, 9, 0, 0);
        below.Children.Add(suggestions);
        var shortcuts = Stack(8, true);
        shortcuts.HorizontalAlignment = H.Center;
        void QuickLink(string glyph, string label, string hint, Action open)
        {
            var content = Stack(6, true);
            content.Children.Add(Icon(glyph, 13, Muted));
            content.Children.Add(Text(label, 12.5, Muted));
            var item = Clickable(content, label + "  " + hint, open, 34);
            item.CornerRadius = new(11);
            item.Resources["ButtonBackgroundPointerOver"] = Ground;
            PressFeedback(item);
            item.Padding = new(10, 0, 10, 0);
            shortcuts.Children.Add(item);
        }
        QuickLink("\uE838", "Open file", "Ctrl+O", () => { FocusPane(p.Tab); ChooseFiles(); });
        QuickLink("\uE734", "Bookmarks", "Ctrl+Shift+B", () => { FocusPane(p.Tab); ShowPanel("Bookmarks"); });
        QuickLink("\uE896", "Downloads", "Ctrl+J", () => { FocusPane(p.Tab); ShowDownloads(); });
        var defaults = Stack(7);
        defaults.Children.Add(shortcuts);
        defaults.Visible(input.Text.Length == 0);
        below.Children.Add(defaults);
        center.SizeChanged += (_, e) =>
        {
            shortcuts.Visible(!state.SimpleStart && e.NewSize.Width > 328);
            wordmark.Visible((p.Tab.Private || !state.SimpleStart) && e.NewSize.Width > 170);
        };
        input.GotFocus += (_, _) => { FocusPane(p.Tab); box.BorderBrush = FocusLine; };
        input.LostFocus += (_, _) => box.BorderBrush = Line;
        int pick = -1;
        List<Link> matches = [];
        input.TextChanged += (_, _) =>
        {
            string q = input.Text.Trim();
            p.Draft = input.Text;
            enter.Visible(q.Length > 0);
            defaults.Visible(q.Length == 0);
            if (pick >= 0 && pick < suggestions.Children.Count)
                ((Button)suggestions.Children[pick]).Background = Clear;
            pick = -1;
            List<Link> next = q.Length == 0 || p.Tab.Private ? [] : state.Bookmarks.Concat(state.History)
                .Where(l => l.Url.Contains(q, StringComparison.OrdinalIgnoreCase) || l.Title.Contains(q, StringComparison.OrdinalIgnoreCase))
                .DistinctBy(l => l.Url).Take(4).ToList();
            if (matches.SequenceEqual(next)) return;
            matches = next;
            suggestions.Children.Clear();
            foreach (var link in matches)
            {
                var result = RowLink("\uE81C", Navigation.Clean(link.Title, 35), Navigation.Clean(Navigation.Authority(link.Url), 25), () => { FocusPane(p.Tab); Go(link.Url); });
                suggestions.Children.Add(result);
            }
            suggestions.Visible(matches.Count > 0);
        };
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                FocusPane(p.Tab);
                Go(pick < 0 ? input.Text : matches[pick].Url);
            }
            else if (e.Key == Key.Escape && input.Text.Length > 0)
            {
                input.Text = "";
                e.Handled = true;
            }
            else if ((e.Key == Key.Up || e.Key == Key.Down) && matches.Count > 0)
            {
                e.Handled = true;
                if (pick >= 0)
                    ((Button)suggestions.Children[pick]).Background = Clear;
                pick = (pick + (e.Key == Key.Up ? (pick == -1 ? 0 : -1) : 1) + matches.Count) % matches.Count;
                ((Button)suggestions.Children[pick]).Background = Wash;
            }
        };
        StartLinks(defaults, center, p);
        var customize = wrap.Add(Tool("\uE70F", "Customize start page", () =>
        {
            FocusPane(p.Tab);
            ShowStartOptions();
        }, 34, 14), 0, 2);
        customize.VerticalAlignment = V.Bottom;
        customize.HorizontalAlignment = H.Right;
        customize.Margin = new(0, 0, 14, 14);
        customize.CornerRadius = new(16);
        ((FontIcon)customize.Content).Foreground = Muted;
        Canvas.SetZIndex(customize, 1);
        wrap.SizeChanged += (_, e) => customize.Visible(e.NewSize.Width >= 290 && e.NewSize.Height >= 310);
        wrap.Add(center, 0, 1);
        var results = wrap.Add(Scroller(below), 0, 2);
        results.Margin = new(20, 0, 20, 48);
        results.MaxWidth = center.MaxWidth;
        p.Content(wrap);
        Reveal(wrap, 0, 4, 145, .72f);
    }
    void Dismiss(bool focus = true)
    {
        CloseMenu();
        if (overlay == null)
            return;
        HideDashboard();
        DiscardReview();
        if (overlay == "Downloads") ResetDownloadRows();
        overlay = null;
        overlayVersion++;
        sheet.Child = null;
        sheet.Visible(false);
        shade.Visible(false);
        if (focus && pages.TryGetValue(Current.Id, out var p) && p.View != null && p.Article == null)
            p.View.Focus(FocusState.Programmatic);
    }
    void Pop(string type, FrameworkElement body, Control? focus = null)
    {
        CloseMenu();
        DismissFind();
        if (overlay == "Review extension" && type != overlay) DiscardReview();
        if (overlay == "Extension options" && type != overlay)
            HideDashboard();
        if (overlay == "Downloads" && type != "Downloads") ResetDownloadRows();
        overlay = type;
        int version = ++overlayVersion;
        sheet.Child = body;
        sheet.Background = Ground;
        sheet.BorderBrush = Line;
        sheet.BorderThickness = new(1);
        sheet.CornerRadius = new(14);
        sheet.TabFocusNavigation = ModalSheet ? KeyboardNavigationMode.Cycle : KeyboardNavigationMode.Local;
        shade.Visible(ModalSheet);
        sheet.Visible(true);
        PlaceOverlay();
        Fade(sheet);
        if (focus != null)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (overlayVersion != version || MenuOpen)
                    return;
                focus.Focus(FocusState.Programmatic);
                if (focus is TextBox box)
                    box.SelectAll();
            });
    }
    void PlaceOverlay()
    {
        bool address = overlay is "Address" or "Tabs";
        bool dialog = ModalSheet;
        sheet.HorizontalAlignment = address || dialog ? H.Center : H.Right;
        sheet.VerticalAlignment = address ? V.Top : dialog ? V.Center : V.Stretch;
        double top = address ? Math.Clamp(root.ActualHeight * .165, 49, 140) : full ? 12 : 48;
        sheet.Width = Math.Max(150, Math.Min(overlay == "Extension options" ? dashboardWidth : overlay == "Review extension" ? 490 : overlay is "Add-ons" or "Extension details" ? 432 : overlay == "Notices" ? 630 : address ? 560 : dialog ? 390 : overlay == "Settings" ? 444 : 410, root.ActualWidth - 26));
        sheet.MaxHeight = Math.Max(100, root.ActualHeight - top - 22);
        sheet.Margin = new(12, top, 12, 14);
    }
    void ShowAddress(bool tabsOnly = false)
    {
        if (!tabsOnly && Current.IsBlank && pages.GetValueOrDefault(Current.Id)?.Input is { } freshInput)
        {
            Dismiss(false);
            freshInput.Focus(FocusState.Programmatic);
            freshInput.SelectAll();
            return;
        }
        var initial = tabsOnly ? "" : Current.Url;
        var frame = GridOf(null, [Auto, Auto, Star()]);
        var row = GridOf([Auto, Star(), Auto]);
        row.Padding = new(18, 8, 10, 8);
        row.Add(Icon(tabsOnly ? "\uE8A9" : "\uE721", 18, Muted));
        var box = row.Add(new TextBox
        {
            Text = initial,
            PlaceholderText = tabsOnly ? "Search tabs and browser tools" : "Search " + state.Engine + " or enter an address",
            Background = Clear,
            BorderThickness = new(0),
            FontSize = 16,
            Margin = new(8, 1, 6, 0),
            MaxLength = 32768,
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
            VerticalAlignment = V.Center
        }, 1);
        Name(box, tabsOnly ? "Search tabs and browser tools" : "Address or search", false);
        row.Add(Tool("\uE711", "Dismiss  Esc", () => Dismiss(), 31, 13), 2);
        var list = Stack(2);
        list.Margin = new(7, 6, 7, 7);
        frame.Add(row);
        frame.Add(new Border { Height = 1, Background = Line }, 0, 1);
        var scroll = frame.Add(Scroller(list), 0, 2);
        scroll.MaxHeight = Math.Clamp(root.ActualHeight * .54, 90, 445);
        List<(Button Button, Action Run)> choices = [];
        int selection = -1;
        void HighlightResult(int pos)
        {
            if (choices.Count == 0)
                return;
            if (selection >= 0)
                choices[selection].Button.Background = Clear;
            selection = (pos + choices.Count) % choices.Count;
            var selected = choices[selection].Button;
            selected.Background = Wash;
            if (selected.IsLoaded)
                selected.StartBringIntoView();
        }
        void Choice(string symbol, string text, string detail, Action action)
        {
            var item = GridOf([Px(26), Star(), Auto]);
            item.Add(Icon(symbol, 15, Muted));
            var txt = item.Add(Text(text, 13.5), 1);
            txt.Margin = new(9, 0, 7, 0);
            if (detail.Length > 0)
            {
                var tag = item.Add(Text(detail, 11.5, Muted), 2);
                tag.MaxWidth = Math.Clamp(root.ActualWidth * .20, 60, 206);
            }
            var b = Clickable(item, text + " " + detail, action, 40, false);
            b.HorizontalContentAlignment = H.Stretch;
            b.Margin = new(0);
            choices.Add((b, action));
            list.Children.Add(b);
        }
        void RefreshResults()
        {
            selection = -1;
            choices.Clear();
            list.Children.Clear();
            string typed = box.Text.Trim();
            bool fresh = typed == initial;
            string q = fresh && !tabsOnly ? "" : typed;
            bool Match(string s) => s.Contains(q, StringComparison.OrdinalIgnoreCase);
            if (!tabsOnly && typed.Length > 0)
            {
                var dest = Navigation.Resolve(typed, state.Engine);
                if (dest != null)
                    Choice("\uE72A", typed, dest.StartsWith(Navigation.Engines[state.Engine], StringComparison.Ordinal) ? state.Engine : "Go", () => Go(typed));
            }
            if (tabsOnly || !fresh && q.Length > 0)
                foreach (var s in state.Spaces)
                    foreach (var t in s.Tabs.Where(t => t.Private == Current.Private && (Match(t.Label) || Match(t.Url))))
                    {
                        if (!tabsOnly && (choices.Count > 3 || t == Current))
                            continue;
                        Choice("\uE8A9", t.Label, "Switch · " + s.Name, () => { state.Index = state.Spaces.IndexOf(s); Select(t); });
                    }
            if (!tabsOnly && !Current.Private)
            {
                var links = state.Bookmarks.Concat(state.History).Where(l => Match(l.Url) || Match(l.Title)).DistinctBy(l => l.Url).Take(7);
                foreach (var l in links)
                {
                    var mark = state.Bookmarks.Contains(l);
                    Choice(mark ? "\uE734" : "\uE81C", l.Title, Navigation.Authority(l.Url), () => Go(l.Url));
                }
            }
            if (tabsOnly && typed.Length > 0)
            {
                void ToolMatch(string name, string hint, string glyph, Action action)
                {
                    if (Match(name) || Match(hint))
                        Choice(glyph, name, hint, () => { Dismiss(false); action(); });
                }
                ToolMatch("Dark mode", "Appearance", "\uE708", () => ChooseAppearance("Dark"));
                ToolMatch("Light mode", "Appearance", "\uE706", () => ChooseAppearance("Light"));
                ToolMatch("System theme", "Appearance", "\uE7F4", () => ChooseAppearance("System"));
                ToolMatch("Default browser", "Windows default apps", "\uE774", OpenDefaultApps);
                ToolMatch("Tab layout", "Compact sidebar", "\uE90C", () => ShowLayouts(more));
                ToolMatch("Settings", "Ctrl+,", "\uE713", () => ShowPanel("Settings"));
                ToolMatch("Bookmarks", "Ctrl+Shift+B", "\uE734", () => ShowPanel("Bookmarks"));
                ToolMatch("Downloads", "Ctrl+J", "\uE896", ShowDownloads);
                ToolMatch("History", "Ctrl+H", "\uE81C", () => ShowPanel("History"));
                ToolMatch("Keyboard shortcuts", "Help", "\uE765", () => ShowPanel("Shortcuts"));
                ToolMatch("Profiles", "Ctrl+Shift+M", "\uE77B", ShowProfiles);
                ToolMatch("New private tab", "Ctrl+Shift+N", "\uE72E", () => NewTab("", true));
                ToolMatch("Customize start page", "Shortcuts", "\uE771", ShowStartOptions);
                ToolMatch("Open files", "Ctrl+O", "\uE838", ChooseFiles);
                ToolMatch("Clear browsing data", "Privacy", "\uE74D", DataPanel);
                ToolMatch("Check for updates", "Sift " + InstalledVersion, "\uE895", OpenUpdates);
                ToolMatch("Manage extensions", "Ctrl+Shift+E", "\uEA86", ShowAddons);
                ToolMatch("uBlock Origin", "Extensions", "\uEA18", ShowExtensions);
                ToolMatch("HaramBlur", "Extensions", "\uE890", ShowHaramBlur);
                ToolMatch("NoMusic", "Extensions", "\uE767", ShowNoMusic);
                if (closed.Count != 0) ToolMatch("Reopen closed tab", "Ctrl+Shift+T", "\uE7A7", Undo);
            }
            if (tabsOnly && choices.Count == 0)
                list.Children.Add(Prose("No matching tabs or tools", 13));
            scroll.Visible(list.Children.Count > 0);
            if (choices.Count > 0 && (tabsOnly || Navigation.Resolve(typed, state.Engine) != null))
                HighlightResult(0);
        }
        box.TextChanged += (_, _) => RefreshResults();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Down or Key.Up)
            {
                HighlightResult(e.Key == Key.Down ? selection + 1 : selection < 0 ? choices.Count - 1 : selection - 1);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (selection >= 0)
                    choices[selection].Run();
                else if (!tabsOnly)
                    Go(box.Text);
            }
            else if (e.Key == Key.Escape)
            {
                Dismiss();
                e.Handled = true;
            }
        };
        RefreshResults();
        Pop(tabsOnly ? "Tabs" : "Address", frame, box);
    }
    void SpaceEditor(Space? editing)
    {
        var content = Stack(17);
        content.Padding = new(24);
        content.Children.Add(Text(editing == null ? "New Space" : "Edit Space", 20, Ink, true));
        var box = new TextBox { PlaceholderText = "Space name", Text = editing?.Name ?? "", MaxLength = 36 };
        Name(box, "Space name", false);
        content.Children.Add(box);
        var colors = Stack(8, true);
        int tint = editing?.Tint ?? state.Spaces.Count % Tints.Length;
        void Swatches()
        {
            colors.Children.Clear();
            for (int i = 0; i < Tints.Length; i++)
            {
                int choice = i;
                var dot = new Border { Width = 24, Height = 24, CornerRadius = new(12), Background = Brush(Tints[i]) };
                if (i == tint)
                    dot.Child = Icon("\uE73E", 12, Brush(0xffffff));
                var b = Clickable(dot, new[] { "Blue", "Green", "Orange", "Purple", "Rose", "Grey" }[i], () => { tint = choice; Swatches(); }, 33);
                b.Padding = new(4);
                colors.Children.Add(b);
            }
        }
        Swatches();
        content.Children.Add(colors);
        void Commit()
        {
            string name = Navigation.Clean(box.Text, 36);
            if (name.Length == 0)
            {
                Notify("Enter a name for this Space.");
                return;
            }
            var target = editing ?? new Space();
            target.Name = name;
            target.Tint = tint;
            target.Normalize();
            if (editing == null)
            {
                target.Current.Private = state.PrivateByDefault;
                state.Spaces.Add(target);
            }
            SwitchSpace(target);
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
        var actions = Stack(8, true);
        actions.HorizontalAlignment = H.Right;
        actions.Children.Add(LabelButton("Cancel", () => Dismiss()));
        actions.Children.Add(LabelButton(editing == null ? "Create Space" : "Save", Commit, true));
        content.Children.Add(actions);
        Pop("Space", content, box);
    }
}
