using Windows.Storage;
using Windows.Storage.Pickers;

namespace Sift;

internal sealed partial class BrowserWindow
{
    readonly List<DownloadEntry> downloads = [];
    readonly Dictionary<DownloadEntry, CoreWebView2DownloadOperation> transfers = [];
    readonly Dictionary<DownloadEntry, Action> detach = [];
    readonly Dictionary<DownloadEntry, Action> progressRows = [];
    Action? refreshDownloads;
    bool pickingDestination;
    internal bool HasDownloads => transfers.Count > 0 || direct.Count > 0 || pickingDestination || pendingVersion != null;

    void RefreshDownloadButton()
    {
        int active = 0;
        if (downloads.Count > 0)
        {
            var priv = Current.Private;
            foreach (var d in downloads)
                if (d.Private == priv && !d.Finished) active++;
        }
        bool confirmed = DownloadConfirmed;
        if (downloadButton.Content is FontIcon icon)
        {
            var glyph = confirmed ? "\uE73E" : "\uE896";
            if (icon.Glyph != glyph) icon.Glyph = glyph;
            icon.Foreground = confirmed ? Good : active > 0 ? Accent : Muted;
        }
        // A custom toolbar owns visibility even on asynchronous completion.
        if (state.Layout.Toolbar == null)
            downloadButton.Visible(root.ActualWidth >= 635 && (!Quiet || active > 0 || confirmed));
        Name(downloadButton, confirmed ? "Download complete  ·  Ctrl+J" :
            active == 0 ? "Downloads  Ctrl+J" : $"Downloads  ·  {active} active  ·  Ctrl+J");
    }
    async void StartDownload(PageState page, CoreWebView2DownloadStartingEventArgs e)
    {
        // Keep Edge's native download safety UI and file marking in place.
        var deferral = e.GetDeferral();
        try
        {
            if (state.AskDownloadFolder)
            {
                if (pickingDestination)
                {
                    e.Cancel = true;
                    Notify("Finish choosing the other download folder first.");
                    return;
                }
                pickingDestination = true;
                try
                {
                    var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
                    picker.FileTypeFilter.Add("*");
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                    var folder = await picker.PickSingleFolderAsync();
                    if (folder == null || quitting || page.Disposed)
                    {
                        e.Cancel = true;
                        return;
                    }
                    e.ResultFilePath = DownloadEntry.Destination(folder.Path, e.ResultFilePath);
                }
                finally { pickingDestination = false; }
            }
            TrackDownload(page, e.DownloadOperation, e.ResultFilePath);
        }
        catch { e.Cancel = true; Notify("Could not start this download. Check the destination and try again."); }
        finally { deferral.Complete(); }
    }
    void TrackDownload(PageState page, CoreWebView2DownloadOperation op, string path)
    {
        var item = new DownloadEntry(page.Tab.Private, path, Navigation.Authority(op.Uri));
        downloads.Insert(0, item);
        transfers.Add(item, op);
        page.Downloads++;
        void ReadBytes()
        {
            item.ReportProgress(op.BytesReceived, op.TotalBytesToReceive, Environment.TickCount64);
            if (!string.IsNullOrWhiteSpace(op.ResultFilePath))
                item.Path = op.ResultFilePath;
        }
        long nextDisplay = 0;
        void Bytes(CoreWebView2DownloadOperation sender, object args)
        {
            if (quitting || !transfers.ContainsKey(item))
                return;
            try
            {
                ReadBytes();
                long now = Environment.TickCount64;
                if (now >= nextDisplay && progressRows.TryGetValue(item, out var refresh))
                {
                    nextDisplay = now + 120;
                    refresh();
                }
            }
            catch { /* A closing WebView can disconnect the operation. */ }
        }
        void StateChanged(CoreWebView2DownloadOperation sender, object args)
        {
            if (quitting || !transfers.ContainsKey(item))
                return;
            try
            {
                ReadBytes();
                item.Resumable = op.State == CoreWebView2DownloadState.Interrupted && op.CanResume;
                item.State = op.State switch
                {
                    CoreWebView2DownloadState.Completed => TransferState.Complete,
                    CoreWebView2DownloadState.InProgress => TransferState.Active,
                    _ when item.Resumable && op.InterruptReason.ToString() is "UserPaused" or "UserCanceled" => TransferState.Paused,
                    _ when !item.Resumable && op.InterruptReason.ToString() is "UserCanceled" or "UserCancelled" => TransferState.Cancelled,
                    _ => TransferState.Interrupted
                };
            }
            catch
            {
                item.Resumable = false;
                item.State = TransferState.Interrupted;
            }
            if (item.Finished)
            {
                FinishTracking(item);
                if (item.Private == Current.Private)
                {
                    if (item.State == TransferState.Complete) ConfirmDownload();
                    Notify(item.State == TransferState.Complete ? "Download complete  ·  Ctrl+J" : "Download " + item.Label.ToLowerInvariant());
                }
                TrimDownloads(item.Private);
            }
            DownloadsChanged();
        }
        op.BytesReceivedChanged += Bytes;
        op.StateChanged += StateChanged;
        detach[item] = () =>
        {
            page.Downloads = Math.Max(0, page.Downloads - 1);
            try { op.BytesReceivedChanged -= Bytes; op.StateChanged -= StateChanged; } catch { }
        };
        // An immediate or cached download can finish before the next UI tick.
        DispatcherQueue.TryEnqueue(() => StateChanged(op, EventArgs.Empty));
        DownloadsChanged();
    }
    void TrimDownloads(bool priv)
    {
        foreach (var old in downloads.Where(d => d.Private == priv && d.Finished).Skip(60).ToArray())
            downloads.Remove(old);
    }
    void FinishTracking(DownloadEntry item)
    {
        if (detach.Remove(item, out var release))
            release();
        transfers.Remove(item);
    }
    void DownloadsChanged()
    {
        if (quitting) return;
        RefreshDownloadButton();
        if (overlay == "Downloads")
            refreshDownloads?.Invoke();
    }
    void ForgetPrivateDownloads()
    {
        foreach (var item in downloads.Where(x => x.Private).ToArray())
        {
            FinishTracking(item);
            if (direct.TryGetValue(item, out var job)) job.Cancel();
            downloads.Remove(item);
        }
        ResetDownloadRows();
    }
    void ResetDownloadRows()
    {
        refreshDownloads = null;
        progressRows.Clear();
    }
    void ReleaseDownloads()
    {
        foreach (var item in transfers.Keys.ToArray()) FinishTracking(item);
        foreach (var job in direct.Values.ToArray()) job.Cancel();
        downloads.Clear();
        ResetDownloadRows();
    }
    void ClearFinished(bool priv)
    {
        downloads.RemoveAll(d => d.Private == priv && d.Finished);
        DownloadsChanged();
    }
    void ControlDownload(DownloadEntry item, bool cancel)
    {
        if (direct.TryGetValue(item, out var job))
        {
            if (cancel) job.Cancel();
            else
            {
                if (job.Paused) job.Resume(); else job.Pause();
                item.Resumable = job.Paused;
                item.State = job.Paused ? TransferState.Paused : TransferState.Active;
                DownloadsChanged();
            }
            return;
        }
        if (!transfers.TryGetValue(item, out var op)) return;
        try
        {
            if (cancel) op.Cancel();
            else if (item.Active) op.Pause();
            else if (op.CanResume) op.Resume();
            else Notify("This download cannot resume. Try the original link again.");
        }
        catch { Notify("The download is no longer available."); }
    }
    void DownloadsFolder()
    {
        if (App.Testing || quitting) return;
        try
        {
            var path = pages.GetValueOrDefault(Current.Id)?.Core?.Profile.DefaultDownloadFolderPath;
            if (Explore(string.IsNullOrWhiteSpace(path) ? DownloadDirectory() : path, false)) return;
        }
        catch { }
        Notify("Windows could not open the Downloads folder.");
    }
    void ShowDownloads()
    {
        ResetDownloadRows();
        var panel = GridOf(null, [Auto, Auto, Auto, Star(), Auto]);
        var top = panel.Add(GridOf([Star(), Auto, Auto, Auto]));
        top.Padding = new(20, 14, 13, 8);
        bool priv = Current.Private;
        top.Add(Text(priv ? "Private downloads" : "Downloads", 20, Ink, true));
        top.Add(Tool("\uE71B", "Download from a link", () => DownloadLink()), 1);
        top.Add(Tool("\uE838", "Open Downloads folder", DownloadsFolder), 2);
        top.Add(Tool("\uE711", "Close panel", () => Dismiss()), 3);
        var find = panel.Add(new TextBox { PlaceholderText = "Search by file or site", Margin = new(18, 6, 18, 4), IsSpellCheckEnabled = false, MaxLength = 255 }, 0, 1);
        Name(find, "Search downloads", false);
        var summary = panel.Add(GridOf([Star(), Auto]), 0, 2);
        summary.Padding = new(20, 3, 17, 4);
        var count = summary.Add(Text("", 12, Muted));
        var clear = summary.Add(Clickable(Text("Clear finished", 12, Accent, true), "Clear finished downloads from this list", () => ClearFinished(priv), 30), 1);
        var content = Stack(8);
        content.Margin = new(20, 4, 18, 8);
        var scroll = panel.Add(Scroller(content), 0, 3);
        var footer = panel.Add(Prose(priv ? "Private list  ·  Cleared when the last private tab closes. Saved files stay on this PC."
            : "Session list  ·  Removing entries leaves your saved files on this PC.", 12), 0, 4);
        footer.Margin = new(20, 14, 20, 18);
        void List()
        {
            progressRows.Clear();
            content.Children.Clear();
            string query = find.Text.Trim();
            var visible = downloads.Where(d => d.Matches(priv, query)).ToList();
            int active = visible.Count(d => d.Active);
            count.Text = (active > 0 ? $"{active} downloading  ·  " : "") + $"{visible.Count} " + (visible.Count == 1 ? "file" : "files");
            clear.Visible(downloads.Any(d => d.Private == priv && d.Finished));
            if (visible.Count == 0)
            {
                var empty = Stack(10);
                empty.Margin = new(12, 50, 12, 10);
                empty.Children.Add(Icon("\uE896", 28, Faint));
                var label = Text(query.Length == 0 ? "No downloads yet" : "No matches", 16, Ink, true);
                label.HorizontalAlignment = H.Center;
                empty.Children.Add(label);
                var desc = Prose(query.Length > 0 ? "Try another file name or website." :
                    priv ? "Files saved in private tabs appear here." : "Files saved in regular tabs appear here.", 13);
                desc.TextAlignment = TextAlignment.Center;
                empty.Children.Add(desc);
                empty.Children.Add(LabelButton("Download from a link", () => DownloadLink(), true));
                empty.Children.Add(LabelButton("Open files", ChooseFiles));
                content.Children.Add(empty);
                return;
            }
            foreach (var item in visible)
            {
                var row = GridOf([Px(33), Star(), Auto]);
                var mark = row.Add(Icon(FileGlyph(item.Path), 19, item.State == TransferState.Complete ? Good : Muted));
                mark.VerticalAlignment = V.Top;
                mark.Margin = new(0, 5, 9, 0);
                var info = row.Add(Stack(5), 1);
                var title = info.Children;
                var name = Text(item.Name, 14, Ink, true);
                Name(name, item.Name);
                title.Add(name);
                if (item.Host.Length != 0) title.Add(Text(item.Host, 11.5, Muted));
                var desc = Text(item.Description, 12, item.State == TransferState.Interrupted ? Warning : Muted);
                desc.TextWrapping = TextWrapping.Wrap;
                desc.TextTrimming = TextTrimming.None;
                title.Add(desc);
                if (!item.Finished)
                {
                    var meter = new ProgressBar { Height = 3, Maximum = 100, Margin = new(0, 3, 5, 3) };
                    title.Add(meter);
                    void Refresh()
                    {
                        name.Text = item.Name;
                        desc.Text = item.Description;
                        meter.IsIndeterminate = item.Active && item.Total <= 0;
                        meter.Value = item.Percent;
                    }
                    Refresh();
                    progressRows[item] = Refresh;
                }
                var actions = Stack(6, true);
                if (!item.Finished)
                {
                    actions.Children.Add(LabelButton(item.Active ? "Pause" : "Resume", () => ControlDownload(item, false)));
                    actions.Children.Add(LabelButton("Cancel", () => ControlDownload(item, true)));
                }
                else
                {
                    var remove = row.Add(Tool("\uE711", "Remove from list", () => { downloads.Remove(item); DownloadsChanged(); }, 25, 11), 2);
                    remove.VerticalAlignment = V.Top;
                    if (item.State == TransferState.Complete)
                    {
                        if (item.CanOpen) actions.Children.Add(LabelButton("Open in Sift", () => OpenFiles([item.Path], item.Private)));
                        else if (SiftUpdate.IsSetupName(item.Name))
                            actions.Children.Add(LabelButton("Verify update", () => ReviewSetup(item.Path)));
                        actions.Children.Add(LabelButton("Show in folder", () => RevealFile(item.Path)));
                    }
                }
                title.Add(actions);
                content.Children.Add(row);
                content.Children.Add(Rule());
            }
        }
        refreshDownloads = List;
        find.TextChanged += (_, _) => { if (overlay == "Downloads" && refreshDownloads == List) { List(); scroll.ChangeView(null, 0, null, true); } };
        List();
        Pop("Downloads", panel, find);
    }
}
