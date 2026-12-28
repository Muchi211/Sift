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

    bool? musicFiles;
    bool MusicReady => musicFiles ??= NoMusic.Available(MusicDirectory);
    bool MusicEnabled => state.AutoNoMusic && MusicReady;
    string MusicModel => state.NoMusicLite ? "Lite" : "Standard";
    string MusicSummary() => !MusicReady ? "Set up" : !state.AutoNoMusic ? "Off" :
        pages.GetValueOrDefault(Here.Active)?.MusicStatus == "on" ? "Filtering" : "Always on";
    string MusicSubtitle() => MusicReady ? MusicModel + " · Local audio" : "Reduce background music";
    const string MusicRead = "window[Symbol.for('sift.NoMusic.v2')]?.status ?? 'missing'";
    const string MusicStop = "window[Symbol.for('sift.NoMusic.v2')]?.stop?.() ?? 'off'";
    const string MusicProbe = "document.querySelector('video,audio') ? 'media' : 'no-player'";
    Task<string>? localModel;
    bool cachedLite;

    // The app never trusts a script result as a URL, command or file name.
    // No browser permissions, host objects or message channels are enabled.
    async Task<string> MusicScript(CoreWebView2 core, string script)
    {
        var raw = await core.ExecuteScriptAsync(script).AsTask().WaitAsync(TimeSpan.FromSeconds(10), lifetime.Token);
        if (raw.Length > 60) return "error";
        var code = JsonSerializer.Deserialize<string>(raw);
        return code switch
        {
            "off" or "missing" or "media" or "no-player" or "waiting" or "gesture" or "starting" or "on" or
            "protected" or "cross-origin" or "in-use" or "unsupported" or "sample-rate" or "csp" or
            "module" or "wasm" or "timeout" or "error" => code,
            _ => "error"
        };
    }
    void QueueMusic(PageState page)
    {
        if (quitting || page.Disposed || page.Core == null || page.TextMode || page.Sleeping ||
            page.MusicPending || page.MusicAttached || !MusicEnabled) return;
        _ = SyncMusic(page);
    }
    // A native audio event catches players inserted after navigation. Only
    // transfer the verified model into a tab that can use it, once per document.
    async Task SyncMusic(PageState page, bool force = false)
    {
        var core = page.Core;
        if (quitting || page.Disposed || core == null || page.TextMode || !Navigation.Web(core.Source)) return;
        bool enabled = MusicEnabled, lite = state.NoMusicLite;
        int epoch = ++page.MusicEpoch;
        bool CurrentDocument() => !quitting && !page.Disposed && core == page.Core && page.MusicEpoch == epoch;
        bool wasAttached = page.MusicAttached;
        page.MusicPending = true;
        try
        {
            if (!enabled)
            {
                page.MusicStatus = "off";
                if (wasAttached)
                {
                    string stopped = await MusicScript(core, MusicStop);
                    if (!CurrentDocument()) return;
                    page.MusicAttached = stopped != "off";
                    if (page.MusicAttached) page.MusicStatus = "stop-failed";
                }
                return;
            }
            if (page.Sleeping && !wasAttached) return;
            if (!wasAttached && !force && !page.Playing && !Shield.YouTubeHost(page.SiteHost))
            {
                var found = await MusicScript(core, MusicProbe);
                if (!CurrentDocument()) return;
                if (found != "media" && !page.Playing) { page.MusicStatus = "no-player"; return; }
            }
            if (!CurrentDocument()) return;
            page.MusicStatus = "starting";
            if (localModel == null || localModel.IsFaulted || cachedLite != lite)
            {
                cachedLite = lite;
                var path = MusicDirectory;
                localModel = Task.Run(() => NoMusic.Player(path, lite), lifetime.Token);
            }
            var script = await localModel;
            if (!CurrentDocument() || !MusicEnabled || state.NoMusicLite != lite) return;
            page.MusicAttached = true;
            var result = await MusicScript(core, script);
            if (!CurrentDocument()) return;
            page.MusicStatus = result;
            if (result is "missing" or "off") page.MusicAttached = false;
            await ReadMusicStatus(page);
        }
        catch (Exception ex)
        {
            if (CurrentDocument())
                page.MusicStatus = !enabled ? "stop-failed" : ex is InvalidDataException or IOException ?
                    "files" : ex is TimeoutException ? "timeout" : "error";
        }
        finally { if (CurrentDocument()) page.MusicPending = false; }
    }
    async Task ReadMusicStatus(PageState page)
    {
        if (quitting || page.Disposed || page.Sleeping || page.Core is not { } core ||
            !page.MusicAttached || !MusicEnabled) return;
        int epoch = page.MusicEpoch;
        try
        {
            var result = await MusicScript(core, MusicRead);
            if (quitting || page.Disposed || core != page.Core || epoch != page.MusicEpoch) return;
            if (result == "missing")
            {
                page.MusicAttached = false;
                if (page.MusicStatus is "starting" or "on" or "waiting") page.MusicStatus = "error";
            }
            else page.MusicStatus = result;
        }
        catch { if (page.MusicEpoch == epoch) page.MusicStatus = "error"; }
    }
    void SetMusic(bool enabled, bool lite)
    {
        bool change = enabled != state.AutoNoMusic || lite != state.NoMusicLite;
        state.AutoNoMusic = enabled;
        state.NoMusicLite = lite;
        if (change || !enabled) localModel = null;
        Save();
        if (MusicReady)
        {
            foreach (var page in pages.Values.ToArray())
            {
                if (!enabled && !page.MusicAttached && !page.MusicPending) { page.MusicStatus = "off"; continue; }
                _ = SyncMusic(page);
            }
        }
    }

    (string Label, string Description) AudioState(PageState? p)
    {
        if (!MusicReady) return ("Set up", "Get the verified audio models once for this profile.");
        if (p?.MusicStatus == "stop-failed") return ("Check player", "Reload this tab to restore the original sound.");
        if (!MusicEnabled) return ("Off", "Original audio plays. Turn on to filter supported players automatically.");
        if (p?.Core == null || p.TextMode || p.Tab.Local || p.Tab.IsBlank)
            return ("Ready", "Play a video on a full web page. The filter starts automatically.");
        return p.MusicStatus switch
        {
            "on" => ("Filtering", "Both local audio stages are processing this player."),
            "waiting" => ("Waiting", "Resume playback. The filter reconnects automatically."),
            "gesture" => ("Tap play", "Click the player to let the site start audio."),
            "starting" => ("Starting", "Preparing the audio filter on this device…"),
            "no-player" or "off" => ("Ready", "Waiting for a supported video or audio player."),
            "cross-origin" => ("Unavailable", "The player loads audio from a different site without audio access."),
            "in-use" => ("Unavailable", "This player already has its own audio processing."),
            "protected" => ("Unavailable", "Protected media and live input streams cannot be filtered."),
            "csp" => ("Site restriction", "This site restricts local audio processing. Try the original video page."),
            "unsupported" or "sample-rate" => ("Unavailable", "This player needs a secure page and 48 kHz Web Audio support."),
            "files" => ("File check failed", "The saved files are missing or changed. Verify the NoMusic installation."),
            "wasm" => ("Model error", "The audio model did not load. Try Lite or reload this page."),
            "module" => ("Audio unavailable", "The page did not load the audio processor. Open the video on its own site."),
            "timeout" => ("Timed out", "Start playback and try again. The audio processor did not respond."),
            _ => ("Check player", "Open the video directly, start playback and retry the filter.")
        };
    }

    void ShowNoMusic()
    {
        if (quitting) return;
        var (panel, body, close) = AddonPanel("NoMusic");
        var page = pages.GetValueOrDefault(Here.Active);
        var card = GridOf([Auto, Star(), Auto], [Auto, Auto]);
        card.ColumnSpacing = 11;
        card.RowSpacing = 9;
        card.Padding = new(13);
        card.Background = Tile;
        card.CornerRadius = new(13);
        card.BorderBrush = Line;
        card.BorderThickness = new(1);
        card.Add(new Border { Background = Ground, CornerRadius = new(9), Width = 34, Height = 34,
            Child = Icon("\uE767", 17, Accent) });
        var titles = card.Add(Stack(1), 1);
        var title = Text("", 13.5, Ink, true);
        titles.Children.Add(title);
        titles.Children.Add(Text("Local audio · " + MusicModel, 11.5, Muted));
        var status = card.Add(Text("", 12, Good, true), 2);
        var description = card.Add(Prose("", 12.5), 0, 1, 3);
        body.Children.Add(card);

        var modes = GridOf([Star(), Star()]);
        modes.ColumnSpacing = 4;
        modes.Padding = new(4);
        modes.CornerRadius = new(12);
        modes.Background = SideFill;
        Button Mode(string label, bool lite, int column)
        {
            bool selected = state.NoMusicLite == lite;
            var button = modes.Add(Clickable(Text(label, 13, selected ? Accent : Muted, selected), label, () =>
            {
                if (musicBusy || state.NoMusicLite == lite) return;
                musicMessage = "";
                SetMusic(state.AutoNoMusic, lite);
                ShowNoMusic();
            }, 34, false), column);
            button.Background = selected ? Ground : Clear;
            button.BorderBrush = selected ? ShellEdge : Clear;
            button.BorderThickness = new(1);
            button.CornerRadius = new(9);
            button.IsEnabled = !musicBusy;
            AutomationProperties.SetItemStatus(button, selected ? "Selected" : "");
            return button;
        }
        body.Children.Add(AddonHeading("Audio model", MusicEnabled ? "Always on" : MusicReady ? "Off" : "", MusicEnabled ? Good : Muted));
        Mode("Lite", true, 0);
        Mode("Standard", false, 1);
        body.Children.Add(modes);
        body.Children.Add(Prose(state.NoMusicLite ? "Lower CPU use for longer videos." : "Stronger background reduction for speech.", 12));
        if (musicBusy) body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 2 });
        var power = LabelButton(musicBusy ? "Working…" : !MusicReady ? "Get NoMusic and turn on" :
            state.AutoNoMusic ? "Turn off" : "Turn on", () =>
        {
            if (!MusicReady) { MusicAction("get"); return; }
            musicMessage = "";
            SetMusic(!state.AutoNoMusic, state.NoMusicLite);
            ShowNoMusic();
        }, !MusicEnabled);
        power.Height = 39;
        power.CornerRadius = new(10);
        power.IsEnabled = !musicBusy && !addonBusy;
        body.Children.Add(power);
        var retry = LabelButton("Retry this player", () =>
        {
            if (page == null || page.MusicPending) return;
            _ = SyncMusic(page, true);
        });
        body.Children.Add(retry);
        if (musicMessage.Length > 0) body.Children.Add(Prose(musicMessage, 12.5, Accent));
        if (!MusicReady)
            body.Children.Add(Prose("Downloads NoMusic from the developer’s GitHub repository and verifies its files. No tab capture or microphone access.", 12));
        else
            body.Children.Add(Prose("Remembers your choice across restarts. Applies in this profile’s regular and private web tabs.", 12));

        void Update()
        {
            var view = AudioState(page);
            title.Text = page?.Tab.Private == true ? "Private tab" :
                page == null || page.Tab.IsBlank || page.Tab.Local ? "No active player" : Navigation.Clean(page.Tab.Label, 80);
            status.Text = view.Label;
            bool failed = view.Label is not ("Filtering" or "Ready" or "Waiting" or "Starting" or "Off" or "Set up");
            status.Foreground = view.Label == "Filtering" ? Good : failed ? Warning : Muted;
            description.Text = view.Description;
            retry.Visible(MusicEnabled && page?.Core != null && failed && page.MusicStatus is not ("cross-origin" or "protected" or "in-use" or "unsupported" or "csp" or "files"));
            retry.IsEnabled = !musicBusy && page?.MusicPending == false;
        }
        Update();
        // Poll the short state string only while a user is looking at this panel.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        bool reading = false;
        async void Tick(object? sender, object args)
        {
            if (reading || page == null || quitting || !panel.IsLoaded || sheet.Child != panel) return;
            reading = true;
            try
            {
                if (!page.MusicPending) await ReadMusicStatus(page);
                if (!quitting && sheet.Child == panel) Update();
            }
            finally { reading = false; }
        }
        timer.Tick += Tick;
        panel.Loaded += (_, _) =>
        {
            if (MusicEnabled && sheet.Child == panel && page != null)
            {
                QueueMusic(page);
                timer.Start();
                Tick(null, EventArgs.Empty);
            }
        };
        panel.Unloaded += (_, _) => timer.Stop();

        body.Children.Add(Rule());
        var details = Stack(8);
        details.Children.Add(Prose("NoMusic " + NoMusic.Version + " · ISC license. Speech enhancement runs locally in mono. Some music may remain, and voices can change.", 12));
        details.Children.Add(Prose("One player per web tab. Protected content, embedded players and sites that restrict audio processing may be unavailable.", 12));
        details.Children.Add(RowLink("\uE946", "Sources and licenses", "", ShowNotices));
        body.Children.Add(AddonDisclosure("How it works", details));
        if (MusicReady || state.NoMusicId.Length != 0)
        {
            var advanced = Stack(8);
            advanced.Children.Add(Prose("Optional for regular tabs. Requests tab capture, active tab, tabs, scripting, offscreen documents and storage. WebView2 may lack tab capture. Turn off local filtering before using the original controls.", 12));
            if (musicAddon == null && state.NoMusicId.Length == 0)
                advanced.Children.Add(LabelButton("Install original extension", () => MusicAction("install")));
            else
            {
                if (musicAddon == null || musicAddon.IsEnabled)
                {
                    var open = LabelButton("Open original controls", () => MusicAction("popup"));
                    open.IsEnabled = !MusicEnabled;
                    advanced.Children.Add(open);
                }
                if (musicAddon != null)
                {
                    bool enabled = musicAddon.IsEnabled;
                    advanced.Children.Add(LabelButton(enabled ? "Disable extension" : "Enable extension", () => MusicAction(enabled ? "disable" : "enable")));
                    var remove = LabelButton("Remove extension", () => { });
                    remove.Click += (_, _) =>
                    {
                        var prompt = new SiftMenu();
                        prompt.Option("Unregister and keep local filter", () => MusicAction("remove"));
                        OpenMenu(prompt, remove, "Confirm");
                    };
                    advanced.Children.Add(remove);
                }
            }
            body.Children.Add(AddonDisclosure("Original Chrome extension", advanced));
        }
        Pop("NoMusic", panel, close);
        CheckExistingAddons();
    }

    async void MusicAction(string operation)
    {
        if (musicBusy || quitting || addonBusy)
            return;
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
                musicFiles = true;
                SetMusic(true, state.NoMusicLite);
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
            else if (!quitting && overlay == "Add-ons") ShowAddons();
            else if (!quitting && musicMessage != "")
                Notify(musicMessage);
        }
    }

}
