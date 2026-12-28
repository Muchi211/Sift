using System.Diagnostics;

namespace Sift;

internal sealed partial class BrowserWindow
{
    bool requestingVersion;
    WebView2? releaseView;
    ProgressBar? transferMeter;

    void RefreshTransfer()
    {
        if (activeUpdate == null || transferMeter == null || updateProgress == null) return;
        long total = activeUpdate.TotalBytesToReceive;
        long received = activeUpdate.BytesReceived;
        transferMeter.IsIndeterminate = total <= 0;
        if (total > 0)
        {
            transferMeter.Value = Math.Clamp(100d * received / total, 0, 100);
            updateProgress.Text = $"Downloading  ·  {LocalFiles.Size(received)} of {LocalFiles.Size(total)}  ·  {transferMeter.Value:0}%";
        }
        else updateProgress.Text = TransferLabel(received);
    }

    void CloseReleaseView()
    {
        var view = releaseView;
        releaseView = null;
        if (view == null) return;
        void TearDown()
        {
            try { root.Children.Remove(view); view.Close(); } catch { }
        }
        // Do not dispose a controller inside its own WebView2 event.
        if (quitting || !DispatcherQueue.TryEnqueue(TearDown)) TearDown();
    }

    // A short-lived controller uses the existing regular profile. Its cookies
    // never leave WebView2. Only the sign-in step needs a visible browser tab.
    async Task RequestRelease(Version? target)
    {
        if (quitting || App.Testing || requestingVersion || pendingVersion != null || verifyingUpdate || activeUpdate != null)
            return;
        CloseReleaseView();
        checkingRelease = null;
        needsGitHubLogin = false;
        ResetPackage();
        int request = ++updateRequest;
        bool check = target == null;
        requestingVersion = check;
        if (check) githubVersion = null;
        var owner = new BrowserTab();
        if (!check) updateDownload = owner;
        pendingVersion = target;
        updateNote = check ? "Checking for updates…" : "Connecting to GitHub…";
        ShowUpdates();
        _ = WatchForDownload(request);
        bool CurrentRequest() => request == updateRequest && !quitting;
        void Finish(Version? release, int status, string? error = null)
        {
            if (!CurrentRequest()) return;
            ++updateRequest;
            requestingVersion = false;
            pendingVersion = null;
            updateDownload = null;
            CloseReleaseView();
            NoteRelease(release, status);
            if (error != null && !needsGitHubLogin)
                updateNote = error;
            if (!quitting) DispatcherQueue.TryEnqueue(() =>
            {
                if (!quitting && request + 1 == updateRequest) StatusFor(null);
            });
        }
        try
        {
            var env = await Engine().WaitAsync(TimeSpan.FromSeconds(20), lifetime.Token);
            if (!CurrentRequest()) return;
            var view = releaseView = new WebView2 { Height = 1, Width = 1, Opacity = 0, IsTabStop = false, IsHitTestVisible = false, AllowDrop = false };
            root.Children.Insert(0, view);
            await view.EnsureCoreWebView2Async(env, Controller(env, false)).AsTask().WaitAsync(TimeSpan.FromSeconds(20), lifetime.Token);
            if (!CurrentRequest() || view != releaseView) return;
            var core = view.CoreWebView2 ?? throw new InvalidOperationException();
            if (core.Profile.IsInPrivateModeEnabled || !core.Profile.ProfileName.Equals("Profile_" + profileId.ToString("N"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException();
            core.Settings.IsScriptEnabled = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.FrameNavigationStarting += (_, e) => e.Cancel = true;
            core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
            bool Allowed(string url) => check ? SiftUpdate.IsCheckPage(url) : SiftUpdate.IsReleaseAsset(url, target!);
            core.NavigationStarting += (_, e) =>
            {
                if (!CurrentRequest() || view != releaseView)
                {
                    e.Cancel = true;
                    return;
                }
                if (Allowed(e.Uri)) return;
                e.Cancel = true;
                if (activeUpdate == null)
                    Finish(null, SiftUpdate.IsGitHubLogin(e.Uri) ? 401 : 0, "The release redirected to an unexpected address.");
            };
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (!CurrentRequest() || !Allowed(e.Request.Uri))
                    e.Response = env.CreateWebResourceResponse(null, 403, "Blocked", "Cache-Control: no-store");
                else if (check)
                    e.Request.Headers.SetHeader("Cache-Control", "no-cache");
            };
            core.DownloadStarting += (_, e) =>
            {
                if (!CurrentRequest() || view != releaseView || check || !BeginReleaseDownload(owner, e))
                    e.Cancel = true;
            };
            core.NavigationCompleted += (_, e) =>
            {
                if (!CurrentRequest() || view != releaseView || activeUpdate != null) return;
                int status = e.HttpStatusCode;
                if (SiftUpdate.IsGitHubLogin(core.Source)) status = 401;
                if (status >= 400 || check)
                {
                    var version = check && e.IsSuccess && status == 200 ? SiftUpdate.FromReleasePage(core.Source) : null;
                    Finish(version, status, version != null ? null : "Could not check GitHub. Check your connection and try again.");
                }
                // Download navigation often completes with OperationCanceled. Its
                // DownloadStarting event or the start timeout owns the result.
            };
            core.ProcessFailed += (_, _) =>
            {
                if (CurrentRequest() && view == releaseView)
                    TransferStopped("The update connection closed. Please retry.");
            };
            core.Navigate(check ? SiftUpdate.Latest : SiftUpdate.Download(target!));
        }
        catch
        {
            Finish(null, 0, "Could not start the update connection. Check WebView2 or choose the signed setup ZIP.");
        }
    }

    static async Task RestartAfterSetup(string installer, string digest)
    {
        string folder = Path.GetDirectoryName(installer)!;
        string launcher = Path.Combine(folder, "Sift.Restart.exe");
        using (var resource = typeof(App).Assembly.GetManifestResourceStream("Sift.Restart.exe") ?? throw new InvalidOperationException())
        using (var output = new FileStream(launcher, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            resource.CopyTo(output);
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\SiftUpdate-" + Path.GetFileName(folder));
        var info = new ProcessStartInfo(launcher) { UseShellExecute = false, WorkingDirectory = folder };
        info.ArgumentList.Add(Environment.ProcessId.ToString());
        info.ArgumentList.Add(digest);
        using var helper = Process.Start(info) ?? throw new IOException();
        if (!await Task.Run(() => ready.WaitOne(TimeSpan.FromSeconds(12))))
            throw new IOException("Could not start the update helper.");
    }
}
