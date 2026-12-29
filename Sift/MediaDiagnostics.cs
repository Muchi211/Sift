using Microsoft.UI.Xaml.Automation.Peers;
using Windows.Storage.Streams;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // SelfTest uses a disposable profile. Serve the entire fixture locally,
    // without downloading an extension, its models or any media.
    async Task MediaTests(Action<string, bool> check)
    {
        var start = Current;
        var original = (state.MediaMask, state.DetectedMediaMode, state.MediaBlurRadius);
        var invalid = new Session { MediaMask = 5, DetectedMediaMode = -1, MediaBlurRadius = 5000 };
        invalid.Normalize();
        check("Media options reject invalid saved values", invalid.MediaMask == 0 &&
            invalid.DetectedMediaMode == 0 && invalid.MediaBlurRadius == 26);
        IEnumerable<Button> Buttons(DependencyObject element)
        {
            if (element is Button button) { yield return button; yield break; }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                foreach (var child in Buttons(VisualTreeHelper.GetChild(element, i))) yield return child;
        }
        async Task<bool> Pick(string label)
        {
            root.UpdateLayout();
            var button = Buttons(sheet).FirstOrDefault(b => AutomationProperties.GetName(b) == label);
            if (button is not { IsLoaded: true, IsEnabled: true, ActualWidth: > 0 } ||
                FrameworkElementAutomationPeer.CreatePeerForElement(button) is not ButtonAutomationPeer peer) return false;
            peer.Invoke();
            await Task.Delay(90);
            return AutomationProperties.GetItemStatus(button) == "Selected";
        }
        try
        {
            ShowHaramBlur();
            await Task.Delay(180);
            check("Detected items support blur strength and solid block", await Pick("Detected items Blur") &&
                await Pick("Blur strength Strong") && await Pick("Detected items Block") &&
                state.MediaBlurRadius == 48 && state.DetectedMediaMode == 2 && state.MediaMask == 0);
            check("All media blocks independently of installing HaramBlur", await Pick("All media Block") &&
                state.MediaMask == 3 && string.IsNullOrEmpty(state.HaramBlurId));
            var saved = store.Load();
            check("The profile remembers media choices", saved.MediaMask == 3 &&
                saved.DetectedMediaMode == 2 && saved.MediaBlurRadius == 48);
            await Capture("media-options");
            Dismiss();
            foreach (bool priv in new[] { false, true })
            {
                NewTab("", priv);
                var tab = Current;
                try
                {
                    const string host = "sift-media-test.invalid";
                    const string url = "https://" + host + "/";
                    var page = pages[tab.Id];
                    state.MediaMask = 3;
                    page.PausedHost = host;
                    try { await InitializeWeb(page).WaitAsync(TimeSpan.FromSeconds(20)); }
                    catch (Exception ex)
                    {
                        App.TraceCheck("UNAVAILABLE Media request and style checks require WebView2. " + ex.Message);
                        break;
                    }
                    var core = page.Core!;
                    using var fixture = new InMemoryRandomAccessStream();
                    using (var writer = new DataWriter(fixture))
                    {
                        writer.WriteString("""
                            <!doctype html><style>img.hb-blur,video.hb-blur{filter:blur(20px)!important}</style>
                            <img class="hb-blur" src="sample.png"><img id="plain">
                            <video class="hb-blur" preload="auto" muted src="clip.mp4"></video>
                            """);
                        await writer.StoreAsync();
                        writer.DetachStream();
                    }
                    fixture.Seek(0);
                    bool imageBlocked = false, videoBlocked = false;
                    core.WebResourceRequested += (_, e) =>
                    {
                        if (e.Request.Uri == url)
                            e.Response = core.Environment.CreateWebResourceResponse(fixture, 200, "OK",
                                "Content-Type: text/html\r\nCache-Control: no-store");
                        else if (e.Response?.StatusCode == 204)
                        {
                            imageBlocked |= e.Request.Uri == url + "sample.png";
                            videoBlocked |= e.Request.Uri == url + "clip.mp4";
                        }
                        else e.Response = core.Environment.CreateWebResourceResponse(null, 404, "Offline", "");
                    };
                    await Navigate(page, url, true);
                    for (int i = 0; i < 100 && (page.Loading || !videoBlocked || !imageBlocked); i++) await Task.Delay(40);
                    string label = priv ? "Private" : "Regular";
                    var prior = CurrentDraft();
                    try
                    {
                        var testBar = prior.Data with { Toolbar = ["new", "address", "history", "reload", "nomusic"], SideRight = true };
                        CommitLayout(prior with { Data = testBar, Top = false, Folded = false, Hidden = false });
                        await Task.Delay(180);
                        root.UpdateLayout();
                        check(label + " live page keeps its origin and custom buttons", Current == tab && page.Core == core &&
                            location is { IsLoaded: true, Visibility: Visibility.Visible, ActualWidth: > 45 } &&
                            AutomationProperties.GetName(location).Contains(host) &&
                            ToolbarExtra("new") is { IsLoaded: true, ActualWidth: > 20, Visibility: Visibility.Visible } &&
                            ToolbarExtra("nomusic") is { Visibility: Visibility.Visible } &&
                            ToolbarExtra("history")?.Visibility == (priv ? Visibility.Collapsed : Visibility.Visible) &&
                            Grid.GetColumn(side) == 1 && Grid.GetColumn(stage) == 0);
                    }
                    finally { CommitLayout(prior); }
                    // Simulate the playback notification without depending on an audio device.
                    // The controller and the mute/unmute operations below are real.
                    page.Playing = true;
                    RenderTabs();
                    root.UpdateLayout();
                    var cell = cells.Single(c => c.Tab == tab);
                    async Task<bool> InvokeSpeaker()
                    {
                        // UpdateLayout can measure a new button before WinUI has fired Loaded.
                        // Yield to the dispatcher, just as the desktop hit-test does.
                        for (int i = 0; i < 80 && !page.Disposed; i++)
                        {
                            await Task.Delay(20);
                            if (cell.Sound is not { IsLoaded: true, IsEnabled: true, Visibility: Visibility.Visible,
                                    ActualWidth: >= 24, ActualHeight: >= 24 } speaker ||
                                FrameworkElementAutomationPeer.CreatePeerForElement(speaker) is not ButtonAutomationPeer peer)
                                continue;
                            peer.Invoke();
                            return true;
                        }
                        App.TraceCheck($"{label} speaker not ready. Loaded {cell.Sound?.IsLoaded}, width {cell.Sound?.ActualWidth}, playing {page.Playing}, folded {cell.Small}");
                        return false;
                    }
                    bool invoked = await InvokeSpeaker();
                    for (int i = 0; i < 60 && !core.IsMuted; i++) await Task.Delay(20);
                    check(label + " speaker mutes the WebView2 controller", invoked && core.IsMuted && tab.Muted && Current == tab);
                    page.Playing = false;
                    RenderTabs();
                    invoked = await InvokeSpeaker();
                    for (int i = 0; i < 60 && core.IsMuted; i++) await Task.Delay(20);
                    check(label + " speaker restores sound after playback stops", invoked && !core.IsMuted && !tab.Muted && Current == tab);
                    var extract = await core.ExecuteScriptAsync($$"""
                        (() => {
                          const doc = document.implementation.createHTMLDocument("Field notes from the coast");
                          const main = doc.body.appendChild(doc.createElement("article"));
                          const aside = main.appendChild(doc.createElement("aside"));
                          aside.textContent = "Newsletter offer";
                          for (let i = 0; i < 8; i++)
                            main.appendChild(doc.createElement("p")).textContent =
                              "The sea was calm near the shore, and a light breeze moved through the trees. Chapter " + i + ".";
                          const result = {{ReaderCode.Extract}}(doc);
                          return result.includes("readability-page-1") && result.includes("Chapter 7") &&
                            !result.includes("Newsletter offer") && aside.isConnected &&
                            main.querySelectorAll("p").length === 8;
                        })()
                        """);
                    check(label + " Mozilla Readability extracts article prose without changing the page", extract == "true");
                    check(label + " media requests stop even with the shield paused", imageBlocked && videoBlocked &&
                        page.Blocked == 0 && page.PausedHost == host);
                    check(label + " block covers the document at startup", await core.ExecuteScriptAsync(
                        "getComputedStyle(document.querySelector('#plain')).filter === 'brightness(0)'") == "true");
                    if (!priv)
                    {
                        await core.ExecuteScriptAsync(MaskScript(0, 2));
                        check("HaramBlur marker covers only flagged images and videos", await core.ExecuteScriptAsync("""
                            [...document.querySelectorAll('.hb-blur')].every(el => getComputedStyle(el).filter === 'brightness(0)')
                            && getComputedStyle(document.querySelector('#plain')).filter === 'none'
                            """) == "true");
                        await core.ExecuteScriptAsync("""
                            document.head.replaceWith(document.createElement('head'));
                            document.querySelector('#plain').className = 'hb-blur-temp';
                            """);
                        check("Replacing the page head preserves pending media protection", await core.ExecuteScriptAsync(
                            "getComputedStyle(document.querySelector('#plain')).filter === 'brightness(0)'") == "true");
                        check("Cleared items return to normal without a reload", await core.ExecuteScriptAsync("""
                            document.querySelector('#plain').className = '';
                            getComputedStyle(document.querySelector('#plain')).filter === 'none'
                            """) == "true");
                    }
                    state.MediaMask = 0;
                    await SetMask(page, true);
                    check(label + " media cover can be removed in place", page.MaskScriptId == null &&
                        await core.ExecuteScriptAsync("!document[Symbol.for('sift-local-media-cover-v1')] && getComputedStyle(document.querySelector('#plain')).filter === 'none'") == "true");
                }
                finally { tab.Url = ""; CloseTab(tab); }
            }
        }
        finally
        {
            Dismiss();
            Select(start);
            (state.MediaMask, state.DetectedMediaMode, state.MediaBlurRadius) = original;
            Save(true);
        }
    }
}
