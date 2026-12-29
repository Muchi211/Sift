using Microsoft.UI.Xaml.Automation.Peers;
using Windows.Foundation;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // These checks run in --self-test only. No input is sent to other windows.
    async Task LayoutTests(Action<string, bool> check)
    {
        var initial = CurrentDraft();
        var first = Current;
        var shortcutsBefore = state.Shortcuts;
        var closedBefore = closed.ToArray();
        async Task Tick()
        {
            await Task.Delay(125);
            root.UpdateLayout();
        }
        Button? Find(string label) => Buttons(sheet).FirstOrDefault(b => AutomationProperties.GetName(b) == label);
        async Task<bool> Press(Button? b)
        {
            if (b is not { IsLoaded: true, IsEnabled: true, ActualWidth: > 0, ActualHeight: > 0, Visibility: Visibility.Visible }
                || FrameworkElementAutomationPeer.CreatePeerForElement(b) is not ButtonAutomationPeer peer)
                return false;
            peer.Invoke();
            await Tick();
            return true;
        }
        async Task<bool> Pick(string label) => await Press(Find(label));
        bool Hit(Button? b)
        {
            if (b is not { IsLoaded: true, ActualWidth: > 0 }) return false;
            var center = b.TransformToVisual(null).TransformPoint(new(b.ActualWidth / 2, b.ActualHeight / 2));
            return InTree(VisualTreeHelper.FindElementsInHostCoordinates(center, root).FirstOrDefault(), b);
        }
        try
        {
            Dismiss(false);
            CustomizeLayout();
            await Tick();
            check("Layout editor opens with draggable shortcuts and a protected menu",
                ModalSheet && Hit(Find("Add New tab")) && Find("Add New tab")?.Tag is LayoutGesture && Find("Arrange Address")?.Tag is LayoutGesture);
            await Capture("layout");
            check("Extension buttons available for quick access", Find("Add NoMusic")?.Tag is LayoutGesture &&
                Find("Add HaramBlur")?.Tag is LayoutGesture);
            if (Environment.GetEnvironmentVariable("SIFT_TEST_LAYOUT_DRAG") == "1" &&
                Find("Add New tab") is Button source && Find("Arrange Address") is Button destination)
            {
                string PointFor(Button b, double fraction)
                {
                    var pos = b.TransformToVisual(root).TransformPoint(new Point(b.ActualWidth * fraction, b.ActualHeight * .5));
                    double scale = root.XamlRoot.RasterizationScale;
                    return $"{(int)(pos.X * scale)} {(int)(pos.Y * scale)}";
                }
                App.TraceCheck("LAYOUT_DRAG " + PointFor(source, .5) + " " + PointFor(destination, .3));
                for (int n = 0; n < 125 && Find("Arrange New tab") == null; n++) await Task.Delay(100);
                await Tick();
                check("Windows pointer drop adds New tab before Address", Find("Arrange New tab") != null &&
                    await Pick("Save layout") && state.Layout.Toolbar is { } order &&
                    order.IndexOf("new") >= 0 && order.IndexOf("new") == order.IndexOf("address") - 1 &&
                    store.Load().Layout.Toolbar?.SequenceEqual(order) == true);
                Dismiss(false);
                CommitLayout(initial);
                CustomizeLayout();
                await Tick();
            }
            if (Find("Add New tab") is Button fromButton && fromButton.Tag is LayoutGesture mouse &&
                Find("Arrange Address") is Button address)
            {
                // Button can report Click first with no intervening move event.
                mouse.PrimeClick!(address.TransformToVisual(root).TransformPoint(
                    new Point(address.ActualWidth * .3, address.ActualHeight * .5)));
                check("A click before pointer release honors the drop location", await Press(fromButton) &&
                    await Pick("Save layout") && store.Load().Layout.Toolbar is { } saved &&
                    saved.IndexOf("new") >= 0 && saved.IndexOf("new") + 1 == saved.IndexOf("address"));
                Dismiss(false);
                CommitLayout(initial);
                CustomizeLayout();
                await Tick();
            }
            else check("New tab and address are both available", false);
            async Task<bool> Drop(string from, string to, double fraction = .5, bool cancel = false)
            {
                if (Find(from)?.Tag is not LayoutGesture gesture || Find(to) is not Button target) return false;
                var pos = target.TransformToVisual(root).TransformPoint(new Point(target.ActualWidth * fraction, target.ActualHeight / 2));
                gesture.Track(pos, false);
                if (cancel) gesture.Cancel();
                else gesture.Track(pos, true);
                await Tick();
                return true;
            }
            check("Canceled drag leaves the same draft", await Drop("Add New tab", "Arrange Address", .3, true) &&
                Find("Save layout")?.IsEnabled == false);
            check("Out of bounds drop leaves the same draft", await Drop("Add New tab", "Save layout") &&
                Find("Save layout")?.IsEnabled == false);
            check("Drop inserts before the address and can be moved to the other side",
                await Drop("Add New tab", "Arrange Address", .3) && Find("Arrange New tab") is Button placed &&
                Grid.GetColumn(placed) + 1 == Grid.GetColumn(Find("Arrange Address")!) &&
                await Drop("Arrange New tab", "Arrange Address", .75) && Find("Arrange New tab") is Button after &&
                Grid.GetColumn(after) == Grid.GetColumn(Find("Arrange Address")!) + 1);
            check("Drag out removes a toolbar item", await Drop("Arrange New tab", "Remove from row") &&
                Find("Arrange New tab") == null);
            Dismiss(false);
            CustomizeLayout("Tabs");
            await Tick();
            check("Dragging the plus between tab positions persists", await Drop("New tab button · After tabs",
                "New tab button · Before tabs") && await Pick("Save layout") && store.Load().Layout.NewTab == "Before");
            Dismiss(false);
            CommitLayout(initial);
            CustomizeLayout();
            await Tick();
            check("Toolbar selection enables removal and move commands", await Pick("Add New tab") &&
                Find("Arrange New tab") != null && Find("Remove from row")?.IsEnabled == true &&
                await Pick("Move left") && await Pick("Remove from row") && Find("Arrange New tab") == null);
            check("Undo and redo affect draft only", await Pick("Undo layout change  Ctrl+Z") &&
                Find("Arrange New tab") != null && await Pick("Redo layout change  Ctrl+Y") &&
                Find("Arrange New tab") == null && state.Layout.Toolbar == null);
            check("Address can move but cannot be removed", await Pick("Arrange Address") &&
                Find("Remove from row")?.IsEnabled == false && await Pick("Move right"));
            check("Cancel keeps original layout", await Pick("Cancel") && overlay == null && initial == CurrentDraft());
            CustomizeLayout();
            await Tick();
            await Pick("Toolbar style · Workspace");
            double width = sheet.Width;
            sheet.Width = Math.Min(398, width);
            await Tick();
            check("Small windows keep toolbar targets and Save reachable", Find("Arrange New tab") is { ActualWidth: >= 24 } &&
                Hit(Find("Save layout")) && Hit(Find("Tabs & sidebar")));
            sheet.Width = width;
            Dismiss();
            var input = pages[first.Id].Input!;
            input.Text = "local draft";
            input.Select(2, 4);
            CustomizeLayout();
            await Tick();
            bool set = await Pick("Toolbar style · Minimal") && await Pick("Add Downloads") && await Pick("Move left");
            check("Add a button and move it in a toolbar preset", set && await Pick("Tabs & sidebar"));
            bool right = await Pick("Tab position · Right") && await Pick("New tab button · Pin to bottom");
            check("New tab can be docked and the sidebar can move right", right && await Pick("Arrange Settings") &&
                await Pick("Remove from row") && await Pick("Add Downloads"));
            check("A full row can replace the selected button", await Pick("Add NoMusic") &&
                Find("Arrange NoMusic") != null && Find("Arrange Downloads") == null &&
                await Pick("Undo layout change  Ctrl+Z") && Find("Arrange Downloads") != null);
            await Capture("layout-tabs");
            check("Move search and change start page actions", await Pick("New tab page") &&
                await Pick("Search position · Upper") && await Pick("Show below · Icons only") &&
                await Pick("Add Private tab"));
            await Capture("layout-start");
            check("Save applies all three areas", await Pick("Save layout") && overlay == null &&
                state.Layout.Toolbar is ["sidebar", "back", "address", "downloads", "new"] &&
                state.Layout.StartIcons && state.Layout.StartPosition == "Upper" && state.Layout.Footer?.Last() == "downloads");
            var newButton = ToolbarExtra("new");
            check("Right sidebar mirrors its grip without covering the page", Grid.GetColumn(side) == 1 &&
                Grid.GetColumn(grip) == 0 && Grid.GetColumn(stage) == 0 && side.ActualWidth > 0 &&
                stage.TransformToVisual(root).TransformPoint(default).X < 8 && bottomTools.Child is StackPanel);
            check("Profile restores layout choices from disk", store.Load().Layout is
                { Toolbar: [.., "new"], Start: [.., "private"], SideRight: true, NewTab: "Fixed", StartIcons: true });
            check("Rearranging preserves unfinished address input", pages[first.Id].Input?.Text == "local draft");
            pages[first.Id].Input!.Text = "";
            await Tick();
            check("The menu and New tab receive clicks after customization", Hit(more) && Hit(newButton) &&
                addonButton.Visibility == Visibility.Collapsed && downloadButton.Visibility == Visibility.Visible);
            await Capture("layout-right");
            check("Toolbar New tab opens a blank tab", await Press(newButton) && Current != first && Current.IsBlank);
            if (Current != first) CloseTab(Current);
            Select(first);
            SetNewTabPosition("Before");
            NewTab("", false);
            await Tick();
            check("The leading add button survives a tab insertion", tabColumn.Children[0] is Button add &&
                AutomationProperties.GetName(add).StartsWith("New tab") && cells.Count == Here.Tabs.Count);
            if (Current != first) CloseTab(Current);
            Select(first);
            ChooseLayout(TopLayout);
            SetNewTabPosition("Fixed");
            await Tick();
            check("New tab can sit at the far end of the top strip", strip.Child is Grid line &&
                line.Children.OfType<Button>().Any(b => Grid.GetColumn(b) == 4 && AutomationProperties.GetName(b).StartsWith("New tab")));
            ChooseLayout(RightLayout);
            var a = new Link("First", "https://a.invalid/", default);
            var b = new Link("Second", "https://b.invalid/", default);
            state.Shortcuts = [a, b];
            check("Website shortcut movement persists", MoveStartShortcut(a, 1) &&
                store.Load().Shortcuts.FirstOrDefault() == b && !MoveStartShortcut(a, 2));
            NewTab("", true);
            await Tick();
            check("Private start pages keep personal shortcuts hidden", !MoveStartShortcut(b, 1) &&
                !Buttons(pages[Current.Id].Body).Any(c => AutomationProperties.GetName(c).StartsWith("History") ||
                AutomationProperties.GetName(c).StartsWith("Bookmarks") || AutomationProperties.GetName(c).Contains("a.invalid")));
            if (Current != first) CloseTab(Current);
            Select(first);
            CustomizeLayout("Tabs");
            await Tick();
            check("Reset is reversible and restores the automatic controls", await Pick("Restore layout defaults") &&
                await Pick("Undo layout change  Ctrl+Z") && await Pick("Redo layout change  Ctrl+Y") &&
                await Pick("Save layout") && state.Layout == new BrowserLayout() && ToolbarExtra("new") == null &&
                Grid.GetColumn(side) == 0 && addonButton.Visibility == Visibility.Visible);
        }
        finally
        {
            Dismiss(false);
            state.Shortcuts = shortcutsBefore;
            closed.Clear();
            closed.AddRange(closedBefore);
            if (Here.Tabs.Contains(first)) Select(first);
            CommitLayout(initial);
            if (pages[first.Id].Input != null) pages[first.Id].Input!.Text = "";
            RefreshBlanks();
            Save();
            await Tick();
        }
    }
}
