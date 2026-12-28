namespace Sift;

internal sealed partial class BrowserWindow
{
    // The uBlock panel offers only checksum-pinned releases. Manual Manifest V3
    // imports require a local picker and separate consent in Addons.cs.
    CoreWebView2BrowserExtension? installed;
    WebView2? extensionView;
    string? activeDashboard;
    Task<CoreWebView2>? extensionReady;
    bool checkingExtension, workingOnExtension;
    string extensionMessage = "";
    readonly CancellationTokenSource lifetime = new();
    static IEnumerable<ExtensionPackage> Editions => [ExtensionPackage.Lite, ExtensionPackage.Classic];

    CoreWebView2ControllerOptions Controller(CoreWebView2Environment env, bool isPrivate)
    {
        var options = env.CreateCoreWebView2ControllerOptions();
        options.ProfileName = (isPrivate ? "Private_" : "Profile_") + profileId.ToString("N");
        options.IsInPrivateModeEnabled = isPrivate;
        return options;
    }
    bool addonsChecked, addonBusy;
    string addonMessage = "";
    readonly Dictionary<string, CoreWebView2BrowserExtension> otherAddons = [];
    bool HasAddonIds => state.ImportedExtensions.Count > 0 || state.HaramBlurId.Length != 0 ||
        state.NoMusicId.Length != 0 || state.ExtensionId.Length != 0;

