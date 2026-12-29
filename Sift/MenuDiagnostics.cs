using Microsoft.UI.Xaml.Automation.Peers;
using Windows.Foundation;

namespace Sift;

internal sealed partial class BrowserWindow
{
    static IEnumerable<Button> Buttons(DependencyObject parent)
    {
        if (parent is Button b) { yield return b; yield break; }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            foreach (var child in Buttons(VisualTreeHelper.GetChild(parent, i))) yield return child;
    }

    async Task MenuTests(Action<string, bool> check)
    {
        async Task Layout()
        {
            await Task.Delay(145);
            root.UpdateLayout();
        }
        Point Center(FrameworkElement e) => e.TransformToVisual(root).TransformPoint(new Point(e.ActualWidth * .5, e.ActualHeight * .5));
        // Verify the topmost XAML hit before invoking through the standard
        // automation peer. A passing command alone could hide a blocked target.
        bool ClickableAtCenter(Button? button)
        {
            if (button is not { IsLoaded: true, ActualWidth: > 0, ActualHeight: > 0, IsEnabled: true }) return false;
            var point = Center(button);
            var host = root.TransformToVisual(null).TransformPoint(point);
            var targets = VisualTreeHelper.FindElementsInHostCoordinates(host, root).ToArray();
            var hit = targets.FirstOrDefault();
            if (!InTree(hit, button))
                App.TraceCheck($"POINT {AutomationProperties.GetName(button)} at {host} :: " +
                    string.Join(" > ", targets.Select(e => $"{e.GetType().Name}:{(e == button ? "target" : e == sheet ? "sheet" : e == menuSurface ? "menu" : e == layout ? "layout" : e == root ? "root" : AutomationProperties.GetName(e))}")));
            if (InTree(hit, button)) return true;
            App.TraceCheck($"MISS {AutomationProperties.GetName(button)} at {point} over {hit?.GetType().Name}");
            return false;
        }
        async Task<bool> Click(Button? button)
        {
            if (!ClickableAtCenter(button) || FrameworkElementAutomationPeer.CreatePeerForElement(button!) is not ButtonAutomationPeer peer)
                return false;
            peer.Invoke();
            await Layout();
            return true;
        }
        Button? Item(string name) => menuButtons.FirstOrDefault(b => AutomationProperties.GetName(b).StartsWith(name, StringComparison.Ordinal));
        Button? ControlNamed(string name) => Buttons(sheet).FirstOrDefault(b => AutomationProperties.GetName(b).Trim().StartsWith(name, StringComparison.Ordinal));
        bool AcceptsInput(Button button)
        {
            if (!customBar) return true;
            var pt = Center(button);
            double scale = root.XamlRoot.RasterizationScale;
            return clickableRegions.Any(r => pt.X * scale >= r.X && pt.X * scale < r.X + r.Width &&
                pt.Y * scale >= r.Y && pt.Y * scale < r.Y + r.Height);
        }
        await Layout();
        var before = Current;
        var initialTheme = state.Theme;
        var quietField = pages[Current.Id].Input!;
        check("Quiet address field receives clicks", InTree(VisualTreeHelper.FindElementsInHostCoordinates(
            root.TransformToVisual(null).TransformPoint(Center(quietField)), root).FirstOrDefault(), quietField));
        check("Quiet title bar reaches menu and extension buttons", Quiet && ClickableAtCenter(more) &&
            ClickableAtCenter(addonButton) && AcceptsInput(more) && AcceptsInput(addonButton));
        check("Quiet menu exposes all three color choices", await Click(more) && await Click(Item("Appearance")) &&
            Item("Dark") != null && Item("Light") != null && Item("System") != null);
        CloseMenu();
        var keyHint = Buttons(pages[Current.Id].Body).FirstOrDefault(b =>
            AutomationProperties.GetName(b).StartsWith("Search tabs and tools"));
        check("The Ctrl+K key opens tab search from the quiet field", await Click(keyHint) && overlay == "Tabs");
        Dismiss(false);
        quietField.Text = "privacy settings";
        await Layout();
        var matching = Buttons(pages[Current.Id].Body).FirstOrDefault(b =>
            AutomationProperties.GetName(b).StartsWith("Privacy settings", StringComparison.Ordinal));
        check("Address commands can open a Settings category without navigating", await Click(matching) &&
            overlay == "Settings" && Current == before && Current.IsBlank);
        Dismiss();
        quietField.Text = "open nomusic";
        await Layout();
        var music = Buttons(pages[Current.Id].Body).FirstOrDefault(b =>
            AutomationProperties.GetName(b).StartsWith("NoMusic", StringComparison.Ordinal));
        check("Address command opens NoMusic without sending a search", await Click(music) &&
            overlay == "NoMusic" && Current == before && Current.IsBlank);
        Dismiss();
        quietField.Text = "preserve this draft";
        SetQuiet(false);
        await Layout();
        check("Switching toolbar preserves an unfinished search", pages[Current.Id].Input?.Text == "preserve this draft");
        var input = pages[Current.Id].Input!;
        input.Text = "";
        await Layout();
        var searchIcon = Buttons(pages[Current.Id].Body).FirstOrDefault(b => AutomationProperties.GetName(b).Contains("Search and display options"));
        check("New tab search field receives pointer input", InTree(VisualTreeHelper.FindElementsInHostCoordinates(
            root.TransformToVisual(null).TransformPoint(Center(input)), root).FirstOrDefault(), input));
        check("Search options and engine choices respond", await Click(searchIcon) && MenuOpen &&
            await Click(Item(state.Engine)) && !MenuOpen);
        Button? StartControl(string name) => Buttons(pages[Current.Id].Body).FirstOrDefault(b =>
            AutomationProperties.GetName(b).StartsWith(name, StringComparison.Ordinal));
        check("Start page shortcut opens tab search", await Click(StartControl("Search tabs and tools")) &&
            overlay == "Tabs");
        var density = state.CompactControls;
        if (sheet.Child is Grid picker)
        {
            var search = picker.Children.OfType<Grid>().First().Children.OfType<TextBox>().First();
            search.Text = "compact controls";
            await Layout();
            check("Ctrl+K can change toolbar density without changing tabs",
                await Click(ControlNamed(density ? "Turn off compact controls" : "Use compact controls")) &&
                state.CompactControls != density && Current == before);
            SetCompactControls(density);
        }
        Dismiss(false);
        // Choosing a provider rebuilds the start page, including its text box.
        input = pages[Current.Id].Input!;
        input.Text = "sample";
        await Layout();
        check("Typing replaces the shortcut with Go", StartControl("Search tabs and tools")?.Visibility == Visibility.Collapsed &&
            ClickableAtCenter(StartControl("Open  Enter")));
        input.Text = "";
        await Layout();
        check("Clearing search brings back the shortcut", ClickableAtCenter(StartControl("Search tabs and tools")));
        bool? originalRibbons = state.ShowRibbons;
        bool customColor = state.CustomStartColor;
        string oldStart = state.StartColor;
        check("Customize start page opens from the pencil", await Click(StartControl("Customize start page")) &&
            overlay == "Start page" && await Click(ControlNamed("Sage background")) && state.StartColor == "Sage");
        var options = sheet.Child;
        check("Start colors update in place and keep the same options open", await Click(ControlNamed("Sand background")) &&
            ReferenceEquals(sheet.Child, options) && await Click(ControlNamed("Sage background")) && ReferenceEquals(sheet.Child, options));
        check("Backdrop switches to a plain gradient and saves the choice", await Click(ControlNamed("Backdrop")) &&
            await Click(Item("Gradient")) && !RibbonEnabled && state.ShowRibbons == false);
        check("Backdrop re-enables the ribbon design", await Click(ControlNamed("Backdrop")) &&
            await Click(Item("Ribbons")) && state.ShowRibbons == true);
        check("Create a start page shortcut", await Click(ControlNamed("Add shortcut")) && overlay == "Edit link");
        var fields = sheet.Child is ScrollViewer { Content: StackPanel form } ? form.Children.OfType<TextBox>().ToList() : [];
        if (fields.Count == 2)
        {
            fields[0].Text = "Reference";
            fields[1].Text = "https://example.invalid/";
        }
        check("Shortcut and color survive a profile reload", await Click(ControlNamed("Save")) &&
            overlay == "Start page" && store.Load() is { StartColor: "Sage", Shortcuts.Count: 1 });
        await Capture("start-options");
        Dismiss();
        await Layout();
        check("Regular start page shows saved shortcut", ClickableAtCenter(StartControl("Reference")));
        await Capture("start-links");
        NewTab("", true);
        await Layout();
        check("Private start page has no profile shortcuts", StartControl("Reference") == null);
        CloseTab(Current);
        ShowStartOptions();
        await Layout();
        check("Search-only layout", await Click(ControlNamed("Layout")) && await Click(Item("Search only")) &&
            state.SimpleStart && StartControl("Reference") == null);
        check("Restoring essentials and deleting a shortcut updates profile", await Click(ControlNamed("Layout")) &&
            await Click(Item("Essentials")) && await Click(ControlNamed("Remove Reference")) &&
            !state.SimpleStart && store.Load().Shortcuts.Count == 0);
        Dismiss();
        state.ShowRibbons = originalRibbons;
        state.CustomStartColor = customColor;
        state.StartColor = oldStart;
        UpdateStartColor();
        await Layout();
        check("Toolbar lets pointer input reach More, profile, appearance and downloads", new[] { more, profileButton, appearanceToggle, downloadButton, addonButton }
            .All(b => ClickableAtCenter(b) && AcceptsInput(b)));
        MainMenu();
        root.UpdateLayout();
        await Task.Delay(32);
        check("Menu actions accept input during the entrance transition", MenuOpen &&
            ClickableAtCenter(Item("New tab")) && ClickableAtCenter(Item("Extensions")) && ClickableAtCenter(more));
        CloseMenu();
        root.UpdateLayout();
        check("Interrupting a menu transition releases the surface immediately", !MenuOpen &&
            menuSurface.Visibility == Visibility.Collapsed && ClickableAtCenter(addonButton));
        check("Toolbar opens Extensions and returns from HaramBlur", await Click(addonButton) && overlay == "Add-ons" &&
            await Click(ControlNamed("HaramBlur")) && overlay == "HaramBlur" && await Click(ControlNamed("Extensions")) && overlay == "Add-ons");
        Dismiss();
        await Layout();
        SetQuiet(true);
        await Layout();
        check("Menu opens inside the browser window", await Click(more) && MenuOpen && levels.Count == 1);
        await Capture("menu");
        check("Every visible main menu action has an unobstructed center",
            menuButtons.Count >= 12 && menuButtons.Where(b => Center(b).Y <= root.ActualHeight - 12).All(ClickableAtCenter));
        bool Focused(string name) => Item(name) is { FocusState: FocusState.Keyboard };
        check("Menu hints expose the keyboard shortcut to assistive technology",
            Item("Downloads") is { } downloadsItem && AutomationProperties.GetAcceleratorKey(downloadsItem) == "Ctrl+J");
        check("Typing in the menu focuses a command and repeated initials cycle without opening it",
            FocusMenuMatch('p', 0) && Focused("Private tab") && FocusMenuMatch('P', 100) && Focused("Profiles") &&
            FocusMenuMatch('p', 200) && Focused("Private tab") && FocusMenuMatch('r', 300) &&
            FocusMenuMatch('o', 400) && Focused("Profiles") && Current == before && MenuOpen);
        check("A pause starts a new menu search and leaves Space to the focused button",
            FocusMenuMatch('s', 1400) && menuPrefix == "s" && !FocusMenuMatch(' ', 1450) && MenuOpen);
        check("Extensions opens on click, without hover", await Click(Item("Extensions")) && levels.Count == 2 && Item("HaramBlur") != null);
        check("A submenu starts with an empty type-ahead buffer", menuPrefix.Length == 0 &&
            FocusMenuMatch('n', 1500) && Focused("NoMusic") && overlay == null);
        await Capture("menu-extensions");
        check("Back keeps the main menu open", await Click(Item("Back to menu")) && levels.Count == 1 && Item("Appearance") != null);
        check("Back restores the exact parent command and resets type-ahead", Focused("Extensions") && menuPrefix.Length == 0);
        var oldButton = Item("Settings");
        var oldAction = oldButton?.Tag as SiftMenu.Entry;
        CloseMenu();
        MainMenu();
        await Layout();
        if (oldAction != null && oldButton != null) ActivateMenuEntry(oldAction, oldButton);
        check("Reopening a cached menu rejects the previous action", oldAction != null && oldButton != null &&
            Item("Settings") == oldButton && !ReferenceEquals(oldButton.Tag, oldAction) && MenuOpen && overlay == null);
        check("Menu switches to Windows colors", await Click(Item("Appearance")) && await Click(Item("System")) &&
            state.Theme == "System" && !MenuOpen);
        ChooseAppearance(initialTheme);
        await Layout();
        check("Open Settings from the menu", await Click(more) && await Click(Item("Settings")) && overlay == "Settings" && !MenuOpen);
        check("Settings leaves menu, tab close and extensions accessible", shade.Visibility == Visibility.Collapsed &&
            ClickableAtCenter(more) && ClickableAtCenter(cells.First(c => c.Selected).Close) && ClickableAtCenter(addonButton) &&
            ClickableAtCenter(ControlNamed("Default browser")));
        check("Toolbar setting toggles in place without closing Settings", await Click(ControlNamed("Show full toolbar")) &&
            !Quiet && overlay == "Settings" && ClickableAtCenter(appearanceToggle) && await Click(ControlNamed("Show full toolbar")) &&
            Quiet && overlay == "Settings" && appearanceToggle.Visibility == Visibility.Collapsed);
        check("Choose a category and open its layout menu", await Click(ControlNamed("Tabs settings")) &&
            await Click(ControlNamed("Tab position")) && MenuOpen && Item("Compact") != null);
        await Capture("menu-picker");
        check("Choosing a layout leaves Settings interactive", await Click(Item("Compact")) && !MenuOpen &&
            overlay == "Settings" && Folded && ClickableAtCenter(ControlNamed("Tab position")));
        check("Return to full tabs from the same control", await Click(ControlNamed("Tab position")) && await Click(Item("Left")) && !Folded);
        check("More opens directly over an existing panel", await Click(more) && overlay == null && MenuOpen);
        check("Menu opens downloads in one action", await Click(Item("Downloads")) && overlay == "Downloads" && !MenuOpen && Current == before);
        Dismiss();
        if (Folded || state.TopTabs) ChooseLayout(LeftLayout);
        await Layout();
        TabMenu(cells.First().Hit!, Current);
        await Layout();
        check("Tab context menu opens and duplicates", await Click(Item("Duplicate")) && Current != before && !MenuOpen);
        if (Current != before) CloseTab(Current);
        double previousWidth = root.Width, previousHeight = root.Height;
        root.Width = 480;
        root.Height = 390;
        await Layout();
        bool opened = await Click(more);
        var topLeft = menuSurface.TransformToVisual(root).TransformPoint(default);
        check("Compact window keeps the menu in bounds and scrollable", opened && topLeft.X >= 0 && topLeft.Y >= head.ActualHeight &&
            topLeft.X + menuSurface.ActualWidth <= root.ActualWidth && topLeft.Y + menuSurface.ActualHeight <= root.ActualHeight &&
            menuSurface.Child is ScrollViewer { ScrollableHeight: > 0 } && ClickableAtCenter(Item("New tab")) && AcceptsInput(more));
        await Capture("menu-small");
        CloseMenu();
        var fixture = new SiftMenu();
        bool ran = false;
        fixture.Group("Items", "\uE8F1", group =>
        {
            group.Option("Alpha    3", () => ran = true, "\uE73E");
            group.Option("Zoom disabled", () => ran = true, enabled: false);
            for (int i = 1; i <= 16; i++) group.Option("Item " + i, () => ran = true);
            group.Option("Zoom", () => ran = true);
        });
        OpenMenu(fixture, more, "Menu test");
        await Layout();
        bool childOpened = await Click(Item("Items"));
        check("A check mark identifies the selection and a numeric count isn't a shortcut",
            childOpened && Item("Alpha") is { } alpha && AutomationProperties.GetItemStatus(alpha) == "Selected" &&
            string.IsNullOrEmpty(AutomationProperties.GetAcceleratorKey(alpha)));
        check("Typing in a long menu skips disabled commands without invoking anything",
            FocusMenuMatch('Z', 2000) && Focused("Zoom") && !ran);
        var list = (menuSurface.Child as Grid)?.Children.OfType<ScrollViewer>().SingleOrDefault();
        if (list != null) list.ChangeView(null, list.ScrollableHeight, null, true);
        await Layout();
        check("Back and Close stay clickable at the bottom of a long submenu",
            list is { VerticalOffset: > 0 } && ClickableAtCenter(Item("Zoom")) &&
            ClickableAtCenter(Buttons(menuSurface).FirstOrDefault(b => AutomationProperties.GetName(b) == "Close menu")) &&
            await Click(Item("Back to menu")) && levels.Count == 1 && !ran);
        CloseMenu();
        root.Width = previousWidth;
        root.Height = previousHeight;
        ChooseAppearance(initialTheme);
        await Layout();
    }
}
