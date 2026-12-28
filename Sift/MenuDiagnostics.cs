using Microsoft.UI.Xaml.Automation.Peers;
using Windows.Foundation;

namespace Sift;

internal sealed partial class BrowserWindow
{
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
        IEnumerable<Button> Buttons(DependencyObject parent)
        {
            if (parent is Button b) { yield return b; yield break; }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                foreach (var child in Buttons(VisualTreeHelper.GetChild(parent, i))) yield return child;
        }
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
        var input = pages[Current.Id].Input!;
        var searchIcon = Buttons(pages[Current.Id].Body).FirstOrDefault(b => AutomationProperties.GetName(b).Contains("Search and display options"));
        check("New tab search field receives pointer input", InTree(VisualTreeHelper.FindElementsInHostCoordinates(
            root.TransformToVisual(null).TransformPoint(Center(input)), root).FirstOrDefault(), input));
        check("Search options and engine choices respond", await Click(searchIcon) && MenuOpen &&
            await Click(Item(state.Engine)) && !MenuOpen);
        check("Toolbar lets pointer input reach More, profile, appearance and downloads", new[] { more, profileButton, appearanceToggle, downloadButton }
            .All(b => ClickableAtCenter(b) && AcceptsInput(b)));
        check("Menu opens inside the browser window", await Click(more) && MenuOpen && levels.Count == 1);
        await Capture("menu");
        check("Every visible main menu action has an unobstructed center",
            menuButtons.Count >= 12 && menuButtons.Where(b => Center(b).Y <= root.ActualHeight - 12).All(ClickableAtCenter));
        check("Extensions opens on click, without hover", await Click(Item("Extensions")) && levels.Count == 2 && Item("HaramBlur") != null);
        await Capture("menu-extensions");
        check("Back keeps the main menu open", await Click(Item("Back to menu")) && levels.Count == 1 && Item("Appearance") != null);
        check("Menu switches to Windows colors", await Click(Item("Appearance")) && await Click(Item("System")) &&
            state.Theme == "System" && !MenuOpen);
        ChooseAppearance(initialTheme);
        await Layout();
        check("Open Settings from the menu", await Click(more) && await Click(Item("Settings")) && overlay == "Settings" && !MenuOpen);
        check("Settings leaves toolbar, tab close and theme accessible", shade.Visibility == Visibility.Collapsed &&
            ClickableAtCenter(more) && ClickableAtCenter(cells.First().Close) && ClickableAtCenter(appearanceToggle) &&
            ClickableAtCenter(ControlNamed("Default browser")));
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
        root.Width = previousWidth;
        root.Height = previousHeight;
        ChooseAppearance(initialTheme);
        await Layout();
    }
}
