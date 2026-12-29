using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // This mode uses a dedicated disposable profile, with no control socket or remote API.
    async Task SelfTest()
    {
        int ok = 0, bad = 0, unavailable = 0;
        void Verify(string name, bool pass)
        {
            if (pass)
                ok++;
            else
                bad++;
            App.TraceCheck((pass ? "PASS " : "FAIL ") + name);
        }
        async Task Until(Func<bool> ready, int seconds = 22)
        {
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (!ready() && DateTime.UtcNow < deadline)
                await Task.Delay(100);
        }
        async Task<bool> InvokeAppearance(Button? button, string expected)
        {
            if (button is not { IsLoaded: true, ActualWidth: > 0, Visibility: Visibility.Visible } ||
                Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(button)
                    is not Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer peer)
                return false;
            peer.Invoke();
            await Until(() => state.Theme == expected && (expected == "System" || Night == (expected == "Dark")), 2);
            return state.Theme == expected && root.RequestedTheme == WindowTheme(expected);
        }
        try
        {
            Verify("Microsoft component terms are bundled for offline review", App.ComponentTerms().Length > 10000);
            Verify("Blank launch needs no page progress UI, hidden strip, web engine or filter warm-up",
                progress == null && horizontalViewport == null && environment == null && !ruleWarmup.IsValueCreated);
            Verify("WinUI window attached", root.IsLoaded && root.ActualHeight > 0 && root.ActualWidth > 0);
            Verify("Native shortcuts attach once after the first layout",
                acceleratorsReady && shortcuts.Count > 40 && root.KeyboardAccelerators.Count == shortcuts.Count);
            var pendingSave = saveTimer.IsEnabled;
            RequestRedraw();
            RequestRedraw();
            Verify("Repeated visual changes share a redraw without scheduling a save",
                redraw.IsEnabled && saveTimer.IsEnabled == pendingSave);
            App.TraceCheck($"Root {root.ActualWidth} x {root.ActualHeight}");
            if (Environment.GetEnvironmentVariable("SIFT_TEST_SWITCHES") == "1")
            {
                App.TraceCheck($"TIMING animation setting {MotionEnabled}");
                for (int i = 0; i < 3; i++)
                    await MeasureTabSwitches(64, 128, true);
                return;
            }
            if (Environment.GetEnvironmentVariable("SIFT_TEST_NOMUSIC") == "1")
            {
                App.TraceCheck("Runtime " + CoreWebView2Environment.GetAvailableBrowserVersionString());
                await TestMusicEngine(Verify);
                return;
            }
            if (Environment.GetEnvironmentVariable("SIFT_TEST_LAYOUT") == "1")
            {
                ChooseAppearance("Light");
                await LayoutTests(Verify);
                return;
            }
            if (Environment.GetEnvironmentVariable("SIFT_TEST_WEBVIEW") == "1")
            {
                App.TraceCheck("Runtime " + CoreWebView2Environment.GetAvailableBrowserVersionString());
                await MediaTests(Verify);
                Verify("First web engine waits for the complete verified filter list",
                    ruleWarmup.IsValueCreated && ruleWarmup.Value.IsCompletedSuccessfully &&
                    Shield.Size > 195000 && Shield.Blocks("a8clk.011330.jp", "sift-media-test.invalid"));
                await AddonTests(Verify);
                await AddonRuntimeTests(Verify);
                return;
            }
            Verify("Runtime includes the complete verified filter list", Shield.Size > 195000);
            state.PrivateByDefault = true;
            NewTab();
            var testPrivate = Current;
            Verify("New profiles follow the Windows appearance", state.Theme == "System" &&
                root.RequestedTheme == ElementTheme.Default && Night == (root.ActualTheme == ElementTheme.Dark));
            ChooseAppearance("Light");
            await Until(() => root.ActualTheme == ElementTheme.Light && !Night, 2);
            Verify("New tabs can default to private", testPrivate.Private && testPrivate.Label == "Private tab");
            Verify("Minimal private window", location.Visibility == Visibility.Collapsed && shield.Visibility == Visibility.Collapsed && refresh.Visibility == Visibility.Collapsed);
            Verify("Quiet default fills the page and keeps native menus accessible",
                Quiet && side.Width == 232 && stage.Margin.Right == 0 && stage.BorderThickness.Left == 0 &&
                !state.TopTabs && head.Height == 34 && appearanceToggle.Visibility == Visibility.Collapsed &&
                addonButton.Visibility == Visibility.Visible && more.Visibility == Visibility.Visible);
            await Capture("private");
            SetQuiet(false);
            await Task.Delay(120);
            Verify("Full toolbar can be restored per profile", !store.Load().Quiet && head.Height == 40 &&
                appearanceToggle.ActualWidth > 20 && downloadButton.ActualWidth > 20);
            Verify("Classic private tab omits the regular bookmark shortcut", !Buttons(pages[Current.Id].Body).Any(b =>
                AutomationProperties.GetName(b).StartsWith("Bookmarks", StringComparison.Ordinal)));
            await Capture("toolbar");
            state.ReduceMotion = true;
            ToggleLayout();
            ToggleLayout();
            Verify("Reduced motion toggles the sidebar without animation", !MotionEnabled);
            state.ReduceMotion = false;
            var originalInput = pages[Current.Id].Input;
            var initialCell = cells.First().Hit;
            Select(Here.Tabs[0]);
            Select(testPrivate);
            Verify("Blank input and tab rows reused", pages[testPrivate.Id].Input == originalInput && cells.First().Hit == initialCell);
            if (originalInput != null)
            {
                originalInput.Text = "unfinished search";
                originalInput.Select(0, 4);
                Verify("Toolbar switches to dark mode without replacing the search draft",
                    await InvokeAppearance(appearanceToggle, "Dark") && Night && Ground.Color.R < 55 &&
                    pages[testPrivate.Id].Input == originalInput && originalInput.Text == "unfinished search" &&
                    originalInput.SelectionLength == 4);
                Verify("Toolbar restores light mode", await InvokeAppearance(appearanceToggle, "Light") &&
                    !Night && Ground.Color.R == 255);
                originalInput.Text = "";
            }
            var menu = BrowserMenu();
            Verify("Browser menu groups tools and includes updates", menu.Items.Any(s => s.Text == "Extensions" && s.Child?.Items.Any(item => item.Text.StartsWith("Manage extensions")) == true) && menu.Items.Any(i => i.Text == "Check for updates"));
            NewTab("", false);
            Verify("Regular sign-in tab allowed alongside private tab", !Current.Private && Here.Tabs.Contains(testPrivate));
            CloseTab(Current);
            CloseTab(testPrivate);
            state.PrivateByDefault = false;
            SetQuiet(true);
            await Task.Delay(145);
            Verify("Quiet window restores a single search field", store.Load().Quiet && head.Height == 34 &&
                pages[Current.Id].Input is { IsLoaded: true, ActualWidth: > 200 } && stage.BorderThickness.Left == 0);
            await Capture("new");
            var beforeFold = pages[Current.Id].Input;
            ChooseAppearance("Dark");
            await Until(() => Night, 2);
            await Capture("new-dark");
            Verify("The midnight palette keeps the address box and recolors ribbon layers", Night && beforeFold == pages[Current.Id].Input &&
                (!RibbonEnabled || landscapes.TryGetValue("normal", out var colors) && colors.All(b => b.GradientStops.Count == 3)));
            ChooseAppearance("Light");
            await Until(() => !Night, 2);
            FlipTabPosition();
            Verify("Move tabs to the top without recreating the search input", state.TopTabs && beforeFold == pages[Current.Id].Input);
            FlipTabPosition();
            Verify("Return to the sidebar and retain the current page", !state.TopTabs && !state.Folded && beforeFold == pages[Current.Id].Input);
            double oldPageWidth = stage.ActualWidth;
            ToggleLayout();
            root.UpdateLayout();
            Verify("Hide sidebar gives the page its full width", HiddenColumn && side.Visibility == Visibility.Collapsed &&
                seam.Visibility == Visibility.Collapsed && stage.ActualWidth > oldPageWidth + 180 &&
                layoutToggle.IsEnabled && layoutToggle.ActualWidth > 20 && pages[Current.Id].Input == beforeFold);
            await Capture("focus");
            ToggleLayout();
            root.UpdateLayout();
            Verify("Restore sidebar preserves width and field", !HiddenColumn && side.Visibility == Visibility.Visible &&
                Math.Abs(stage.ActualWidth - oldPageWidth) < 1 && pages[Current.Id].Input == beforeFold);
            await LayoutTests(Verify);
            await TabTests(Verify);
            await WorkbenchTests(Verify);
            await MenuTests(Verify);
            await PageToolTests(Verify);
            await WindowsDefaultTests(Verify);
            await FileTests(Verify);
            await DocumentTests(Verify);
            await MediaTests(Verify);
            await AddonTests(Verify);
            var initial = Current;
            var web = pages[initial.Id];
            ShowAddress();
            await Task.Delay(230);
            Verify("Address input visible", web.Input is { IsLoaded: true, ActualWidth: > 0 });
            Go("example.com");
            await Until(() => !web.Loading, 32);
            if (web.Core != null)
            {
                Verify("WebView2 rendered HTTPS Example Domain", web.Failure == null && initial.Title.Contains("Example Domain") &&
                    (await web.Core.ExecuteScriptAsync("document.querySelector('h1')?.textContent")).Contains("Example Domain"));
                App.TraceCheck("Environment " + web.Core.Environment.BrowserVersionString);
                await Capture("engine");
                ToggleReader(initial);
                await Until(() => web.Article != null, 5);
                Verify("Reader from rendered document", web.Article != null);
                if (web.Article != null)
                    ToggleReader(initial);
                await Navigate(web, "https://www.iana.org/help/example-domains");
                await Until(() => !web.Loading);
                Verify("IANA navigation", web.Failure == null && web.Core.CanGoBack && Navigation.Host(initial.Url) == "www.iana.org");
                Travel(-1);
                await Until(() => !web.Loading && Navigation.Host(initial.Url) == "example.com", 10);
                Verify("Native back", web.Core.CanGoForward && Navigation.Host(initial.Url) == "example.com");
                Travel(1);
                await Until(() => !web.Loading && Navigation.Host(initial.Url) == "www.iana.org", 10);
                Verify("Native forward", Navigation.Host(initial.Url) == "www.iana.org");
                await Navigate(web, Navigation.Resolve("example domain", "DuckDuckGo")!);
                await Until(() => !web.Loading);
                Verify("Search engine page reached", web.Failure == null && Navigation.Host(initial.Url).Contains("duckduckgo.com") && web.Core.DocumentTitle.Length > 0);
                var priv = Here.Add("https://example.org/", true);
                Rebuild();
                await Until(() => !pages[priv.Id].Loading);
                Verify("InPrivate WebView2", pages[priv.Id].Core?.Profile.IsInPrivateModeEnabled == true);
                CloseTab(priv);
            }
            else
            {
                unavailable++;
                App.TraceCheck("UNAVAILABLE WebView2 render / history / private engine. " + web.Failure);
                Verify("Failed engine exposes retry and text view", web.Failure != null && web.Surface.Child != null);
                await Capture("problem");
            }
            await ReadNetwork(web, "https://example.com/", false);
            Verify("Live text view of Example Domain", web.Article?.Items.Count > 0 && web.Article.Title == "Example Domain");
            Verify("Google search selected", state.Engine == "Google");
            state.Engine = "DuckDuckGo";
            state.TextFirst = true;
            NewTab("", true);
            var searchTab = Current;
            var textSearch = pages[Current.Id];
            Go("example domain");
            await Until(() => !textSearch.Loading, 32);
            var target = textSearch.Article?.Items.FirstOrDefault(p => p.Link != null && Navigation.Host(p.Link) is "example.com" or "www.example.com")?.Link;
            Verify("Text search in a private tab", textSearch.TextMode && textSearch.Core == null && target != null);
            await Capture("search-results");
            if (target is "https://www.example.com/" or "https://example.com/")
            {
                await Navigate(textSearch, target);
                Verify("Open a result in text view", textSearch.Article?.Title == "Example Domain" && textSearch.Back.Count == 1);
            }
            CloseTab(searchTab);
            state.TextFirst = false;
            state.Engine = "Google";
            ToggleBookmark();
            Here.Pin(initial);
            var other = Here.Add("", false, false);
            AddPane(other);
            var second = pages[other.Id];
            await ReadNetwork(second, "https://www.iana.org/help/example-domains");
            Verify("IANA in second pane", second.Article?.Items.Count > 2 && Here.Panes.Count == 2 && stage.ColumnDefinitions.Count == 3);
            Verify("Both panes visible", web.Frame.Visibility == Visibility.Visible && second.Frame.Visibility == Visibility.Visible);
            var splitOrder = Here.Panes.ToArray();
            StepPane(-1);
            Verify("Focus left preserves both split pages and widths", Current == initial && Here.Panes.SequenceEqual(splitOrder) && onStage.Count == 2);
            StepPane(1);
            Verify("Focus right keeps the reader in its existing pane", Current == other && Here.Panes.SequenceEqual(splitOrder) && pages[other.Id] == second);
            await Capture("split");
            Here.Single();
            Select(other);
            await ReadNetwork(second, "https://www.w3.org/");
            Verify("W3C loaded", second.Article?.Items.Count > 1);
            Travel(-1);
            await Until(() => !second.Loading);
            Verify("Text history back", Navigation.Host(other.Url) == "www.iana.org" && second.Article != null);
            Travel(1);
            await Until(() => !second.Loading);
            Verify("Text history forward", Navigation.Host(other.Url) == "www.w3.org" && second.Article != null);
            root.UpdateLayout();
            Verify("Address bar has a dedicated copy target", copyLink.IsLoaded && copyLink.ActualWidth >= 24 &&
                copyLink.Visibility == Visibility.Visible && copyLink.IsHitTestVisible);
            AddressActions();
            Verify("Address menu includes Markdown copy", menuButtons.Any(b =>
                AutomationProperties.GetName(b).StartsWith("Copy Markdown link")));
            await Capture("page-tools");
            CloseMenu();
            ShowPageCode();
            await Until(() => Buttons(sheet).Any(b => AutomationProperties.GetName(b) == "Save PNG" && b.IsEnabled), 4);
            Verify("Page QR code renders offline with Save PNG enabled", overlay == "Page QR" &&
                Buttons(sheet).Any(b => AutomationProperties.GetName(b) == "Save PNG" && b.IsEnabled));
            await Capture("page-qr");
            Dismiss(false);
            Verify("QR code never accepts files or truncates large URLs",
                MakePageCode("file:///C:/test") == null && MakePageCode("https://example.org/" + new string('a', 1100)) == null);
            var lazy = Here.Add("https://example.net/", false, false);
            Verify("Background page lazy", !pages.ContainsKey(lazy.Id));
            var secret = Here.Add("", true);
            Rebuild();
            secret.Url = "https://private-check.invalid/";
            secret.Title = "Never on disk";
            state.Record(secret);
            Save();
            Verify("Private tab omitted", !File.ReadAllText(Path.Combine(Profiles.DirectoryFor(profileId), "session.json")).Contains("Never on disk"));
            CloseTab(secret);
            Verify("Private tab omitted from undo", !closed.Any(x => x.Tab == secret));
            Select(other);
            state.TopTabs = true;
            Rebuild();
            await Task.Delay(150);
            Verify("Horizontal tab layout", strip.Visibility == Visibility.Visible && side.Visibility == Visibility.Collapsed && tabRow.Children.Count == Here.Tabs.Count);
            await Capture("top");
            ShowAddress(true);
            await Capture("switch");
            Dismiss();
            state.TopTabs = false;
            state.Folded = true;
            Rebuild();
            Verify("Collapsed sidebar", Folded && side.Width == 74);
            state.Folded = false;
            var s = new Space { Name = "Study", Tint = 1 };
            s.Normalize();
            state.Spaces.Add(s);
            state.Move(other, Here, s);
            bool handledSpace = QueueShortcut(Key.Number2, VirtualKeyModifiers.Menu);
            await Until(() => Here == s, 1);
            Verify("Alt+2 selects the second Space", handledSpace && Here == s);
            if (Here != s) SwitchSpace(s);
            Verify("Switch Spaces", Current == other && pages[other.Id].Article != null && web.Frame.Visibility == Visibility.Collapsed);
            foreach (string type in new[] { "Settings", "History", "Downloads", "Bookmarks", "Shortcuts" })
            {
                ShowPanel(type);
                await Task.Delay(180);
                Verify(type + " panel opens", overlay == type && sheet.Child != null && sheet.ActualHeight > 50);
                if (type == "Settings")
                {
                    await Capture("settings");
                    var options = appearanceChoices;
                    var settings = sheet.Child;
                    var currentSurface = second.Surface.Child;
                    Button? Choice(string value) => options?.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == value);
                    bool Readable(string value) => Choice(value) is
                        { Background: SolidColorBrush bg, Content: StackPanel label } &&
                        label.Children[1] is TextBlock { Foreground: SolidColorBrush fg } &&
                        (value == "Dark" ? fg.Color.R - bg.Color.R : bg.Color.R - fg.Color.R) >= 175;
                    Verify("System appearance follows Windows", await InvokeAppearance(Choice("System"), "System"));
                    Save();
                    Verify("System theme survives session reload", store.Load().Theme == "System");
                    Verify("Light mode is selectable from Settings", await InvokeAppearance(Choice("Light"), "Light") && !Night);
                    Verify("Light selection has dark text on a light background", Readable("Light"));
                    Verify("Dark mode recolors Settings, toolbar and reader in place", await InvokeAppearance(Choice("Dark"), "Dark") &&
                        Night && sheet.Child == settings && settings != null && sheet.Background is SolidColorBrush panelColor &&
                        panelColor.Color.R < 55 && head.Background is SolidColorBrush headColor && headColor.Color.R < 55 &&
                        second.Surface.Child == currentSurface && Ink.Color.R > 215 && appearanceChoices == options);
                    await Capture("settings-dark");
                    Verify("Dark selection has light text on a dark background", Readable("Dark"));
                }
                Dismiss();
            }
            Verify("Dark palette", Night);
            await Capture("night");
            var beforeExtensions = extensionView;
            ShowExtensions();
            await Capture("extensions");
            Verify("Extension panel starts without installing anything", overlay == "Extensions" && installed == null && extensionView == beforeExtensions);
            Dismiss();
            ConnectionPanel();
            await Capture("connection");
            Dismiss();
            bool[] connection = new bool[3];
            await TestConnection((i, ok, message) => { connection[i] = ok; App.TraceCheck("Connection check " + i + " " + message); });
            Verify("Connection check reports installed runtime", connection[0]);
            Verify("Connection check reads live IANA text", connection[2]);
            if (unavailable == 0)
                Verify("Connection check verifies a rendered page", connection[1]);
            else
                Verify("A text success cannot produce a WebView2 success", !connection[1]);
            state.MergeSpace(s, state.Spaces[0]);
            Rebuild();
            Verify("Merge keeps tabs", Here.Tabs.Contains(other));
            Save();
            var restored = store.Load();
            Verify("Persisted tabs, bookmark and theme", restored.Theme == "Dark" && restored.All.Any(t => t.Pinned) && restored.Bookmarks.Count > 0);
            Select(initial);
            await Capture("reader");
            var alt = Profiles.Save(null, "Second profile", 1);
            Verify("Separate WebView data roots", Profiles.WebViewFor(profileId) != Profiles.WebViewFor(alt.Id));
            BrowserWindow? alternate = null;
            try
            {
                ShowProfiles();
                await Capture("profiles");
                Verify("Profile picker", overlay == "Profiles" && sheet.ActualWidth > 0);
                ProfileEditor(alt);
                await Capture("profile-edit");
                Verify("Profile editor", overlay == "Profile editor" && sheet.Child != null);
                Dismiss();
                alternate = App.Current.OpenProfile(alt.Id);
                await Until(() => alternate.ready, 5);
                Verify("Second window is independent", alternate.ready && alternate.Current.IsBlank && alternate.state.History.Count == 0 && alternate.state.Bookmarks.Count == 0);
                Verify("Switching reuses existing profile window", App.Current.OpenProfile(alt.Id) == alternate && App.Current.OpenProfile(profileId) == this);
                alternate.root.RequestedTheme = ElementTheme.Light;
                alternate.state.Theme = "Light";
                alternate.state.Engine = "Bing";
                var otherPage = alternate.pages[alternate.Current.Id];
                if (unavailable == 0)
                {
                    await alternate.Navigate(otherPage, "https://example.com/");
                    await Until(() => !otherPage.Loading, 25);
                    var another = Here.Add("https://example.com/");
                    Rebuild();
                    await Until(() => !pages[another.Id].Loading, 25);
                    var c = pages[another.Id].Core;
                    if (c != null && otherPage.Core != null)
                    {
                        await c.ExecuteScriptAsync("localStorage.setItem('sift-test','first')");
                        await otherPage.Core.ExecuteScriptAsync("localStorage.setItem('sift-test','second')");
                        Verify("Same-site profile storage isolation",
                            await c.ExecuteScriptAsync("localStorage.getItem('sift-test')") == "\"first\"" &&
                            await otherPage.Core.ExecuteScriptAsync("localStorage.getItem('sift-test')") == "\"second\"");
                    }
                    else
                        Verify("Second WebView initialized", false);
                    // Synthetic session marker in the disposable self-test profile only.
                    if (c != null)
                    {
                        var marker = c.CookieManager.CreateCookie("sift-profile-test", "regular", "sift-test.invalid", "/");
                        c.CookieManager.AddOrUpdateCookie(marker);
                    }
                    CloseTab(another);
                    await Task.Delay(650);
                    var reopened = Here.Add("https://example.com/");
                    Rebuild();
                    await Until(() => !pages[reopened.Id].Loading, 25);
                    if (pages[reopened.Id].Core is { } again && otherPage.Core is { } secondCore)
                    {
                        const string fakeSite = "https://sift-test.invalid/";
                        var own = await again.CookieManager.GetCookiesAsync(fakeSite);
                        var separate = await secondCore.CookieManager.GetCookiesAsync(fakeSite);
                        Verify("Session marker survives closing and reopening a regular tab", own.Any(k => k.Name == "sift-profile-test" && k.Value == "regular"));
                        Verify("Other profile never gets the session marker", separate.All(k => k.Name != "sift-profile-test"));
                        again.CookieManager.DeleteCookiesWithDomainAndPath("sift-profile-test", "sift-test.invalid", "/");
                    }
                    else Verify("Reopened regular profile is available", false);
                    CloseTab(reopened);
                }
                await alternate.ReadNetwork(otherPage, "https://www.iana.org/help/example-domains", false);
                Verify("Separate live reader in second window", otherPage.Article != null && otherPage.Tab.Url != initial.Url);
                alternate.ToggleBookmark();
                alternate.Here.Name = "Alt tasks";
                alternate.Save();
                Verify("Themes independent", Night && !alternate.Night);
                Verify("First profile unaffected", Here.Name != "Alt tasks" && state.Engine != "Bing" && state.Bookmarks.All(b => b.Url != otherPage.Tab.Url));
                await alternate.Capture("second-profile");
                alternate.Close();
                alternate = null;
                await Task.Delay(300);
                alternate = App.Current.OpenProfile(alt.Id);
                await Until(() => alternate.ready, 5);
                Verify("Reopen second profile with its own session", alternate.Current.Url == otherPage.Tab.Url && alternate.state.Bookmarks.Count == 1 && alternate.Here.Name == "Alt tasks" && alternate.state.Engine == "Bing");
                alternate.ShowProfiles();
                await alternate.Capture("second-picker");
                alternate.Dismiss();
                Profiles.Save(alt.Id, "Alternate", 3);
                App.Current.RefreshProfiles();
                Verify("Renaming preserves active identity", alternate.Profile.Name == "Alternate" && alternate.Current.Url == otherPage.Tab.Url);
            }
            finally { alternate?.Close(); }
            Profiles.Archive(alt.Id, true);
            Profiles.Archive(alt.Id, false);
            Verify("Restoring archived profile preserves bookmarks", Profiles.StoreFor(alt.Id).Load().Bookmarks.Count == 1);
            DataPanel();
            await Capture("data");
            Verify("Clear data panel", overlay == "Data" && sheet.ActualHeight > 50);
            Dismiss();
            ClearActivity();
            var cleared = store.Load();
            Verify("Clear activity resets history and session", cleared.History.Count == 0 && !cleared.Restore && closed.Count == 0);
            Verify("Clear activity retains pins and bookmarks", cleared.Bookmarks.Count > 0 && cleared.All.Any(t => t.Pinned));
            Verify("Clear activity keeps alternate profile", Profiles.StoreFor(alt.Id).Load().History.Count > 0);
            OpenUpdates();
            Verify("Restart helper embedded in Sift", typeof(App).Assembly.GetManifestResourceNames().Contains("Sift.Restart.exe"));
            await Capture("updates");
            Verify("Updater waits for user request", overlay == "Updates" && updateRequest == null && readyVersion == null && InstalledVersion == new Version(0, 9, 3));
            {
                var originalTab = Current;
                NoteRelease(InstalledVersion);
                Verify("Release check identifies the installed version", githubVersion == InstalledVersion && updateNote.Contains("up to date"));
                NoteRelease(new Version(InstalledVersion.Major, InstalledVersion.Minor, InstalledVersion.Build + 1));
                ShowUpdates();
                Verify("Public release offered without navigating a tab", githubVersion > InstalledVersion && overlay == "Updates" && readyVersion == null && Current == originalTab);
                pendingVersion = githubVersion;
                updateReceived = 1000;
                updateTotal = 2000;
                ShowUpdates();
                Verify("Update progress reflects bytes received", transferMeter?.Value == 50);
                Dismiss();
                Verify("Closing the panel leaves transfer running", pendingVersion != null);
                StopUpdateDownload();
                Verify("Cancellation clears download state", pendingVersion == null && updateRequest == null && transferMeter == null);
                githubVersion = null;
                updateNote = "";
                var args = Environment.GetCommandLineArgs();
                int at = Array.IndexOf(args, "--test-setup");
                if (at >= 0 && at + 1 < args.Length)
                {
                    Dismiss();
                    await VerifyPackage(args[at + 1], InstalledVersion);
                    Verify("Verified background ZIP leaves current tab in place", overlay == null && readyVersion == null && updateNote.Contains("already have"));
                    await VerifyPackage(args[at + 1], new Version(InstalledVersion.Major, InstalledVersion.Minor, InstalledVersion.Build + 1));
                    Verify("Reject ZIP version different from selected release", readyVersion == null && updateNote.Contains("could not be verified"));
                }
            }
            Dismiss();
            ShowNoMusic();
            await Capture("nomusic");
            Verify("NoMusic panel opens without acquiring any files", overlay == "NoMusic" && !NoMusic.Available(Profiles.DirectoryFor(profileId)));
            Verify("NoMusic model selection is local and persistent", await PressMusicButton("Lite") &&
                store.Load().NoMusicLite && await PressMusicButton("Standard") && !store.Load().NoMusicLite && !MusicReady);
            Dismiss();
            ShowHaramBlur();
            await Capture("blur");
            Verify("HaramBlur panel opens without installing", overlay == "HaramBlur" && blurAddon == null && !HaramBlur.Available(Profiles.DirectoryFor(profileId)));
            Verify("No automatic media cover or extension registration", state.MediaMask == 0 && state.HaramBlurId.Length == 0 && state.NoMusicId.Length == 0 && MaskScript(2).Contains("const mode = 2;"));
            Dismiss();
            Verify("Extended shield uses the local data file", Shield.Size > 195000 && YouTubeScript.Contains("ad-showing"));
            ShowNotices();
            await Capture("notices");
            Verify("Privacy notice and upstream license", overlay == "Notices" && File.Exists(Path.Combine(AppContext.BaseDirectory, "Notices", "Sift.txt")) &&
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Notices", "LICENSE-Search.txt")).Contains("Copyright (c) 2026 Office Commun"));
            Dismiss();
            if (unavailable == 0) await AddonRuntimeTests(Verify);
            else App.TraceCheck("UNAVAILABLE Live MV3 registration and options require WebView2.");
            await MeasureTabSwitches();
        }
        catch (Exception ex) { App.TraceCheck("FAIL " + ex); bad++; }
        finally
        {
            App.TraceCheck($"END {ok} passed, {bad} failed, {unavailable} unavailable");
            Environment.ExitCode = bad > 0 ? 1 : unavailable > 0 ? 2 : 0;
            Close();
        }
    }
    // Test-only, isolated profile. Measure synchronous UI and layout work, excluding network and presentation.
    async Task MeasureTabSwitches(int count = 16, int switches = 32, bool paced = false)
    {
        var previous = Here;
        var space = new Space { Name = "Tab timings" };
        bool top = state.TopTabs, folded = state.Folded;
        state.TopTabs = state.Folded = false;
        state.Spaces.Add(space);
        for (int i = 0; i < count; i++)
            space.Add("", true, false);
        SwitchSpace(space);
        foreach (var t in space.Tabs)
        {
            Select(t);
            root.UpdateLayout();
        }
        var samples = new double[switches];
        long bytes = 0;
        if (paced) await Task.Delay(225);
        for (int i = 0; i < switches; i++)
        {
            // Let the compositor process each selection between samples.
            if (paced) await Task.Delay(32);
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            Select(space.Tabs[i % count]);
            root.UpdateLayout();
            samples[i] = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Array.Sort(samples);
        App.TraceCheck($"TIMING {switches} selections across {count} warm blank tabs {samples.Sum():F1} ms total, {samples.Average():F2} ms per switch, median {samples[switches/2]:F2} ms, p95 {samples[(int)Math.Ceiling(switches * .95) - 1]:F2} ms, {bytes / switches} bytes/switch");
        if (paced)
        {
            // Verify the final selection after the measured operations, so a
            // skipped or delayed scroll cannot improve timings by losing the row.
            async Task CheckPosition(BrowserTab expected)
            {
                for (int i = 0; i < 24; i++)
                {
                    await Task.Delay(16);
                    if (scrollQueued || Current != expected || tabFocus is not { IsLoaded: true } row) continue;
                    var y = row.TransformToVisual(tabsScroll).TransformPoint(default).Y;
                    if (y >= -1 && y + row.ActualHeight <= tabsScroll.ViewportHeight + 1) return;
                }
                throw new InvalidOperationException("Active tab was not scrolled into view");
            }
            await CheckPosition(space.Tabs[(switches - 1) % count]);
            Select(space.Tabs[0]);
            Select(space.Tabs[count - 1]);
            Select(space.Tabs[0]);
            await CheckPosition(space.Tabs[0]);
            App.TraceCheck("Visible selection after forward scrolling and rapid reversal");
        }
        state.TopTabs = top;
        state.Folded = folded;
        state.Spaces.Remove(space);
        foreach (var tab in space.Tabs)
            if (pages.Remove(tab.Id, out var page))
            {
                stage.Children.Remove(page.Frame);
                page.Dispose();
            }
        SwitchSpace(previous);
    }
    async Task Capture(string name)
    {
        if (!App.Testing)
            return;
        try
        {
            await Task.Delay(325);
            var target = new RenderTargetBitmap();
            await target.RenderAsync(root);
            var pixels = await target.GetPixelsAsync();
            using var memory = new InMemoryRandomAccessStream();
            var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, memory);
            enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)target.PixelWidth, (uint)target.PixelHeight, 96, 96, pixels.ToArray());
            await enc.FlushAsync();
            memory.Seek(0);
            using var file = File.Create(Path.Combine(App.Root, name + ".png"));
            await memory.AsStreamForRead().CopyToAsync(file);
        }
        catch (Exception e) { App.TraceCheck("Layout capture unavailable " + e.Message); }
    }
}
