namespace Sift;

internal sealed partial class BrowserWindow
{
    void Blank(PageState p)
    {
        var wrap = GridOf(null, [Star(.92), Auto, Star(1.08)]);
        var center = Stack(7);
        center.MaxWidth = 604;
        center.Margin = new(22, 15, 22, 15);
        center.HorizontalAlignment = H.Stretch;
        var bar = GridOf([Auto, Star(), Auto]);
        bar.Padding = new(10, 4, 9, 4);
        Button engine = null!;
        engine = bar.Add(Tool(p.Tab.Private ? "\uE72E" : "\uE721", (p.Tab.Private ? "Private tab · " : "") + state.Engine + " · Search and display options", () =>
        {
            var menu = new MenuFlyout();
            foreach (var provider in Navigation.Engines.Keys)
                menu.Option(provider, () => { state.Engine = provider; Dirty(); RefreshBlanks(); }, provider == state.Engine ? "\uE73E" : null);
            menu.Divider();
            menu.Option("Full pages", () => { state.TextFirst = false; Dirty(); RefreshBlanks(); }, !state.TextFirst ? "\uE73E" : null);
            menu.Option("Text view", () => { state.TextFirst = true; Dirty(); RefreshBlanks(); }, state.TextFirst ? "\uE73E" : null);
            menu.Divider();
            menu.Option(p.Tab.Private ? "New regular tab    Ctrl+N" : "New private tab    Ctrl+Shift+N", () => NewTab("", !p.Tab.Private));
            menu.ShowMenu(engine);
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
        var box = new Border { Child = bar, Height = 52, CornerRadius = new(13), Shadow = new ThemeShadow(), Translation = new(0, 0, 6), Background = Ground, BorderBrush = Line, BorderThickness = new(1) };
        var suggestions = Stack(1);
        suggestions.Visible(false);
        center.Children.Add(box);
        center.Children.Add(suggestions);
        input.GotFocus += (_, _) => { FocusPane(p.Tab); box.BorderBrush = Brush(Night ? 0x525252u : 0xdadadau); };
        input.LostFocus += (_, _) => box.BorderBrush = Line;
        int pick = -1;
        List<Link> matches = [];
        input.TextChanged += (_, _) =>
        {
            string q = input.Text.Trim();
            p.Draft = input.Text;
            enter.Visible(q.Length > 0);
            pick = -1;
            suggestions.Children.Clear();
            matches = q.Length == 0 || p.Tab.Private ? [] : state.Bookmarks.Concat(state.History)
                .Where(l => l.Url.Contains(q, StringComparison.OrdinalIgnoreCase) || l.Title.Contains(q, StringComparison.OrdinalIgnoreCase))
                .DistinctBy(l => l.Url).Take(4).ToList();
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
        if (!p.Tab.Private && state.ShowRecent)
        {
            var links = state.Bookmarks.Concat(state.History).DistinctBy(l => Navigation.Host(l.Url)).Take(5).ToList();
            if (links.Count > 0)
            {
                var tiles = Stack(6, true);
                tiles.HorizontalAlignment = H.Center;
                foreach (var link in links)
                {
                    var tile = Stack(7);
                    tile.Children.Add(Monogram(link.Title, 35, true));
                    var title = Text(link.Title, 11, Muted);
                    title.MaxWidth = 78;
                    title.HorizontalAlignment = H.Center;
                    tile.Children.Add(title);
                    var linkButton = Clickable(tile, link.Url, () => { FocusPane(p.Tab); _ = Navigate(p, link.Url); }, 77);
                    linkButton.Width = 90;
                    linkButton.Padding = new(2);
                    tiles.Children.Add(linkButton);
                }
                center.SizeChanged += (_, e) => { for (int i = 0; i < tiles.Children.Count; i++) tiles.Children[i].Visible((i + 1) * 96 <= e.NewSize.Width); };
                center.Children.Add(tiles);
            }
        }
        wrap.Add(center, 0, 1);
        p.Content(wrap);
        Reveal(center, 0, 6, 160);
    }
    void Dismiss(bool focus = true)
    {
        if (overlay == null)
            return;
        HideDashboard();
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
        if (overlay == "Extension options" && type != overlay)
            HideDashboard();
        overlay = type;
        int version = ++overlayVersion;
        sheet.Child = body;
        sheet.Background = Ground;
        sheet.BorderBrush = Line;
        sheet.BorderThickness = new(1);
        sheet.CornerRadius = new(14);
        sheet.Shadow = new ThemeShadow();
        sheet.Translation = new(0, 0, 26);
        sheet.TabFocusNavigation = KeyboardNavigationMode.Cycle;
        shade.Visible(true);
        sheet.Visible(true);
        PlaceOverlay();
        if (type is "Address" or "Tabs" or "Space" or "Profile editor")
            Reveal(sheet, 0, 7, 160);
        else
            Reveal(sheet, 10, 0, 160);
        if (focus != null)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (overlayVersion != version)
                    return;
                focus.Focus(FocusState.Programmatic);
                if (focus is TextBox box)
                    box.SelectAll();
            });
    }
    void PlaceOverlay()
    {
        bool address = overlay is "Address" or "Tabs";
        bool dialog = overlay is "Space" or "Profile editor";
        sheet.HorizontalAlignment = address || dialog ? H.Center : H.Right;
        sheet.VerticalAlignment = address ? V.Top : dialog ? V.Center : V.Stretch;
        double top = address ? Math.Clamp(root.ActualHeight * .165, 49, 140) : full ? 12 : 52;
        sheet.Width = Math.Max(150, Math.Min(overlay == "Extension options" ? 1100 : overlay == "Notices" ? 630 : address ? 560 : dialog ? 390 : 410, root.ActualWidth - 26));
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
            PlaceholderText = tabsOnly ? "Search open tabs" : "Search " + state.Engine + " or enter an address",
            Background = Clear,
            BorderThickness = new(0),
            FontSize = 16,
            Margin = new(8, 1, 6, 0),
            MaxLength = 32768,
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
            VerticalAlignment = V.Center
        }, 1);
        Name(box, tabsOnly ? "Search open tabs" : "Address or search", false);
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
            if (tabsOnly && choices.Count == 0)
                list.Children.Add(Prose("No matching tabs", 13));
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
