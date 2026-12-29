namespace Sift;

internal sealed partial class BrowserWindow
{
    readonly Microsoft.UI.Xaml.Media.Imaging.BitmapImage NewTabMark = new(new Uri("ms-appx:///SiftMark.png"));
    double StartFraction(bool quiet) => state.Layout.StartPosition switch
    {
        "Upper" => .24,
        "Lower" => .70,
        _ => quiet ? .50 : .41
    };
    void Blank(PageState p)
    {
        var previousInput = p.Input;
        if (previousInput != null) p.Draft = previousInput.Text;
        int caret = previousInput?.SelectionStart ?? p.Draft.Length;
        int selected = previousInput?.SelectionLength ?? 0;
        p.FirstBookmark = state.Bookmarks.FirstOrDefault();
        p.FirstVisit = state.History.FirstOrDefault();
        if (Quiet)
        {
            AddressField(p.Tab, false, p);
            if (previousInput != null) p.Input?.Select(caret, selected);
            return;
        }
        double split = StartFraction(false);
        var wrap = GridOf(null, [Star(split), Auto, Star(1 - split)]);
        wrap.Background = p.Tab.Private ? privateFill : startFill;
        var center = Stack(9);
        center.MaxWidth = 620;
        center.Margin = new(20, 0, 20, 0);
        center.HorizontalAlignment = H.Stretch;
        var bar = GridOf([Auto, Star(), Auto]);
        bar.Padding = new(12, 4, 13, 4);
        bar.Add(SearchOptionsButton(p));
        var input = bar.Add(new TextBox
        {
            PlaceholderText = (state.TextFirst ? "Text view · " : "") + "Search " + state.Engine + " or enter an address",
            Text = p.Draft,
            FontSize = 16,
            Height = 40,
            VerticalContentAlignment = V.Center,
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
        if (previousInput != null) input.Select(caret, selected);
        Name(input, "Search or enter an address", false);
        var enter = bar.Add(Tool("\uE72A", "Open  Enter", () => { FocusPane(p.Tab); Go(input.Text); }, 32), 2);
        enter.CornerRadius = new(16);
        enter.Background = Wash;
        ((FontIcon)enter.Content).Foreground = Accent;
        var tabsKey = bar.Add(Clickable(Text("Ctrl  K", 11.5, Muted, true), "Search tabs and tools  Ctrl+K", () =>
        {
            FocusPane(p.Tab);
            ShowAddress(true);
        }, 27), 2);
        tabsKey.Background = SideFill;
        tabsKey.BorderBrush = Line;
        tabsKey.BorderThickness = new(1);
        tabsKey.CornerRadius = new(8);
        tabsKey.Padding = new(9, 0, 9, 0);
        tabsKey.Margin = new(4, 0, 2, 0);
        void SearchControls(bool typing)
        {
            enter.Visible(typing);
            tabsKey.Visible(!typing && !state.SimpleStart && center.ActualWidth >= 412);
        }
        SearchControls(input.Text.Trim().Length > 0);
        var box = new Border { Child = bar, Height = 58, CornerRadius = new(23), Background = Ground, BorderBrush = Line, BorderThickness = new(1) };
        var suggestions = Stack(1);
        suggestions.Visible(false);
        // Keep the field fixed while local matches appear below it.
        var wordmark = Stack(11, true);
        wordmark.HorizontalAlignment = H.Center;
        wordmark.Margin = new(0, 0, 0, 23);
        if (p.Tab.Private)
            wordmark.Children.Add(Icon("\uE72E", 21, Muted));
        else
            wordmark.Children.Add(new Image { Source = NewTabMark, Width = 43, Height = 43 });
        var brand = Text(p.Tab.Private ? "Private tab" : "Sift", p.Tab.Private ? 23 : 36, Ink, true);
        brand.CharacterSpacing = p.Tab.Private ? -18 : -31;
        wordmark.Children.Add(brand);
        center.Children.Add(wordmark);
        var field = GridOf();
        field.Add(Backdrop(23, 13));
        field.Add(box);
        center.Children.Add(field);
        var below = Stack(8);
        below.Margin = new(0, 13, 0, 0);
        below.Children.Add(suggestions);
        var defaults = Stack(7);
        if (!state.SimpleStart) defaults.Children.Add(StartTools(p, center));
        defaults.Visible(input.Text.Length == 0);
        below.Children.Add(defaults);
        center.SizeChanged += (_, e) =>
        {
            SearchControls(input.Text.Trim().Length > 0);
            wordmark.Visible((p.Tab.Private || !state.SimpleStart) && e.NewSize.Width > 170);
        };
        input.GotFocus += (_, _) => { FocusPane(p.Tab); box.BorderBrush = FocusLine; };
        input.LostFocus += (_, _) => box.BorderBrush = Line;
        int pick = -1;
        var unselected = Clear;
        var matches = new List<(Link Link, Button Button)>(4);
        var next = new List<(Link Link, Button Button)>(4);
        Button Suggestion(Link link) => RowLink("\uE81C", Navigation.Clean(link.Title, 35),
            Navigation.Clean(Navigation.Authority(link.Url), 25), () =>
            {
                if (p.Disposed || p.Input != input || p.Tab.Private || p.Draft != input.Text ||
                    !matches.Any(entry => entry.Link == link)) return;
                FocusPane(p.Tab);
                Go(link.Url);
            });
        void AddMatches(List<Link> links, string query)
        {
            foreach (var link in links)
            {
                if (next.Count == 4) break;
                if (!link.Url.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !link.Title.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                bool duplicate = false;
                foreach (var entry in next)
                    if (entry.Link.Url == link.Url) { duplicate = true; break; }
                if (duplicate) continue;
                Button? button = null;
                foreach (var entry in matches)
                    if (entry.Link == link) { button = entry.Button; break; }
                next.Add((link, button ?? Suggestion(link)));
            }
        }
        void RefreshSuggestions()
        {
            if (p.Input != input || p.Disposed) return;
            p.Draft = input.Text;
            string q = p.Draft.Trim();
            SearchControls(q.Length > 0);
            defaults.Visible(q.Length == 0);
            if (pick >= 0) matches[pick].Button.Background = unselected;
            pick = -1;
            if (q.StartsWith('='))
            {
                var answer = QuickMath.Evaluate(q);
                var result = RowLink("\uE8EF", answer ?? "Try = 240 × 15%", answer == null ? "Offline" : "Copy result",
                    () => { if (input.Text.Trim() == q && p.Input == input && !p.Disposed) { FocusPane(p.Tab); Go(q); } });
                next.Add((new Link("Calculator", q, default), result));
            }
            else if (q.Length != 0 && !p.Tab.Private)
            {
                AddMatches(state.Bookmarks, q);
                AddMatches(state.History, q);
            }
            int keep = 0;
            while (keep < matches.Count && keep < next.Count && matches[keep].Button == next[keep].Button) keep++;
            for (int i = matches.Count - 1; i >= keep; i--) suggestions.Children.RemoveAt(i);
            for (int i = keep; i < next.Count; i++) suggestions.Children.Add(next[i].Button);
            (matches, next) = (next, matches);
            next.Clear();
            suggestions.Visible(matches.Count > 0);
        }
        input.TextChanged += (_, _) => { RefreshSuggestions(); PrepareForTyping(input.Text); };
        if (p.Draft.Length != 0) RefreshSuggestions();
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                FocusPane(p.Tab);
                Go(pick < 0 || p.Draft != input.Text ? input.Text : matches[pick].Link.Url);
            }
            else if (e.Key == Key.Escape && input.Text.Length > 0)
            {
                input.Text = "";
                e.Handled = true;
            }
            else if ((e.Key == Key.Up || e.Key == Key.Down) && matches.Count > 0)
            {
                e.Handled = true;
                if (pick >= 0) matches[pick].Button.Background = unselected;
                pick = (pick + (e.Key == Key.Up ? (pick == -1 ? 0 : -1) : 1) + matches.Count) % matches.Count;
                matches[pick].Button.Background = Wash;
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
        PlaceRibbons(wrap, p);
        wrap.Add(center, 0, 1);
        var results = wrap.Add(Scroller(below), 0, 2);
        results.Margin = new(20, 0, 20, 48);
        results.MaxWidth = center.MaxWidth;
        p.Content(wrap);
        // The input and shortcuts are ready immediately, including on Ctrl+T.
        Fade(wordmark);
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
        StopSheetMotion();
        sheet.Child = null;
        sheet.Visible(false);
        shade.Visible(false);
        if (focus && pages.TryGetValue(Current.Id, out var p)) FocusPage(p);
    }
    void Pop(string type, FrameworkElement body, Control? focus = null)
    {
        CloseMenu();
        DismissFind();
        if (overlay == "Review extension" && type != overlay) DiscardReview();
        if (overlay == "Extension options" && type != overlay)
            HideDashboard();
        if (overlay == "Downloads" && type != "Downloads") ResetDownloadRows();
        bool opening = overlay != type;
        overlay = type;
        int version = ++overlayVersion;
        sheet.Child = body;
        sheet.Background = Ground;
        sheet.BorderBrush = Line;
        sheet.BorderThickness = new(1);
        sheet.CornerRadius = new(14);
        sheet.TabFocusNavigation = ModalSheet ? KeyboardNavigationMode.Cycle : KeyboardNavigationMode.Local;
        bool cover = Quiet && type is ("Address" or "Tabs");
        shade.IsHitTestVisible = ModalSheet || cover;
        shade.Background = cover ? Ground : Brush(0, Night ? (byte)102 : (byte)44);
        shade.Opacity = cover && !Current.IsBlank ? .74 : 1;
        shade.Visible(ModalSheet || cover);
        sheet.Visible(true);
        PlaceOverlay();
        if (opening) RevealSheet(body, type);
        if (focus != null)
        {
            void FocusControl()
            {
                if (overlayVersion != version || MenuOpen)
                    return;
                focus.Focus(FocusState.Programmatic);
                if (focus is TextBox box)
                    box.SelectAll();
            }
            if (focus.IsLoaded) FocusControl();
            else DispatcherQueue.TryEnqueue(() => FocusControl());
        }
    }
    void PlaceOverlay()
    {
        bool address = overlay is "Address" or "Tabs";
        bool editor = overlay == "Customize layout";
        bool settings = overlay == "Settings" || editor;
        bool dialog = ModalSheet || settings;
        // Tint just the page, leaving all of the tab and window controls
        // visible and clickable. A click on the tint closes the field.
        if (Quiet && address && stage.IsLoaded)
        {
            var pos = stage.TransformToVisual(root).TransformPoint(default);
            shade.Margin = new(Math.Max(0, pos.X), Math.Max(0, pos.Y),
                Math.Max(0, root.ActualWidth - pos.X - stage.ActualWidth),
                Math.Max(0, root.ActualHeight - pos.Y - stage.ActualHeight));
            shade.CornerRadius = stage.CornerRadius;
        }
        else
        {
            shade.Margin = new(0);
            shade.CornerRadius = new(0);
        }
        sheet.HorizontalAlignment = address || dialog ? H.Center : H.Right;
        sheet.VerticalAlignment = address ? V.Top : dialog ? V.Center : V.Stretch;
        double top = address ? Quiet ? Math.Max(49, (root.ActualHeight - CentrePadding - AddressHeight) / 2) :
            Math.Clamp(root.ActualHeight * .165, 49, 140) : full ? 12 : head.Height + 2;
        sheet.Width = Math.Max(150, Math.Min(overlay == "Extension options" ? dashboardWidth : overlay == "Review extension" ? 490 : overlay is "Add-ons" or "Extension details" ? 432 : overlay == "Notices" ? 630 : address ? AddressWidth : settings ? 720 : dialog ? 390 : 410, root.ActualWidth - 26));
        double available = Math.Max(100, root.ActualHeight - top - 22);
        if (editor) sheet.Width = Math.Max(150, Math.Min(758, root.ActualWidth - 26));
        sheet.MaxHeight = settings ? Math.Min(editor ? 672 : 540, available) : available;
        sheet.Height = settings ? sheet.MaxHeight : double.NaN;
        sheet.Margin = new(12, top, 12, 14);
        if (Quiet && address && stage.IsLoaded && stage.ActualWidth >= 180)
        {
            // Use the same coordinates as a fresh tab, including horizontal
            // tabs, a resized sidebar and a narrow window.
            var page = stage.TransformToVisual(root).TransformPoint(default);
            double y = Math.Max(page.Y + 8, page.Y + (stage.ActualHeight - CentrePadding - AddressHeight) * StartFraction(true));
            sheet.Width = Math.Min(AddressWidth, stage.ActualWidth - 28);
            sheet.MaxHeight = Math.Max(80, root.ActualHeight - y - 14);
            sheet.Margin = new(Math.Max(0, page.X) + 14, y,
                Math.Max(0, root.ActualWidth - page.X - stage.ActualWidth) + 14, 14);
        }
    }
    void ShowAddress(bool tabsOnly = false)
    {
        var current = Current;
        if (!tabsOnly && current.IsBlank && pages.GetValueOrDefault(current.Id)?.Input is { } freshInput)
        {
            Dismiss(false);
            void FocusFresh()
            {
                if (quitting || overlay != null || MenuOpen || Current != current ||
                    pages.GetValueOrDefault(current.Id)?.Input != freshInput) return;
                freshInput.Focus(FocusState.Programmatic);
                freshInput.SelectAll();
            }
            if (freshInput.IsLoaded) FocusFresh();
            else DispatcherQueue.TryEnqueue(() => FocusFresh());
            return;
        }
        AddressField(current, tabsOnly);
    }

    // Adapted from Office Commun's Omnibox.swift and Design.swift (MIT).
    // The field stays on its own baseline as offers appear underneath.
    const double AddressWidth = 560, AddressHeight = 54, CentrePadding = 60;
    void AddressField(BrowserTab current, bool tabsOnly, PageState? blank = null)
    {
        bool quiet = Quiet;
        var initial = tabsOnly ? "" : current.Url;
        if (blank != null) initial = blank.Draft;
        var frame = GridOf(null, [Auto, Auto, Star()]);
        var row = GridOf([Auto, Star(), Auto]);
        if (quiet)
        {
            row.Height = AddressHeight;
            row.Padding = new(12, 0, 12, 0);
            row.Background = Clear;
            if (blank != null)
            {
                var provider = row.Add(SearchOptionsButton(blank));
                provider.Margin = new(0, 0, 8, 0);
            }
            else
            {
                var badge = row.Add(Icon(tabsOnly ? "\uE8A9" : current.Private ? "\uE72E" : "\uE721", 15, Muted));
                badge.Margin = new(7, 0, 12, 0);
                row.Add(Tool("\uE711", "Dismiss  Esc", () => Dismiss(), 30, 12), 2);
            }
        }
        else
        {
            row.Padding = new(18, 8, 10, 8);
            row.Add(Icon(tabsOnly ? "\uE8A9" : "\uE721", 18, Muted));
        }
        string prompt = tabsOnly ? "Search tabs and tools" : blank == null ? "Enter a web address" :
            (state.TextFirst ? "Text view · " : "") + "Search " + state.Engine + " or enter an address";
        var box = row.Add(new TextBox
        {
            Text = initial,
            PlaceholderText = quiet ? prompt : tabsOnly ? "Search tabs and browser tools" : "Search " + state.Engine + " or enter an address",
            Background = Clear,
            BorderThickness = new(0),
            FontSize = quiet ? 15.5 : 16,
            Margin = quiet ? new(0) : new(8, 1, 6, 0),
            MaxLength = 32768,
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
            VerticalAlignment = V.Center
        }, 1);
        Name(box, tabsOnly ? "Search tabs and browser tools" : "Search or enter an address", false);
        if (quiet)
        {
            box.MinWidth = 0;
            box.Height = 40;
            // The WinUI text presenter anchors to the top even when the
            // TextBox itself is vertically centred. Account for its line box.
            box.Padding = new(0, 9, 0, 0);
            box.VerticalContentAlignment = V.Center;
            box.Foreground = Ink;
            box.PlaceholderForeground = Faint;
            foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
                "TextControlBorderBrush", "TextControlBorderBrushFocused", "TextControlBorderBrushPointerOver" })
                box.Resources[key] = Clear;
            row.Tapped += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, row)) box.Focus(FocusState.Programmatic);
            };
        }
        else row.Add(Tool("\uE711", "Dismiss  Esc", () => Dismiss(), 31, 13), 2);
        var list = Stack(quiet ? 0 : 2);
        list.Margin = quiet ? new(6) : new(7, 6, 7, 7);
        var scroll = Scroller(list);
        var divider = new Border { Height = 1, Background = Line };
        FrameworkElement? tiles = null;
        Button? tabsKey = null, enter = null;
        double rowHeight = quiet ? 34 : 40;
        var unselected = Clear;
        var rows = new List<(Button Button, FontIcon Icon, TextBlock Label, TextBlock Hint,
            string Symbol, string Caption, string Detail)>();
        var choices = new List<Action>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        TextBlock? empty = null;
        string typed = "";
        int shown = 0;
        int selection = -1;
        if (blank == null)
        {
            frame.Add(row);
            frame.Add(divider, 0, 1);
            frame.Add(scroll, 0, 2);
            scroll.MaxHeight = Math.Clamp(root.ActualHeight * .54, 90, 445);
        }
        else
        {
            blank.Input = box;
            box.GotFocus += (_, _) => { FocusPane(current); row.BorderBrush = FocusLine; };
            box.LostFocus += (_, _) => row.BorderBrush = Line;
            double split = StartFraction(true);
            frame.RowDefinitions[0].Height = Star(split);
            frame.RowDefinitions[2].Height = Star(1 - split);
            frame.Margin = new(14, 0, 14, CentrePadding);
            frame.MaxWidth = AddressWidth;
            var page = GridOf();
            page.Background = current.Private ? privateFill : startFill;
            PlaceRibbons(page, blank);
            page.Add(frame);
            frame.Add(Backdrop(16, 17), 0, 1);
            row.Background = Ground;
            row.CornerRadius = new(16);
            row.BorderThickness = new(1);
            row.BorderBrush = Line;
            frame.Add(row, 0, 1);
            scroll.Background = Ground;
            scroll.CornerRadius = new(14);
            scroll.BorderThickness = new(1);
            scroll.BorderBrush = Line;
            scroll.VerticalAlignment = V.Top;
            scroll.Margin = new(0, 8, 0, 0);
            scroll.MaxHeight = 326;
            frame.Add(scroll, 0, 2);
            if (!state.SimpleStart)
            {
                var title = frame.Add(StartSignature(current.Private));
                var content = Stack();
                content.Children.Add(StartTools(blank, frame));
                StartLinks(content, frame, blank);
                // On short windows, a lower search field can leave less than
                // one row of links. Only allocate a scroller if links exist.
                tiles = content.Children.Count > 1 ? Scroller(content) : content;
                frame.Add(tiles, 0, 2);
                tiles.VerticalAlignment = V.Top;
                tabsKey = row.Add(Clickable(SwitchKeys(), "Search tabs and tools  Ctrl+K",
                    () => { FocusPane(current); ShowAddress(true); }, 25), 2);
                PressFeedback(tabsKey);
                tabsKey.Padding = new(6, 0, 6, 0);
                tabsKey.Background = Clear;
                tabsKey.BorderBrush = Line;
                tabsKey.BorderThickness = new(0);
                tabsKey.CornerRadius = new(7);
                frame.SizeChanged += (_, e) =>
                {
                    var size = e.NewSize;
                    title.Visible((size.Height - AddressHeight) * split >= 75 && size.Width >= 200);
                    tabsKey.Visible(size.Width >= 384 && string.IsNullOrWhiteSpace(box.Text));
                    box.PlaceholderText = size.Width >= 320 ? prompt : current.Private ? "Private search" : "Search";
                };
            }
            enter = row.Add(Tool("\uE72A", "Open  Enter", Submit, 31, 14), 2);
            enter.CornerRadius = new(10);
            PressFeedback(enter);
            enter.Background = Brush(0x285ad3);
            enter.Resources["ButtonBackgroundPointerOver"] = Brush(0x2957b0);
            enter.Resources["ButtonBackgroundPressed"] = Brush(0x224992);
            ((FontIcon)enter.Content).Foreground = Brush(0xffffff);
            var customize = page.Add(Tool("\uE70F", "Customize start page", () =>
            {
                FocusPane(current);
                ShowStartOptions();
            }, 34, 14));
            customize.VerticalAlignment = V.Bottom;
            customize.HorizontalAlignment = H.Right;
            customize.CornerRadius = new(12);
            customize.Margin = new(0, 0, 16, 16);
            ((FontIcon)customize.Content).Foreground = Muted;
            page.SizeChanged += (_, e) => customize.Visible(e.NewSize.Width >= 290 && e.NewSize.Height >= 310);
            blank.Content(page);
            // Keep the text caret stationary from the first frame.
            if (current == Current) OpacityIn(row, .74f);
        }
        void Submit()
        {
            if (blank != null && (blank.Disposed || blank.Input != box || !current.IsBlank)) return;
            if (box.Text.Trim() != typed) RefreshResults();
            if (selection >= 0 && box.Text.Trim() == typed)
                InvokeChoice(selection);
            else if (!tabsOnly)
            {
                if (blank != null) FocusPane(current);
                if (Current == current) Go(box.Text);
            }
        }
        void InvokeChoice(int index)
        {
            if (index < 0 || index >= choices.Count || box.Text.Trim() != typed) return;
            if (blank != null)
            {
                if (blank.Disposed || blank.Input != box || !current.IsBlank) return;
                FocusPane(current);
            }
            else if (sheet.Child != frame) return;
            if (Current != current) return;
            choices[index]();
        }
        void HighlightResult(int index)
        {
            if (selection == index) return;
            if (selection >= 0)
            {
                var old = rows[selection];
                old.Button.Background = unselected;
                old.Icon.Foreground = Muted;
                old.Hint.Foreground = Muted;
                AutomationProperties.SetItemStatus(old.Button, "");
            }
            selection = index;
            if (index < 0) return;
            var active = rows[index];
            active.Button.Background = SuggestionFill;
            active.Icon.Foreground = active.Hint.Foreground = Accent;
            AutomationProperties.SetItemStatus(active.Button, "Selected");
            if (shown > 0 && active.Icon.IsLoaded) SelectResult(active.Icon);
            // Scroll only if the selection has left the viewport. Holding an
            // arrow key should never queue a series of animated scrolls.
            double height = scroll.ViewportHeight;
            if (height <= 0) return;
            double top = list.Margin.Top + index * (rowHeight + list.Spacing);
            double bottom = top + rowHeight;
            if (top < scroll.VerticalOffset) scroll.ChangeView(null, Math.Max(0, top - list.Margin.Top), null, true);
            else if (bottom > scroll.VerticalOffset + height) scroll.ChangeView(null, bottom - height, null, true);
        }
        void Choice(string symbol, string text, string detail, Action action)
        {
            // Keep controls in place and rebind the action on every pass. Two
            // tabs can have identical labels and still be different targets.
            int index = choices.Count;
            choices.Add(action);
            if (index == rows.Count)
            {
                var item = GridOf([Px(quiet ? 14 : 26), Star(), Auto]);
                var icon = item.Add(Icon(symbol, quiet ? 12 : 15, Muted));
                var txt = item.Add(Text(text, quiet ? 13 : 13.5), 1);
                txt.Margin = quiet ? new(10, 0, 10, 0) : new(9, 0, 7, 0);
                var tag = item.Add(Text(detail, quiet ? 12 : 11.5, Muted), 2);
                tag.MaxWidth = Math.Clamp((blank?.Frame.ActualWidth ?? root.ActualWidth) * .20, 60, 206);
                int slot = index;
                var b = Clickable(item, text + " " + detail, () => InvokeChoice(slot), rowHeight, false);
                b.HorizontalContentAlignment = H.Stretch;
                b.Margin = new(0);
                if (quiet)
                {
                    b.CornerRadius = new(9);
                    b.Padding = new(12, 0, 12, 0);
                    b.Resources["ButtonBackgroundPointerOver"] = Tile;
                }
                rows.Add((b, icon, txt, tag, symbol, text, detail));
            }
            else
            {
                var existing = rows[index];
                if (existing.Symbol != symbol) existing.Icon.Glyph = symbol;
                if (existing.Caption != text || existing.Detail != detail)
                {
                    if (existing.Caption != text) existing.Label.Text = text;
                    if (existing.Detail != detail) existing.Hint.Text = detail;
                    Name(existing.Button, text + " " + detail, false);
                }
                rows[index] = (existing.Button, existing.Icon, existing.Label, existing.Hint, symbol, text, detail);
            }
            if (index >= shown) list.Children.Add(rows[index].Button);
        }
        void TabChoice(Space space, BrowserTab tab, string label, bool recent = false)
        {
            Choice(recent ? "\uE72B" : "\uE8A9", label, (recent ? "Last used" : tab == current ? "Current" : "Switch") + " · " + space.Name, () =>
            {
                int index = state.Spaces.IndexOf(space);
                if (index < 0 || !space.Tabs.Contains(tab) || tab.Private != current.Private) return;
                state.Index = index;
                Select(tab);
            });
        }
        void LinkChoice(Link link, string symbol) =>
            Choice(symbol, link.Title, link.Title == Navigation.Authority(link.Url) ?
                symbol == "\uE734" ? "Bookmark" : "History" : Navigation.Authority(link.Url), () => Go(link.Url));
        void RefreshResults()
        {
            if (blank != null)
            {
                if (blank.Disposed || blank.Input != box) return;
                blank.Draft = box.Text;
            }
            choices.Clear();
            if (empty?.Parent == list) list.Children.Remove(empty);
            typed = box.Text.Trim();
            bool fresh = blank == null && typed == initial;
            string q = fresh && !tabsOnly ? "" : typed;
            bool Match(string s) => s.Contains(q, StringComparison.OrdinalIgnoreCase);
            bool calculate = !tabsOnly && typed.StartsWith('=');
            var dest = !tabsOnly && !calculate && typed.Length > 0 ? Navigation.Resolve(typed, state.Engine) : null;
            bool search = dest?.StartsWith(Navigation.Engines[state.Engine], StringComparison.Ordinal) == true;
            if (calculate)
            {
                var result = QuickMath.Evaluate(typed);
                Choice("\uE8EF", result ?? "Try = 240 × 15%", result == null ? "Offline" : "Copy result", () => Go(typed));
            }
            // AddressCommands.swift. The exact command runs on Enter. A partial
            // match stays below the ordinary search, never claiming a query.
            if (quiet && search && !fresh)
            {
                void Command(string name, string key, string symbol, Action run) =>
                    Choice(symbol, name, key, () =>
                    {
                        if (blank != null) box.Text = "";
                        Dismiss(false);
                        run();
                    });
                switch (typed.ToLowerInvariant())
                {
                    case "settings" or "preferences": Command("Settings", "Ctrl+,", "\uE713", () => ShowPanel("Settings")); break;
                    case "new tab" or "open blank tab": Command("New tab", "Ctrl+T", "\uE710", () => NewTab()); break;
                    case "private tab" or "new private tab": Command("New private tab", "Ctrl+Shift+N", "\uE72E", () => NewTab("", true)); break;
                    case "new space": Command("New Space", "", "\uE8F1", () => SpaceEditor(null)); break;
                    case "bookmarks" when !current.Private: Command("Bookmarks", "Ctrl+Shift+B", "\uE734", () => ShowPanel("Bookmarks")); break;
                    case "history" when !current.Private: Command("History", "Ctrl+H", "\uE81C", () => ShowPanel("History")); break;
                    case "downloads": Command("Downloads", "Ctrl+J", "\uE896", ShowDownloads); break;
                    case "general settings": Command("General settings", "Settings", "\uE713", () => ShowSettings()); break;
                    case "tabs settings": Command("Tabs settings", "Settings", "\uE8A9", () => ShowSettings(PreferencesPage.Tabs)); break;
                    case "browsing settings": Command("Browsing settings", "Settings", "\uE774", () => ShowSettings(PreferencesPage.Browsing)); break;
                    case "privacy settings": Command("Privacy settings", "Settings", "\uE72E", () => ShowSettings(PreferencesPage.Privacy)); break;
                    case "extensions settings": Command("Extensions settings", "Settings", "\uEA86", () => ShowSettings(PreferencesPage.Extensions)); break;
                    case "about settings": Command("About Sift", "Settings", "\uE946", () => ShowSettings(PreferencesPage.About)); break;
                    case "open nomusic": Command("NoMusic", "Ctrl+Alt+F", "\uE767", ShowNoMusic); break;
                    case "open haramblur": Command("HaramBlur", "Ctrl+Alt+B", "\uE890", ShowHaramBlur); break;
                    case "open ublock origin": Command("uBlock Origin", "Extensions", "\uEA18", ShowExtensions); break;
                    case "toggle sidebar" or "sidebar": Command("Toggle sidebar", "Ctrl+S", "\uE700", ToggleLayout); break;
                }
            }
            bool exactCommand = choices.Count != 0;
            if (dest != null)
                Choice(quiet && search ? "\uE721" : "\uE72A", typed, search ? state.Engine : "Go", () => Go(typed));
            if (tabsOnly || !calculate && !fresh && q.Length > 0)
            {
                var recent = tabsOnly && typed.Length == 0 ? LastUsedTab() : null;
                if (recent != null) TabChoice(Here, recent, recent.Label, true);
                foreach (var s in state.Spaces)
                {
                    if (!tabsOnly && choices.Count > 3) break;
                    foreach (var t in s.Tabs)
                    {
                        if (t == recent || t.Private != current.Private || !tabsOnly && t == current) continue;
                        var label = t.Label;
                        if (!Match(label) && !Match(t.Url)) continue;
                        TabChoice(s, t, label);
                        if (!tabsOnly && choices.Count > 3) break;
                    }
                }
            }
            if (!tabsOnly && !calculate && !current.Private && (blank == null || q.Length != 0))
            {
                seen.Clear();
                void AddLinks(List<Link> links, string symbol)
                {
                    foreach (var link in links)
                    {
                        if (seen.Count == 7) break;
                        if ((!Match(link.Url) && !Match(link.Title)) || !seen.Add(link.Url)) continue;
                        LinkChoice(link, symbol);
                    }
                }
                AddLinks(state.Bookmarks, "\uE734");
                AddLinks(state.History, "\uE81C");
            }
            if (tabsOnly && typed.Length == 0)
            {
                void Quick(string glyph, string name, string keys, Action command) =>
                    Choice(glyph, name, keys, () => { Dismiss(false); command(); });
                if (!current.Private && closed.Count != 0)
                    Quick("\uE7A7", "Reopen closed tab", "Ctrl+Shift+T", Undo);
                Quick("\uE838", "Open files", "Ctrl+O", ChooseFiles);
                Quick("\uE8A9", state.TopTabs ? "Show tabs on the left" : "Show tabs on top", "Ctrl+Shift+S", FlipTabPosition);
                Quick(Night ? "\uE706" : "\uE708", Night ? "Light mode" : "Dark mode", "Ctrl+Shift+U", ToggleAppearance);
                Quick("\uE713", "Settings", "Ctrl+,", () => ShowPanel("Settings"));
            }
            if ((tabsOnly && typed.Length > 0) || (quiet && search && !exactCommand && q.Length >= 3))
            {
                int offered = 0;
                void ToolMatch(string name, string hint, string glyph, Action action)
                {
                    if (!tabsOnly && offered >= 4) return;
                    if (!Match(name) && !(tabsOnly && Match(hint))) return;
                    offered++;
                    Choice(glyph, name, hint, () =>
                    {
                        if (blank != null) box.Text = "";
                        Dismiss(false);
                        action();
                    });
                }
                ToolMatch("Dark mode", "Appearance", "\uE708", () => ChooseAppearance("Dark"));
                ToolMatch("Light mode", "Appearance", "\uE706", () => ChooseAppearance("Light"));
                ToolMatch("System theme", "Appearance", "\uE7F4", () => ChooseAppearance("System"));
                ToolMatch("Default browser", "Windows default apps", "\uE774", OpenDefaultApps);
                ToolMatch(state.TopTabs ? state.Layout.SideRight ? "Show tabs on the right" : "Show tabs on the left" : "Show tabs on top", "Ctrl+Shift+S", "\uE8A9", FlipTabPosition);
                ToolMatch("Tab layout", "Compact sidebar", "\uE90C", () => ShowLayouts(more));
                ToolMatch("Customize layout", "Move buttons and tabs", "\uE771", () => CustomizeLayout("Toolbar"));
                ToolMatch(state.CompactControls ? "Turn off compact controls" : "Use compact controls", "Toolbar and tabs",
                    "\uE8A9", () => SetCompactControls(!state.CompactControls));
                ToolMatch("Toggle sidebar", "Ctrl+S", "\uE700", ToggleLayout);
                ToolMatch("Spaces", "Switch space", "\uE8F1", () => SpaceMenu(more));
                if (tabsOnly && state.Spaces.Count > 1)
                {
                    for (int i = 0; i < state.Spaces.Count; i++)
                    {
                        var space = state.Spaces[i];
                        if (space != Here && current.Private == space.Current.Private)
                            ToolMatch("Switch to " + space.Name, i < 9 ? $"Alt+{i + 1}" : "Space", "\uE8F1", () => SwitchSpace(space));
                    }
                }
                ToolMatch("Split view", "Manage panes", "\uE8A9", SplitMenu);
                if (Here.Panes.Count < 4)
                    ToolMatch("Add split pane", "Ctrl+Alt+N", "\uE8A9", () => AddPane());
                if (!current.Local && Navigation.Web(current.Url))
                {
                    ToolMatch("Copy address", "Ctrl+Shift+L", "\uE8C8", CopyAddress);
                    ToolMatch("QR code for this page", "Share", "\uED14", ShowPageCode);
                    ToolMatch("Copy clean link", "Without tracking tags", "\uEA18", CopyCleanLink);
                    ToolMatch("Copy title and address", "Page link", "\uE71B", () => CopyPageLink(true));
                    ToolMatch("Copy Markdown link", "Page link", "\uE71B", () => CopyPageLink(true, true));
                }
                ToolMatch("Duplicate tab", "Ctrl+Shift+K", "\uE8C8", () => DuplicateTab(current));
                ToolMatch("New regular tab", "Ctrl+N", "\uE710", () => NewTab("", false));
                if (!current.IsBlank)
                {
                    ToolMatch("Find on page", "Ctrl+F", "\uE721", FindOnPage);
                    ToolMatch("Reset zoom", "Ctrl+0", "\uE71E", () => ChangeZoom(0));
                    if (!current.Local)
                        ToolMatch("Reading mode", "Ctrl+Shift+R", "\uE736", () => ToggleReader(current));
                }
                ToolMatch("Settings", "Ctrl+,", "\uE713", () => ShowPanel("Settings"));
                if (!current.Private) ToolMatch("Bookmarks", "Ctrl+Shift+B", "\uE734", () => ShowPanel("Bookmarks"));
                ToolMatch("Downloads", "Ctrl+J", "\uE896", ShowDownloads);
                if (!current.Private) ToolMatch("History", "Ctrl+H", "\uE81C", () => ShowPanel("History"));
                ToolMatch("Keyboard shortcuts", "Help", "\uE765", () => ShowPanel("Shortcuts"));
                ToolMatch("Profiles", "Ctrl+Shift+M", "\uE77B", ShowProfiles);
                ToolMatch("iCloud Passwords", "Ctrl+Shift+P", "\uE72E", OpenPasswords);
                ToolMatch("New Space", "Spaces", "\uE8F1", () => SpaceEditor(null));
                ToolMatch("New private tab", "Ctrl+Shift+N", "\uE72E", () => NewTab("", true));
                ToolMatch("Customize start page", "Shortcuts", "\uE771", ShowStartOptions);
                ToolMatch("Open files", "Ctrl+O", "\uE838", ChooseFiles);
                ToolMatch("Clear browsing data", "Privacy", "\uE74D", DataPanel);
                ToolMatch("Check for updates", "Sift " + InstalledVersion, "\uE895", OpenUpdates);
                ToolMatch("Manage extensions", "Ctrl+Shift+E", "\uEA86", ShowAddons);
                ToolMatch("uBlock Origin", "Extensions", "\uEA18", ShowExtensions);
                ToolMatch("HaramBlur", "Extensions", "\uE890", ShowHaramBlur);
                ToolMatch("NoMusic", "Extensions", "\uE767", ShowNoMusic);
                if (!current.Private && closed.Count != 0) ToolMatch("Reopen closed tab", "Ctrl+Shift+T", "\uE7A7", Undo);
            }
            bool revealing = shown == 0 && choices.Count > 0;
            while (shown > choices.Count) list.Children.RemoveAt(--shown);
            shown = choices.Count;
            if (tabsOnly && shown == 0) list.Children.Add(empty ??= Prose("No matching tabs or tools", 13));
            scroll.Visible(tabsOnly || shown > 0);
            divider.Visible(tabsOnly || shown > 0);
            tiles?.Visible(typed.Length == 0);
            tabsKey?.Visible(typed.Length == 0 && frame.ActualWidth >= 384);
            bool hasInput = typed.Length > 0;
            if (enter != null && enter.Visibility != (hasInput ? Visibility.Visible : Visibility.Collapsed))
            {
                enter.Visible(hasInput);
                if (frame.IsLoaded && hasInput) Shift((FrameworkElement)enter.Content, -5, 0, Curve.Fold);
                else if (frame.IsLoaded && tabsKey != null) OpacityIn(tabsKey, .55f);
            }
            // Follow Search's Omnibox.swift. Animate the list arriving once,
            // keeping the selected row and the caret live on each keystroke.
            if (revealing && blank != null && frame.IsLoaded) RevealField(scroll);
            if (scroll.VerticalOffset != 0) scroll.ChangeView(null, 0, null, true);
            HighlightResult(shown > 0 && (tabsOnly || calculate || dest != null) ? 0 : -1);
        }
        box.TextChanged += (_, _) => { RefreshResults(); if (blank != null) PrepareForTyping(box.Text); };
        box.PreviewKeyDown += (_, e) =>
        {
            if (blank != null && (blank.Disposed || blank.Input != box)) return;
            if (e.Key is Key.Down or Key.Up)
            {
                if (choices.Count != 0)
                {
                    int next = e.Key == Key.Down ? selection + 1 : selection < 0 ? choices.Count - 1 : selection - 1;
                    HighlightResult((next + choices.Count) % choices.Count);
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Submit();
            }
            else if (e.Key == Key.Escape)
            {
                if (blank == null) Dismiss();
                else if (box.Text.Length > 0) box.Text = "";
                else return;
                e.Handled = true;
            }
        };
        if (blank != null && initial.Length == 0)
        {
            scroll.Visible(false);
            enter?.Visible(false);
        }
        else RefreshResults();
        if (blank == null) Pop(tabsOnly ? "Tabs" : "Address", frame, box);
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
