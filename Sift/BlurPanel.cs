namespace Sift;

internal sealed partial class BrowserWindow
{
    CoreWebView2BrowserExtension? blurAddon;
    bool blurBusy;
    string blurMessage = "";
    static string MaskScript(int mode, int detected = 0, int radius = 26) =>
        NoMusic.Resource("MediaMask.js")
            .Replace("__SIFT_COVER__", mode.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("__SIFT_DETECTED__", detected.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("__SIFT_RADIUS__", radius.ToString(System.Globalization.CultureInfo.InvariantCulture));

    int DetectionMode(PageState page) =>
        page.Tab.Private || state.DetectedMediaMode == 0 || string.IsNullOrEmpty(state.HaramBlurId) || blurAddon?.IsEnabled == false
            ? 0 : state.DetectedMediaMode;

    async Task SetMask(PageState page, bool update)
    {
        var core = page.Core;
        if (core == null || page.Disposed)
            return;
        var previous = page.MaskScriptId;
        string? replacement = null;
        var (mode, detected, radius) = (state.MediaMask, DetectionMode(page), state.MediaBlurRadius);
        if (mode == 0 && detected == 0 && previous == null)
            return;
        var script = MaskScript(mode, detected, radius);
        if (mode != 0 || detected != 0)
        {
            string key = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            if (page.Core != core)
                return;
            if ((state.MediaMask, DetectionMode(page), state.MediaBlurRadius) != (mode, detected, radius) || page.MaskScriptId != previous)
            {
                core.RemoveScriptToExecuteOnDocumentCreated(key);
                return;
            }
            replacement = key;
        }
        // Register before removing the previous cover. If registration fails,
        // the previous script still protects new navigations.
        if (previous != null) core.RemoveScriptToExecuteOnDocumentCreated(previous);
        page.MaskScriptId = replacement;
        if (update && page.Core == core && Navigation.Web(core.Source))
            await core.ExecuteScriptAsync(script);
    }

    async Task<bool> RefreshMasks()
    {
        try
        {
            // A sleeping or unresponsive renderer must not lock the settings panel.
            await Task.WhenAll(pages.Values.ToArray().Select(page => SetMask(page, true)))
                .WaitAsync(TimeSpan.FromSeconds(4), lifetime.Token);
            return true;
        }
        catch { return false; }
    }

    void ShowHaramBlur()
    {
        var (panel, body, close) = AddonPanel("HaramBlur");
        AddMediaOptions(body);
        body.Children.Add(Rule());
        string status = ReportedState(blurAddon, state.HaramBlurId, "Not installed");
        body.Children.Add(AddonHeading("Detection extension", status, status == "Enabled" ? Good : Muted));
        if (blurMessage.Length > 0)
            body.Children.Add(Prose(blurMessage, 13, Accent));
        if (blurBusy)
            body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 2 });
        else if (blurAddon == null)
        {
            if (!string.IsNullOrEmpty(state.HaramBlurId))
            {
                body.Children.Add(LabelButton("Open detection settings", () => BlurAction("popup"), true));
                body.Children.Add(LabelButton("Check extension status", () => BlurAction("check")));
            }
            else
            {
                body.Children.Add(Prose("From alganzory’s GitHub project. Can read and change HTTP and HTTPS pages, store data, add context menus and use offscreen documents. May fetch models from jsDelivr and open a setup page.", 12.5));
                body.Children.Add(LabelButton("Install HaramBlur", () => BlurAction("install"), true));
            }
        }
        else
        {
            bool on = blurAddon.IsEnabled;
            if (on)
                body.Children.Add(LabelButton("Open detection settings", () => BlurAction("popup"), true));
            var toggle = LabelButton(on ? "Disable extension" : "Enable extension", () => BlurAction(on ? "disable" : "enable"), !on);
            var remove = LabelButton("Remove extension", () => { });
            remove.Click += (_, _) =>
            {
                var confirm = new SiftMenu();
                confirm.Option("Unregister from this profile", () => BlurAction("remove"));
                OpenMenu(confirm, remove, "Confirm");
            };
            body.Children.Add(AddonActions(toggle, remove));
        }
        body.Children.Add(Prose("Detection can miss content. Some Chrome features may be unavailable in WebView2.", 12));
        if (Current.Private)
            body.Children.Add(RowLink("\uE77B", "New regular tab", "Ctrl+N", () => NewTab("", false)));
        body.Children.Add(AddonDisclosure("How blocking works", Prose(
            $"HaramBlur {HaramBlur.Version} by alganzory identifies media in regular tabs. Detected items set to Block get a black cover, including pending items marked by Blurry Start. Sift’s All media block also stops new requests in regular and private tabs.", 12.5)));
        body.Children.Add(RowLink("\uE946", "Sources and licenses", "", ShowNotices));
        Pop("HaramBlur", panel, close);
        CheckExistingAddons();
    }

