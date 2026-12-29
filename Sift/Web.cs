using Microsoft.UI.Xaml.Media.Imaging;
using System.Text.Json;
using Windows.Storage.Streams;

namespace Sift;

internal sealed class PageState : IDisposable
{
    internal readonly BrowserTab Tab;
    internal readonly Border Frame = new();
    internal readonly Grid Body = new();
    internal readonly Border Surface = new();
    internal WebView2? View;
    internal FileView? File;
    internal CoreWebView2? Core;
    internal BitmapImage? Favicon;
    internal bool Loading, Sleeping, Suspending, Disposed, Playing, TextMode;
    internal int Blocked, Ticket, Downloads;
    internal string? MaskScriptId;
    internal string PausedHost = "";
    internal int MusicEpoch;
    internal bool MusicAttached, MusicPending;
    internal string MusicStatus = "no-player";
    internal void ResetMusic()
    {
        MusicEpoch++;
        MusicAttached = MusicPending = false;
        MusicStatus = "no-player";
    }
    internal ulong NavigationId;
    internal string? Failure;
    internal DateTimeOffset LastHidden = DateTimeOffset.Now;
    internal Task? Starting;
    internal CancellationTokenSource? ReadCancel;
    internal Article? Article;
    internal TextBox? Input;
    internal string Draft = "";
    internal double WebZoom = 1;
    string? siteUrl;
    string siteHost = "";
    internal string SiteHost
    {
        get
        {
            if (siteUrl != Tab.Url)
            {
                siteUrl = Tab.Url;
                siteHost = Navigation.Host(siteUrl);
            }
            return siteHost;
        }
    }
    internal Link? FirstBookmark, FirstVisit;
    internal bool RecentChanged(Session state) => !ReferenceEquals(FirstBookmark, state.Bookmarks.FirstOrDefault()) ||
        !ReferenceEquals(FirstVisit, state.History.FirstOrDefault());
    internal Stack<string> Back = new(), Forward = new();
    internal PageState(BrowserTab t, Brush background)
    {
        Tab = t;
        Frame.Child = Body;
        Body.Background = background;
        Body.Add(Surface);
    }
    internal void Content(FrameworkElement? content)
    {
        if (!Tab.IsBlank)
        {
            Input = null;
            Draft = "";
        }
        Surface.Background = Body.Background;
        Surface.Child = content;
        Surface.Visible(content != null);
    }
    internal void CloseWeb()
    {
        var view = View;
        View = null;
        Core = null;
        MaskScriptId = null;
        Starting = null;
        if (view != null)
        {
            Body.Children.Remove(view);
            try
            {
                view.Close();
            }
            catch { }
        }
        Playing = Sleeping = Suspending = false;
        ResetMusic();
    }
    public void Dispose()
    {
        Disposed = true;
        File?.Dispose();
        File = null;
        Ticket++;
        ReadCancel?.Cancel();
        ReadCancel?.Dispose();
        CloseWeb();
    }
}

