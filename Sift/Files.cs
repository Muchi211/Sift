using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.Media.Playback;
using Windows.Media.Core;
using Windows.Data.Pdf;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace Sift;

// Local tabs deliberately have no address, web history, or normal WebView profile.
internal sealed class FileView : IDisposable
{
    internal MediaPlayer? Player;
    internal MediaPlayerElement? Video;
    internal MediaSource? Source;
    internal WebView2? Html;
    internal IRandomAccessStream? Stream;
    internal PdfDocument? Pdf;
    internal FileStream? DocumentSource;
    internal string? Error;
    internal bool Closed;
    internal Action? PageChanged;
    uint page;
    internal uint Page
    {
        get => page;
        set
        {
            if (page == value) return;
            page = value;
            PageChanged?.Invoke();
        }
    }
    internal Func<uint, Task>? Turn;
    internal BrowserWindow.VisualReader? Reader;
    internal readonly StackPanel Tools = Stack(2, true);
    internal bool WrapText = true;
    internal Action<int>? ZoomBy;
    internal Func<double>? Scale;
    internal string? PlainText;
    internal CancellationTokenSource? ReadingDocument;
    internal readonly Border FindSlot = new();
    internal Func<int, int, (TextBlock Block, int Offset)>? RevealText;
    internal void CloseHtml()
    {
        var html = Html;
        Html = null;
        try { html?.Close(); } catch { }
    }
    public void Dispose()
    {
        if (Closed) return;
        Closed = true;
        ReadingDocument?.Cancel();
        ReadingDocument?.Dispose();
        ReadingDocument = null;
        PageChanged = null;
        Turn = null;
        Reader?.Dispose();
        Reader = null;
        Tools.Children.Clear();
        ZoomBy = null;
        Scale = null;
        PlainText = null;
        RevealText = null;
        CloseHtml();
        try { Video?.SetMediaPlayer(null); } catch { }
        try { Player?.Pause(); Player?.Dispose(); } catch { }
        try { Source?.Dispose(); } catch { }
        try { Stream?.Dispose(); } catch { }
        Stream = null;
        DocumentSource?.Dispose();
        DocumentSource = null;
        Source = null;
        Player = null;
        Video = null;
        Pdf = null;
    }
}