    async void BlurAction(string action)
    {
        if (blurBusy || quitting)
            return;
        if (addonBusy)
        {
            Notify("Finish the current extension change first.");
            return;
        }
        blurBusy = true;
        blurMessage = "";
        ShowHaramBlur();
        try
        {
            var core = await ExtensionCore();
            var profile = core.Profile;
            blurAddon = (await profile.GetBrowserExtensionsAsync()).FirstOrDefault(x => x.Id == state.HaramBlurId);
            if (blurAddon == null && action == "install")
            {
                var token = lifetime.Token;
                var directory = Profiles.DirectoryFor(profileId);
                string path = HaramBlur.Folder(directory);
                if (HaramBlur.Available(directory))
                    await Task.Run(() => HaramBlur.CheckFiles(path), token);
                else
                {
                    var bytes = await HaramBlur.Fetch(token);
                    path = await Task.Run(() => HaramBlur.Import(bytes, directory), token);
                }
                token.ThrowIfCancellationRequested();
                var added = await profile.AddBrowserExtensionAsync(path);
                state.HaramBlurId = added.Id;
                Save();
                blurAddon = (await profile.GetBrowserExtensionsAsync()).FirstOrDefault(x => x.Id == added.Id);
                blurMessage = blurAddon?.IsEnabled == true ? "Reload regular tabs to use HaramBlur." : "WebView2 did not confirm activation.";
            }
            else if (blurAddon == null)
            {
                state.HaramBlurId = "";
                Save();
                blurMessage = "No registered copy found in this profile.";
            }
            else if (action == "popup" && blurAddon.IsEnabled && overlay == "HaramBlur")
                PresentDashboard(core, blurAddon, true);
            else if (action == "remove")
            {
                await blurAddon.RemoveAsync();
                blurAddon = null;
                state.HaramBlurId = "";
                Save(true);
                blurMessage = "Extension unregistered. The verified files remain in this profile.";
            }
            else if (action is "enable" or "disable")
            {
                await blurAddon.EnableAsync(action == "enable");
                blurMessage = "Reload regular tabs to apply this change.";
            }
            if (!quitting && state.DetectedMediaMode != 0 && !await RefreshMasks())
                blurMessage = "Some tabs could not update. Reopen those tabs.";
        }
        catch (Exception e)
        {
            blurMessage = e switch
            {
                InvalidDataException => "File verification failed. The extension was not installed.",
                HttpRequestException => "Could not reach the developer download.",
                OperationCanceledException => "HaramBlur download cancelled.",
                _ => "WebView2 could not complete the request (0x" + e.HResult.ToString("X8") + "). Sift media cover is available separately."
            };
        }
        finally
        {
            blurBusy = false;
            if (!quitting && overlay == "HaramBlur")
                ShowHaramBlur();
            else if (!quitting && overlay == "Add-ons") ShowAddons();
        }
    }
}
