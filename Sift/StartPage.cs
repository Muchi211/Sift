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
    // Mist used to be the implicit background, before the plain field was
    // available. A later manual choice of Mist should always be respected.
    string EffectiveStartColor => Quiet && !state.CustomStartColor && state.StartColor == "Mist" ? "Plain" : state.StartColor;
    static (uint Top, uint Middle, uint Base) StartShades(string name, bool night) => (name, night) switch
    {
        ("Mist", false) => (0xffffff, 0xfafcff, 0xeaf2ff),
        ("Mist", true) => (0x1c1e22, 0x1b1f26, 0x192436),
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
        Apply(privateFill, EffectiveStartColor == "Plain" ? "Plain" : "Lilac");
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
            RefreshBlanks();
            Save(true);
            ShowStartOptions();
        }
        body.Children.Add(Text("Background", 14, Ink, true));
        var choices = GridOf(StartColors.Select(_ => Star()).ToArray());
        choices.ColumnSpacing = 5;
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
            if (selected) swatch.Child = Icon("\uE73E", 14, Accent);
            tile.Children.Add(swatch);
            var label = Text(shade, 12, selected ? Accent : Muted, selected);
            label.HorizontalAlignment = H.Center;
            tile.Children.Add(label);
            var button = Clickable(tile, shade + " background", () =>
            {
                state.StartColor = shade;
                state.CustomStartColor = true;
                UpdateStartColor();
                Dirty();
                ShowStartOptions();
            }, 72);
            button.Padding = new(3);
            button.HorizontalContentAlignment = H.Stretch;
            AutomationProperties.SetItemStatus(button, selected ? "Selected" : "");
            choices.Add(button, choices.Children.Count);
        }
        body.Children.Add(choices);
        if (Current.Private)
            body.Children.Add(Prose("Regular tabs use this background. Private tabs use Lilac or Plain and never show shortcuts.", 12));
        body.Children.Add(ChoiceButton("Layout", ["Essentials", "Search only"], state.SimpleStart ? "Search only" : "Essentials",
            choice => { state.SimpleStart = choice == "Search only"; SaveChoices(); }));
        if (!state.SimpleStart && !Current.Private)
        {
            body.Children.Add(Rule());
            body.Children.Add(Text("Website shortcuts", 14, Ink, true));
            body.Children.Add(Prose("Keep up to six links on this profile’s regular start page. Right-click a shortcut to edit or remove it.", 12));
            foreach (var link in state.Shortcuts)
            {
                var row = GridOf([Star(), Auto]);
                row.Add(RowLink("\uE70F", link.Title, "", () => ShortcutEditor(link)));
                row.Add(Tool("\uE711", "Remove " + link.Title, () => { state.Shortcuts.Remove(link); SaveChoices(); }), 1);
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
        var row = Stack(6, true);
        row.Margin = new(0, 12, 0, 0);
        row.HorizontalAlignment = H.Center;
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
            button.RightTapped += (_, e) =>
            {
                e.Handled = true;
                var menu = new SiftMenu();
                menu.Option("Open in new tab", () => NewTab(link.Url, false), "\uE710");
                menu.Option("Open in private tab", () => NewTab(link.Url, true), "\uE72E");
                if (state.Shortcuts.Contains(link))
                {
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
        center.SizeChanged += (_, e) =>
        {
            // The sixth tile fits the 560 px field. There are only five gaps.
            for (int i = 0; i < row.Children.Count; i++) row.Children[i].Visible((i + 1) * 88 + i * row.Spacing <= e.NewSize.Width);
        };
        defaults.Children.Add(row);
    }
}