internal sealed partial class BrowserWindow
{
    bool choosingFiles;
    static string FileGlyph(string path) => LocalFiles.Kind(path) switch
    {
        FileKind.Document => "\uE736",
        FileKind.Pdf => "\uEA90",
        FileKind.Image => "\uEB9F",
        FileKind.Audio => "\uE767",
        FileKind.Video => "\uE714",
        FileKind.Html => "\uE774",
        _ => "\uE8A5"
    };
    async void ChooseFiles()
    {
        if (quitting || App.Testing || choosingFiles)
            return;
        choosingFiles = true;
        var priv = Current.Private;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads, ViewMode = PickerViewMode.List };
            foreach (var suffix in LocalFiles.Extensions)
                picker.FileTypeFilter.Add(suffix);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var files = await picker.PickMultipleFilesAsync();
            if (!quitting && files.Count > 0)
                OpenFiles(files.Select(f => f.Path), priv);
        }
        catch { Notify("Windows could not open the file picker. Try dropping the file on a new tab."); }
        finally { choosingFiles = false; }
    }
    void EnableFileDrops()
    {
        root.AllowDrop = true;
        root.DragOver += (_, e) =>
        {
            if (dragged != null || !e.DataView.Contains(StandardDataFormats.StorageItems))
                return;
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Open in Sift";
            e.Handled = true;
        };
        root.Drop += async (_, e) =>
        {
            if (dragged != null || !e.DataView.Contains(StandardDataFormats.StorageItems))
                return;
            var priv = Current.Private;
            var deferral = e.GetDeferral();
            e.Handled = true;
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                if (!quitting)
                    OpenFiles(items.OfType<StorageFile>().Select(f => f.Path), priv);
            }
            catch { Notify("Could not read the drop. Try Ctrl+O."); }
            finally { deferral.Complete(); }
        };
    }
    void OpenFiles(IEnumerable<string> input, bool priv)
    {
        if (quitting)
            return;
        var paths = input.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var accepted = paths.Where(LocalFiles.CanView).Take(32).ToArray();
        if (accepted.Length == 0)
        {
            Notify("Choose a PDF, DOCX, EPUB, image, media, HTML or text file on a local drive.");
            return;
        }
        Dismiss(false);
        BrowserTab? first = null;
        foreach (var path in accepted)
        {
            var t = Here.Add("", priv, false);
            t.LocalPath = path;
            t.Title = Navigation.Clean(Path.GetFileName(path), 255);
            first ??= t;
        }
        // Creating the other file views lazily avoids opening a whole batch of media players.
        Select(first!);
        if (accepted.Length != paths.Length)
            Notify(accepted.Length == 32 ? "Opened the first 32 supported files." : $"Opened {accepted.Length} of {paths.Length} files. Unsupported files were skipped.");
    }
    async void RevealFile(string path)
    {
        if (App.Testing || quitting)
            return;
        try
        {
            if (!LocalFiles.Available(path))
                throw new FileNotFoundException();
            var file = await StorageFile.GetFileFromPathAsync(path);
            var folder = await file.GetParentAsync();
            var options = new FolderLauncherOptions();
            options.ItemsToSelect.Add(file);
            if (folder != null && await Launcher.LaunchFolderAsync(folder, options))
                return;
        }
        catch { }
        if (LocalFiles.Available(path) && Explore(path, true)) return;
        Notify("This file may have moved or been deleted.");
    }

    async Task LoadFile(PageState page)
    {
        if (page.Disposed || page.Tab.LocalPath is not string path)
            return;
        if (page.Tab == Current) DismissFind();
        page.File?.Dispose();
        var view = page.File = new FileView();
        page.Playing = false;
        page.Loading = true;
        bool Live() => !quitting && page.File == view && !view.Closed && !page.Disposed;
        var frame = GridOf(null, [Auto, Auto, Star()]);
        var bar = frame.Add(GridOf([Star(), Auto, Star()]));
        bar.BorderBrush = Line;
        bar.BorderThickness = new(0, 0, 0, 1);
        bar.Padding = new(10, 6, 10, 6);
        var info = bar.Add(GridOf([Auto, Star()]));
        info.Margin = new(3, 0, 12, 0);
        info.Add(Icon(FileGlyph(path), 18, Accent));
        var labels = info.Add(Stack(), 1);
        labels.VerticalAlignment = V.Center;
        labels.Margin = new(10, 0, 0, 0);
        labels.Children.Add(Text(page.Tab.Label, 13, Ink, true));
        Name(info, page.Tab.Label);
        var meta = Text("Opening…", 11, Muted);
        labels.Children.Add(meta);
        var commands = bar.Add(Scroller(view.Tools, true), 1);
        commands.HorizontalContentAlignment = H.Center;
        commands.VerticalAlignment = V.Center;
        commands.IsTabStop = false;
        var actions = bar.Add(Stack(3, true), 2);
        actions.HorizontalAlignment = H.Right;
        actions.VerticalAlignment = V.Center;
        var findPdf = Tool("\uE721", "Find and copy PDF text  Ctrl+F", () =>
        {
            FocusPane(page.Tab);
            if (pdfFind?.Page == page) DismissFind();
            else FindOnPage();
        });
        findPdf.Visible(false);
        actions.Children.Add(findPdf);
        var folder = Tool("\uE838", "Show in folder", () => RevealFile(path));
        var open = Tool("\uE8E5", "Open files  Ctrl+O", ChooseFiles);
        actions.Children.Add(folder);
        actions.Children.Add(open);
        void FitCommands()
        {
            // Keep every command reachable even in a narrow split pane.
            var w = bar.ActualWidth;
            bool compact = w < 760 && view.Tools.Children.Count != 0;
            info.Visible(!compact);
            bar.ColumnDefinitions[0].Width = compact ? Px(0) : Star();
            bar.ColumnDefinitions[1].Width = compact ? Star() : Auto;
            bar.ColumnDefinitions[2].Width = compact || view.Tools.Children.Count == 0 ? Auto : Star();
            findPdf.Visible(view.Pdf != null && w >= 325);
            open.Visible(w >= 530);
            folder.Visible(w >= (view.Pdf != null ? 485 : 430));
        }
        bar.SizeChanged += (_, _) => FitCommands();
        view.Tools.SizeChanged += (_, _) => FitCommands();
        frame.Add(view.FindSlot, 0, 1);
        var area = frame.Add(GridOf(), 0, 2);
        var pending = area.Add(Stack(14));
        pending.VerticalAlignment = V.Center;
        pending.HorizontalAlignment = H.Center;
        pending.Children.Add(new ProgressRing { Width = 26, Height = 26, IsActive = true });
        pending.Children.Add(Text("Opening file…", 13, Muted));
        frame.Background = Ground;
        page.Content(frame);
        Changed();
        void Error(string message)
        {
            if (!Live())
                return;
            view.Error = message;
            // Release the stream so the file can be fixed or replaced before retry.
            view.Dispose();
            meta.Text = "Unavailable";
            page.Loading = page.Playing = false;
            var box = Stack(11);
            box.MaxWidth = 430;
            box.VerticalAlignment = V.Center;
            box.HorizontalAlignment = H.Center;
            box.Margin = new(22);
            var icon = Icon(FileGlyph(path), 28, Warning);
            icon.HorizontalAlignment = H.Left;
            box.Children.Add(icon);
            box.Children.Add(Text("Could not open " + page.Tab.Label, 20, Ink, true));
            box.Children.Add(Prose(message, 14));
            var choices = Stack(8, true);
            choices.Margin = new(0, 6, 0, 0);
            choices.Children.Add(LabelButton("Try again", () => _ = LoadFile(page), true));
            choices.Children.Add(LabelButton("Open files", ChooseFiles));
            box.Children.Add(choices);
            area.Children.Clear();
            area.Add(Scroller(box));
            Changed();
        }
        try
        {
            if (!LocalFiles.CanView(path) || !await Task.Run(() => LocalFiles.Available(path)))
                throw new InvalidDataException("Choose an available file on a local drive. Network shares, links and online-only files are skipped.");
            if (!Live())
                return;
            var kind = LocalFiles.Kind(path);
            var length = new FileInfo(path).Length;
            var detail = LocalFiles.Size(length);
            meta.Text = Path.GetExtension(path).TrimStart('.').ToUpperInvariant() + "  ·  " + detail;
            if (kind == FileKind.Document)
            {
                view.ReadingDocument = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                var token = view.ReadingDocument.Token;
                var book = await Task.Run(() => DocumentPreview.Read(path, token), token);
                if (!Live()) return;
                meta.Text = Path.GetExtension(path).TrimStart('.').ToUpperInvariant() + "  ·  Text preview";
                DisplayDocument(area, page, view, book);
            }
            else if (kind is FileKind.Text or FileKind.Html)
            {
                var value = await Task.Run(() => LocalFiles.ReadText(path));
                if (!Live())
                    return;
                if (kind == FileKind.Text)
                    DisplayText(area, view, value);
                else
                {
                    var preview = await Task.Run(() => LocalFiles.Html(value));
                    if (!Live())
                        return;
                    meta.Text = "Offline HTML  ·  " + detail;
                    await DisplayHtml(area, view, preview, value, meta);
                }
            }
            else
            {
                var openFile = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
                var stream = openFile.AsRandomAccessStream();
                if (!Live())
                {
                    stream.Dispose();
                    return;
                }
                view.Stream = stream;
                switch (kind)
                {
                    case FileKind.Pdf:
                        view.DocumentSource = openFile;
                        PdfDocument doc;
                        try { doc = await PdfDocument.LoadFromStreamAsync(stream); }
                        catch { throw new InvalidDataException("Windows could not read the PDF. The document may be damaged or require a password."); }
                        if (!Live()) return;
                        if (doc.PageCount == 0) throw new InvalidDataException("This PDF has no pages.");
                        view.Pdf = doc;
                        FitCommands();
                        using (var first = doc.GetPage(0))
                        {
                            var size = first.Size;
                            view.Reader = new VisualReader(this, area, view, size.Width, size.Height);
                        }
                        await view.Reader.Start();
                        break;
                    case FileKind.Image:
                        var decoder = await BitmapDecoder.CreateAsync(stream);
                        if (!Live()) return;
                        var w = decoder.OrientedPixelWidth;
                        var h = decoder.OrientedPixelHeight;
                        if (w == 0 || h == 0 || (long)w * h > 160000000)
                            throw new InvalidDataException("The image is empty or too large to display safely.");
                        var source = new BitmapImage { DecodePixelType = DecodePixelType.Physical };
                        if (Math.Max(w, h) > 6144)
                        {
                            if (w >= h) source.DecodePixelWidth = 6144;
                            else source.DecodePixelHeight = 6144;
                        }
                        stream.Seek(0);
                        await source.SetSourceAsync(stream);
                        if (!Live()) return;
                        meta.Text = $"{w} × {h}  ·  " + detail;
                        view.Reader = new VisualReader(this, area, view, w, h, source);
                        await view.Reader.Start();
                        break;
                    case FileKind.Audio:
                    case FileKind.Video:
                        PlayFile(area, view, page, kind == FileKind.Audio, Error);
                        break;
                }
            }
        }
        catch (OperationCanceledException) when (!Live()) { }
        catch (InvalidDataException error) { Error(error.Message); }
        catch (Exception ex)
        {
            App.TraceCheck("File viewer error " + ex.GetType().Name + $" 0x{ex.HResult:X8}");
            Error("Check that the file is readable, unlocked and supported by the codecs on this PC.");
        }
        finally
        {
            if (Live())
            {
                page.Loading = false;
                Changed();
            }
        }
    }
    Border FileDivider() => new() { Width = 1, Background = Line, Margin = new(6, 6, 6, 6) };
    Button FileZoom(FileView view, Action click, string label)
    {
        view.Tools.Children.Add(Tool("\uE71F", "Zoom out  Ctrl+−", () => view.ZoomBy?.Invoke(-1), 30));
        var percent = Clickable("100%", label, click, 30);
        percent.FontSize = 12;
        percent.MinWidth = 54;
        percent.Background = Tile;
        view.Tools.Children.Add(percent);
        view.Tools.Children.Add(Tool("\uE8A3", "Zoom in  Ctrl++", () => view.ZoomBy?.Invoke(1), 30));
        return percent;
    }
    void DisplayText(Grid area, FileView view, string value, LocalFiles.Preview? article = null)
    {
        area.Children.Clear();
        var body = Stack();
        body.Margin = new(28, article == null ? 24 : 42, 28, 32);
        var scroll = area.Add(Scroller(body));
        scroll.SizeChanged += (_, e) => body.MinWidth = Math.Clamp(e.NewSize.Width - 56, 0, article == null ? 960 : 800);
        var blocks = new List<(TextBlock Block, int Start)>();
        double scale = 1;
        view.PlainText = value;
        view.Scale = () => scale;
        var zoom = FileZoom(view, () => view.ZoomBy?.Invoke(0), "Reset zoom  Ctrl+0");
        view.Tools.Children.Add(FileDivider());
        Button wrap = null!;
        wrap = Clickable("Wrap", "Wrap long lines", ToggleWrap, 30);
        wrap.FontSize = 13;
        view.Tools.Children.Add(wrap);
        view.Tools.Children.Add(Tool("\uE721", "Find in file  Ctrl+F", FindOnPage));
        void ToggleWrap()
        {
            view.WrapText = !view.WrapText;
            ApplyWrap();
        }
        void ApplyWrap()
        {
            bool on = view.WrapText;
            wrap.Background = on ? ActiveTab : Clear;
            wrap.Foreground = on ? Accent : Ink;
            Name(wrap, on ? "Wrap long lines · On" : "Wrap long lines · Off");
            scroll.HorizontalScrollBarVisibility = on ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            scroll.HorizontalScrollMode = on ? ScrollMode.Disabled : ScrollMode.Enabled;
            body.MaxWidth = on ? (article == null ? 960 : 800) : double.PositiveInfinity;
            foreach (var (block, _) in blocks)
                block.TextWrapping = on ? TextWrapping.Wrap : TextWrapping.NoWrap;
        }
        ApplyWrap();
        void SizeText(TextBlock block, int start)
        {
            bool heading = start == 0 && article?.HeadingLength > 0;
            block.FontSize = (heading ? 31 : article == null ? 15 : 17) * scale;
            block.LineHeight = (heading ? 40 : article == null ? 23 : 28) * scale;
        }
        view.ZoomBy = direction =>
        {
            scale = ZoomStep(scale, direction);
            zoom.Content = $"{Math.Round(scale * 100)}%";
            foreach (var (block, start) in blocks) SizeText(block, start);
        };
        int at = 0;
        const int batch = 96000;
        void MoreText(int target = -1, int length = 0)
        {
            var stop = Math.Min(value.Length, at + batch);
            while (at < stop)
            {
                bool heading = at == 0 && article?.HeadingLength > 0;
                int end = heading ? article!.HeadingLength : Math.Min(at + 16000, value.Length);
                if (!heading && end < value.Length)
                {
                    int split = value.LastIndexOf('\n', end - 1, end - at);
                    if (split > at + 8000) end = split + 1;
                    else if (char.IsHighSurrogate(value[end - 1])) end--;
                }
                if (at <= target && target < end && target + length > end)
                    end = target + length;
                var text = Prose(value[at..end], 15 * scale, Ink);
                text.IsTextSelectionEnabled = true;
                text.TextWrapping = view.WrapText ? TextWrapping.Wrap : TextWrapping.NoWrap;
                text.FlowDirection = Rtl(text.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                if (article == null) text.FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI");
                if (heading) text.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                SizeText(text, at);
                body.Children.Add(text);
                blocks.Add((text, at));
                at = end;
            }
            if (at < value.Length)
            {
                body.Children.Add(LabelButton("Next section", () =>
                {
                    WindowAt(at);
                    scroll.ChangeView(0, 0, null, true);
                }));
            }
        }
        // Jump straight to a distant match without constructing a TextBlock tree for the
        // entire file. Keep a way back to earlier text and don't split a UTF-16 pair.
        void WindowAt(int start, int target = -1, int length = 0)
        {
            body.Children.Clear();
            blocks.Clear();
            if (start > 0 && char.IsLowSurrogate(value[start])) start--;
            at = start;
            if (start > 0)
                body.Children.Add(LabelButton("Previous section", () =>
                {
                    WindowAt(Math.Max(0, start - batch + 16000));
                    scroll.ChangeView(null, 0, null, true);
                }));
            MoreText(target, length);
        }
        view.RevealText = (index, length) =>
        {
            bool Includes((TextBlock Block, int Start) entry) =>
                entry.Start <= index && index + length <= entry.Start + entry.Block.Text.Length;
            var found = blocks.FindIndex(Includes);
            if (found < 0)
            {
                WindowAt(Math.Max(0, index - 8000), index, length);
                found = blocks.FindIndex(Includes);
            }
            var (block, start) = blocks[found];
            return (block, index - start);
        };
        WindowAt(0);
        if (value.Length == 0) body.Children.Add(Text("This file is empty.", 15, Muted));
    }
    async Task DisplayHtml(Grid area, FileView view, LocalFiles.Preview preview, string source, TextBlock meta)
    {
        void ShowText(bool raw, bool canPreview)
        {
            if (view.Closed) return;
            if (ToolPage?.File == view) DismissFind();
            view.CloseHtml();
            view.Tools.Children.Clear();
            meta.Text = raw ? "HTML source" : "Offline HTML  ·  Text only";
            DisplayText(area, view, raw ? source : preview.Text, raw ? null : preview);
            view.Tools.Children.Add(FileDivider());
            view.Tools.Children.Add(Clickable(raw ? "Preview" : "Source", raw ? "Show offline preview" : "View HTML source", () =>
            {
                if (raw && canPreview) _ = DisplayHtml(area, view, preview, source, meta);
                else ShowText(!raw, false);
            }, 30));
        }
        void TextFallback() => ShowText(false, false);
        if (ToolPage?.File == view) DismissFind();
        view.Tools.Children.Clear();
        view.Scale = null;
        view.ZoomBy = null;
        view.RevealText = null;
        view.PlainText = null;
        if (preview.Markup == null)
        {
            TextFallback();
            return;
        }
        try
        {
            meta.Text = "Offline HTML  ·  No scripts";
            var env = await Engine().WaitAsync(TimeSpan.FromSeconds(10), lifetime.Token);
            if (view.Closed) return;
            var options = env.CreateCoreWebView2ControllerOptions();
            options.ProfileName = "LocalPreview_" + profileId.ToString("N");
            options.IsInPrivateModeEnabled = true;
            var control = view.Html = new WebView2 { AllowDrop = false };
            area.Children.Clear();
            area.Add(control);
            await control.EnsureCoreWebView2Async(env, options).AsTask().WaitAsync(TimeSpan.FromSeconds(10), lifetime.Token);
            if (view.Closed) return;
            var core = control.CoreWebView2;
            if (core == null || !core.Profile.IsInPrivateModeEnabled) { TextFallback(); return; }
            ApplyWebTheme(core);
            core.Settings.IsScriptEnabled = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != "about:blank";
            core.FrameNavigationStarting += (_, e) => e.Cancel = true;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (!e.Request.Uri.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                    e.Response = env.CreateWebResourceResponse(null, 403, "Offline", "Cache-Control: no-store");
            };
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && !view.Closed)
                    DispatcherQueue.TryEnqueue(() => { if (view.Html == control) TextFallback(); });
            };
            core.NavigateToString(preview.Markup);
            view.Tools.Children.Add(Tool("\uE721", "Find in preview  Ctrl+F", FindOnPage));
            view.Tools.Children.Add(Tool("\uE749", "Print preview  Ctrl+P", PrintPage));
            view.Tools.Children.Add(FileDivider());
            view.Tools.Children.Add(Clickable("Source", "View HTML source", () => ShowText(true, true), 30));
        }
        catch { TextFallback(); }
    }

    void PlayFile(Grid area, FileView view, PageState page, bool audio, Action<string> error)
    {
        var path = page.Tab.LocalPath!;
        var player = view.Player = new MediaPlayer { AutoPlay = false, IsMuted = page.Tab.Muted };
        var video = view.Video = new MediaPlayerElement
        {
            AreTransportControlsEnabled = true, AutoPlay = false, Stretch = Stretch.Uniform
        };
        video.SetMediaPlayer(player);
        var transport = video.TransportControls;
        transport.IsPlaybackRateButtonVisible = transport.IsPlaybackRateEnabled = true;
        transport.IsRepeatButtonVisible = transport.IsRepeatEnabled = true;
        transport.IsSkipForwardButtonVisible = transport.IsSkipForwardEnabled = true;
        transport.IsSkipBackwardButtonVisible = transport.IsSkipBackwardEnabled = true;
        if (audio)
        {
            video.MaxWidth = 720;
            video.Height = 118;
            video.TransportControls.IsCompact = true;
        }
        video.TransportControls.ShowAndHideAutomatically = !audio;
        var source = view.Source = MediaSource.CreateFromStream(view.Stream, LocalFiles.Mime(path));
        player.MediaFailed += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (!view.Closed)
                error("Windows could not play this file. It may need a different codec or be damaged.");
        });
        player.PlaybackSession.PlaybackStateChanged += (session, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (view.Closed || quitting) return;
            page.Playing = session.PlaybackState == MediaPlaybackState.Playing;
            Changed();
        });
        area.Children.Clear();
        if (audio)
        {
            area.Background = Tile;
            var stack = area.Add(Stack(16));
            stack.VerticalAlignment = V.Center;
            stack.Margin = new(16);
            stack.MaxWidth = 680;
            stack.Children.Add(new Border { Width = 104, Height = 104, CornerRadius = new(26), Background = ActiveTab,
                Child = Icon("\uE767", 42, Accent), HorizontalAlignment = H.Center });
            var title = Text(page.Tab.Label, 18, Ink, true);
            title.HorizontalAlignment = H.Center;
            stack.Children.Add(title);
            stack.Children.Add(video);
        }
        else
        {
            area.Background = Brush(0x000000);
            area.Add(video);
        }
        player.Source = source;
    }
}