    // Never start the runtime merely to show the catalogue on a fresh profile.
    // A regular page also supplies a profile, so saved settings become available
    // without requiring a second visit to a separate status panel.
    void CheckExistingAddons()
    {
        if (!addonsChecked && HasAddonIds && !quitting)
            ObserveExtensions();
    }
    void RememberExtensions(IEnumerable<CoreWebView2BrowserExtension> items)
    {
        installed = musicAddon = blurAddon = null;
        otherAddons.Clear();
        foreach (var item in items)
        {
            if (item.Id == state.ExtensionId) installed = item;
            else if (item.Id == state.HaramBlurId) blurAddon = item;
            else if (item.Id == state.NoMusicId) musicAddon = item;
            else otherAddons[item.Id] = item;
        }
        addonsChecked = true;
    }
    async void ObserveExtensions(CoreWebView2Profile? profile = null, bool force = false)
    {
        if (quitting || checkingExtension || workingOnExtension || blurBusy || musicBusy || addonBusy ||
            !force && (addonsChecked || (profile == null && !HasAddonIds))) return;
        checkingExtension = true;
        try
        {
            profile ??= (await ExtensionCore()).Profile;
            if (profile.IsInPrivateModeEnabled) return;
            var items = await profile.GetBrowserExtensionsAsync();
            if (quitting || workingOnExtension || musicBusy || blurBusy || addonBusy) return;
            RememberExtensions(items);
            if (force) addonMessage = "Status updated.";
            if (state.ExtensionId.Length > 0 && installed == null)
                extensionMessage = "This copy is missing from the profile. You can install it again.";
            if (overlay == "Extensions") ShowExtensions();
            else if (overlay == "HaramBlur") ShowHaramBlur();
            else if (overlay == "NoMusic") ShowNoMusic();
            else if (overlay == "Add-ons" && !pickingAddon) ShowAddons();
        }
        catch
        {
            addonMessage = "Could not read extension status. Check WebView2 and try Refresh.";
            if (!quitting && overlay == "Add-ons" && !pickingAddon) ShowAddons();
        }
        finally { checkingExtension = false; }
    }
    async Task<CoreWebView2> MakeExtensionView()
    {
        var env = await Engine().WaitAsync(TimeSpan.FromSeconds(20), lifetime.Token);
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
        if (core.Profile.IsInPrivateModeEnabled || !string.Equals(core.Profile.ProfileName, "Profile_" + profileId.ToString("N"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Wrong extension profile.");
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.PermissionRequested += (_, e) =>
        {
            e.SavesInProfile = false;
            e.State = CoreWebView2PermissionState.Deny;
        };
        core.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or
                CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (quitting || control != extensionView) return;
                bool returnToExtensions = overlay == "Extension options";
                if (returnToExtensions) Dismiss(false);
                CloseExtensionView();
                addonsChecked = false;
                installed = musicAddon = blurAddon = null;
                otherAddons.Clear();
                addonMessage = "Extension process stopped. Refresh to reconnect.";
                if (returnToExtensions || overlay is "Add-ons" or "Extensions" or "HaramBlur" or "NoMusic")
                    ShowAddons();
            });
        };
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.NavigationStarting += (_, e) =>
        {
            if (e.Uri == "about:blank" && activeDashboard == null) return;
            if (DashboardUri(activeDashboard, e.Uri)) dashboardNavigation = e.NavigationId;
            else e.Cancel = true;
        };
        core.NavigationCompleted += (_, e) =>
        {
            if (quitting || overlay != "Extension options" || extensionView != control || e.NavigationId != dashboardNavigation) return;
            if (e.IsSuccess && DashboardUri(activeDashboard, core.Source))
            {
                if (control.Parent is Grid parent && parent.Children.OfType<ProgressRing>().FirstOrDefault() is { } ring)
                    parent.Children.Remove(ring);
                control.Opacity = 1;
                control.IsHitTestVisible = control.IsTabStop = true;
                return;
            }
            if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
            var version = overlayVersion;
            var navigation = e.NavigationId;
            var back = dashboardBack;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (quitting || overlayVersion != version || dashboardNavigation != navigation) return;
                Dismiss(false);
                back?.Invoke();
                Notify("WebView2 could not open this extension page.");
            });
        };
        return core;
    }
    async Task<CoreWebView2> ExtensionCore()
    {
        var task = extensionReady ??= MakeExtensionView();
        try
        {
            return await task.WaitAsync(TimeSpan.FromSeconds(25), lifetime.Token);
        }
        catch
        {
            if (extensionReady == task) CloseExtensionView();
            throw;
        }
    }
    void HideDashboard()
    {
        if (extensionView == null || overlay != "Extension options")
            return;
        var v = extensionView;
        activeDashboard = null;
        dashboardBack = null;
        dashboardNavigation = 0;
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
        var (panel, body, close) = AddonPanel("uBlock Origin");
        body.Children.Add(Prose(Current.Private ? "uBlock runs in regular tabs only. This tab is private." :
            "Regular tabs  ·  " + Profile.Name, 12.5));
        if (Current.Private)
            body.Children.Add(LabelButton("Open a new regular tab", () => NewTab("", false)));
        if (extensionMessage.Length > 0) body.Children.Add(Prose(extensionMessage, 13, Warning));
        if (workingOnExtension)
        {
            body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 2 });
            body.Children.Add(Prose("Checking the extension in WebView2…", 13));
        }
        else if (installed != null)
        {
            bool active = installed.IsEnabled;
            body.Children.Add(AddonHeading(Navigation.Clean(installed.Name, 70), active ? "Enabled" : "Disabled", active ? Good : Muted));
            if (state.ExtensionEdition.Length > 0)
                body.Children.Add(Prose(state.ExtensionEdition + "  ·  WebView2", 12));
            if (active)
                body.Children.Add(LabelButton("Extension settings", () => ManageExtension("dashboard"), true));
            var toggle = LabelButton(active ? "Disable" : "Enable", () => ManageExtension(active ? "disable" : "enable"), !active);
            var remove = LabelButton("Remove from this profile…", () => { });
            remove.Click += (_, _) =>
            {
                SiftMenu menu = new();
                menu.Option("Remove extension", () => ManageExtension("remove"));
                OpenMenu(menu, remove, "Confirm");
            };
            body.Children.Add(AddonActions(toggle, remove));
        }
        else
        {
            if (!string.IsNullOrEmpty(state.ExtensionId))
            {
                body.Children.Add(Prose(state.ExtensionEdition + "  ·  Status unconfirmed", 13, Warning));
                body.Children.Add(LabelButton("Open settings", () => ManageExtension("dashboard"), true));
            }
            body.Children.Add(AddonHeading("Choose an edition"));
            body.Children.Add(Prose("Both editions come from the developer’s GitHub releases. Installing grants access to pages you visit and lets uBlock inspect and block requests.", 13));
            var choices = Stack(5);
            foreach (var release in Editions)
            {
                bool lite = release.Manifest == 3;
                if (!lite) choices.Children.Add(Rule());
                var row = GridOf([Star(), Auto]);
                row.ColumnSpacing = 8;
                var labels = row.Add(Stack(2));
                labels.Children.Add(Text(release.Name, 14, Ink, true));
                labels.Children.Add(Prose($"Manifest V{release.Manifest}  ·  {release.Version}", 12));
                var install = row.Add(LabelButton("Install", () => ManageExtension("install", release), lite), 1);
                Name(install, "Install " + release.Name);
                choices.Children.Add(row);
                choices.Children.Add(Prose(lite ? "Rule-based filtering with fewer advanced controls." :
                    "Classic uses Manifest V2. WebView2 may reject it.", 12, lite ? Muted : Warning));
            }
            body.Children.Add(new Border { Background = Tile, CornerRadius = new(11), Padding = new(13), Child = choices });
            body.Children.Add(Prose("Sift verifies each download against the version shown.", 12));
        }
        body.Children.Add(Rule());
        body.Children.Add(AddonHeading("Sift protection", state.ShieldOn ? "On" : "Off", state.ShieldOn ? Good : Muted));
        body.Children.Add(Prose(state.ShieldOn
            ? $"Sift uses {Shield.Size:N0} domain rules and hides ad slots. Pausing Sift on a site leaves uBlock unchanged."
            : "Turn on Sift’s built-in blocker in Settings. uBlock has separate controls.", 12.5));
        body.Children.Add(AddonDisclosure("About uBlock Origin", Prose(
            "An independent project by Raymond Hill and contributors. Sift doesn’t send your browsing history to the developer. The available versions are pinned to this Sift release.", 12.5)));
        Pop("Extensions", panel, close);
        CheckExistingAddons();
    }
    async void ManageExtension(string operation, ExtensionPackage? release = null)
    {
        if (workingOnExtension || quitting || addonBusy)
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
            else if (operation is "check" or "dashboard" && installed == null)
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
            else if (!quitting && overlay == "Add-ons") ShowAddons();
        }
    }
    double dashboardWidth = 1100;
    Action? dashboardBack;
    ulong dashboardNavigation;
    static bool DashboardUri(string? id, string uri) =>
        id is { Length: 32 } && id.All(c => c is >= 'a' and <= 'p') &&
        Uri.TryCreate(uri, UriKind.Absolute, out var address) &&
        address.Scheme == "chrome-extension" && address.UserInfo.Length == 0 &&
        address.IsDefaultPort && address.Host.Equals(id, StringComparison.OrdinalIgnoreCase);

    void PresentDashboard(CoreWebView2 core, CoreWebView2BrowserExtension? music = null, bool haramBlur = false)
    {
        var target = music ?? installed;
        if (target == null) return;
        if (haramBlur) OpenExtensionPage(core, target, "src/popup.html", true, ShowHaramBlur);
        else if (music != null) OpenExtensionPage(core, target, "popup.html", true, ShowNoMusic);
        else OpenExtensionPage(core, target, "dashboard.html", false, ShowExtensions);
    }
    async void WatchDashboard(int version)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(20), lifetime.Token); }
        catch (OperationCanceledException) { return; }
        if (quitting || overlayVersion != version || extensionView is not { IsHitTestVisible: false }) return;
        var back = dashboardBack;
        Dismiss(false);
        back?.Invoke();
        Notify("This extension page didn’t finish opening. Try refreshing extension status.");
    }
    void OpenExtensionPage(CoreWebView2 core, CoreWebView2BrowserExtension item, string path, bool popup, Action backTo)
    {
        if (extensionView is not { } v || quitting || !item.IsEnabled) return;
        string url = "chrome-extension://" + item.Id + "/" + path;
        if (path.Length == 0 || !DashboardUri(item.Id, url))
            throw new InvalidDataException("This extension page is unavailable.");
        activeDashboard = item.Id;
        dashboardWidth = popup ? 454 : 1100;
        dashboardBack = backTo;
        dashboardNavigation = 0;
        var panel = GridOf(null, [Auto, Star()]);
        var bar = GridOf([Auto, Star(), Auto]);
        bar.Padding = new(13, 6, 13, 6);
        bar.ColumnSpacing = 6;
        var back = bar.Add(Tool("\uE72B", "Back", () => { Dismiss(false); backTo(); }));
        bar.Add(Text(Navigation.Clean(item.Name, 70), 14, Ink, true), 1);
        bar.Add(Tool("\uE711", "Close", () => Dismiss()), 2);
        panel.Add(bar);
        root.Children.Remove(v);
        // Reusing the profile must never expose the preceding extension's UI.
        v.Opacity = 0;
        v.IsHitTestVisible = v.IsTabStop = false;
        v.Height = v.Width = double.NaN;
        panel.Add(new ProgressRing { IsActive = true, Width = 24, Height = 24, IsHitTestVisible = false }, 0, 1);
        panel.Add(v, 0, 1);
        Pop("Extension options", panel, back);
        try { core.Navigate(url); WatchDashboard(overlayVersion); }
        catch
        {
            Dismiss(false);
            backTo();
            throw;
        }
    }
}
