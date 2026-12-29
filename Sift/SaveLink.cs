using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Storage.Pickers;

namespace Sift;

internal sealed partial class BrowserWindow
{
    readonly Dictionary<DownloadEntry, LinkDownload> direct = [];
    [DllImport("shell32.dll", ExactSpelling = true)]
    static extern int SHGetKnownFolderPath(in Guid id, uint flags, IntPtr user, out IntPtr result);

    static string DownloadDirectory()
    {
        Guid downloadsId = new("374DE290-123F-4565-9164-39C4925E467B");
        int hr = SHGetKnownFolderPath(in downloadsId, 0, IntPtr.Zero, out var path);
        try
        {
            Marshal.ThrowExceptionForHR(hr);
            return Marshal.PtrToStringUni(path) ?? throw new IOException();
        }
        finally { Marshal.FreeCoTaskMem(path); }
    }
    static bool Explore(string path, bool select)
    {
        try
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            { UseShellExecute = false };
            if (select) info.ArgumentList.Add("/select,");
            info.ArgumentList.Add(path);
            using var process = Process.Start(info);
            return process != null;
        }
        catch { return false; }
    }
    void DownloadLink(string link = "")
    {
        var panel = GridOf(null, [Auto, Star()]);
        var top = panel.Add(GridOf([Star(), Auto]));
        top.Padding = new(18, 14, 13, 10);
        top.Add(Text("Download from a link", 20, Ink, true));
        top.Add(Tool("\uE711", "Close", () => Dismiss()), 1);
        var body = Stack(12);
        body.Margin = new(20, 7, 20, 20);
        panel.Add(Scroller(body), 0, 1);
        var field = new TextBox { Text = link, PlaceholderText = "https://example.com/document.pdf", MaxLength = 8192, IsSpellCheckEnabled = false };
        Name(field, "Public HTTPS file link", false);
        var hint = Prose("", 13, Accent);
        var save = LabelButton("Download", () => { }, true);
        body.Children.Add(field);
        body.Children.Add(hint);
        body.Children.Add(save);
        body.Children.Add(LabelButton("Back to downloads", ShowDownloads));
        body.Children.Add(Prose("Use a public HTTPS link ending in a supported file type, up to 2 GB. This request uses no sign-in cookies. For other files or a site that needs sign-in, use its download button.", 12));
        void Check()
        {
            string address = field.Text.Trim();
            var name = LinkDownload.Suggested(address);
            hint.Text = name != null ? name + "  ·  " + Navigation.Authority(address) :
                "Paste a link to a PDF, picture, audio, video, HTML or text file.";
            save.IsEnabled = name != null;
        }
        field.TextChanged += (_, _) => Check();
        Check();
        save.Click += async (_, _) =>
        {
            var address = field.Text.Trim();
            var name = LinkDownload.Suggested(address);
            if (name == null || App.Testing || quitting || pickingDestination) return;
            bool priv = Current.Private;
            int version = overlayVersion;
            save.IsEnabled = field.IsEnabled = false;
            try
            {
                string folder;
                if (state.AskDownloadFolder)
                {
                    pickingDestination = true;
                    try
                    {
                        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
                        picker.FileTypeFilter.Add("*");
                        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                        var selected = await picker.PickSingleFolderAsync();
                        if (quitting || selected == null || version != overlayVersion) return;
                        folder = selected.Path;
                    }
                    finally { pickingDestination = false; }
                }
                else folder = DownloadDirectory();
                var item = new DownloadEntry(priv, Path.Combine(folder, name), Navigation.Authority(address));
                downloads.Insert(0, item);
                ShowDownloads();
                await SaveDirect(item, address, folder);
            }
            catch { Notify("Could not use this download folder. Choose another folder in Settings."); }
            finally { save.IsEnabled = field.IsEnabled = true; }
        };
        Pop("Download link", panel, field);
    }
    async Task SaveDirect(DownloadEntry item, string address, string folder)
    {
        using var job = new LinkDownload();
        direct[item] = job;
        DownloadsChanged();
        var progress = new Progress<(long Received, long Total)>(p =>
        {
            if (quitting || !direct.ContainsKey(item)) return;
            item.ReportProgress(p.Received, p.Total, Environment.TickCount64);
            progressRows.GetValueOrDefault(item)?.Invoke();
        });
        try
        {
            item.Path = await job.Save(address, folder, progress);
            item.Received = item.Total = new FileInfo(item.Path).Length;
            item.State = TransferState.Complete;
        }
        catch (OperationCanceledException) when (job.Cancelled) { item.State = TransferState.Cancelled; }
        catch { item.State = TransferState.Interrupted; }
        finally
        {
            item.Resumable = false;
            direct.Remove(item);
            if (!quitting && downloads.Contains(item))
            {
                if (item.Private == Current.Private)
                {
                    if (item.State == TransferState.Complete) ConfirmDownload();
                    Notify(item.State == TransferState.Complete ? "Download complete  ·  Ctrl+J" :
                        item.State == TransferState.Cancelled ? "Download cancelled." : "Download interrupted. Check the public link and the download folder.");
                }
                TrimDownloads(item.Private);
                DownloadsChanged();
            }
        }
    }
}
