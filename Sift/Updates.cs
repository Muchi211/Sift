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
        if (pendingVersion != null)
        {
            updateProgress = Prose(TransferLabel(activeUpdate?.BytesReceived ?? 0), 13);
            body.Children.Add(updateProgress);
            body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 2 });
            body.Children.Add(LabelButton("Cancel download", () => { StopUpdateDownload(); ShowUpdates(); }));
        }
        else if (verifyingUpdate)
        {
            body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 2 });
            body.Children.Add(Prose("Verifying the package and installer.", 13));
        }
        else if (updateZip != null && readyVersion != null)
        {
            body.Children.Add(Prose("Windows Setup will open and all Sift windows will close. Save any work first. Private tabs will be lost. The installer updates the installed copy. A portable folder stays unchanged."));
            body.Children.Add(LabelButton("Close Sift and install " + readyVersion, InstallVerified, true));
            body.Children.Add(LabelButton("Cancel", () => { ResetPackage(); updateNote = ""; ShowUpdates(); }));
        }
        else
        {
            if (needsGitHubLogin)
                body.Children.Add(LabelButton("Sign in to GitHub", () => OpenUpdatePage(true), true));
            else if (githubVersion > InstalledVersion)
                body.Children.Add(LabelButton("Download Sift " + githubVersion, GetRelease, true));
            body.Children.Add(Prose("Check the private Muchi211/Sift release in a regular tab. Downloads are verified here. You choose when to install. No background checks.", 13));
            body.Children.Add(LabelButton("Check GitHub", CheckGitHub, githubVersion == null && !needsGitHubLogin));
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
    void CheckGitHub() => OpenUpdatePage(false);
    void OpenUpdatePage(bool login)
    {
        if (quitting || verifyingUpdate || activeUpdate != null || App.Testing)
            return;
        updateNote = "";
        githubVersion = null;
        needsGitHubLogin = false;
        ResetPackage();
        NewTab("", false);
        var page = pages[Current.Id];
        checkingRelease = page.Tab;
        // Never reuse a private tab, and never send an authenticated update through text view.
        _ = Navigate(page, login ? SiftUpdate.SignIn : SiftUpdate.Latest, true);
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
        githubVersion = release;
        needsGitHubLogin = release == null && (status is 401 or 403 or 404);
        updateNote = release != null ?
            (release > InstalledVersion ? "Sift " + release + " is available." : "You’re up to date with the latest release.") :
            needsGitHubLogin ? "This private release needs a GitHub account with access. Sign in and check again." :
            "GitHub did not return a stable Sift release. Try again later.";
        if (!App.Testing)
            DispatcherQueue.TryEnqueue(() => StatusFor(page.Tab));
    }
    void GetRelease()
    {
        if (App.Testing || githubVersion == null || githubVersion <= InstalledVersion || activeUpdate != null || verifyingUpdate)
            return;
        var version = githubVersion;
        Dismiss(false);
        if (Current.Private || !pages.TryGetValue(Current.Id, out var source) || source.Core == null ||
            SiftUpdate.FromReleasePage(source.Core.Source) != version)
            NewTab("", false);
        var page = pages[Current.Id];
        updateDownload = page.Tab;
        pendingVersion = version;
        int request = ++updateRequest;
        updateNote = "Connecting to GitHub…";
        _ = Navigate(page, SiftUpdate.Download(version), true);
        if (updateDownload != null)
            ShowUpdates();
        _ = WatchForDownload(request);
    }
    async Task WatchForDownload(int request)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(45), lifetime.Token);
        }
        catch (OperationCanceledException) { return; }
        if (!quitting && request == updateRequest && updateDownload != null)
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
    bool BeginReleaseDownload(PageState page, CoreWebView2DownloadStartingEventArgs e)
    {
        if (page.Tab != updateDownload || page.Tab.Private || pendingVersion == null)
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
            e.ResultFilePath = path;
            e.Handled = true;
            activeUpdate = op;
            transferTab = page.Tab;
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
                    updateProgress.Text = TransferLabel(op.BytesReceived);
            };
            op.StateChanged += (_, _) =>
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
                _ = VerifyPackage(path, expected, page.Tab);
            };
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
        var selected = readyVersion;
        var zip = updateZip;
        verifyingUpdate = true;
        ShowUpdates();
        var dialog = overlayVersion;
        try
        {
            string installer = await Task.Run(() => SiftUpdate.Stage(zip, InstalledVersion, selected, Path.Combine(App.Root, "Updates")));
            if (quitting || overlay != "Updates" || overlayVersion != dialog)
                return;
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe")) { UseShellExecute = false };
            start.ArgumentList.Add("/i");
            start.ArgumentList.Add(installer);
            start.ArgumentList.Add("/norestart");
            using var setup = Process.Start(start) ?? throw new InvalidOperationException();
            App.Current.CloseForUpdate();
        }
        catch
        {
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
