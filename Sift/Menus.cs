using Windows.Foundation;

namespace Sift;

// Actions are data until the menu opens. Each level is rendered in the same
// window so selecting a group never requires moving across a popup boundary.
internal sealed class SiftMenu
{
    internal sealed record Entry(string Text, string? Glyph, Action? Run, bool Enabled, SiftMenu? Child = null);
    internal readonly List<Entry> Items = [];
    internal void Option(string title, Action action, string? glyph = null, bool enabled = true) =>
        Items.Add(new(title, glyph, action, enabled));
    internal void Divider() => Items.Add(new("", null, null, false));
    internal void Group(string title, string glyph, Action<SiftMenu> fill)
    {
        var child = new SiftMenu();
        fill(child);
        Items.Add(new(title, glyph, null, true, child));
    }
}

internal sealed partial class BrowserWindow
{
    readonly Border menuSurface = new()
    {
        HorizontalAlignment = H.Left, VerticalAlignment = V.Top,
        CornerRadius = new(14), BorderThickness = new(1), Visibility = Visibility.Collapsed,
        TabFocusNavigation = KeyboardNavigationMode.Cycle
    };
    readonly Stack<(SiftMenu Model, string Title, Button? Origin)> levels = new();
    readonly List<Button> menuButtons = [];
    readonly record struct MenuFace(string Text, string? Glyph, bool Group);
    sealed record MainMenuView(ScrollViewer Scroll, MenuFace[] Faces, Button[] Buttons);
    MainMenuView? mainMenuView;
    int menuVersion;
    string menuPrefix = "";
    long menuTypingTime;
    FrameworkElement? menuAnchor;
    bool MenuOpen => menuAnchor != null;
    bool ModalSheet => overlay is "Customize layout" or "Space" or "Profile editor" or "Edit link" or "Close warning" or "Review extension" or "Remove extension" or "Page QR";
    static bool InTree(DependencyObject? source, UIElement parent)
    {
        while (source is UIElement current)
        {
            if (current == parent) return true;
            source = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    // Keep depth off every interactive subtree. Elevated WinUI containers can
    // render their children normally while skipping them in the pointer hit test.
    Border Backdrop(double radius, float depth)
    {
        return new Border
        {
            IsHitTestVisible = false, CornerRadius = new(radius), Background = Ground,
            Shadow = new ThemeShadow(), Translation = new(0, 0, depth)
        };
    }
    void AddLayer(Border layer)
    {
        var shadow = root.Add(Backdrop(14, 14));
        shadow.Visible(false);
        root.Add(layer);
        void Sync()
        {
            if (layer.Visibility != Visibility.Visible || layer.ActualHeight < 1)
            {
                shadow.Visible(false);
                return;
            }
            shadow.HorizontalAlignment = layer.HorizontalAlignment;
            shadow.VerticalAlignment = layer.VerticalAlignment;
            shadow.Margin = layer.Margin;
            shadow.Width = layer.ActualWidth;
            shadow.Height = layer.ActualHeight;
            shadow.Visible(true);
        }
        layer.SizeChanged += (_, _) => Sync();
        foreach (var property in new[] { UIElement.VisibilityProperty, FrameworkElement.MarginProperty,
            FrameworkElement.HorizontalAlignmentProperty, FrameworkElement.VerticalAlignmentProperty })
            layer.RegisterPropertyChangedCallback(property, (_, _) => Sync());
    }
    void SetupMenus()
    {
        AddLayer(menuSurface);
        menuSurface.Background = Ground;
        menuSurface.BorderBrush = Line;
        menuSurface.CharacterReceived += (_, e) =>
        {
            // Use the composed character so non-US layouts and named spaces
            // work too. Leave Ctrl/Alt shortcuts, Enter and Space to WinUI.
            if (e.Handled || !MenuOpen || (KeyboardModifiers() & ~VirtualKeyModifiers.Shift) != 0) return;
            e.Handled = FocusMenuMatch(e.Character, Environment.TickCount64);
        };
        menuSurface.PreviewKeyDown += (_, e) =>
        {
            if (e.Handled || !MenuOpen) return;
            int current = menuButtons.FindIndex(b => b.FocusState != FocusState.Unfocused);
            switch (e.Key)
            {
                case Key.Escape:
                    CloseMenu(true);
                    break;
                case Key.Left:
                    PreviousMenu();
                    break;
                case Key.Right:
                    if (current < 0 || menuButtons[current].Tag is not SiftMenu.Entry { Child: not null } branch) return;
                    ActivateMenuEntry(branch, menuButtons[current]);
                    break;
                case Key.Home:
                case Key.End:
                case Key.Down:
                case Key.Up:
                    if (menuButtons.Count == 0) return;
                    int next = e.Key switch
                    {
                        Key.Home => 0,
                        Key.End => menuButtons.Count - 1,
                        Key.Up => (Math.Max(0, current) + menuButtons.Count - 1) % menuButtons.Count,
                        _ => (current + 1) % menuButtons.Count
                    };
                    menuButtons[next].Focus(FocusState.Keyboard);
                    break;
                default: return;
            }
            menuPrefix = "";
            e.Handled = true;
        };
        // Do not put an input-catching layer above the toolbar. The same click
        // that dismisses a panel must reach the tab, toolbar or page underneath.
        root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.OriginalSource is not DependencyObject origin || InTree(origin, menuSurface)) return;
            if (menuAnchor != null && !InTree(origin, menuAnchor)) CloseMenu();
            if (overlay == "Add-ons" && InTree(origin, addonButton)) return;
            if (overlay != null && !ModalSheet && !InTree(origin, sheet) && InTree(origin, layout))
                Dismiss(false);
        }), true);
        Activated += (_, e) => { if (e.WindowActivationState == WindowActivationState.Deactivated) CloseMenu(); };
    }

    // Only move focus. Even a unique match must wait for Enter or a click.
    bool FocusMenuMatch(char letter, long now)
    {
        if (!MenuOpen || !char.IsLetterOrDigit(letter) || menuButtons.Count == 0) return false;
        int current = menuButtons.FindIndex(b => b.FocusState != FocusState.Unfocused);
        var first = letter.ToString();
        bool extend = menuPrefix.Length > 0 && now - menuTypingTime < 800 &&
            !menuPrefix.Equals(first, StringComparison.OrdinalIgnoreCase);
        bool Match(string prefix, int start)
        {
            for (var i = 0; i < menuButtons.Count; i++)
            {
                var b = menuButtons[(start + i) % menuButtons.Count];
                if (b.Tag is not SiftMenu.Entry { Enabled: true } entry ||
                    !entry.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (b.FocusState != FocusState.Keyboard && !b.Focus(FocusState.Keyboard)) continue;
                menuPrefix = prefix;
                menuTypingTime = now;
                return true;
            }
            return false;
        }
        if (extend && Match(menuPrefix + first, Math.Max(0, current))) return true;
        menuPrefix = "";
        return Match(first, current + 1);
    }

    void CloseMenu(bool restore = false)
    {
        if (menuAnchor == null) return;
        var old = menuAnchor;
        menuAnchor = null;
        menuPrefix = "";
        menuSurface.Visible(false);
        menuSurface.Child = null;
        // Keep only the main menu's visuals between opens. An action or
        // submenu may reference a tab that has since been closed.
        if (mainMenuView is { } cached)
            foreach (var button in cached.Buttons)
                button.Tag = null;
        menuButtons.Clear();
        levels.Clear();
        if (restore && old is Control { IsLoaded: true, IsEnabled: true } control)
            control.Focus(FocusState.Programmatic);
    }
    void MainMenu()
    {
        if (menuAnchor == more) { CloseMenu(true); return; }
        Dismiss(false);
        OpenMenu(BrowserMenu(), more, "Sift");
    }
    void OpenMenu(SiftMenu model, FrameworkElement anchor, string title)
    {
        if (quitting || !anchor.IsLoaded || model.Items.Count == 0) return;
        if (menuAnchor == anchor && levels.TryPeek(out var prev) && prev.Title == title) { CloseMenu(true); return; }
        CloseMenu();
        menuAnchor = anchor;
        levels.Push((model, title, null));
        RenderMenu();
    }
    void PreviousMenu()
    {
        if (levels.Count < 2) { CloseMenu(true); return; }
        var entry = levels.Pop().Origin?.Tag as SiftMenu.Entry;
        RenderMenu(entry);
    }
    void ActivateMenuEntry(SiftMenu.Entry entry, Button button)
    {
        if (!MenuOpen || !entry.Enabled || !ReferenceEquals(button.Tag, entry) || !menuButtons.Contains(button)) return;
        if (entry.Child is { } child)
        {
            levels.Push((child, entry.Text, button));
            RenderMenu();
            return;
        }
        CloseMenu();
        entry.Run?.Invoke();
    }

    void PlaceMenu()
    {
        if (menuAnchor is not { IsLoaded: true, Visibility: Visibility.Visible } anchor)
        {
            CloseMenu();
            return;
        }
        double width = root.ActualWidth, height = root.ActualHeight;
        var point = anchor.TransformToVisual(root).TransformPoint(default);
        var top = full ? 8 : head.ActualHeight + 4;
        double maxHeight = Math.Max(40, height - top - 10);
        var w = Math.Min(Quiet ? 296 : 326, Math.Max(130, width - 16));
        menuSurface.Width = w;
        menuSurface.MaxHeight = maxHeight;
        var alignRight = point.X + anchor.ActualWidth / 2 > width / 2;
        var x = Math.Clamp(point.X + (alignRight ? anchor.ActualWidth - w : 0), 8, Math.Max(8, width - w - 8));
        // Toolbar menus always fit beneath the header. Let XAML measure them
        // once during layout rather than walking the entire tree in Click.
        if (point.Y + anchor.ActualHeight <= top)
        {
            menuSurface.Margin = new(x, top, 0, 0);
            return;
        }
        // Leave the triggering control exposed when there is enough room
        // on either side for a header and several rows. Scroll the rest.
        var below = point.Y + anchor.ActualHeight + 6;
        var above = point.Y - 6;
        var room = Math.Max(height - 10 - below, above - top);
        if (room >= 168) menuSurface.MaxHeight = maxHeight = Math.Min(room, maxHeight);
        menuSurface.Margin = new(0);
        menuSurface.Measure(new Size(w, maxHeight));
        var h = Math.Min(maxHeight, menuSurface.DesiredSize.Height);
        var y = below;
        if (y + h > height - 10 && above - h >= top) y = above - h;
        menuSurface.Margin = new(x, Math.Clamp(y, top, Math.Max(top, height - h - 10)), 0, 0);
    }
    Grid MenuHeader(string title)
    {
        var row = GridOf([Star(), Auto]);
        row.Margin = new(7, 6, 7, 0);
        row.Padding = new(0, 0, 0, 5);
        row.BorderBrush = Line;
        row.BorderThickness = new(0, 0, 0, 1);
        var label = Text(title, 14, Ink, true);
        if (levels.Count > 1)
        {
            var heading = GridOf([Px(20), Star()]);
            heading.Add(Icon("\uE72B", 14, Muted));
            heading.Add(label, 1).Margin = new(9, 0, 0, 0);
            var back = row.Add(Clickable(heading, "Back to menu", () =>
            {
                if (InTree(row, menuSurface)) PreviousMenu();
            }, 31));
            back.HorizontalContentAlignment = H.Stretch;
            AutomationProperties.SetHelpText(back, title);
            menuButtons.Add(back);
        }
        else row.Add(label).Margin = new(9, 0, 4, 0);
        var close = row.Add(Tool("\uE711", "Close menu", () =>
        {
            if (InTree(row, menuSurface)) CloseMenu(true);
        }, 30, 12), 1);
        PressFeedback(close);
        return row;
    }
    void RenderMenu(SiftMenu.Entry? restore = null)
    {
        var (model, title, _) = levels.Peek();
        bool main = levels.Count == 1 && title == "Sift";
        menuButtons.Clear();
        menuPrefix = "";
        MenuFace[]? faces = main && model.Items.All(e => e.Text.Length == 0 || e.Enabled)
            ? model.Items.Select(e => new MenuFace(e.Text, e.Glyph, e.Child != null)).ToArray() : null;
        if (faces != null && mainMenuView is { } cached && faces.SequenceEqual(cached.Faces))
        {
            foreach (var entry in model.Items)
            {
                if (entry.Text.Length == 0) continue;
                var button = cached.Buttons[menuButtons.Count];
                button.Tag = entry;
                menuButtons.Add(button);
            }
            ShowMenuContent(cached.Scroll, title, restore);
            return;
        }
        var content = Stack(Quiet ? 0 : 1);
        content.Padding = new(7, main ? 7 : 4, 7, 7);
        var scroll = Scroller(content);
        var header = main ? null : MenuHeader(title);
        Button Make(SiftMenu.Entry entry, FrameworkElement body, string name, double height)
        {
            Button b = null!;
            b = Clickable(body, name, () =>
            {
                if (b.Tag is SiftMenu.Entry current) ActivateMenuEntry(current, b);
            }, height, false);
            b.Tag = entry;
            b.IsEnabled = entry.Enabled;
            if (entry.Enabled) menuButtons.Add(b);
            else b.Opacity = .6;
            b.Resources["ButtonBackgroundPointerOver"] = Wash;
            b.Resources["ButtonBackgroundPressed"] = Line;
            b.Resources["ButtonBorderBrushPointerOver"] = Clear;
            return b;
        }
        if (main && !Quiet)
        {
            var quick = GridOf([Star(), Star(), Star()]);
            quick.ColumnSpacing = 5;
            quick.Margin = new(3, 3, 3, 4);
            int col = 0;
            foreach (var entry in model.Items.Take(3))
            {
                var tile = Stack(4);
                tile.HorizontalAlignment = H.Center;
                tile.Children.Add(Icon(entry.Glyph!, 16, Ink));
                tile.Children.Add(Text(entry.Text.Split("    ")[0], 12, Ink, true));
                var action = Make(entry, tile, entry.Text, 55);
                action.Background = Tile;
                action.Padding = new(1);
                action.CornerRadius = new(9);
                PressFeedback(action);
                ToolTipService.SetToolTip(action, entry.Text);
                quick.Add(action, col++);
            }
            content.Children.Add(quick);
        }
        foreach (var entry in model.Items.Skip(main && !Quiet ? 3 : 0))
        {
            if (entry.Text == "")
            {
                content.Children.Add(new Border { Background = Line, Height = 1, Margin = new(8, 5, 8, 5) });
                continue;
            }
            var parts = entry.Text.Split("    ", 2);
            var body = GridOf([Px(Quiet ? 20 : 24), Star(), Auto]);
            var selected = entry.Glyph == "\uE73E";
            if (entry.Glyph != null) body.Add(Icon(entry.Glyph, Quiet ? 14 : 15, selected ? Accent : Muted));
            var label = body.Add(Text(parts[0], Quiet ? 13 : 13.5, selected ? Accent : entry.Enabled ? Ink : Muted, selected), 1);
            label.Margin = new(9, 0, 6, 0);
            var button = Make(entry, body, entry.Text, Quiet ? 30 : 35);
            if (selected) AutomationProperties.SetItemStatus(button, "Selected");
            if (entry.Child != null) body.Add(Icon("\uE76C", 11, Muted), 2);
            else if (parts.Length == 2)
            {
                var hint = parts[1];
                // Counts, chosen layouts and selected states aren't shortcuts.
                if (hint is "F11" or "Home" or "End" or "=" or "R" ||
                    hint.StartsWith("Ctrl+", StringComparison.Ordinal) || hint.StartsWith("Alt+", StringComparison.Ordinal))
                {
                    AutomationProperties.SetAcceleratorKey(button, hint);
                    body.Add(new Border
                    {
                        Child = Text(hint, 11, Muted, true), VerticalAlignment = V.Center,
                        BorderBrush = Line, BorderThickness = new(1),
                        CornerRadius = new(5), Padding = new(5, 1, 5, 1)
                    }, 2);
                }
                else body.Add(Text(hint, 11.5, Muted), 2);
            }
            button.HorizontalContentAlignment = H.Stretch;
            button.Padding = new(7, 0, 11, 0);
            label.IsTextTrimmedChanged += (_, _) => ToolTipService.SetToolTip(button,
                label.IsTextTrimmed ? AutomationProperties.GetName(button) : null);
            content.Children.Add(button);
        }
        if (faces != null)
            mainMenuView = new(scroll, faces, menuButtons.ToArray());
        ShowMenuContent(scroll, title, restore, header);
    }
    void ShowMenuContent(ScrollViewer scroll, string title, SiftMenu.Entry? restore, Grid? header = null)
    {
        int version = ++menuVersion;
        FrameworkElement surface = scroll;
        if (header != null)
        {
            // Back and Close stay within reach even at the end of a long menu.
            var frame = GridOf(null, [Auto, Star()]);
            frame.Add(header);
            frame.Add(scroll, 0, 1);
            surface = frame;
        }
        menuSurface.Child = surface;
        Name(menuSurface, title, false);
        menuSurface.Visible(true);
        PlaceMenu();
        if (menuSurface.Child != surface) return;
        if (restore == null && scroll.VerticalOffset > 0) scroll.ChangeView(null, 0, null, true);
        RevealMenu(scroll, restore != null);
        var selected = menuButtons.FirstOrDefault(b => b.Tag != null && ReferenceEquals(b.Tag, restore))
            ?? menuButtons.FirstOrDefault(b => b.Tag != null) ?? menuButtons.FirstOrDefault();
        if (selected == null) return;
        void FocusCommand()
        {
            if (menuVersion == version && menuSurface.Child == surface && menuPrefix.Length == 0)
                selected.Focus(restore == null ? FocusState.Programmatic : FocusState.Keyboard);
        }
        if (selected.IsLoaded) FocusCommand();
        else DispatcherQueue.TryEnqueue(() => FocusCommand());
    }
}
