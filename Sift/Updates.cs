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
        if (verifyingUpdate)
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
            if (githubVersion > InstalledVersion)
                body.Children.Add(LabelButton("Download " + githubVersion, GetRelease, true));
            body.Children.Add(Prose("Check the private Muchi211/Sift repository in a regular tab. GitHub needs an account with access. Sift does not check in the background."));
            body.Children.Add(LabelButton("Check GitHub", CheckGitHub, githubVersion == null));
            body.Children.Add(Rule());
            body.Children.Add(Text("Already downloaded?", 14, Ink, true));
            body.Children.Add(Prose("Choose the original Sift setup ZIP. Sift checks the release signature, installer hash and version before asking to install.", 13));
            body.Children.Add(LabelButton("Choose update ZIP", ChooseUpdate));
        }
        Pop("Updates", panel, close);
    }
    void CheckGitHub()
    {
        githubVersion = null;
        updateNote = "";
        NewTab(SiftUpdate.Latest, false);
        checkingRelease = Current;
    }
    void ReleasePage(PageState page, int status)
    {
        if (checkingRelease != page.Tab || page.Tab.Private || !Navigation.Web(page.Tab.Url))
            return;
        checkingRelease = null;
        if (status == 200 && SiftUpdate.FromReleasePage(page.Tab.Url) is { } release)
        {
            githubVersion = release;
            updateNote = release > InstalledVersion ? "Version " + release + " is available." : "Sift is up to date with this release.";
        }
        else
        {
            updateNote = "Could not confirm a private release. Check GitHub access, sign in if needed and try again.";
            if (Current == page.Tab)
                Notify(updateNote);
            return;
        }
        if (Current == page.Tab && overlay == null)
            DispatcherQueue.TryEnqueue(() => { if (!quitting && Current == page.Tab && overlay == null) ShowUpdates(); });
    }
    void GetRelease()
    {
        if (githubVersion == null || githubVersion <= InstalledVersion)
            return;
        Dismiss();
        NewTab(SiftUpdate.Download(githubVersion), false);
        updateDownload = Current;
    }
    void ReleaseDownload(PageState page, CoreWebView2DownloadOperation op)
    {
        if (updateDownload != page.Tab || page.Tab.Private)
            return;
        updateDownload = null;
        if (op.State == CoreWebView2DownloadState.Completed && op.ResultFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            && Current == page.Tab && overlay == null && !verifyingUpdate)
            _ = VerifyPackage(op.ResultFilePath);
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
    async Task VerifyPackage(string path)
    {
        if (verifyingUpdate || quitting)
            return;
        ResetPackage();
        updateNote = "";
        verifyingUpdate = true;
        ShowUpdates();
        try
        {
            var version = await Task.Run(() => SiftUpdate.Verify(path, InstalledVersion));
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
