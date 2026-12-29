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
            if (Quiet && !cell.Selected)
            {
                cell.Hit!.Focus(FocusState.Keyboard);
                await PumpUntil(() => cell.Close!.Opacity == 1);
                check("Keyboard navigation reveals the inactive tab's close control",
                    cell.Close is { Opacity: 1, IsHitTestVisible: true });
            }
            if (FrameworkElementAutomationPeer.CreatePeerForElement(cell.Close!) is ButtonAutomationPeer peer)
                peer.Invoke();
            await PumpUntil(() => !Here.Tabs.Contains(tab));
            check(label, !Here.Tabs.Contains(tab) && !pages.ContainsKey(tab.Id));
            if (Here.Tabs.Contains(tab)) CloseTab(tab);
        }
        bool UsableButtons() => cells.Count == Here.Tabs.Count && cells.All(c =>
            c.Hit is { IsLoaded: true, ActualWidth: >= 22 } &&
            c.Close is { IsLoaded: true, ActualWidth: >= 24, ActualHeight: >= 24,
                Visibility: Visibility.Visible, IsTabStop: true } &&
            (Quiet && !c.Selected && !c.Hovered && c.Hit.FocusState == FocusState.Unfocused &&
                c.Sound is not { FocusState: not FocusState.Unfocused } &&
                c.Close.FocusState == FocusState.Unfocused ? c.Close is { Opacity: 0, IsHitTestVisible: false }
                    : c.Close is { Opacity: 1, IsHitTestVisible: true }) &&
            c.Hit.ActualWidth + (c.Sound is { Visibility: Visibility.Visible } audio ? audio.ActualWidth : 0) +
                (c.Close.IsHitTestVisible ? c.Close.ActualWidth : 0) <= c.Host.ActualWidth + 1 &&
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
                (Folded || Quiet ? buttons.All(b => b.Content is FontIcon) :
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
        check("Compact controls reduce row and toolbar height without changing the page", head.Height == (Quiet ? 34 : 40) &&
            cells[0].Host.ActualHeight < tall && cells[0].Close!.Height >= 24 && pages[first.Id] == firstPage);
        if (Quiet)
            check("Search row geometry and neutral selection wash",
                tall == 36 && cells[0].Host.ActualHeight == 28 && cells[0].Host.CornerRadius.TopLeft == 9 &&
                cells[0].Title?.FontSize == 12.5 && cells[0].Marker.Background == SelectedFill &&
                cells[0].Close!.Width == 30 && tabColumn.Spacing == 2);
        SetCompactControls(density);
        await Task.Delay(80);
        var original = cells.Single(c => c.Tab == first).Hit;
        var originalTools = bottomTools.Child;
        var originalSpace = spaceButton.Child;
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
        check("Vertical tabs keep separate select and close targets", UsableButtons());
        if (Quiet)
        {
            check("Space heading counts open tabs without changing its button",
                originalSpace is Button && originalSpace == spaceButton.Child && spaceTabCount?.Text == "3");
            check("Active tab's colour and rim are decorative",
                cells.Single(c => c.Selected).Marker is { BorderThickness.Left: 1,
                    IsHitTestVisible: false, Child: Border { IsHitTestVisible: false } });
            var other = cells.Single(c => c.Tab == middle);
            HoverTab(other, true);
            check("Hover reveals the close button without touching selection", UsableButtons() &&
                other.Close!.Opacity == 1 && !other.Selected && Current == secret);
            HoverTab(other, false);
        }
        // Simulate a playback event in a background page. This test neither
        // opens a site nor changes the Windows audio session.
        var reading = cells.Single(c => c.Tab == middle);
        var readingBody = reading.Hit!.Content;
        var middlePage = pages[middle.Id];
        middlePage.Playing = true;
        RenderTabs();
        await PumpUntil(() => reading.Sound is { IsLoaded: true, ActualWidth: >= 24 });
        root.UpdateLayout();
        var audio = reading.Sound;
        if (audio != null)
        {
            var center = audio.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(
                audio.ActualWidth * .5, audio.ActualHeight * .5));
            check("A playing tab has a distinct, clickable speaker beside the close control",
                UsableButtons() && audio.ActualHeight >= 24 && AutomationProperties.GetName(audio) == "Mute Reading" &&
                InTree(VisualTreeHelper.FindElementsInHostCoordinates(center, root).FirstOrDefault(), audio));
            if (FrameworkElementAutomationPeer.CreatePeerForElement(audio) is ButtonAutomationPeer speaker)
                speaker.Invoke();
            await PumpUntil(() => middle.Muted);
        }
        middlePage.Playing = false;
        RenderTabs();
        check("Mute leaves selection, content and targets intact even when playback stops",
            Current == secret && middle.Muted && audio is { Visibility: Visibility.Visible } &&
            audio == reading.Sound && reading.Hit.Content == readingBody && reading.Close == close &&
            AutomationProperties.GetName(audio) == "Unmute Reading");
        SiftMenu? AudioControls()
        {
            var list = new SiftMenu();
            AddSpaceTools(list);
            return list.Items.SingleOrDefault(entry => entry.Text == "Tab audio")?.Child;
        }
        check("A private tab's audio menu excludes regular tabs", AudioControls() == null);
        Select(first);
        var unmute = AudioControls()?.Items.SingleOrDefault();
        Select(secret);
        unmute?.Run?.Invoke();
        check("An audio command cannot cross a privacy switch", unmute?.Text == "Unmute Reading" && middle.Muted);
        Select(first);
        unmute?.Run?.Invoke();
        unmute?.Run?.Invoke();
        RenderTabs();
        root.UpdateLayout();
        check("Unmute clears a silent speaker and a stale second action cannot mute it again",
            !middle.Muted && audio?.Visibility == Visibility.Collapsed && AudioControls() == null &&
            Current == first && UsableButtons());
        Select(secret);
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
                  c.Marker.Opacity == (c.Selected ? 1 : 0)) && cells.First().Hit == original && UsableButtons());
        var tools = new SiftMenu();
        AddSpaceTools(tools);
        check("A lone private tab cannot switch back to a regular tab or copy blank tabs",
            tools.Items.Any(i => i.Text == "Back to last used tab" && !i.Enabled) &&
            tools.Items.Any(i => i.Text == "Copy regular tab links" && !i.Enabled));
        // Exercise link collection without navigating or using the system clipboard.
        var sample = new Space();
        var one = sample.Add("https://example.org/one");
        sample.Add("https://example.org/private", true);
        sample.Add("https://example.org/local").LocalPath = "test.txt";
        sample.Add(one.Url);
        sample.Add();
        sample.Add("file:///test.txt");
        var two = sample.Add("https://example.org/Two#chapter");
        check("Copy links keeps tab order and skips private, local, blank, non-web and duplicate links",
            RegularTabLinks(sample).SequenceEqual(new[] { one.Url, two.Url }));
        state.ReduceMotion = true;
        Select(first);
        Select(secret);
        check("Reduce animations disables tab background transitions",
            cells.Where(c => c.Tab == first || c.Tab == secret).All(c => c.Host.BackgroundTransition == null));
        state.ReduceMotion = false;
        Select(first);
        tools = new();
        AddSpaceTools(tools);
        var previousTab = tools.Items.SingleOrDefault(i => i.Text == "Back to last used tab");
        previousTab?.Run?.Invoke();
        check("Last used tab skips the private page and keeps the existing search draft",
            previousTab?.Enabled == true && Current == middle && pages[middle.Id].Input == draft &&
            draft.Text == "unsent" && LastUsedTab() == first);
        AddPane(first);
        previousTab?.Run?.Invoke();
        check("A stale switch action cannot change a split view", Current == first && LastUsedTab() == null &&
            Here.Panes.SequenceEqual(new[] { middle.Id, first.Id }));
        Here.Single();
        Select(first);
        ShowAddress(true);
        await Task.Delay(190);
        if (sheet.Child is Grid search && search.Children.OfType<Grid>().First().Children.OfType<TextBox>().First() is { } query &&
            search.Children.OfType<ScrollViewer>().First().Content is StackPanel results)
        {
            var row = results.Children[0] as Button;
            check("Ctrl+K promotes the last regular tab and exposes tools before typing", row != null &&
                AutomationProperties.GetName(row).Contains("Last used") && AutomationProperties.GetItemStatus(row) == "Selected" &&
                results.Children.OfType<Button>().Any(b => AutomationProperties.GetName(b).StartsWith("Settings")) &&
                !results.Children.OfType<Button>().Any(b => AutomationProperties.GetName(b).Contains(secret.Label)));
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
        if (Quiet)
            check("Count follows a background tab close", spaceTabCount?.Text == "2" && spaceButton.Child == originalSpace);
        check("Tab changes reuse sidebar tools", originalTools != null && originalTools == bottomTools.Child);

        var pinned = Here.Add();
        Here.Pin(pinned);
        if (Quiet)
        {
            var pins = Enumerable.Range(0, 4).Select(_ => Here.Add(focus: false)).ToArray();
            foreach (var pin in pins) Here.Pin(pin);
            Rebuild();
            await Capture("tab-pins");
            var rows = (tabColumn.Children[0] as StackPanel)?.Children.OfType<Grid>().ToArray() ?? [];
            check("Search pin rows balance five tiles and preserve distinct close targets",
                rows.Length == 2 && rows[0].Children.Count == 3 && rows[1].Children.Count == 2 &&
                rows.All(g => g.ColumnSpacing == 4) && UsableButtons() &&
                cells.Where(c => c.Pinned).All(c => c.Host.ActualHeight == PinHeight));
            pinned.Muted = true;
            RenderTabs();
            root.UpdateLayout();
            var pinCell = cells.Single(c => c.Tab == pinned);
            check("Pin audio uses a status mark without reducing either button's target",
                pinCell.Sound == null && UsableButtons() && AutomationProperties.GetName(pinCell.Hit!).Contains("Muted"));
            AudioControls()?.Items.SingleOrDefault()?.Run?.Invoke();
            check("Tab audio can unmute a pin without switching pages", !pinned.Muted && Current == pinned);
            pinned.Muted = false;
            foreach (var pin in pins) Here.Tabs.Remove(pin);
        }
        state.Folded = true;
        ResizeBar();
        Rebuild();
        await Capture("tab-folded");
        check("Pinned and compact tabs retain accessible close buttons", UsableButtons());
        await CheckSidebarActions("Settings", "Settings");
        await InvokeClose(pinned, "Pinned tab closes from the compact sidebar");
        state.Folded = false;
        state.TopTabs = true;
        ResizeBar();
        Select(secret);
        await Capture("tab-strip");
        check("Every horizontal tab retains its close button", UsableButtons());
        await InvokeClose(secret, "Active private tab closes from the strip");
        check("Private close preserves the regular tab without an undo entry", Current == first && closed.Count == 0);
        state.TopTabs = false;
        ResizeBar();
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
        var originalPage = pages[busy.Id];
        var moves = new SiftMenu();
        AddMoveOptions(moves, busy);
        var firstMove = moves.Items.SingleOrDefault()?.Child?.Items.FirstOrDefault();
        firstMove?.Run?.Invoke();
        check("First position stays after pins and preserves the active page and transfer",
            firstMove is { Enabled: true, Text: "First position" } && Current == next &&
            Here.Tabs.SequenceEqual(new[] { first, busy, anchor, next, otherMode }) &&
            pages[busy.Id] == originalPage && originalPage.Downloads == 1);
        moves = new SiftMenu();
        AddMoveOptions(moves, busy);
        var options = moves.Items.SingleOrDefault()?.Child?.Items;
        var lastMove = options?.FirstOrDefault(i => i.Text == "Last position");
        lastMove?.Run?.Invoke();
        check("Last position restores order without reopening the tab",
            options?.FirstOrDefault()?.Enabled == false && lastMove?.Enabled == true &&
            Here.Tabs.SequenceEqual(new[] { first, anchor, next, otherMode, busy }) &&
            Current == next && pages[busy.Id] == originalPage);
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

        // Represent a closed site without using the live network.
        first.Url = "https://example.com/";
        CloseTab(first);
        check("Last page leaves a usable start tab", Current != first && Current.IsBlank && closed.Count == 1);
        var replacement = Current;
        ShowPanel("History");
        root.UpdateLayout();
        check("History offers restore and forget for a closed regular site",
            Buttons(sheet).Any(b => AutomationProperties.GetName(b).StartsWith("Restore ")) &&
            Buttons(sheet).Any(b => AutomationProperties.GetName(b).StartsWith("Forget ")));
        Dismiss(false);
        NewTab("", true);
        ShowPanel("History");
        root.UpdateLayout();
        check("Private history omits the regular undo list", !Buttons(sheet).Any(b =>
            AutomationProperties.GetName(b).StartsWith("Restore ")));
        Dismiss(false);
        CloseTab(Current);
        // Preload a local stand-in so Select does not navigate to the test URL.
        var restoredPage = new PageState(first, Ground);
        pages.Add(first.Id, restoredPage);
        stage.Add(restoredPage.Frame);
        restoredPage.Frame.Visible(false);
        QueueShortcut(Key.T, ctrl | shift);
        await PumpUntil(() => Current == first);
        check("Ctrl+Shift+T restores the previous tab position", Current == first && Here.Tabs[0] == first && closed.Count == 0);
        first.Url = "";
        EnsureBlank(restoredPage);
        CloseTab(replacement);
    }
}
