namespace Sift;

internal sealed partial class BrowserWindow
{
    static readonly (string Name, string Glyph)[] ThemeModes =
        [("Light", "\uE706"), ("Dark", "\uE708"), ("System", "\uE7F4")];
    Grid? appearanceChoices;

    static ElementTheme WindowTheme(string theme) => theme switch
    {
        "Dark" => ElementTheme.Dark,
        "Light" => ElementTheme.Light,
        _ => ElementTheme.Default
    };

    void ChooseAppearance(string theme)
    {
        if (quitting || state.Theme == theme)
            return;
        state.Theme = theme;
        root.RequestedTheme = WindowTheme(theme);
        // Selecting System can leave the current color unchanged. In that case
        // ActualThemeChanged won't fire but the picker and web profile still change.
        RefreshAppearance();
        foreach (var p in pages.Values)
            ApplyWebTheme(p.Core ?? p.File?.Html?.CoreWebView2);
        if (extensionReady is { IsCompletedSuccessfully: true } active)
            ApplyWebTheme(active.Result);
        Dirty();
    }

    void ApplyWebTheme(CoreWebView2? core)
    {
        if (core == null)
            return;
        var mode = state.Theme switch
        {
            "Dark" => CoreWebView2PreferredColorScheme.Dark,
            "Light" => CoreWebView2PreferredColorScheme.Light,
            _ => CoreWebView2PreferredColorScheme.Auto
        };
        try
        {
            var profile = core.Profile;
            if (profile.PreferredColorScheme != mode)
                profile.PreferredColorScheme = mode;
        }
        catch { App.TraceCheck("Page color preference unavailable."); }
    }

    void ToggleAppearance() => ChooseAppearance(Night ? "Light" : "Dark");

    Button AppearanceButton()
    {
        var button = Tool("\uE708", "Switch to dark mode  Ctrl+Shift+U", ToggleAppearance);
        button.RightTapped += (_, e) =>
        {
            e.Handled = true;
            var menu = new SiftMenu();
            foreach (var (theme, glyph) in ThemeModes)
            {
                var label = theme == "System" ? "System (follow Windows)" : theme;
                menu.Option(label, () => ChooseAppearance(theme), state.Theme == theme ? "\uE73E" : glyph, true);
            }
            OpenMenu(menu, button, "Appearance");
        };
        return button;
    }

    Grid AppearanceOptions()
    {
        var row = GridOf([Star(), Star(), Star()]);
        row.Padding = new(3);
        row.ColumnSpacing = 3;
        row.CornerRadius = new(10);
        row.Background = Wash;
        Name(row, "Appearance", false);
        void AddChoice(int column, string theme, string glyph)
        {
            var label = Stack(7, true);
            label.Children.Add(Icon(glyph, 15));
            label.Children.Add(Text(theme, 13, Ink, true));
            var button = row.Add(Clickable(label, theme == "System" ? "Use Windows theme" : theme + " mode",
                () => ChooseAppearance(theme), 35, false), column);
            button.Tag = theme;
            button.BorderThickness = new(1);
            button.Padding = new(3, 0, 3, 0);
        }
        for (int i = 0; i < ThemeModes.Length; i++)
            AddChoice(i, ThemeModes[i].Name, ThemeModes[i].Glyph);
        appearanceChoices = row;
        row.Unloaded += (_, _) => { if (appearanceChoices == row) appearanceChoices = null; };
        RefreshAppearance();
        return row;
    }

    void RefreshAppearance()
    {
        if (appearanceToggle.Content is FontIcon icon)
        {
            icon.Glyph = Night ? "\uE706" : "\uE708";
            var label = Night ? "Switch to light mode" : "Switch to dark mode";
            Name(appearanceToggle, label + "  Ctrl+Shift+U\nRight-click for Light, Dark or System");
        }
        if (appearanceChoices == null)
            return;
        foreach (var button in appearanceChoices.Children.OfType<Button>())
        {
            bool selected = button.Tag is string value && state.Theme == value;
            // During a theme change the old palette can still be visible to
            // WinUI. Resolve the selected fill from the requested theme so
            // the text and its background change together.
            var dark = state.Theme == "Dark" || (state.Theme == "System" && Night);
            var fill = selected ? Brush(dark ? 0x414144u : 0xffffffu) : Clear;
            button.Background = fill;
            button.BorderBrush = selected ? FocusLine : Clear;
            button.Resources["ButtonBackgroundPointerOver"] = selected ? fill : Tile;
            button.Resources["ButtonBackgroundPressed"] = selected ? fill : Wash;
            if (button.Content is StackPanel content)
            {
                var color = selected ? Brush(dark ? 0xffffffu : 0x171717u) : Muted;
                ((FontIcon)content.Children[0]).Foreground = color;
                ((TextBlock)content.Children[1]).Foreground = color;
            }
            AutomationProperties.SetItemStatus(button, selected ? "Selected" : "");
        }
    }
}
