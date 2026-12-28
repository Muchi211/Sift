namespace Sift;

internal sealed partial class BrowserWindow
{
    // WinUI does not expose Edge's extensions toolbar. This panel manages only
    // official, checksum-pinned releases. It never loads a folder chosen by a site.
    CoreWebView2BrowserExtension? installed;
    WebView2? extensionView;
    string? activeDashboard;
    Task<CoreWebView2>? extensionReady;
    bool checkingExtension, workingOnExtension;
    string extensionMessage = "";
    readonly CancellationTokenSource lifetime = new();
    static IEnumerable<ExtensionPackage> Editions => [ExtensionPackage.Classic, ExtensionPackage.Lite];

    CoreWebView2ControllerOptions Controller(CoreWebView2Environment env, bool isPrivate)
    {
        var options = env.CreateCoreWebView2ControllerOptions();
        options.ProfileName = (isPrivate ? "Private_" : "Profile_") + profileId.ToString("N");
        options.IsInPrivateModeEnabled = isPrivate;
        return options;
    }
    async void ObserveExtensions(CoreWebView2Profile profile)
    {
        if (workingOnExtension || checkingExtension || installed != null || string.IsNullOrEmpty(state.ExtensionId))
            return;
        checkingExtension = true;
        try
        {
            var items = await profile.GetBrowserExtensionsAsync();
            if (quitting || workingOnExtension)
                return;
            installed = items.FirstOrDefault(item => item.Id == state.ExtensionId);
            extensionMessage = installed == null ? "The runtime did not report this extension. You can install it again." : "";
            if (overlay == "Extensions")
                ShowExtensions();
        }
        catch { extensionMessage = "The runtime could not report extension status."; }
        finally { checkingExtension = false; }
    }
    async Task<CoreWebView2> MakeExtensionView()
    {
        var env = await Engine();
        lifetime.Token.ThrowIfCancellationRequested();
        var control = new WebView2 { Width = 1, Height = 1, IsTabStop = false, IsHitTestVisible = false, Opacity = 0 };
        Exception? problem = null;
        control.CoreWebView2Initialized += (_, e) => problem = e.Exception;
        extensionView = control;
        root.Children.Insert(0, control);
        await control.EnsureCoreWebView2Async(env, Controller(env, false));
        lifetime.Token.ThrowIfCancellationRequested();
        var core = control.CoreWebView2 ?? throw problem ?? new InvalidOperationException("WebView2 could not start.");
        ApplyWebTheme(core);
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.NavigationStarting += (_, e) =>
        {
            if (e.Uri == "about:blank")
                return;
            if (activeDashboard == null || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var address) ||
                address.Scheme != "chrome-extension" || !string.Equals(address.Host, activeDashboard, StringComparison.OrdinalIgnoreCase))
                e.Cancel = true;
        };
        core.NavigationCompleted += (_, e) =>
        {
            if (e.IsSuccess || quitting || overlay != "Extension options")
                return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (overlay == "Extension options")
                {
                    bool music = activeDashboard == state.NoMusicId, blur = activeDashboard == state.HaramBlurId;
                    Dismiss(false);
                    if (blur)
                    {
                        blurMessage = "The original HaramBlur popup could not open in WebView2.";
                        ShowHaramBlur();
                        return;
                    }
                    if (music)
                    {
                        musicMessage = "The Chrome popup could not open here. You can use the local player filter.";
                        ShowNoMusic();
                        return;
                    }
                    extensionMessage = "WebView2 could not open the extension’s settings page.";
                    ShowExtensions();
                }
            });
        };
        return core;
    }
    async Task<CoreWebView2> ExtensionCore()
    {
        try
        {
            var task = extensionReady ??= MakeExtensionView();
            return await task.WaitAsync(TimeSpan.FromSeconds(25), lifetime.Token);
        }
        catch
        {
            CloseExtensionView();
            throw;
        }
    }
    void HideDashboard()
    {
        if (extensionView == null || overlay != "Extension options")
            return;
        var v = extensionView;
        activeDashboard = null;
        if (v.Parent is Grid g)
            g.Children.Remove(v);
        v.Opacity = 0;
        v.IsHitTestVisible = false;
        v.IsTabStop = false;
        v.Height = v.Width = 1;
        if (!quitting)
        {
            root.Children.Insert(0, v);
            try
            {
                v.CoreWebView2?.Navigate("about:blank");
            }
            catch { }
        }
    }
    void CloseExtensionView()
    {
        var view = extensionView;
        extensionView = null;
        extensionReady = null;
        if (view == null)
            return;
        if (view.Parent is Grid g)
            g.Children.Remove(view);
        try
        {
            view.Close();
        }
        catch { }
    }
    void ShowExtensions()
    {
        var panel = GridOf(null, [Auto, Star()]);
        var title = GridOf([Star(), Auto]);
        title.Padding = new(20, 14, 14, 10);
        title.Add(Text("Content blocking", 20, Ink, true));
        var close = title.Add(Tool("\uE711", "Close", () => Dismiss()), 1);
        panel.Add(title);
        var body = Stack(12);
        body.Margin = new(20, 5, 20, 22);
        panel.Add(Scroller(body), 0, 1);
        body.Children.Add(Text("Sift protection", 14, Ink, true));
        body.Children.Add(Prose(state.ShieldOn ? $"On  ·  {Shield.Size} domain rules, plus ad slots." : "Off  ·  Change in Settings.", 13));
        body.Children.Add(Prose("Pausing Sift on a site only affects the built-in rules. An extension has its own controls.", 12));
        body.Children.Add(Rule());
        body.Children.Add(Text("uBlock Origin", 16, Ink, true));
        body.Children.Add(Prose(Current.Private ?
            "This is a private tab. Sift’s own rules apply here. uBlock Origin is registered only for regular tabs, which can use saved sign-ins." :
            "Extension status applies to regular web pages in this profile. Text view uses no extension.", 12));
        if (Current.Private)
            body.Children.Add(LabelButton("Open a new regular tab", () => NewTab("", false)));
        if (workingOnExtension)
        {
            body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 2 });
            body.Children.Add(Prose("Checking the extension in WebView2…", 13));
        }
        else if (installed != null)
        {
            bool active = installed.IsEnabled;
            body.Children.Add(Prose(installed.Name + (active ? "  ·  Enabled in WebView2" : "  ·  Disabled"), 14, active ? Good : Muted));
            if (active)
                body.Children.Add(LabelButton("Extension settings", () => ManageExtension("dashboard"), true));
            body.Children.Add(LabelButton(active ? "Disable" : "Enable", () => ManageExtension(active ? "disable" : "enable")));
            var remove = LabelButton("Remove from this profile…", () => { });
            remove.Click += (_, _) =>
            {
                MenuFlyout menu = new();
                menu.Option("Remove extension", () => ManageExtension("remove"));
                menu.ShowMenu(remove);
            };
            body.Children.Add(remove);
        }
        else
        {
            if (!string.IsNullOrEmpty(state.ExtensionId))
            {
                body.Children.Add(Prose(state.ExtensionEdition + " was selected. Its current state has not been confirmed.", 13));
                body.Children.Add(LabelButton("Check status", () => ManageExtension("check"), true));
            }
            body.Children.Add(Prose("Install directly from the developer’s GitHub release. This grants the extension access to pages you visit and lets it inspect and block requests in this profile. Sift checks the download before loading it.", 13));
            foreach (var release in Editions)
            {
                body.Children.Add(Text(release.Name + "  ·  " + release.Version, 13, Ink, true));
                body.Children.Add(Prose(release.Manifest == 2 ? "Classic uses Manifest V2. Current consumer Edge versions have retired it. Sift respects the runtime’s decision." : "The official Manifest V3 edition has a smaller feature set. It uses declarative network rules.", 12));
                body.Children.Add(LabelButton("Install " + release.Name, () => ManageExtension("install", release)));
            }
            body.Children.Add(Prose("These releases are pinned. A new build is needed for a new extension version. This preview does not bypass browser restrictions.", 12));
        }
        if (extensionMessage.Length > 0)
            body.Children.Add(Prose(extensionMessage, 13, Warning));
        body.Children.Add(Rule());
        body.Children.Add(Prose("Independent integration. uBlock Origin is by Raymond Hill and contributors. Sift does not send your history to its developer.", 12));
        Pop("Extensions", panel, close);
    }
    async void ManageExtension(string operation, ExtensionPackage? release = null)
    {
        if (workingOnExtension || quitting)
            return;
        workingOnExtension = true;
        extensionMessage = "";
        ShowExtensions();
        try
        {
            var core = await ExtensionCore();
            var profile = core.Profile;
            var list = await profile.GetBrowserExtensionsAsync();
            installed = list.FirstOrDefault(i => i.Id == state.ExtensionId);
            if (operation == "install" && release != null && installed == null)
            {
                var bytes = await release.FetchAsync(lifetime.Token);
                var path = Profiles.DirectoryFor(profileId);
                string folder = await Task.Run(() => release.Extract(bytes, path), lifetime.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                var candidate = await profile.AddBrowserExtensionAsync(folder);
                state.ExtensionId = candidate.Id;
                state.ExtensionEdition = release.Name + " " + release.Version;
                Save();
                var verified = await profile.GetBrowserExtensionsAsync();
                installed = verified.FirstOrDefault(i => i.Id == candidate.Id);
                if (installed == null || !installed.IsEnabled)
                    extensionMessage = "The runtime did not confirm activation. Sift’s own blocker remains separate.";
            }
            else if (installed != null && operation == "remove")
            {
                await installed.RemoveAsync();
                installed = null;
                state.ExtensionEdition = state.ExtensionId = "";
                Save(true);
            }
            else if (installed != null && operation is "disable" or "enable")
            {
                await installed.EnableAsync(operation == "enable");
            }
            else if (installed != null && installed.IsEnabled && operation == "dashboard" && overlay == "Extensions")
            {
                PresentDashboard(core);
                return;
            }
            else if (operation == "check" && installed == null)
            {
                extensionMessage = "The runtime did not report this extension.";
            }
            if (!quitting && overlay != "Extensions")
                Notify(installed?.IsEnabled == true ? "Extension enabled" : "Extension check finished");
        }
        catch (OperationCanceledException) { extensionMessage = "The request timed out. Please try again."; }
        catch (Exception e)
        {
            string code = $"0x{e.HResult:X8}";
            extensionMessage = e switch
            {
                InvalidDataException => e.Message,
                HttpRequestException => "The official release could not be downloaded. Check your connection.",
                _ when extensionView == null => "WebView2 could not start (" + code + "). No extension was activated.",
                _ when release?.Manifest == 2 => "WebView2 could not load classic uBlock Origin (" + code + "). Manifest V2 may be unavailable.",
                _ => "The extension request failed (" + code + "). Check the WebView2 version and try again."
            };
            if (!quitting && overlay != "Extensions")
                Notify(extensionMessage);
        }
        finally
        {
            workingOnExtension = false;
            if (!quitting && overlay == "Extensions")
                ShowExtensions();
        }
    }
    void PresentDashboard(CoreWebView2 core, CoreWebView2BrowserExtension? music = null, bool haramBlur = false)
    {
        var target = music ?? installed;
        if (target == null || extensionView == null)
            return;
        activeDashboard = target.Id;
        var v = extensionView;
        var panel = GridOf(null, [Auto, Star()]);
        var bar = GridOf([Auto, Star(), Auto]);
        bar.Padding = new(13, 6, 13, 6);
        var back = bar.Add(Tool("\uE72B", "Back", () => { Dismiss(false); if (haramBlur) ShowHaramBlur(); else if (music == null) ShowExtensions(); else ShowNoMusic(); }));
        bar.Add(Text(target.Name, 14, Ink, true), 1);
        bar.Add(Tool("\uE711", "Close", () => Dismiss()), 2);
        panel.Add(bar);
        root.Children.Remove(v);
        v.Opacity = 1;
        v.IsHitTestVisible = true;
        v.IsTabStop = true;
        v.Height = v.Width = double.NaN;
        panel.Add(v, 0, 1);
        Pop("Extension options", panel, back);
        core.Navigate("chrome-extension://" + target.Id + (haramBlur ? "/src/popup.html" : music == null ? "/dashboard.html" : "/popup.html"));
    }
}
