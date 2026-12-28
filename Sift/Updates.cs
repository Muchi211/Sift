using System.Diagnostics;
using Windows.Storage.Pickers;

namespace Sift;

internal sealed partial class BrowserWindow
{
    static Version InstalledVersion => new(typeof(App).Assembly.GetName().Version!.ToString(3));
    bool verifyingUpdate;
    BrowserTab? checkingRelease, updateDownload;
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
        checkingRelease = null;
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
            updateProgress = Prose(TransferLabel(activeUpdate?.BytesReceived ?? 0), 13);
            body.Children.Add(updateProgress);
            body.Children.Add(transferMeter = new ProgressBar { IsIndeterminate = true, Height = 3 });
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
            if (needsGitHubLogin)
                body.Children.Add(LabelButton("Sign in to GitHub", () => OpenSignIn(), true));
            else if (githubVersion > InstalledVersion)
                body.Children.Add(LabelButton("Download Sift " + githubVersion, GetRelease, true));
            body.Children.Add(Prose("Updates use your regular profile’s GitHub sign-in for the private Muchi211/Sift project. Sift checks only when you ask.", 13));
            body.Children.Add(LabelButton(githubVersion == null ? "Check for updates" : "Check again", CheckGitHub, githubVersion == null && !needsGitHubLogin));
            body.Children.Add(Rule());
            body.Children.Add(Text("Already downloaded?", 14, Ink, true));
            body.Children.Add(Prose("Choose the original Sift setup ZIP. Sift checks the release signature, installer hash and version before asking to install.", 13));
            body.Children.Add(LabelButton("Choose update ZIP", ChooseUpdate));
        }
        Pop("Updates", panel, close);
    }
    bool needsGitHubLogin;
    CoreWebView2DownloadOperation? activeUpdate;
    BrowserTab? transferTab;
    TextBlock? updateProgress;
    Version? pendingVersion;
    int updateRequest;
    static string TransferLabel(long bytes) => $"Downloading Sift  ·  {bytes / 1048576d:F1} MB";
    void OpenUpdates()
    {
        if (requestingVersion || verifyingUpdate || pendingVersion != null || readyVersion != null || githubVersion > InstalledVersion ||
            needsGitHubLogin || App.Testing)
            ShowUpdates();
        else
            CheckGitHub();
    }
    void CheckGitHub() => _ = RequestRelease(null);
    void OpenSignIn()
    {
        if (quitting || requestingVersion || verifyingUpdate || pendingVersion != null || App.Testing)
            return;
        updateNote = "";
        githubVersion = null;
        needsGitHubLogin = false;
        ResetPackage();
        NewTab("", false);
        var page = pages[Current.Id];
        checkingRelease = page.Tab;
        // Never reuse a private tab, and never send an authenticated update through text view.
        _ = Navigate(page, SiftUpdate.SignIn, true);
    }
    void StatusFor(BrowserTab? owner)
    {
        if (quitting)
            return;
        if (overlay == "Updates" || (overlay == null && Current == owner))
            ShowUpdates();
        else if (updateNote != "")
            Notify(updateNote + "  ·  Menu → Check for updates");
    }
    void ReleaseNavigationFailed(PageState page)
    {
        if (checkingRelease == page.Tab)
        {
            checkingRelease = null;
            updateNote = "The GitHub check could not load. Retry or choose a signed setup ZIP.";
            DispatcherQueue.TryEnqueue(() => StatusFor(page.Tab));
        }
        if (updateDownload == page.Tab)
            TransferStopped("The download page could not open. Check your connection and try again.");
    }
    void ReleasePage(PageState page, int status)
    {
        if (page.Tab.Private)
            return;
        string url = page.Core?.Source ?? page.Tab.Url;
        if (page.Tab == updateDownload && (status >= 400 || SiftUpdate.IsGitHubLogin(url)))
        {
            needsGitHubLogin = status is 401 or 403 or 404 || SiftUpdate.IsGitHubLogin(url);
            TransferStopped("This account could not download the private release. Check GitHub access.");
            return;
        }
        if (checkingRelease != page.Tab || !Navigation.Web(url))
            return;
        if (SiftUpdate.IsGitHubLogin(url) && status < 400)
        {
            updateNote = "Finish signing in on GitHub. Then check for updates again if needed.";
            return;
        }
        var release = status == 200 ? SiftUpdate.FromReleasePage(url) : null;
        if (release == null && status < 400 && !url.StartsWith(SiftUpdate.Repo + "/releases", StringComparison.OrdinalIgnoreCase))
        {
            // Leave multi-step GitHub authentication pages undisturbed.
            return;
        }
        checkingRelease = null;
        NoteRelease(release, status);
        if (!App.Testing)
            DispatcherQueue.TryEnqueue(() => StatusFor(page.Tab));
    }
    void NoteRelease(Version? release, int status)
    {
        githubVersion = release;
        needsGitHubLogin = release == null && (status is 401 or 403 or 404);
        updateNote = release != null ?
            (release > InstalledVersion ? "Sift " + release + " is available." : "You’re up to date with the latest release.") :
            needsGitHubLogin ? "This private release needs a GitHub account with access. Sign in and check again." :
            "GitHub did not return a stable Sift release. Try again later.";
    }
    void GetRelease()
    {
        if (githubVersion > InstalledVersion)
            _ = RequestRelease(githubVersion);
    }
    async Task WatchForDownload(int request)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(45), lifetime.Token);
        }
        catch (OperationCanceledException) { return; }
        if (quitting || request != updateRequest) return;
        if (requestingVersion)
        {
            StopUpdateDownload();
            updateNote = "The update check timed out. Check your connection and retry.";
            StatusFor(null);
        }
        else if (updateDownload != null)
            TransferStopped("The download did not start. Check GitHub access and try again.");
    }
    void UpdateTabClosed(BrowserTab tab)
    {
        if (tab == checkingRelease)
            checkingRelease = null;
        if (tab == updateDownload || tab == transferTab)
            StopUpdateDownload();
    }
    void StopUpdateDownload()
    {
        var operation = activeUpdate;
        requestingVersion = false;
        transferMeter = null;
        ++updateRequest;
        activeUpdate = null;
        updateDownload = transferTab = null;
        pendingVersion = null;
        updateProgress = null;
        try
        {
            operation?.Cancel();
        }
        catch { }
        CloseReleaseView();
        ReleaseInternalZip();
        updateNote = "Download cancelled.";
    }
    void TransferStopped(string message)
    {
        var owner = transferTab ?? updateDownload;
        StopUpdateDownload();
        updateNote = message;
        if (!quitting)
            DispatcherQueue.TryEnqueue(() => StatusFor(owner));
    }
    bool BeginReleaseDownload(BrowserTab tab, CoreWebView2DownloadStartingEventArgs e)
    {
        if (tab != updateDownload || tab.Private || pendingVersion == null)
            return false;
        var op = e.DownloadOperation;
        var expected = pendingVersion;
        if (!SiftUpdate.IsReleaseAsset(op.Uri, expected))
        {
            e.Cancel = true;
            TransferStopped("The download source did not match this Sift release.");
            return true;
        }
        try
        {
            if (op.TotalBytesToReceive > 250L * 1024 * 1024)
            {
                e.Cancel = true;
                TransferStopped("The update exceeds the download limit.");
                return true;
            }
            var dir = Path.Combine(App.Root, "Updates", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "Sift-Setup-" + expected + "-x64.zip");
            internalDownload = path;
            e.ResultFilePath = path;
            e.Handled = true;
            activeUpdate = op;
            transferTab = tab;
            updateDownload = null;
            updateNote = "";
            int request = updateRequest;
            op.BytesReceivedChanged += (_, _) =>
            {
                if (quitting || request != updateRequest || activeUpdate != op)
                    return;
                if (op.BytesReceived > 250L * 1024 * 1024)
                {
                    TransferStopped("The update exceeds the download limit.");
                    return;
                }
                if (updateProgress != null && overlay == "Updates")
                    RefreshTransfer();
            };
            void CheckDownload()
            {
                if (quitting || request != updateRequest || activeUpdate != op || op.State == CoreWebView2DownloadState.InProgress)
                    return;
                if (op.State != CoreWebView2DownloadState.Completed)
                {
                    TransferStopped("Download interrupted. Check your connection and retry.");
                    return;
                }
                activeUpdate = null;
                pendingVersion = null;
                transferTab = null;
                updateProgress = null;
                transferMeter = null;
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (request != updateRequest || quitting) return;
                    CloseReleaseView();
                    _ = VerifyPackage(path, expected, tab);
                });
            }
            op.StateChanged += (_, _) => CheckDownload();
            DispatcherQueue.TryEnqueue(CheckDownload);
            DispatcherQueue.TryEnqueue(() => { if (!quitting && activeUpdate == op && overlay == "Updates") ShowUpdates(); });
        }
        catch
        {
            e.Cancel = true;
            TransferStopped("Sift could not save this download. Check your disk space.");
        }
        return true;
    }
    async void ChooseUpdate()
    {
        if (App.Testing || verifyingUpdate)
            return;
        checkingRelease = null;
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
    async Task VerifyPackage(string path, Version? expected = null, BrowserTab? owner = null)
    {
        if (verifyingUpdate || quitting)
            return;
        ResetPackage();
        updateNote = "";
        verifyingUpdate = true;
        var foreground = overlay == "Updates" || (overlay == null && owner == Current);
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
            else if (!quitting && owner != null)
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
