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
    internal string? Error;
    internal bool Closed;
    internal uint Page;
    internal Func<uint, Task>? Turn;
    internal Action? Repaint;
    internal Action<int>? ZoomBy;
    internal Func<double>? Scale;
    internal string? PlainText;
    internal readonly Border FindSlot = new();
    internal Func<int, int, (TextBlock Block, int Offset)>? RevealText;
    internal void CloseHtml()
    {
        try { Html?.Close(); } catch { }
        Html = null;
    }
    public void Dispose()
    {
        Closed = true;
        Turn = null;
        Repaint = null;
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
            Notify("Choose a local PDF, image, video, audio, HTML or text file.");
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
        var bar = frame.Add(GridOf([Auto, Star(), Auto, Auto]));
        bar.BorderBrush = Line;
        bar.BorderThickness = new(0, 0, 0, 1);
        bar.Padding = new(13, 5, 8, 5);
        bar.Add(Icon(FileGlyph(path), 15, Accent));
        var meta = bar.Add(Text(page.Tab.Label, 12.5, Ink, true), 1);
        meta.Margin = new(9, 0, 12, 0);
        Name(meta, page.Tab.Label);
        bar.Add(Tool("\uE838", "Show in folder", () => RevealFile(path)), 2);
        bar.Add(Tool("\uE8E5", "Open files  Ctrl+O", ChooseFiles), 3);
        frame.Add(view.FindSlot, 0, 1);
        var area = frame.Add(GridOf(), 0, 2);
        area.Add(new ProgressRing { Width = 26, Height = 26, IsActive = true });
        view.Repaint = () =>
        {
            bar.BorderBrush = Line;
            meta.Foreground = Ink;
            frame.Background = Ground;
        };
        view.Repaint();
        page.Content(frame);
        Changed();
        void Error(string message)
        {
            if (!Live())
                return;
            view.Error = message;
            page.Loading = page.Playing = false;
            var box = Stack(11);
            box.MaxWidth = 430;
            box.VerticalAlignment = V.Center;
            box.HorizontalAlignment = H.Center;
            box.Margin = new(22);
            box.Children.Add(Text("Could not open file", 21, Ink, true));
            box.Children.Add(Prose(message, 14));
            box.Children.Add(LabelButton("Open another file", ChooseFiles, true));
            area.Children.Clear();
            area.Add(box);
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
            meta.Text = page.Tab.Label + "    ·    " + detail;
            if (kind is FileKind.Text or FileKind.Html)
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
                    meta.Text = page.Tab.Label + "    ·    Offline HTML";
                    await DisplayHtml(area, view, preview, value, meta, page.Tab.Label);
                }
            }
            else
            {
                var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous)
                    .AsRandomAccessStream();
                if (!Live())
                {
                    stream.Dispose();
                    return;
                }
                view.Stream = stream;
                switch (kind)
                {
                    case FileKind.Pdf:
                        await DisplayPdf(area, view);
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
                        meta.Text = page.Tab.Label + $"    ·    {w} × {h}    ·    " + detail;
                        Picture(area, view, source);
                        break;
                    case FileKind.Audio:
                    case FileKind.Video:
                        PlayFile(area, view, page, kind == FileKind.Audio, Error);
                        break;
                }
            }
        }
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
    void DisplayText(Grid area, FileView view, string value, string note = "")
    {
        area.Children.Clear();
        var wrap = area.Add(GridOf(null, [Auto, Star()]));
        var line = wrap.Add(Text(note, 12, Muted));
        line.Margin = new(18, 10, 18, 0);
        line.Visible(note != "");
        var body = Stack(0);
        body.Margin = new(24, 18, 24, 26);
        var scroll = wrap.Add(Scroller(body), 0, 1);
        var blocks = new List<(TextBlock Block, int Start)>();
        double scale = 1;
        view.PlainText = value;
        view.Scale = () => scale;
        view.ZoomBy = direction =>
        {
            scale = ZoomStep(scale, direction);
            foreach (var (block, _) in blocks)
            {
                block.FontSize = 15 * scale;
                block.LineHeight = 23 * scale;
            }
        };
        int at = 0;
        const int batch = 96000;
        void MoreText(int target = -1, int length = 0)
        {
            var stop = Math.Min(value.Length, at + batch);
            while (at < stop)
            {
                int end = Math.Min(at + 16000, value.Length);
                if (end < value.Length)
                {
                    int split = value.LastIndexOf('\n', end - 1, end - at);
                    if (split > at + 8000) end = split + 1;
                    else if (char.IsHighSurrogate(value[end - 1])) end--;
                }
                if (at <= target && target < end && target + length > end)
                    end = target + length;
                var text = Prose(value[at..end], 15 * scale, Ink);
                text.IsTextSelectionEnabled = true;
                text.FlowDirection = Rtl(text.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                text.FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI");
                text.LineHeight = 23 * scale;
                body.Children.Add(text);
                blocks.Add((text, at));
                at = end;
            }
            if (at < value.Length)
            {
                var next = LabelButton("Load more text", () => { });
                next.Click += (_, _) => { body.Children.Remove(next); MoreText(); };
                body.Children.Add(next);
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
                body.Children.Add(LabelButton("Load previous text", () =>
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
        var prior = view.Repaint;
        view.Repaint = () => { prior?.Invoke(); line.Foreground = Muted; foreach (var (block, _) in blocks) block.Foreground = Ink; };
    }
    async Task DisplayHtml(Grid area, FileView view, LocalFiles.Preview preview, string source, TextBlock meta, string name)
    {
        void TextFallback()
        {
            if (view.Closed) return;
            view.CloseHtml();
            meta.Text = name + "    ·    HTML in text view";
            DisplayText(area, view, preview.Text.Length > 0 ? preview.Text : source, "Offline preview  ·  Scripts and remote content are off");
        }
        if (preview.Markup == null)
        {
            TextFallback();
            return;
        }
        try
        {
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
        }
        catch { TextFallback(); }
    }

    (Image Image, ScrollViewer Scroll, StackPanel Tools) Picture(Grid area, FileView view, BitmapImage? source = null)
    {
        area.Children.Clear();
        var wrap = area.Add(GridOf(null, [Auto, Star()]));
        var tools = Stack(3, true);
        wrap.Add(Scroller(tools, true));
        tools.HorizontalAlignment = H.Center;
        tools.Margin = new(0, 5, 0, 5);
        var image = new Image { Source = source, Stretch = Stretch.Uniform, HorizontalAlignment = H.Center, VerticalAlignment = V.Center };
        var holder = GridOf();
        holder.Add(image);
        var scroll = wrap.Add(new ScrollViewer
        {
            Content = holder, ZoomMode = ZoomMode.Enabled, MinZoomFactor = 1, MaxZoomFactor = 6,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Enabled,
            HorizontalContentAlignment = H.Center, VerticalContentAlignment = V.Center,
            Background = Tile
        }, 0, 1);
        bool viewIsImage = source != null;
        void FitImage()
        {
            holder.Width = Math.Max(1, scroll.ActualWidth - 2);
            holder.Height = Math.Max(1, scroll.ActualHeight - 2);
            if (image.Source is not BitmapImage bitmap || bitmap.PixelWidth == 0 || bitmap.PixelHeight == 0) return;
            double scale = Math.Max(.0001, Math.Min((holder.Width - 16) / bitmap.PixelWidth, (holder.Height - 16) / bitmap.PixelHeight));
            if (viewIsImage && bitmap.PixelWidth < 32 && bitmap.PixelHeight < 32)
                scale = Math.Min(64, scale);
            image.Width = bitmap.PixelWidth * scale;
            image.Height = bitmap.PixelHeight * scale;
        }
        scroll.SizeChanged += (_, _) => FitImage();
        image.RegisterPropertyChangedCallback(Image.SourceProperty, (_, _) => FitImage());
        image.ImageOpened += (_, _) => FitImage();
        var zoom = Clickable("Fit", "Fit to window", () => scroll.ChangeView(0, 0, 1, !MotionEnabled), 30);
        zoom.MinWidth = 54;
        scroll.ViewChanged += (_, _) => zoom.Content = scroll.ZoomFactor <= 1.005 ? "Fit" : $"{scroll.ZoomFactor:P0}";
        void Zoom(float step)
        {
            float scale = Math.Clamp(scroll.ZoomFactor * step, 1, 6);
            var ratio = scale / scroll.ZoomFactor;
            double X(double offset, double size) => Math.Max(0, (offset + size / 2) * ratio - size / 2);
            scroll.ChangeView(X(scroll.HorizontalOffset, scroll.ViewportWidth), X(scroll.VerticalOffset, scroll.ViewportHeight), scale, !MotionEnabled);
        }
        tools.Children.Add(Tool("\uE71F", "Zoom out", () => Zoom(.8f)));
        tools.Children.Add(zoom);
        tools.Children.Add(Tool("\uE8A3", "Zoom in", () => Zoom(1.25f)));
        view.Scale = () => scroll.ZoomFactor;
        view.ZoomBy = direction =>
        {
            if (direction == 0) scroll.ChangeView(0, 0, 1, !MotionEnabled);
            else Zoom(direction > 0 ? 1.25f : .8f);
        };
        var repaint = view.Repaint;
        view.Repaint = () => { repaint?.Invoke(); scroll.Background = Tile; };
        return (image, scroll, tools);
    }
    async Task DisplayPdf(Grid area, FileView view)
    {
        PdfDocument doc;
        try { doc = await PdfDocument.LoadFromStreamAsync(view.Stream); }
        catch { throw new InvalidDataException("Windows could not read the PDF. The document may be damaged or require a password."); }
        if (view.Closed) return;
        if (doc.PageCount == 0) throw new InvalidDataException("This PDF has no pages.");
        view.Pdf = doc;
        var (image, scroll, tools) = Picture(area, view);
        int serial = 0;
        var jump = new TextBox { Width = 55, MinWidth = 40, MaxLength = 7, FontSize = 13, Padding = new(6, 4, 6, 4), TextAlignment = TextAlignment.Center };
        Name(jump, "Page number, press Enter");
        Button prev = null!, next = null!;
        prev = Tool("\uE76B", "Previous page", () => { if (view.Page > 0) _ = Turn(view.Page - 1); });
        next = Tool("\uE76C", "Next page", () => _ = Turn(view.Page + 1));
        var number = Text("/ " + doc.PageCount, 13, Muted);
        var rule = new Border { Width = 1, Background = Line, Margin = new(8, 5, 8, 5) };
        tools.Children.Insert(0, prev);
        tools.Children.Insert(1, jump);
        tools.Children.Insert(2, number);
        tools.Children.Insert(3, next);
        tools.Children.Insert(4, rule);
        async Task Turn(uint index)
        {
            if (view.Closed || index >= doc.PageCount) return;
            int ticket = ++serial;
            jump.Text = (index + 1).ToString();
            prev.IsEnabled = next.IsEnabled = jump.IsEnabled = false;
            try
            {
                using var page = doc.GetPage(index);
                using var dest = new InMemoryRandomAccessStream();
                var size = page.Size;
                double scale = 2500 / Math.Max(1, Math.Max(size.Width, size.Height));
                await page.RenderToStreamAsync(dest, new PdfPageRenderOptions
                {
                    DestinationWidth = (uint)Math.Clamp(size.Width * scale, 1, 2500),
                    DestinationHeight = (uint)Math.Clamp(size.Height * scale, 1, 2500)
                });
                if (view.Closed || ticket != serial) return;
                var bitmap = new BitmapImage();
                dest.Seek(0);
                await bitmap.SetSourceAsync(dest);
                if (view.Closed || ticket != serial) return;
                view.Page = index;
                image.Source = bitmap;
                scroll.ChangeView(0, 0, 1, true);
            }
            catch
            {
                if (view.Closed) return;
                if (image.Source == null) throw new InvalidDataException("Windows could not display this PDF page.");
                Notify("Could not display that page.");
            }
            finally
            {
                if (!view.Closed && ticket == serial)
                {
                    jump.IsEnabled = true;
                    jump.Text = (view.Page + 1).ToString();
                    prev.IsEnabled = view.Page > 0;
                    next.IsEnabled = view.Page + 1 < doc.PageCount;
                }
            }
        }
        view.Turn = Turn;
        jump.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (uint.TryParse(jump.Text, out var n) && n >= 1 && n <= doc.PageCount) _ = Turn(n - 1);
            else jump.Text = (view.Page + 1).ToString();
        };
        await Turn(0);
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
            var stack = area.Add(Stack(18));
            stack.VerticalAlignment = V.Center;
            stack.Margin = new(16);
            stack.Children.Add(Icon("\uE767", 36, Accent));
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
