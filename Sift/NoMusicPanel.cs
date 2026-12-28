using System.Text.Json;

namespace Sift;

internal sealed partial class BrowserWindow
{
    const string AppleFamily = "AppleInc.iCloud_nzyj5cx40ttqa";
    const string PasswordsID = AppleFamily + "!iCloudPasswords";
    async void OpenPasswords()
    {
        Dismiss(false);
        try
        {
            // Only launch the signed Apple package registered by Windows.
            // No credentials, clipboard state, current URL or app data are exchanged.
            var pm = new Windows.Management.Deployment.PackageManager();
            foreach (var package in pm.FindPackagesForUser("", AppleFamily))
            {
                if (package.Id.FamilyName != AppleFamily || package.IsFramework || package.IsResourcePackage)
                    continue;
                var entries = await package.GetAppListEntriesAsync();
                var passwords = entries.FirstOrDefault(e => e.AppUserModelId == PasswordsID);
                if (passwords != null && await passwords.LaunchAsync())
                    return;
            }
        }
        catch (Exception ex) { App.TraceCheck("Password app discovery " + ex.HResult); }
        try
        {
            // The Windows shell resolves this fixed AppUserModelID on older installations.
            var info = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false };
            info.ArgumentList.Add("shell:AppsFolder\\" + PasswordsID);
            using var opened = System.Diagnostics.Process.Start(info);
            if (opened != null)
                return;
        }
        catch { }
        Notify("Could not open iCloud Passwords. Check iCloud for Windows in the Start menu.");
    }

    string musicMessage = "";
    bool musicBusy;
    CoreWebView2BrowserExtension? musicAddon;
    string MusicDirectory => Profiles.DirectoryFor(profileId);

    void ShowNoMusic()
    {
        var panel = GridOf(null, [Auto, Star()]);
        var title = GridOf([Star(), Auto]);
        title.Padding = new(20, 14, 13, 8);
        title.Add(Text("NoMusic", 20, Ink, true));
        var close = title.Add(Tool("\uE711", "Close", () => Dismiss()), 1);
        panel.Add(title);
        var body = Stack(12);
        body.Margin = new(20, 8, 20, 24);
        panel.Add(Scroller(body), 0, 1);
        body.Children.Add(Text("Watch Any Video Without Background Music", 14, Ink, true));
        body.Children.Add(Prose("From NoMusic contributors · Version " + NoMusic.Version + " · ISC license", 12));
        body.Children.Add(Prose("Reduce background music and keep speech audible. Processing stays in this tab. No microphone or cloud audio service is used.", 13));
        if (!string.IsNullOrEmpty(musicMessage))
            body.Children.Add(Prose(musicMessage, 13, Accent));
        if (musicBusy)
        {
            body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 2 });
            body.Children.Add(Prose("Checking NoMusic…", 13));
        }
        else if (!NoMusic.Available(MusicDirectory))
        {
            body.Children.Add(LabelButton("Get NoMusic", () => MusicAction("get"), true));
            body.Children.Add(Prose("Downloads the developer’s open-source package from GitHub and verifies the files before saving them to this profile. Downloading does not grant tab-capture access.", 12));
        }
        else
        {
            body.Children.Add(Rule());
            body.Children.Add(Text("Local player filter", 15, Ink, true));
            var page = pages.GetValueOrDefault(Current.Id);
            if (page?.Core == null || page.TextMode || Current.IsBlank)
            {
                body.Children.Add(Prose("Open a full web page, start a video, then press Ctrl+Alt+F to return here.", 13));
            }
            else if (page.FilteringAudio)
            {
                body.Children.Add(Prose("The local filter was started for this player. Stop it before switching modes.", 13));
                body.Children.Add(LabelButton("Stop filtering", () => MusicAction("stop"), true));
            }
            else
            {
                body.Children.Add(Prose("Start the video, then choose a model. This adapts NoMusic to one player on the current page, including private tabs.", 13));
                body.Children.Add(LabelButton("Filter this player", () => MusicAction("standard"), true));
                body.Children.Add(LabelButton("Use the lighter model", () => MusicAction("lite")));
            }
            body.Children.Add(Prose("The local filter uses mono audio. It can affect voices and may leave some music. Protected media, cross-origin players, embedded frames and some sites may be incompatible. Reloading ends the local filter.", 12));
            body.Children.Add(Rule());
            body.Children.Add(Text("Original Chrome extension", 15, Ink, true));
            body.Children.Add(Prose("Optional for regular tabs. The extension requests tab capture, active tab, tabs, scripting, offscreen documents and storage. WebView2 may lack Chrome’s tab capture or toolbar support. Use one audio mode at a time.", 12));
            if (musicAddon == null)
            {
                if (!string.IsNullOrEmpty(state.NoMusicId))
                    body.Children.Add(LabelButton("Check extension status", () => MusicAction("check")));
                else
                    body.Children.Add(LabelButton("Install original extension", () => MusicAction("install")));
            }
            else
            {
                bool enabled = musicAddon.IsEnabled;
                body.Children.Add(Prose(enabled ? "WebView2 reports the extension enabled. This does not confirm audio capture." : "Extension disabled.", 12));
                if (enabled)
                    body.Children.Add(LabelButton("Open original controls", () => MusicAction("popup")));
                body.Children.Add(LabelButton(enabled ? "Disable extension" : "Enable extension", () => MusicAction(enabled ? "disable" : "enable")));
                var remove = LabelButton("Remove extension", () => { });
                remove.Click += (_, _) =>
                {
                    var prompt = new MenuFlyout();
                    prompt.Option("Unregister and keep local filter", () => MusicAction("remove"));
                    prompt.ShowMenu(remove);
                };
                body.Children.Add(remove);
            }
        }
        body.Children.Add(Rule());
        body.Children.Add(RowLink("\uE946", "Sources and licenses", "", ShowNotices));
        Pop("NoMusic", panel, close);
    }

    async void MusicAction(string operation)
    {
        if (musicBusy || quitting)
            return;
        var page = pages.GetValueOrDefault(Current.Id);
        musicBusy = true;
        musicMessage = "";
        ShowNoMusic();
        try
        {
            if (operation == "get")
            {
                var archive = await NoMusic.Fetch(lifetime.Token);
                var path = MusicDirectory;
                await Task.Run(() => NoMusic.Import(archive, path), lifetime.Token);
                musicMessage = "Verified all " + NoMusic.FileCount + " files. Play a video and choose Filter this player.";
                return;
            }
            if (operation is "standard" or "lite" or "stop")
            {
                if (page?.Core == null || page.TextMode)
                {
                    musicMessage = "Open a full web page first.";
                    return;
                }
                await FilterPlayer(page, operation);
                return;
            }
            var profileCore = await ExtensionCore();
            var profile = profileCore.Profile;
            var addons = await profile.GetBrowserExtensionsAsync();
            musicAddon = addons.FirstOrDefault(i => i.Id == state.NoMusicId);
            if (operation == "install" && musicAddon == null)
            {
                string path = NoMusic.Folder(MusicDirectory);
                await Task.Run(() => NoMusic.CheckFiles(path), lifetime.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                var added = await profile.AddBrowserExtensionAsync(path);
                state.NoMusicId = added.Id;
                Save();
                musicAddon = (await profile.GetBrowserExtensionsAsync()).FirstOrDefault(i => i.Id == added.Id);
                if (musicAddon == null || !musicAddon.IsEnabled)
                    musicMessage = "WebView2 did not confirm activation.";
            }
            else if (musicAddon == null)
            {
                musicMessage = "WebView2 did not find an installed copy. The local player filter remains available.";
                state.NoMusicId = "";
                Save();
            }
            else if (operation == "remove")
            {
                await musicAddon.RemoveAsync();
                state.NoMusicId = "";
                musicAddon = null;
                Save(true);
                musicMessage = "Unregistered the extension. Local player controls remain available.";
            }
            else if (operation is "enable" or "disable")
                await musicAddon.EnableAsync(operation == "enable");
            else if (operation == "popup" && musicAddon.IsEnabled && overlay == "NoMusic")
                PresentDashboard(profileCore, musicAddon);
        }
        catch (Exception e)
        {
            musicMessage = e switch
            {
                InvalidDataException => "The package did not pass verification. No new code was enabled.",
                OperationCanceledException => "NoMusic timed out.",
                HttpRequestException => "The developer download was unavailable. Try again later.",
                _ => "NoMusic could not complete that operation (0x" + e.HResult.ToString("X8") + "). Check the current player and the WebView2 runtime."
            };
        }
        finally
        {
            musicBusy = false;
            if (!quitting && overlay == "NoMusic")
                ShowNoMusic();
            else if (!quitting && musicMessage != "")
                Notify(musicMessage);
        }
    }

    async Task FilterPlayer(PageState page, string mode)
    {
        var core = page.Core!;
        ulong id = page.NavigationId;
        bool SamePage() => !quitting && !page.Disposed && page.Core == core && page.NavigationId == id;
        const string status = "window[Symbol.for('sift.NoMusic.v2')]?.status ?? 'error'";
        const string stop = "window[Symbol.for('sift.NoMusic.v2')]?.stop?.() ?? 'off'";
        async Task<string> Run(string script)
        {
            string raw = await core.ExecuteScriptAsync(script).AsTask().WaitAsync(TimeSpan.FromSeconds(10), lifetime.Token);
            return raw.Length <= 80 ? JsonSerializer.Deserialize<string>(raw) ?? "error" : "error";
        }
        var profilePath = MusicDirectory;
        string script = mode == "stop" ? stop : await Task.Run(() => NoMusic.Player(profilePath, mode == "lite"), lifetime.Token);
        if (!SamePage() || page.Tab != Current)
        {
            musicMessage = "The selected page changed. Try again.";
            return;
        }
        string result = await Run(script);
        for (int i = 0; i < 50 && SamePage() && result is "starting" or "waiting"; i++)
        {
            await Task.Delay(160, lifetime.Token);
            if (!SamePage())
                break;
            result = await Run(status);
            if (result == "waiting" && i > 10)
                break;
        }
        if (!SamePage())
        {
            musicMessage = "The page changed. Select the new player.";
            return;
        }
        if (result == "starting")
        {
            await Run(stop);
            result = "error";
        }
        page.FilteringAudio = result is "on" or "waiting";
        musicMessage = result switch
        {
            "on" => "Audio frames are passing through the local filter.",
            "waiting" => "Filter connected. Press play or tap the player to start audio.",
            "off" => "Local filtering is off.",
            "protected" or "cross-origin" => "This player cannot be processed locally. Its audio was left alone.",
            "no-player" => "Start a video on this page, then try again.",
            _ => "Filtering could not start here. Use a normal HTTPS player. Reload to restore the original page."
        };
    }
}
