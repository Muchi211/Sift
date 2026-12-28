namespace Sift;

internal sealed partial class BrowserWindow
{
    CoreWebView2BrowserExtension? blurAddon;
    bool blurBusy;
    string blurMessage = "";
    static string MaskScript(int mode) => NoMusic.Resource("MediaMask.js").Replace("__SIFT_COVER__", mode.ToString(System.Globalization.CultureInfo.InvariantCulture));

    async Task SetMask(PageState page, int mode, bool update)
    {
        var core = page.Core;
        if (core == null || page.Disposed)
            return;
        if (page.MaskScriptId != null)
        {
            core.RemoveScriptToExecuteOnDocumentCreated(page.MaskScriptId);
            page.MaskScriptId = null;
        }
        var script = MaskScript(mode);
        if (mode > 0)
        {
            string key = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            if (page.Core != core)
                return;
            if (state.MediaMask != mode || page.MaskScriptId != null)
            {
                core.RemoveScriptToExecuteOnDocumentCreated(key);
                return;
            }
            page.MaskScriptId = key;
        }
        if (update && page.Core == core && Navigation.Web(core.Source))
            await core.ExecuteScriptAsync(script);
    }

    async void ChangeMask(int mode)
    {
        if (blurBusy || state.MediaMask == mode)
            return;
        state.MediaMask = mode;
        Save();
        blurBusy = true;
        blurMessage = "";
        ShowHaramBlur();
        int failures = 0;
        foreach (var page in pages.Values.ToArray())
        {
            if (quitting)
                return;
            try
            {
                await SetMask(page, mode, true);
            }
            catch { failures++; }
        }
        blurBusy = false;
        blurMessage = failures == 0 ? "Reload open pages to update embedded frames." : "Some tabs could not update. Reopen those tabs.";
        if (!quitting && overlay == "HaramBlur")
            ShowHaramBlur();
    }

    void ShowHaramBlur()
    {
        var panel = GridOf(null, [Auto, Star()]);
        var title = GridOf([Star(), Auto]);
        title.Padding = new(20, 14, 13, 8);
        title.Add(Text("HaramBlur", 20, Ink, true));
        var close = title.Add(Tool("\uE711", "Close", () => Dismiss()), 1);
        panel.Add(title);
        var body = Stack(12);
        body.Margin = new(20, 8, 20, 24);
        panel.Add(Scroller(body), 0, 1);
        body.Children.Add(Text("Automatic detection", 15, Ink, true));
        body.Children.Add(Prose("HaramBlur " + HaramBlur.Version + " by alganzory checks images and videos on regular tabs. Detection can miss content. WebView2 may lack required Chrome features.", 13));
        if (blurMessage.Length > 0)
            body.Children.Add(Prose(blurMessage, 13, Accent));
        if (blurBusy)
            body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 2 });
        else if (blurAddon == null)
        {
            if (!string.IsNullOrEmpty(state.HaramBlurId))
                body.Children.Add(LabelButton("Check extension status", () => BlurAction("check")));
            else
            {
                body.Children.Add(Prose("Install from the developer’s GitHub project. The extension can read and change HTTP and HTTPS pages, use storage, context menus and offscreen documents. It may fetch models from jsDelivr and open a setup page.", 12));
                body.Children.Add(LabelButton("Install HaramBlur", () => BlurAction("install"), true));
            }
        }
        else
        {
            bool on = blurAddon.IsEnabled;
            body.Children.Add(Prose(on ? "WebView2 reports it enabled. Check the effect on the page." : "Extension disabled.", 12));
            if (on)
                body.Children.Add(LabelButton("Open original controls", () => BlurAction("popup")));
            body.Children.Add(LabelButton(on ? "Disable extension" : "Enable extension", () => BlurAction(on ? "disable" : "enable")));
            var remove = LabelButton("Remove extension", () => { });
            remove.Click += (_, _) =>
            {
                var confirm = new MenuFlyout();
                confirm.Option("Unregister from this profile", () => BlurAction("remove"));
                confirm.ShowMenu(remove);
            };
            body.Children.Add(remove);
        }
        if (Current.Private)
            body.Children.Add(RowLink("\uE77B", "New regular tab", "Ctrl+N", () => NewTab("", false)));
        body.Children.Add(Rule());
        body.Children.Add(Text("Sift media cover", 15, Ink, true));
        body.Children.Add(Prose("An independent option for private and regular tabs. Blurs or hides common images and videos without identifying people. Some site backgrounds and players can remain visible.", 12));
        string[] options = ["Off", "Blur media", "Hide media"];
        var pick = new ComboBox { ItemsSource = options, SelectedIndex = state.MediaMask, IsEnabled = !blurBusy, HorizontalAlignment = H.Stretch };
        Name(pick, "Sift media cover", false);
        pick.SelectionChanged += (_, _) => { if (pick.SelectedIndex is >= 0 and <= 2) ChangeMask(pick.SelectedIndex); };
        body.Children.Add(pick);
        body.Children.Add(RowLink("\uE946", "Sources and licenses", "", ShowNotices));
        Pop("HaramBlur", panel, close);
    }

    async void BlurAction(string action)
    {
        if (blurBusy || quitting)
            return;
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
        }
    }
}