internal sealed partial class BrowserWindow
{
    Task<CoreWebView2Environment>? environment;
    async Task<CoreWebView2Environment> Engine()
    {
        var task = environment ??= CoreWebView2Environment.CreateWithOptionsAsync(null, Profiles.WebViewFor(profileId),
            new CoreWebView2EnvironmentOptions
            {
                AreBrowserExtensionsEnabled = true,
                EnableTrackingPrevention = true,
                AllowSingleSignOnUsingOSPrimaryAccount = false
            }).AsTask();
        try
        {
            return await task;
        }
        catch { if (environment == task) environment = null; throw; }
    }
    static readonly Lazy<Task<int>> ruleWarmup = new(() => Task.Run(() => Shield.Size));
    // Search starts preparing its engine when the user begins typing.
    // Create no WebView or controller here. No address leaves the field.
    bool preparingEngine;
    internal static bool WebInput(string text) =>
        text.AsSpan().TrimStart() is { Length: > 0 } value && value[0] != '=';
    void PrepareForTyping(string text)
    {
        if (preparingEngine || environment != null || quitting || state.TextFirst || !WebInput(text)) return;
        preparingEngine = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
        {
            try
            {
                if (quitting || environment != null || state.TextFirst || !Current.IsBlank ||
                    pages.GetValueOrDefault(Current.Id)?.Input is not { } box || !WebInput(box.Text)) return;
                if (state.ShieldOn) _ = ruleWarmup.Value;
                await Engine();
            }
            catch { } // A real navigation will retry and report any failure.
            finally { preparingEngine = false; }
        });
    }
    async Task InitializeWeb(PageState p)
    {
        // Start the index and WebView2 together. A blank tab needs neither.
        var rules = state.ShieldOn ? ruleWarmup.Value : null;
        var env = await Engine();
        if (p.Disposed)
            return;
        var controller = Controller(env, p.Tab.Private);
        var view = new WebView2 { HorizontalAlignment = H.Stretch, VerticalAlignment = V.Stretch, AllowDrop = false };
        p.View = view;
        Exception? problem = null;
        view.CoreWebView2Initialized += (_, e) => problem = e.Exception;
        view.GotFocus += (_, _) => FocusPane(p.Tab);
        // WebView2 may forward an accelerator directly instead of sending a
        // XAML preview key event. Route only registered browser commands.
        view.ProcessKeyboardAccelerators += (_, e) =>
        {
            if (!e.Handled && !p.Disposed && p.View == view && p.Tab == Current && overlay == null &&
                e.Key != Key.Escape)
                e.Handled = QueueShortcut(e.Key, e.Modifiers);
        };
        p.Body.Children.Insert(0, view);
        await view.EnsureCoreWebView2Async(env, controller);
        if (rules != null) await rules;
        if (p.Disposed || p.View != view)
            return;
        var core = view.CoreWebView2 ?? throw problem ?? new InvalidOperationException("WebView2 did not return a page.");
        p.Core = core;
        if (p.Tab.Private != core.Profile.IsInPrivateModeEnabled ||
            !string.Equals(core.Profile.ProfileName, controller.ProfileName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Could not open the requested website profile.");
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.AreDevToolsEnabled = true;
        core.Settings.IsStatusBarEnabled = true;
        core.Settings.IsZoomControlEnabled = true;
        core.PermissionRequested += (_, e) =>
        {
            e.SavesInProfile = false;
            if (state.BlockPermissions)
                e.State = CoreWebView2PermissionState.Deny;
        };
        SetTracking(core);
        if (!p.Tab.Private)
        {
            // Reuse the profile's idle about:blank controller. Closing the last website
            // leaves session cookies available until this profile window closes.
            _ = KeepRegularSession();
            ObserveExtensions(core.Profile);
        }
        core.IsMuted = p.Tab.Muted;
        ApplyWebTheme(core);
        bool Live() => !quitting && !p.Disposed && p.View == view;
        core.NavigationStarting += (_, e) =>
        {
            if (!Live() || !Navigation.Web(e.Uri))
            {
                e.Cancel = true;
                if (Live() && e.Uri != "about:blank")
                    Notify("Only HTTP and HTTPS links can open here.");
                return;
            }
            if (Current == p.Tab) DismissFind();
            if (p.NavigationId != e.NavigationId)
            {
                p.NavigationId = e.NavigationId;
                p.ResetMusic();
                if (p.PausedHost != Navigation.Host(e.Uri))
                    p.PausedHost = "";
                p.Blocked = 0;
                p.Favicon = null;
                p.Tab.Title = "";
                p.Article = null;
                p.Failure = null;
                p.Content(null);
            }
            p.Loading = true;
            p.Tab.Url = e.Uri;
            Changed();
        };
        core.SourceChanged += (_, e) =>
        {
            if (!Live() || !Navigation.Web(core.Source))
                return;
            p.Tab.Url = core.Source;
            if (!e.IsNewDocument) QueueMusic(p);
            Changed();
        };
        core.HistoryChanged += (_, _) => { if (Live() && Current == p.Tab) RequestRedraw(); };
        core.DocumentTitleChanged += (_, _) =>
        {
            if (!Live() || p.Failure != null)
                return;
            p.Tab.Title = Navigation.Clean(core.DocumentTitle);
            Changed();
        };
        core.DOMContentLoaded += (sender, e) =>
        {
            if (!Live() || p.NavigationId != e.NavigationId) return;
            ApplyWebZoom(p);
            QueueMusic(p);
            if (Protects(p, Navigation.Host(core.Source)))
                _ = HideSlots(p);
        };
        core.NavigationCompleted += (sender, e) =>
        {
            if (!Live() || p.NavigationId != e.NavigationId)
                return;
            p.Loading = false;
            if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
            {
                if (e.HttpStatusCode < 400)
                {
                    ShowProblem(p, "The page did not load. " + e.WebErrorStatus);
                    Changed();
                    return;
                }
            }
            if (Navigation.Web(core.Source))
                p.Tab.Url = core.Source;
            p.Tab.Title = Navigation.Clean(core.DocumentTitle);
            if (e.IsSuccess || e.HttpStatusCode >= 400)
            {
                state.Record(p.Tab);
                QueueMusic(p);
                if (Protects(p, Navigation.Host(p.Tab.Url)))
                    _ = HideSlots(p);
                App.TraceCheck($"WebView2 HTTP {e.HttpStatusCode} {Navigation.Authority(p.Tab.Url)} {p.Tab.Title}");
            }
            Changed();
        };
        core.FaviconChanged += async (_, _) =>
        {
            if (!Live())
                return;
            try
            {
                var source = core.Source;
                using var icon = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (icon == null || icon.Size > 500000 || icon.Size == 0)
                    return;
                var img = new BitmapImage { DecodePixelWidth = 32 };
                await img.SetSourceAsync(icon);
                if (Live() && core.Source == source)
                {
                    p.Favicon = img;
                    RequestRedraw();
                }
            }
            catch { /* A missing site icon keeps its initial. */ }
        };
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (!Live())
                return;
            if (e.IsUserInitiated && Navigation.Web(e.Uri))
            {
                string url = e.Uri;
                DispatcherQueue.TryEnqueue(() => { if (Live()) OpenFromPage(p, url); });
            }
            else
                Notify("Pop-up blocked");
        };
        core.LaunchingExternalUriScheme += (_, e) => { e.Cancel = true; if (Live()) Notify("Opening other apps is disabled in this preview."); };
        core.WindowCloseRequested += (_, _) => { if (Live() && p.Tab != Current) DispatcherQueue.TryEnqueue(() => CloseTab(p.Tab)); };
        core.IsDocumentPlayingAudioChanged += (_, _) =>
        {
            if (!Live()) return;
            p.Playing = core.IsDocumentPlayingAudio;
            if (p.Playing) QueueMusic(p);
            RequestRedraw();
        };
        core.ProcessFailed += (_, e) =>
        {
            if (!Live() || e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited))
                return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!Live())
                    return;
                p.CloseWeb();
                p.Loading = false;
                ShowProblem(p, "The page process closed. Reload to start it again.");
                Changed();
            });
        };
        core.DownloadStarting += (_, e) =>
        {
            if (!Live())
            {
                e.Cancel = true;
                return;
            }
            StartDownload(p, e);
        };
        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            if (Live() && Current == p.Tab && core.ContainsFullScreenElement != full)
                ToggleFull();
        };
        // Include media, document, and worker requests. Each profile owns its environment.
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, e) =>
        {
            if (!Live())
                return;
            // This user preference is independent of the shield and its site exceptions.
            if (state.MediaMask == 3 &&
                e.ResourceContext is CoreWebView2WebResourceContext.Image or CoreWebView2WebResourceContext.Media &&
                (e.Request.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                 e.Request.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
            {
                e.Response = env.CreateWebResourceResponse(null, 204, "No Content", "Cache-Control: no-store");
                return;
            }
            if (!state.ShieldOn)
                return;
            string top = p.SiteHost;
            if (!Protects(p, top) || !Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var dest)
                || !Shield.ShouldBlock(dest, top, state.YouTubeProtection))
                return;
            e.Response = env.CreateWebResourceResponse(null, 204, "No Content", "Cache-Control: no-store");
            p.Blocked++;
        };
        if (state.MediaMask != 0 || DetectionMode(p) != 0)
            await SetMask(p, false);
    }
    async Task KeepRegularSession()
    {
        if (extensionReady != null || quitting) return;
        try { await ExtensionCore(); }
        catch { App.TraceCheck("Could not keep the regular profile active between tabs."); }
    }
    void SetTracking(CoreWebView2 core)
    {
        try
        {
            core.Profile.PreferredTrackingPreventionLevel = state.StrictTracking ?
                CoreWebView2TrackingPreventionLevel.Strict : CoreWebView2TrackingPreventionLevel.Balanced;
        }
        catch { Notify("The runtime could not apply tracking prevention."); }
    }
    void OpenFromPage(PageState page, string url)
    {
        var source = state.Spaces.FirstOrDefault(s => s.Tabs.Contains(page.Tab));
        if (source == null)
            return;
        if (source == Here)
            NewTab(url, page.Tab.Private);
        else
        {
            source.Add(url, page.Tab.Private, false);
            Dirty();
        }
    }
    async Task Navigate(PageState p, string url, bool forceWeb = false)
    {
        if (p.Disposed || p.Tab.Local || !Navigation.Web(url))
            return;
        if (Current == p.Tab) DismissFind();
        if (!forceWeb && (p.TextMode || (state.TextFirst && p.Core == null && p.Failure == null)))
        {
            await ReadNetwork(p, url);
            return;
        }
        p.ReadCancel?.Cancel();
        int ticket = ++p.Ticket;
        p.TextMode = false;
        p.Failure = null;
        p.Article = null;
        p.Loading = true;
        p.Tab.Url = url;
        p.Tab.Title = "";
        p.Favicon = null;
        p.Content(null);
        Changed();
        try
        {
            if (p.Core == null)
            {
                p.Starting ??= InitializeWeb(p);
                await p.Starting.WaitAsync(TimeSpan.FromSeconds(25));
            }
            if (p.Disposed || p.Ticket != ticket)
                return;
            if (p.Core == null)
                throw new InvalidOperationException("No page control.");
            p.Core.Navigate(url);
            if (Current == p.Tab && overlay == null)
                p.View?.Focus(FocusState.Programmatic);
        }
        catch (Exception e)
        {
            if (p.Disposed || p.Ticket != ticket)
                return;
            App.TraceCheck("WebView2 initialization / navigation: " + e);
            p.CloseWeb();
            p.Loading = false;
            ShowProblem(p, $"WebView2 could not start (0x{e.HResult:X8}). Check that Microsoft Edge WebView2 Runtime is installed, then retry.");
            Changed();
        }
    }
    void Go(string target)
    {
        if (target.AsSpan().TrimStart().StartsWith("="))
        {
            if (QuickMath.Evaluate(target) is string value) CopyText(value, "Result copied");
            else Notify("Use numbers, +, −, ×, ÷, % and parentheses. Try = 240 × 15%.");
            return;
        }
        var url = Navigation.Resolve(target, state.Engine);
        if (url == null)
        {
            Notify(LocalFiles.LooksLikePath(target) ? "Press Ctrl+O to open a file on this PC." : "Enter an HTTP or HTTPS address, or search for a phrase.");
            return;
        }
        Dismiss(false);
        if (!pages.TryGetValue(Current.Id, out var p))
            return;
        if (p.Tab.Local)
            NewTab(url, p.Tab.Private);
        else
            _ = Navigate(p, url);
    }
    void Travel(int amount)
    {
        DismissFind();
        Dismiss(false);
        if (!pages.TryGetValue(Current.Id, out var p))
            return;
        if (p.TextMode)
        {
            var from = amount < 0 ? p.Back : p.Forward;
            var to = amount < 0 ? p.Forward : p.Back;
            if (from.TryPop(out var url))
            {
                to.Push(p.Tab.Url);
                _ = ReadNetwork(p, url, false);
            }
        }
        else if (p.Core is { } core)
        {
            if (amount < 0 && core.CanGoBack)
                core.GoBack();
            else if (amount > 0 && core.CanGoForward)
                core.GoForward();
        }
    }
    void Reload()
    {
        DismissFind();
        if (!pages.TryGetValue(Current.Id, out var p) || Current.IsBlank)
            return;
        if (p.Tab.Local)
        {
            _ = LoadFile(p);
            return;
        }
        if (p.Loading)
        {
            p.Ticket++;
            p.ReadCancel?.Cancel();
            p.Core?.Stop();
            p.Loading = false;
            if (p.Core == null)
            {
                p.CloseWeb();
                ShowProblem(p, "Loading stopped.");
            }
            Changed();
            return;
        }
        if (p.TextMode)
        {
            _ = ReadNetwork(p, Current.Url, false);
            return;
        }
        if (p.Core != null && p.Failure == null)
        {
            p.Content(null);
            p.Article = null;
            p.Core.Reload();
        }
        else
            _ = Navigate(p, Current.Url, true);
    }
    void ShowProblem(PageState p, string reason)
    {
        p.Failure = reason;
        p.Article = null;
        var box = Stack(12);
        box.MaxWidth = 455;
        box.Padding = new(26);
        box.VerticalAlignment = V.Center;
        box.HorizontalAlignment = H.Center;
        box.Children.Add(Text(Navigation.Authority(p.Tab.Url), 13, Muted));
        box.Children.Add(Text(p.TextMode ? "No text view available" : "Could not open this page", 23, Ink, true));
        box.Children.Add(Prose(reason, 14));
        var actions = Stack(8, true);
        actions.Margin = new(0, 8, 0, 0);
        actions.Children.Add(LabelButton(p.TextMode ? "Try full page" : "Retry", () => _ = Navigate(p, p.Tab.Url, true), true));
        actions.Children.Add(LabelButton(p.TextMode ? "Retry text view" : "Open text view", () => _ = ReadNetwork(p, p.Tab.Url, false)));
        box.Children.Add(actions);
        box.Children.Add(Prose("Text view loads public text and links without sign-ins, scripts or video.", 12));
        p.Content(Scroller(box));
    }
    bool Protects(PageState p, string host) => state.ShieldOn && host.Length > 0 &&
        (p.Tab.Private ? p.PausedHost != host : state.Protect(host));
    static readonly string YouTubeScript = NoMusic.Resource("YouTube.js");
    async Task HideSlots(PageState p)
    {
        if (p.Core == null)
            return;
        try
        {
            var core = p.Core;
            if (state.YouTubeProtection && Shield.YouTubeHost(Navigation.Host(core.Source)))
                await core.ExecuteScriptAsync(YouTubeScript);
            if (p.Core != core)
                return;
            // Cosmetic selectors from Shield.swift, restricted to explicit ad slots.
            await p.Core.ExecuteScriptAsync("""
                (()=>{if(document.getElementById("sift-blocked-slots"))return;const s=document.createElement("style");s.id="sift-blocked-slots";
                s.textContent='.adsbygoogle,ins.adsbygoogle,[data-ad-slot],[data-ad-client],.ad-placement,.ad-wrapper,.ads-container,[id^="google_ads_"],[id^="div-gpt-ad"],[id^="taboola-"],#taboola-below-article,iframe[src*="doubleclick.net"],iframe[src*="googlesyndication"],iframe[src*="amazon-adsystem"],.ad-slot,.ad-slot-container,.top-banner-ad-container,.ad-leaderboard,.ad-billboard,.ad-giga,.ad-mpu,.ad-mrec,.ad-unit,.adunit,.adslot,.dfp-ad,.gpt-ad,.w_ad{display:none!important}';
                document.head?.append(s);})();
                """);
        }
        catch { }
    }
    async void SleepIdle()
    {
        if (state.SleepMinutes == 0)
            return;
        foreach (var p in pages.Values.ToList())
            if ((DateTimeOffset.Now - p.LastHidden).TotalMinutes >= state.SleepMinutes)
                await Suspend(p);
    }
    async Task Suspend(PageState p)
    {
        var c = p.Core;
        if (p.Disposed || p.Loading || p.Sleeping || p.Suspending || p.Frame.Visibility == Visibility.Visible || c == null
            || p.Playing || p.Tab.Pinned || p.Tab.KeepAwake || p.Downloads > 0)
            return;
        p.Suspending = true;
        try
        {
            bool asleep = await c.TrySuspendAsync();
            if (p.Disposed || p.Core != c)
                return;
            if (!asleep) return;
            p.Sleeping = true;
            if (p.Frame.Visibility == Visibility.Visible)
                Wake(p);
            else
                RequestRedraw();
        }
        catch { }
        finally { p.Suspending = false; }
    }
    void Wake(PageState p)
    {
        if (!p.Sleeping)
            return;
        try
        {
            p.Core?.Resume();
            p.Sleeping = false;
            QueueMusic(p);
            RequestRedraw();
        }
        catch { }
    }
    void Mute(BrowserTab t)
    {
        t.Muted = !t.Muted;
        if (pages.GetValueOrDefault(t.Id)?.File?.Player is { } player)
            player.IsMuted = t.Muted;
        if (pages.GetValueOrDefault(t.Id)?.Core is { } core)
            core.IsMuted = t.Muted;
        Changed();
    }
}
