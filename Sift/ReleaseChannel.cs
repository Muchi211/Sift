using System.Diagnostics;

namespace Sift;

internal sealed partial class BrowserWindow
{
    bool requestingVersion;
    ProgressBar? transferMeter;
    long updateReceived, updateTotal;
    CancellationTokenSource? updateRequest;

    void RefreshTransfer()
    {
        if (transferMeter == null || updateProgress == null) return;
        transferMeter.IsIndeterminate = updateTotal <= 0;
        if (updateTotal > 0)
        {
            transferMeter.Value = Math.Clamp(100d * updateReceived / updateTotal, 0, 100);
            updateProgress.Text = $"Downloading  ·  {LocalFiles.Size(updateReceived)} of {LocalFiles.Size(updateTotal)}  ·  {transferMeter.Value:0}%";
        }
        else updateProgress.Text = TransferLabel(updateReceived);
    }
    void StopUpdateDownload()
    {
        var request = updateRequest;
        updateRequest = null;
        request?.Cancel();
        requestingVersion = false;
        pendingVersion = null;
        transferMeter = null;
        updateProgress = null;
        updateNote = "Download cancelled.";
        if (quitting) ReleaseInternalZip();
    }
    void EndRequest(CancellationTokenSource request)
    {
        if (request != updateRequest) return;
        updateRequest = null;
        pendingVersion = null;
        requestingVersion = false;
        transferMeter = null;
        updateProgress = null;
    }
    void NoteRelease(Version release)
    {
        githubVersion = release;
        updateNote = release > InstalledVersion ? "Sift " + release + " is available." : "You’re up to date with the latest release.";
    }

    async Task RequestRelease(Version? target)
    {
        if (App.Testing || quitting || updateRequest != null || verifyingUpdate || launchingSetup)
            return;
        ResetPackage();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        using var feed = new ReleaseFeed();
        updateRequest = request;
        requestingVersion = target == null;
        if (requestingVersion) githubVersion = null;
        pendingVersion = target;
        updateReceived = updateTotal = 0;
        updateNote = requestingVersion ? "Checking for updates…" : "Connecting to the release server…";
        ShowUpdates();
        string? temporaryZip = null;
        try
        {
            if (target == null)
            {
                var release = await feed.Latest(request.Token);
                if (updateRequest != request || quitting) return;
                NoteRelease(release);
            }
            else
            {
                string dir = Path.Combine(App.Root, "Updates", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                temporaryZip = Path.Combine(dir, "Sift-Setup-" + target + "-x64.zip");
                var progress = new Progress<(long Bytes, long Total)>(p =>
                {
                    if (request != updateRequest || quitting) return;
                    (updateReceived, updateTotal) = p;
                    if (overlay == "Updates") RefreshTransfer();
                });
                await feed.Download(target, temporaryZip, progress, request.Token);
                if (updateRequest != request || quitting) return;
                internalDownload = temporaryZip;
                temporaryZip = null;
                EndRequest(request);
                await VerifyPackage(internalDownload, target);
                return;
            }
        }
        catch
        {
            if (updateRequest != request || quitting) return;
            updateNote = target == null ? "Could not check the public release. Check your connection and try again." :
                "Could not download the update. Check the connection and available disk space.";
        }
        finally
        {
            if (temporaryZip != null)
            {
                try { File.Delete(temporaryZip); Directory.Delete(Path.GetDirectoryName(temporaryZip)!, false); } catch { }
            }
            if (request == updateRequest)
            {
                EndRequest(request);
                if (!quitting && overlay == "Updates") ShowUpdates();
                else if (!quitting) Notify(updateNote + "  ·  Menu → Check for updates");
            }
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
