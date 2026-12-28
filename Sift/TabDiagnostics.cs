using Microsoft.UI.Xaml.Automation.Peers;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // Runs only in --self-test with a disposable profile.
    async Task TabTests(Action<string, bool> check)
    {
        const VirtualKeyModifiers ctrl = VirtualKeyModifiers.Control, shift = VirtualKeyModifiers.Shift;
        async Task PumpUntil(Func<bool> complete)
        {
            for (int i = 0; i < 40 && !complete(); i++) await Task.Delay(25);
        }
        async Task InvokeClose(BrowserTab tab, string label)
        {
            var cell = cells.Single(c => c.Tab == tab);
            if (FrameworkElementAutomationPeer.CreatePeerForElement(cell.Close!) is ButtonAutomationPeer peer)
                peer.Invoke();
            await PumpUntil(() => !Here.Tabs.Contains(tab));
            check(label, !Here.Tabs.Contains(tab) && !pages.ContainsKey(tab.Id));
            if (Here.Tabs.Contains(tab)) CloseTab(tab);
        }
        bool VisibleButtons() => cells.Count == Here.Tabs.Count && cells.All(c =>
            c.Hit is { IsLoaded: true, ActualWidth: >= 22 } &&
            c.Close is { IsLoaded: true, ActualWidth: >= 24, ActualHeight: >= 24,
                Visibility: Visibility.Visible, Opacity: 1, IsHitTestVisible: true } &&
            c.Hit.ActualWidth + c.Close.ActualWidth <= c.Host.ActualWidth + 1 &&
            AutomationProperties.GetName(c.Close).StartsWith("Close "));

        async Task CheckSidebarActions(string action, string panel)
        {
            string mode = Folded ? "Compact" : "Wide";
            var buttons = (bottomTools.Child as Grid)?.Children.OfType<Button>().ToArray() ?? [];
            Button? Named(string name) => buttons.FirstOrDefault(b => AutomationProperties.GetName(b).StartsWith(name));
            var settings = Named("Settings");
            check(mode + " sidebar keeps four distinct accessible actions", buttons.Length == 4 &&
                buttons.All(b => b is { IsLoaded: true, ActualWidth: >= 24, ActualHeight: >= 28, IsHitTestVisible: true }) &&
                settings != null && Named("Spaces") != null && Named("Tab layout") != null && Named("Search tabs") != null &&
                (Folded ? buttons.All(b => b.Content is FontIcon) :
                    settings.Content is Grid label && label.Children.OfType<TextBlock>().Any(t => t.Text == "Settings")));
            if (Named(action) is Button target &&
                FrameworkElementAutomationPeer.CreatePeerForElement(target) is ButtonAutomationPeer peer)
                peer.Invoke();
            await PumpUntil(() => overlay == panel);
            check(mode + " sidebar opens " + panel, overlay == panel && sheet.Child != null);
            Dismiss(false);
        }

        var first = Current;
        var firstPage = pages[first.Id];
        var density = state.CompactControls;
        SetCompactControls(false);
        root.UpdateLayout();
        var tall = cells[0].Host.ActualHeight;
        SetCompactControls(true);
        root.UpdateLayout();
        check("Compact controls reduce row and toolbar height without changing the page", head.Height == 40 &&
            cells[0].Host.ActualHeight < tall && cells[0].Close!.Height >= 28 && pages[first.Id] == firstPage);
        SetCompactControls(density);
        await Task.Delay(80);
        var original = cells.Single(c => c.Tab == first).Hit;
        var originalTools = bottomTools.Child;
        QueueShortcut(Key.T, ctrl);
        await PumpUntil(() => Current != first);
        var middle = Current;
        check("New tab command opens a fresh tab", middle != first && middle.IsBlank);
        if (middle == first) return;
        var close = cells.Single(c => c.Tab == middle).Close;
        middle.Title = "Reading";
        RenderTabs();
        check("Loading a new title preserves the close button", cells.Single(c => c.Tab == middle).Close == close);
        NewTab("", true);
        var secret = Current;
        await Capture("tab-close");
        check("Every vertical tab has a separate, visible close target", VisibleButtons());
        var draft = pages[middle.Id].Input!;
        draft.Text = "unsent";
        for (int i = 0; i < 18; i++)
            Select(i % 3 == 0 ? middle : i % 3 == 1 ? first : secret);
        root.UpdateLayout();
        check("Rapid switches preserve drafts and keep just the final frame visible",
            Current == secret && onStage.Count == 1 && onStage[0].Tab == secret &&
            pages.Values.All(p => (p.Frame.Visibility == Visibility.Visible) == (p.Tab == secret)) &&
            pages[middle.Id].Input == draft && draft.Text == "unsent");
        check("Only the selected tab has an accent and it cannot intercept clicks",
            cells.All(c => c.Selected == (c.Tab == Current) && !c.Marker.IsHitTestVisible &&
                c.Marker.Opacity == (c.Selected ? 1 : 0)) && cells.First().Hit == original && VisibleButtons());
        state.ReduceMotion = true;
        Select(first);
        Select(secret);
        check("Reduce animations disables tab background transitions",
            cells.Where(c => c.Tab == first || c.Tab == secret).All(c => c.Host.BackgroundTransition == null));
        state.ReduceMotion = false;
        Select(first);
        ShowAddress(true);
        await Task.Delay(190);
        if (sheet.Child is Grid search && search.Children.OfType<Grid>().First().Children.OfType<TextBox>().First() is { } query &&
            search.Children.OfType<ScrollViewer>().First().Content is StackPanel results)
        {
            var row = results.Children[0] as Button;
            query.Text = "unique missing item 42";
            await PumpUntil(() => results.Children.Count == 1 && results.Children[0] is TextBlock);
            bool empty = results.Children.Count == 1 && results.Children[0] is TextBlock;
            query.Text = "Readin";
            await PumpUntil(() => results.Children.Count == 1 && results.Children[0] == row);
            if (row != null && FrameworkElementAutomationPeer.CreatePeerForElement(row) is ButtonAutomationPeer peer)
                peer.Invoke();
            await PumpUntil(() => Current == middle);
            check("Tab search reuses rows and opens the newly matched tab", empty && Current == middle && overlay == null);
        }
        else check("Tab search field and results", false);
        Select(secret);
        await CheckSidebarActions("Search tabs", "Tabs");
        await InvokeClose(middle, "Inactive tab closes from its own button");
        check("Closing a background tab keeps selection and sibling controls", Current == secret && cells[0].Hit == original);
        check("Tab changes reuse sidebar tools", originalTools != null && originalTools == bottomTools.Child);

        var pinned = Here.Add();
        Here.Pin(pinned);
        state.Folded = true;
        Rebuild();
        await Capture("tab-folded");
        check("Pinned and compact tabs retain visible close buttons", VisibleButtons());
        await CheckSidebarActions("Settings", "Settings");
        await InvokeClose(pinned, "Pinned tab closes from the compact sidebar");
        state.Folded = false;
        state.TopTabs = true;
        Select(secret);
        await Capture("tab-strip");
        check("Every horizontal tab has a visible close button", VisibleButtons());
        await InvokeClose(secret, "Active private tab closes from the strip");
        check("Private close preserves the regular tab without an undo entry", Current == first && closed.Count == 0);
        state.TopTabs = false;
        Rebuild();

        NewTab();
        QueueShortcut(Key.W, ctrl);
        await PumpUntil(() => Current == first);
        check("Ctrl+W command closes only the active tab", Here.Tabs.Count == 1 && Current == first);
        var anchor = Here.Add();
        var next = Here.Add();
        var otherMode = Here.Add("", true);
        var busy = Here.Add();
        Here.Pin(first);
        Select(busy);
        Select(next);
        pages[busy.Id].Downloads = 1;
        CloseRelatedTabs(anchor, true);
        check("Close below keeps pinned, private and downloading tabs", Current == anchor &&
            !Here.Tabs.Contains(next) && Here.Tabs.SequenceEqual(new[] { first, anchor, otherMode, busy }));
        pages[busy.Id].Downloads = 0;
        CloseRelatedTabs(anchor, false);
        check("Close others preserves pinned and private tabs", Here.Tabs.SequenceEqual(new[] { first, anchor, otherMode }));
        CloseTab(otherMode);
        Here.Pin(first);
        Select(anchor);
        QueueShortcut(Key.F4, ctrl);
        await PumpUntil(() => !Here.Tabs.Contains(anchor));
        check("Ctrl+F4 closes a tab", Here.Tabs.Count == 1 && Current == first);

        // A closed page is kept in memory. Clear the synthetic address before
        // testing reinsertion so this UI test never contacts a remote site.
        first.Url = "https://example.com/";
        CloseTab(first);
        check("Last page leaves a usable start tab", Current != first && Current.IsBlank && closed.Count == 1);
        var replacement = Current;
        first.Url = "";
        QueueShortcut(Key.T, ctrl | shift);
        await PumpUntil(() => Current == first);
        check("Ctrl+Shift+T restores the previous tab position", Current == first && Here.Tabs[0] == first && closed.Count == 0);
        CloseTab(replacement);
    }
}
