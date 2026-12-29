using Windows.ApplicationModel.DataTransfer;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // New tabs share one paint surface in a window. A theme change doesn't
    // rebuild text boxes, lose drafts, or require any background web requests.
    readonly LinearGradientBrush startFill = new()
    {
        StartPoint = new Windows.Foundation.Point(.12, 0),
        EndPoint = new Windows.Foundation.Point(.84, 1)
    };
    readonly LinearGradientBrush privateFill = new()
    {
        StartPoint = new Windows.Foundation.Point(.12, 0),
        EndPoint = new Windows.Foundation.Point(.84, 1)
    };
    static readonly string[] StartColors = ["Mist", "Sage", "Sand", "Lilac", "Plain"];
    // Both Plain and Mist have been implicit defaults. Only change automatic
    // colors. Choosing any swatch, including Plain, takes precedence.
    string EffectiveStartColor => Quiet && !state.CustomStartColor && state.StartColor is ("Mist" or "Plain")
        ? state.SimpleStart ? "Plain" : "Mist" : state.StartColor;
    static (uint Top, uint Middle, uint Base) StartShades(string name, bool night) => (name, night) switch
    {
        ("Mist", false) => (0xfefefe, 0xf7f9fc, 0xe6eefb),
        ("Mist", true) => (0x1c1d20, 0x1c1f25, 0x172337),
        ("Sage", false) => (0xfcfdf9, 0xf3f8f4, 0xe0eee6),
        ("Sage", true) => (0x202322, 0x1d2625, 0x1b3531),
        ("Sand", false) => (0xfffcf9, 0xfff8ee, 0xf9e6d6),
        ("Sand", true) => (0x24201e, 0x2c231f, 0x3a2922),
        ("Lilac", false) => (0xfcfbff, 0xf6f4ff, 0xebe5fc),
        ("Lilac", true) => (0x202028, 0x222131, 0x2d2442),
        (_, false) => (0xffffff, 0xffffff, 0xffffff),
        (_, true) => (0x1c1c1c, 0x1c1c1c, 0x1c1c1c)
    };
    void UpdateStartColor()
    {
        void Apply(LinearGradientBrush brush, string name)
        {
            var (top, middle, bottom) = StartShades(name, Night);
            brush.GradientStops.Clear();
            Color Shade(uint value) => name == "Plain" && !Quiet ? Ground.Color : Rgb(value);
            brush.GradientStops.Add(new() { Color = Shade(top), Offset = 0 });
            brush.GradientStops.Add(new() { Color = Shade(middle), Offset = .48 });
            brush.GradientStops.Add(new() { Color = Shade(bottom), Offset = 1 });
        }
        Apply(startFill, EffectiveStartColor);
        UpdateRibbons();
        Apply(privateFill, EffectiveStartColor == "Plain" ? "Plain" : "Lilac");
    }

    Button SearchOptionsButton(PageState page)
    {
        var tab = page.Tab;
        var label = (tab.Private ? "Private tab · " : "") + state.Engine + " · Search and display options";
        var mark = Stack(6, true);
        mark.Children.Add(Icon(tab.Private ? "\uE72E" : "\uE721", 16, Muted));
        if (Quiet) mark.Children.Add(Icon("\uE70D", 9, Muted));
        Button button = null!;
        button = Clickable(mark, label, () =>
        {
            if (page.Disposed || !tab.IsBlank) return;
            FocusPane(tab);
            var menu = new SiftMenu();
            void Pick(string engine, bool text)
            {
                if (page.Disposed || !tab.IsBlank || Current != tab) return;
                if (state.Engine != engine || state.TextFirst != text)
                {
                    state.Engine = engine;
                    state.TextFirst = text;
                    Dirty();
                    RefreshBlanks();
                }
                if (page.Input is { } input)
                {
                    void Restore()
                    {
                        if (quitting || page.Disposed || Current != tab || page.Input != input || overlay != null || MenuOpen)
                            return;
                        input.Focus(FocusState.Programmatic);
                        input.Select(input.Text.Length, 0);
                    }
                    if (input.IsLoaded) Restore();
                    else DispatcherQueue.TryEnqueue(() => Restore());
                }
            }
            foreach (var engine in Navigation.Engines.Keys)
                menu.Option(engine, () => Pick(engine, state.TextFirst), engine == state.Engine ? "\uE73E" : null);
            menu.Divider();
            menu.Option("Full pages", () => Pick(state.Engine, false), !state.TextFirst ? "\uE73E" : null);
            menu.Option("Text view", () => Pick(state.Engine, true), state.TextFirst ? "\uE73E" : null);
            menu.Divider();
            menu.Option("Calculate offline    =", () =>
            {
                if (page.Disposed || page.Input is not { } input || Current != tab) return;
                if (!input.Text.TrimStart().StartsWith('=')) input.Text = "= " + input.Text;
                input.Focus(FocusState.Programmatic);
                input.Select(input.Text.Length, 0);
            }, "\uE8EF");
            menu.Option(tab.Private ? "New regular tab    Ctrl+N" : "New private tab    Ctrl+Shift+N", () => NewTab("", !tab.Private));
            OpenMenu(menu, button, "Search options");
        }, 32);
        button.Padding = new(6, 0, 6, 0);
        button.CornerRadius = new(9);
        return button;
    }

    StackPanel StartSignature(bool priv)
    {
        var title = Stack(10, true);
        title.HorizontalAlignment = H.Center;
        title.VerticalAlignment = V.Bottom;
        title.Margin = new(0, 0, 0, 25);
        title.IsHitTestVisible = false;
        title.Children.Add(new Image { Source = NewTabMark, Width = 39, Height = 39, VerticalAlignment = V.Center });
        var word = Text("Sift", 34, Ink, true);
        word.CharacterSpacing = -32;
        title.Children.Add(word);
        if (priv)
        {
            title.Children.Add(new Border
            {
                Child = Text("Private", 12, Muted, true), Padding = new(9, 3, 9, 4), CornerRadius = new(9),
                BorderBrush = Line, BorderThickness = new(1), Background = Ground, VerticalAlignment = V.Center
            });
        }
        return title;
    }

    StackPanel StartTools(PageState page, FrameworkElement frame)
    {
        bool quiet = Quiet, iconsOnly = state.Layout.StartIcons;
        var tools = Stack(quiet ? 4 : 12, true);
        tools.HorizontalAlignment = H.Center;
        var items = new List<(Button Button, StackPanel Group, TextBlock? Label)>(6);
        double wide = 0;
        foreach (var id in state.Layout.Items("Start", quiet))
        {
            if (page.Tab.Private && id is ("bookmarks" or "history")) continue;
            var (label, glyph) = LayoutInfo(id);
            string hint = id switch
            {
                "bookmarks" => "  Ctrl+Shift+B", "history" => "  Ctrl+H",
                "downloads" => "  Ctrl+J", "open" => "  Ctrl+O",
                "new" => "  Ctrl+T", "private" => "  Ctrl+Shift+N",
                "search" => "  Ctrl+K", "settings" => "  Ctrl+,",
                "extensions" => "  Ctrl+Shift+E", _ => ""
            };
            var group = Stack(7, true);
            var symbol = Icon(glyph, quiet ? 15 : 14, Muted);
            group.Children.Add(symbol);
            TextBlock? text = null;
            if (!iconsOnly)
            {
                text = Text(label, 12.5, Muted);
                text.HorizontalAlignment = H.Center;
                group.Children.Add(text);
                wide += 42 + 7 * label.Length + tools.Spacing;
            }
            Button item = null!;
            item = Clickable(group, label + hint, () =>
            {
                if (page.Disposed || !page.Tab.IsBlank || !item.IsLoaded) return;
                FocusPane(page.Tab);
                if (Current == page.Tab) RunLayoutAction(id, item);
            }, quiet ? 32 : 34);
            item.CornerRadius = new(quiet ? 9 : 11);
            item.Padding = new(10, 0, 10, 0);
            item.Resources["ButtonBackgroundPointerOver"] = quiet ? Brush(0x708299, 26) : Ground;
            LiftOnHover(item, symbol);
            PressFeedback(item);
            tools.Children.Add(item);
            items.Add((item, group, text));
        }
        if (items.Count == 0) { tools.Visible(false); return tools; }
        if (quiet) tools.Margin = new(0, 14, 0, 0);
        // Keep the chosen actions reachable in split panes. Labelled tools
        // stack their captions before falling back to just icons and tooltips.
        (bool Stacked, bool Icons, double Pad)? previous = null;
        frame.SizeChanged += (_, e) =>
        {
            double width = e.NewSize.Width;
            bool stacked = !iconsOnly && width < wide && width >= 84 * items.Count;
            bool icons = iconsOnly || (width < wide && !stacked);
            tools.Visible(width >= 25 * items.Count && (!quiet || e.NewSize.Height >= 160));
            double pad = stacked ? 1 : icons ? Math.Clamp(Math.Floor((width / items.Count - 20) * .5), 2, 10) : 10;
            if (previous == (stacked, icons, pad)) return;
            previous = (stacked, icons, pad);
            tools.Spacing = stacked ? 2 : icons ? 3 : quiet ? 4 : 12;
            foreach (var (button, group, label) in items)
            {
                button.Padding = new(pad, 0, pad, 0);
                button.Height = stacked ? 48 : quiet ? 32 : 34;
                group.Orientation = stacked ? Orientation.Vertical : Orientation.Horizontal;
                group.Spacing = stacked ? 4 : 7;
                if (label == null) continue;
                label.Visible(!icons);
                label.MaxWidth = stacked ? 78 : double.PositiveInfinity;
            }
        };
        return tools;
    }

    void ShowStartOptions()
    {
        var panel = GridOf(null, [Auto, Star()]);
        var bar = panel.Add(GridOf([Star(), Auto]));
        bar.Padding = new(20, 14, 14, 10);
        bar.Add(Text("Start page", 20, Ink, true));
        var close = bar.Add(Tool("\uE711", "Close", () => Dismiss()), 1);
        var body = Stack(10);
        body.Margin = new(20, 7, 20, 22);
        panel.Add(Scroller(body), 0, 1);
        void SaveChoices()
        {
            UpdateStartColor();
            RefreshBlanks();
            Save(true);
            ShowStartOptions();
        }
        body.Children.Add(Text("Background", 14, Ink, true));
        var choices = GridOf(StartColors.Select(_ => Star()).ToArray());
        choices.ColumnSpacing = 5;
        var swatches = new List<Action>();
        Button? scenery = null;
        foreach (string shade in StartColors)
        {
            var tile = Stack(5);
            bool selected = shade == EffectiveStartColor;
            var swatch = new Border
            {
                Height = 40, CornerRadius = new(9),
                Background = shade == "Plain" ? Ground : Brush(StartShades(shade, Night).Base),
                BorderThickness = new(selected ? 2 : 1), BorderBrush = selected ? Accent : Line
            };
            var check = Icon("\uE73E", 14, Accent);
            check.Visible(selected);
            swatch.Child = check;
            tile.Children.Add(swatch);
            var label = Text(shade, 12, selected ? Accent : Muted, selected);
            label.HorizontalAlignment = H.Center;
            tile.Children.Add(label);
            var button = Clickable(tile, shade + " background", () =>
            {
                bool hadArt = RibbonEnabled;
                state.ShowRibbons ??= !state.CustomStartColor;
                state.StartColor = shade;
                state.CustomStartColor = true;
                UpdateStartColor();
                if (hadArt != RibbonEnabled) RefreshBlanks();
                foreach (var update in swatches) update();
                if (scenery != null) scenery.IsEnabled = shade != "Plain";
                Dirty();
            }, 72);
            button.Padding = new(3);
            button.HorizontalContentAlignment = H.Stretch;
            AutomationProperties.SetItemStatus(button, selected ? "Selected" : "");
            swatches.Add(() =>
            {
                bool on = EffectiveStartColor == shade;
                swatch.BorderThickness = new(on ? 2 : 1);
                swatch.BorderBrush = on ? Accent : Line;
                label.Foreground = on ? Accent : Muted;
                label.FontWeight = on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
                check.Visible(on);
                if (on) OpacityIn(check, .4f);
                AutomationProperties.SetItemStatus(button, on ? "Selected" : "");
            });
            choices.Add(button, choices.Children.Count);
        }
        body.Children.Add(choices);
        if (!state.SimpleStart)
        {
            scenery = ChoiceButton("Backdrop", ["Ribbons", "Gradient"],
                (state.ShowRibbons ?? !state.CustomStartColor) ? "Ribbons" : "Gradient", choice =>
                {
                    state.ShowRibbons = choice == "Ribbons";
                    UpdateRibbons();
                    RefreshBlanks();
                    Dirty();
                });
            scenery.IsEnabled = EffectiveStartColor != "Plain";
            body.Children.Add(scenery);
        }
        if (Current.Private)
            body.Children.Add(Prose("Regular tabs use this background. Private tabs use Lilac or Plain and never show shortcuts.", 12));
        body.Children.Add(ChoiceButton("Layout", ["Essentials", "Search only"], state.SimpleStart ? "Search only" : "Essentials",
            choice => { state.SimpleStart = choice == "Search only"; SaveChoices(); }));
        body.Children.Add(RowLink("\uE90C", "Customize layout", "Search and tools", () => CustomizeLayout("Start")));
        if (!state.SimpleStart && !Current.Private)
        {
            body.Children.Add(Rule());
            body.Children.Add(Text("Website shortcuts", 14, Ink, true));
            body.Children.Add(Prose("Keep up to six sites here. Drag shortcuts on a new tab to reorder them or use the arrows below.", 12));
            foreach (var link in state.Shortcuts)
            {
                var row = GridOf([Star(), Auto, Auto, Auto]);
                row.Add(RowLink("\uE70F", link.Title, "", () => ShortcutEditor(link)));
                if (state.Shortcuts.Count > 1)
                {
                    int index = state.Shortcuts.IndexOf(link);
                    void Move(int target)
                    {
                        if (MoveStartShortcut(link, target)) ShowStartOptions();
                    }
                    row.Add(Tool("\uE70E", "Move " + link.Title + " up", () => Move(index - 1), 28, 12), 1).IsEnabled = index > 0;
                    row.Add(Tool("\uE70D", "Move " + link.Title + " down", () => Move(index + 1), 28, 12), 2).IsEnabled = index + 1 < state.Shortcuts.Count;
                }
                row.Add(Tool("\uE711", "Remove " + link.Title, () => { state.Shortcuts.Remove(link); SaveChoices(); }), 3);
                body.Children.Add(row);
            }
            if (state.Shortcuts.Count < 6)
                body.Children.Add(LabelButton("Add shortcut", () => ShortcutEditor(null), true));
            body.Children.Add(ChoiceButton("Fill unused places", ["Off", "Bookmarks and history"],
                state.ShowRecent ? "Bookmarks and history" : "Off",
                choice => { state.ShowRecent = choice != "Off"; SaveChoices(); }));
        }
        Pop("Start page", panel, close);
    }

    bool MoveStartShortcut(Link link, int target)
    {
        int from = state.Shortcuts.IndexOf(link);
        if (quitting || Current.Private || state.SimpleStart || from < 0 || from == target ||
            target < 0 || target >= state.Shortcuts.Count) return false;
        state.Shortcuts.RemoveAt(from);
        state.Shortcuts.Insert(target, link);
        Save();
        RefreshBlanks();
        return true;
    }

    void StartLinks(StackPanel defaults, FrameworkElement center, PageState page)
    {
        if (page.Tab.Private || state.SimpleStart) return;
        var links = state.Shortcuts.ToList();
        if (state.ShowRecent)
        {
            var seen = links.Select(l => Navigation.Host(l.Url)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            links.AddRange(state.Bookmarks.Concat(state.History).Where(l => seen.Add(Navigation.Host(l.Url))).Take(6 - links.Count));
        }
        if (links.Count == 0) return;
        var row = GridOf();
        row.ColumnSpacing = row.RowSpacing = 6;
        row.Margin = new(0, 12, 0, 0);
        row.HorizontalAlignment = H.Center;
        // The payload contains only a marker. The source lives on this row
        // so another window or an external drag cannot edit the profile.
        const string format = "application/x-sift-start-shortcut";
        Link? moving = null;
        bool Live() => !quitting && !page.Disposed && page.Tab.IsBlank && !page.Tab.Private &&
            row.IsLoaded && !state.SimpleStart && overlay == null;
        foreach (var link in links)
        {
            var content = Stack(7);
            var badge = new Border { Width = 40, Height = 40, Background = Ground, CornerRadius = new(13),
                BorderBrush = Line, BorderThickness = new(1) };
            var glyph = Text(Initial(link.Title), 16, Accent, true);
            glyph.HorizontalAlignment = H.Center;
            badge.Child = glyph;
            content.Children.Add(badge);
            var title = Text(link.Title, 12, Muted);
            title.MaxWidth = 80;
            title.HorizontalAlignment = H.Center;
            content.Children.Add(title);
            var button = Clickable(content, link.Title + "\n" + link.Url,
                () => { FocusPane(page.Tab); Go(link.Url); }, 80);
            button.CornerRadius = new(13);
            button.Width = 88;
            button.Padding = new(2);
            PressFeedback(button);
            LiftOnHover(button, badge);
            if (state.Shortcuts.Count > 1 && state.Shortcuts.Contains(link))
            {
                button.CanDrag = true;
                button.AllowDrop = true;
                button.DragStarting += (_, e) =>
                {
                    if (!Live() || !state.Shortcuts.Contains(link)) { e.Cancel = true; return; }
                    moving = link;
                    e.Data.RequestedOperation = DataPackageOperation.Move;
                    e.Data.SetData(format, "move");
                    button.Opacity = .5;
                };
                button.DragOver += (_, e) =>
                {
                    if (!Live() || moving == null || moving == link || !e.DataView.Contains(format)) return;
                    e.Handled = true;
                    e.AcceptedOperation = DataPackageOperation.Move;
                    e.DragUIOverride.Caption = "Move shortcut";
                    badge.BorderBrush = Accent;
                    badge.BorderThickness = new(2);
                };
                void ClearTarget()
                {
                    badge.BorderBrush = Line;
                    badge.BorderThickness = new(1);
                }
                button.DragLeave += (_, _) => ClearTarget();
                button.Drop += (_, e) =>
                {
                    ClearTarget();
                    if (!Live() || moving == null || !e.DataView.Contains(format)) return;
                    e.Handled = true;
                    var source = moving;
                    moving = null;
                    FocusPane(page.Tab);
                    if (Current == page.Tab && MoveStartShortcut(source, state.Shortcuts.IndexOf(link)))
                        e.AcceptedOperation = DataPackageOperation.Move;
                };
                button.DropCompleted += (_, _) => { moving = null; button.Opacity = 1; };
            }
            button.RightTapped += (_, e) =>
            {
                e.Handled = true;
                if (!Live()) return;
                FocusPane(page.Tab);
                var menu = new SiftMenu();
                menu.Option("Open in new tab", () => NewTab(link.Url, false), "\uE710");
                menu.Option("Open in private tab", () => NewTab(link.Url, true), "\uE72E");
                if (state.Shortcuts.Contains(link))
                {
                    int index = state.Shortcuts.IndexOf(link);
                    if (index > 0) menu.Option("Move left", () => MoveStartShortcut(link, index - 1), "\uE72B");
                    if (index + 1 < state.Shortcuts.Count) menu.Option("Move right", () => MoveStartShortcut(link, index + 1), "\uE72A");
                    menu.Option("Edit shortcut", () => ShortcutEditor(link), "\uE70F");
                    menu.Option("Remove shortcut", () => { state.Shortcuts.Remove(link); Save(true); RefreshBlanks(); }, "\uE711");
                }
                else
                {
                    menu.Option("Keep on start page", () => { state.Shortcuts.Add(link); Save(); RefreshBlanks(); }, "\uE718");
                    menu.Option("Hide suggested links", () => { state.ShowRecent = false; Save(); RefreshBlanks(); });
                }
                OpenMenu(menu, button, "Shortcut");
            };
            row.Children.Add(button);
        }
        // Wrap rather than silently dropping saved links in narrow split views.
        // Each 88 px tile spans two half columns, so even an odd last row can
        // sit on the centre line without changing keyboard or drag order.
        int columns = 0;
        void Arrange(double width)
        {
            row.Visible(width >= 88);
            int slots = Math.Clamp((int)((width + 6) / 94), 1, links.Count);
            int rows = (links.Count + slots - 1) / slots;
            int perRow = (links.Count + rows - 1) / rows;
            if (perRow == columns) return;
            columns = perRow;
            row.ColumnDefinitions.Clear();
            row.RowDefinitions.Clear();
            for (int i = 0; i < columns * 2; i++) row.ColumnDefinitions.Add(new() { Width = Px(41) });
            for (int i = 0; i < rows; i++) row.RowDefinitions.Add(new() { Height = Auto });
            for (int i = 0; i < links.Count; i++)
            {
                int y = i / columns;
                int shift = Math.Max(0, (y + 1) * columns - links.Count);
                var tile = (Button)row.Children[i];
                Grid.SetRow(tile, y);
                Grid.SetColumn(tile, (i % columns) * 2 + shift);
                Grid.SetColumnSpan(tile, 2);
            }
        }
        Arrange(AddressWidth);
        center.SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        defaults.Children.Add(row);
    }
}
