namespace Sift;

internal sealed partial class BrowserWindow
{
    async Task WorkbenchTests(Action<string, bool> verify)
    {
        var start = Current;
        var preference = MotionPreference;
        verify("Tab spring settles in 140ms", SpringAt(0, .14, .86) == 0 &&
            SpringAt(.05, .14, .86) > .5 && Math.Abs(SpringAt(.14, .14, .86) - 1) < .02);
        ChangeMotion("Quick");
        Save();
        verify("Quick motion persists per profile", LightMotion && store.Load().QuickMotion && !state.ReduceMotion);
        ChangeMotion("Off");
        ShowSettings();
        Dismiss(false);
        verify("Off skips panel effects including on dismiss", !MotionEnabled && overlay == null);
        ChangeMotion(preference);
        Save();
        verify("Markdown copy escapes brackets and protects URL parentheses",
            PageReference("Study [1]", "https://example.org/notes(a)", true) == @"[Study \[1\]](<https://example.org/notes(a)>)");
        ConfirmDownload();
        verify("Completion feedback is visible in this session", DownloadConfirmed);
        NewTab("", true);
        var privateStart = Current;
        verify("Regular download confirmation stays out of private tabs", !DownloadConfirmed);
        completeTimer.Stop();
        RefreshDownloadButton();
        NewTab();
        verify("New tabs opened from private mode stay private", Current.Private && Current != privateStart);
        CloseTab(Current);
        CloseTab(privateStart);
        NewTab();
        var busy = Current;
        pages[busy.Id].Downloads = 1;
        CloseTab(busy);
        verify("Closing a downloading tab asks before interrupting it", overlay == "Close warning" && Current == busy);
        Dismiss();
        pages[busy.Id].Downloads = 0;
        CloseTab(busy);
        var draft = pages[start.Id].Input!;
        var options = BrowserMenu().Items;
        verify("Quiet menu provides downloads and appearance", Quiet && options.Any(x => x.Text.StartsWith("Downloads")) &&
            options.Any(x => x.Text == "Appearance" && x.Child?.Items.Count == 3));
        var originalHome = state.HomePage;
        var originalBookmarks = state.Bookmarks;
        state.Bookmarks = [];
        state.HomePage = "";
        var normal = Here.Add("https://example.org/one", false, false);
        var duplicate = Here.Add(normal.Url, false, false);
        var secret = Here.Add("https://sift-test.invalid/private", true, false);
        var file = Here.Add("", false, false);
        file.LocalPath = "example.txt";
        BookmarkTabs();
        verify("Bookmark tabs saves one copy and excludes private, blank and local tabs", state.Bookmarks.Count == 1 &&
            state.Bookmarks[0].Url == normal.Url);
        BookmarkTabs();
        verify("Bookmark tabs does not duplicate existing bookmarks", state.Bookmarks.Count == 1);
        foreach (var t in new[] { normal, duplicate, secret, file }) Here.Remove(t);
        toast.Visible(false);
        Rebuild();
        await Task.Delay(220);
        root.UpdateLayout();
        var origin = draft.TransformToVisual(root).TransformPoint(default);
        draft.Text = "= 240 × 15%";
        await Task.Delay(120);
        root.UpdateLayout();
        verify("Local calculator offers a result without navigating",
            Current.IsBlank && Buttons(pages[start.Id].Body).Any(b => AutomationProperties.GetName(b).StartsWith("36 Copy result")));
        draft.Text = "example.org";
        await Task.Delay(110);
        root.UpdateLayout();
        var next = draft.TransformToVisual(root).TransformPoint(default);
        App.TraceCheck($"Search position {origin} then {next}, draft preserved {draft.Text == pages[start.Id].Draft}");
        await Capture("suggestions");
        verify("Typing local suggestions keeps the address field still", origin == next && draft.Text == pages[start.Id].Draft);
        draft.Text = "";
        GoHome();
        verify("Home on a blank page focuses the existing search field", Current == start && Here.Tabs.Count == 1);
        state.HomePage = normal.Url;
        Save();
        verify("Saved Home page is per profile", store.Load().HomePage == normal.Url);
        HomeEditor();
        verify("Home editor opens", overlay == "Edit link");
        Dismiss();
        BookmarkEditor(state.Bookmarks[0]);
        verify("Bookmark editor opens", overlay == "Edit link");
        Dismiss();
        ShowPanel("Settings");
        var grid = (Grid)sheet.Child;
        var search = grid.Children.OfType<TextBox>().Single();
        search.Text = "Download";
        await Task.Delay(85);
        verify("Settings search filters sections", appearanceChoices?.Visibility == Visibility.Collapsed);
        search.Text = "dark";
        await Task.Delay(85);
        verify("Searching Dark shows the appearance buttons", appearanceChoices?.Visibility == Visibility.Visible);
        Dismiss();
        ShowAddress(true);
        var tools = (Grid)sheet.Child;
        var box = tools.Children.OfType<Grid>().First().Children.OfType<TextBox>().Single();
        box.Text = "dark";
        await Task.Delay(125);
        var results = (StackPanel)tools.Children.OfType<ScrollViewer>().Single().Content;
        verify("Tab search discovers dark mode", results.Children.OfType<Button>().Any(b => AutomationProperties.GetName(b).StartsWith("Dark mode")));
        Dismiss();
        // Exercise the layout at high Windows display scaling without changing the user's display.
        double oldWidth = root.Width;
        root.Width = 506;
        await Task.Delay(190);
        root.UpdateLayout();
        var right = more.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point(more.ActualWidth, 0)).X;
        verify("Narrow toolbar keeps menu outside Windows caption buttons",
            right <= root.ActualWidth - head.Padding.Right + 1 && more.ActualWidth > 20 && Folded);
        verify("Narrow sidebar retains visible close", cells[0].Close is { ActualWidth: >= 24, Visibility: Visibility.Visible });
        await Capture("narrow");
        root.Width = oldWidth;
        await Task.Delay(130);
        state.HomePage = originalHome;
        state.Bookmarks = originalBookmarks;
        Save(true);
        Select(start);
    }
}
