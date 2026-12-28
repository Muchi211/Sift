using Windows.Storage.Pickers;

namespace Sift;

internal sealed partial class BrowserWindow
{
    static Version InstalledVersion => new(typeof(App).Assembly.GetName().Version!.ToString(3));
    bool verifyingUpdate;
    Version? githubVersion, readyVersion;
    string? updateZip;
    string? internalDownload;
    bool launchingSetup;
    void ReviewSetup(string path)
    {
        if (verifyingUpdate || pendingVersion != null || requestingVersion || launchingSetup)
        {
            ShowUpdates();
            return;
        }
        ShowUpdates();
        _ = VerifyPackage(path);
    }
    void ReleaseInternalZip()
    {
        var path = internalDownload;
        internalDownload = null;
        if (path == null) return;
        // Only reclaim files generated in this instance's private update directory.
        // A manually chosen ZIP and a user's Downloads folder are never touched.
        try
        {
            File.Delete(path);
            Directory.Delete(Path.GetDirectoryName(path)!, false);
        }
        catch { }
    }
    string updateNote = "";

    void ShowUpdates()
    {
        var panel = GridOf(null, [Auto, Star()]);
        var title = GridOf([Star(), Auto]);
        title.Padding = new(20, 14, 13, 8);
        title.Add(Text("Updates", 20, Ink, true));
        var close = title.Add(Tool("\uE711", "Close", () => Dismiss()), 1);
        panel.Add(title);
        var body = Stack(12);
        body.Margin = new(20, 8, 20, 24);
        panel.Add(Scroller(body), 0, 1);
        body.Children.Add(Text("Sift " + InstalledVersion + "  ·  Windows x64", 15, Ink, true));
        if (updateNote.Length > 0)
            body.Children.Add(Prose(updateNote, 13, Accent));
        if (requestingVersion)
        {
            body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 2 });
            body.Children.Add(LabelButton("Cancel check", () => { StopUpdateDownload(); updateNote = "Check cancelled."; ShowUpdates(); }));
        }
        else if (pendingVersion != null)
        {
            updateProgress = Prose(TransferLabel(updateReceived), 13);
            body.Children.Add(updateProgress);
            body.Children.Add(transferMeter = new ProgressBar { Minimum = 0, Maximum = 100, IsIndeterminate = true, Height = 3 });
            RefreshTransfer();
            body.Children.Add(LabelButton("Cancel download", () => { StopUpdateDownload(); ShowUpdates(); }));
        }
        else if (verifyingUpdate)
        {
            body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 2 });
            body.Children.Add(Prose(launchingSetup ? "Preparing to restart Sift…" : "Verifying the package and installer.", 13));
        }
        else if (updateZip != null && readyVersion != null)
        {
            body.Children.Add(Prose("Save your work first. All Sift windows will close, including private tabs. Windows Setup will update the installed copy and reopen it. A portable folder stays unchanged."));
            body.Children.Add(LabelButton("Install " + readyVersion + " and restart", InstallVerified, true));
            body.Children.Add(LabelButton("Cancel", () => { ResetPackage(); updateNote = ""; ShowUpdates(); }));
        }
        else
        {
            if (githubVersion > InstalledVersion)
                body.Children.Add(LabelButton("Download Sift " + githubVersion, GetRelease, true));
            body.Children.Add(Prose("Updates come from the public Sift release on GitHub. No sign-in is needed. Sift only checks when you ask.", 13));
            body.Children.Add(LabelButton(githubVersion == null ? "Check for updates" : "Check again", CheckGitHub, githubVersion == null));
            body.Children.Add(Rule());
            body.Children.Add(Text("Already downloaded?", 14, Ink, true));
            body.Children.Add(Prose("Choose the original Sift setup ZIP. Sift checks the release signature, installer hash and version before asking to install.", 13));
            body.Children.Add(LabelButton("Choose update ZIP", ChooseUpdate));
        }
        Pop("Updates", panel, close);
    }
    TextBlock? updateProgress;
    Version? pendingVersion;
    static string TransferLabel(long bytes) => $"Downloading Sift  ·  {bytes / 1048576d:F1} MB";
    void OpenUpdates()
    {
        if (requestingVersion || verifyingUpdate || pendingVersion != null || readyVersion != null || githubVersion > InstalledVersion || App.Testing)
            ShowUpdates();
        else
            CheckGitHub();
    }
    void CheckGitHub() => _ = RequestRelease(null);
    void GetRelease()
    {
        if (githubVersion > InstalledVersion)
            _ = RequestRelease(githubVersion);
    }
    async void ChooseUpdate()
    {
        if (App.Testing || verifyingUpdate)
            return;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            picker.FileTypeFilter.Add(".zip");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var file = await picker.PickSingleFileAsync();
            if (file != null && !quitting && overlay == "Updates")
                await VerifyPackage(file.Path);
        }
        catch { if (!quitting) Notify("Windows could not open the update picker."); }
    }
    void ResetPackage()
    {
        if (updateZip != null && updateZip == internalDownload) ReleaseInternalZip();
        updateZip = null;
        readyVersion = null;
    }
    async Task VerifyPackage(string path, Version? expected = null)
    {
        if (verifyingUpdate || quitting)
            return;
        ResetPackage();
        updateNote = "";
        verifyingUpdate = true;
        var foreground = overlay == "Updates";
        if (foreground)
            ShowUpdates();
        try
        {
            var version = await Task.Run(() => SiftUpdate.Verify(path, InstalledVersion));
            if (expected != null && expected != version)
                throw new InvalidDataException();
            if (version <= InstalledVersion)
                updateNote = "Verified version " + version + ". You already have this version or a newer one.";
            else
            {
                readyVersion = version;
                updateZip = path;
                updateNote = "Verified Sift " + version + " for Windows x64.";
            }
        }
        catch { updateNote = "This ZIP could not be verified. No update was started."; }
        finally
        {
            verifyingUpdate = false;
            if (readyVersion == null && path == internalDownload) ReleaseInternalZip();
            if (!quitting && overlay == "Updates")
                ShowUpdates();
            else if (!quitting)
                Notify(updateNote + "  ·  Menu → Check for updates");
        }
    }
    async void InstallVerified()
    {
        if (App.Testing || verifyingUpdate || readyVersion == null || updateZip == null || quitting)
            return;
        if (App.Current.HasDownloads)
        {
            updateNote = "Finish or cancel active downloads in all Sift windows before restarting.";
            ShowUpdates();
            return;
        }
        var selected = readyVersion;
        var zip = updateZip;
        verifyingUpdate = true;
        ShowUpdates();
        var dialog = overlayVersion;
        try
        {
            var staged = await Task.Run(() => SiftUpdate.StageForRestart(zip, InstalledVersion, selected, Path.Combine(App.Root, "Updates")));
            if (quitting || overlay != "Updates" || overlayVersion != dialog || App.Current.HasDownloads)
            {
                try { File.Delete(staged.Path); Directory.Delete(Path.GetDirectoryName(staged.Path)!, false); } catch { }
                if (!quitting) updateNote = "Restart cancelled. When downloads finish you can install the verified update.";
                return;
            }
            launchingSetup = true;
            ShowUpdates();
            await RestartAfterSetup(staged.Path, staged.Sha256);
            ReleaseInternalZip();
            App.Current.CloseForUpdate();
        }
        catch
        {
            launchingSetup = false;
            ResetPackage();
            updateNote = "Setup did not start. Download the original update ZIP again.";
        }
        finally
        {
            verifyingUpdate = false;
            if (!quitting && overlay == "Updates")
                ShowUpdates();
        }
    }
}
