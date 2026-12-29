using System.Text;
using System.Text.Json;
namespace Sift;

internal sealed partial class BrowserWindow
{
    async Task ReadNetwork(PageState p, string url, bool remember = true)
    {
        if (p.Disposed || p.Tab.Local || !Navigation.Web(url))
            return;
        if (p.Tab == Current) DismissFind();
        p.ReadCancel?.Cancel();
        p.ReadCancel?.Dispose();
        using var limit = new CancellationTokenSource();
        p.ReadCancel = limit;
        int ticket = ++p.Ticket;
        if (remember && p.TextMode && p.Tab.Url != url)
        {
            p.Back.Push(p.Tab.Url);
            p.Forward.Clear();
        }
        p.CloseWeb();
        p.TextMode = true;
        p.Tab.Url = url;
        p.Tab.Title = "";
        p.Loading = true;
        p.Failure = null;
        p.Article = null;
        var label = Text("Opening text view…", 14, Muted);
        label.HorizontalAlignment = H.Center;
        p.Content(label);
        Changed();
        try
        {
            var doc = await Article.Fetch(url, limit.Token);
            if (p.Disposed || p.Ticket != ticket)
                return;
            p.Tab.Url = doc.Url;
            p.Tab.Title = doc.Title;
            p.Article = doc;
            state.Record(p.Tab);
            ShowArticle(p);
        }
        catch (Exception e)
        {
            if (!p.Disposed && p.Ticket == ticket)
                ShowProblem(p, e is OperationCanceledException ? "The request timed out." : e.Message);
        }
        finally
        {
            if (p.ReadCancel == limit)
                p.ReadCancel = null;
            if (!p.Disposed && p.Ticket == ticket)
            {
                p.Loading = false;
                Changed();
            }
        }
    }
    // Load the article extractor on first use only.
    private static class ReaderCode
    {
        internal static readonly string Extract = NoMusic.Resource("ReaderMode.js")
            .Replace("/*__READABILITY__*/", NoMusic.Resource("Readability.js"));
    }

    async void ToggleReader(BrowserTab tab)
    {
        if (!pages.TryGetValue(tab.Id, out var p) || tab.IsBlank || tab.Local)
            return;
        DismissFind();
        Dismiss(false);
        if (p.TextMode)
        {
            _ = Navigate(p, tab.Url, true);
            return;
        }
        if (p.Article != null)
        {
            p.Article = null;
            p.Content(null);
            RenderBar();
            p.View?.Focus(FocusState.Programmatic);
            return;
        }
        if (p.Core == null || p.Failure != null)
        {
            await ReadNetwork(p, tab.Url, false);
            return;
        }
        var ticket = p.Ticket;
        string original = tab.Url;
        try
        {
            var json = await p.Core.ExecuteScriptAsync(ReaderCode.Extract + "(document)");
            var html = JsonSerializer.Deserialize<string>(json) ?? "";
            var doc = await Task.Run(() => Article.Extract(original, html));
            if (p.Disposed || ticket != p.Ticket || original != tab.Url)
                return;
            p.Article = doc.Title == Navigation.Authority(original) ? doc with
            {
                Title = tab.Label
            } : doc;
            ShowArticle(p);
            RenderBar();
        }
        catch { Notify("No readable article was found on this page."); }
    }
    sealed record ReadingSurface(List<TextBlock> Blocks, Action<int> Zoom, Border FindSlot);
    // Newly opened articles use the last choice in this window. Keep other
    // open readers at their existing layout, including readers in split panes.
    readonly record struct ReaderStyle(bool Sans, int Width, int Spacing);
    ReaderStyle readerStyle;

    static int ReaderWords(List<ParagraphData> paragraphs)
    {
        int words = 0;
        foreach (var paragraph in paragraphs)
        {
            bool inWord = false;
            foreach (var r in paragraph.Text.EnumerateRunes())
            {
                // Keep combining marks (including Arabic vowel signs) attached
                // to their base letter. Ignore lone punctuation and symbols.
                if (Rune.IsWhiteSpace(r) || r.Value is ',' or ';' or '،' or '؛' or '؟' or '—')
                    inWord = false;
                else if (!inWord && Rune.IsLetterOrDigit(r))
                {
                    inWord = true;
                    words++;
                }
            }
        }
        return words;
    }

    void ReadingPreferences(Button anchor, ReaderStyle style, Action<ReaderStyle> apply)
    {
        var menu = new SiftMenu();
        void Choice(string label, ReaderStyle value) =>
            menu.Option(label + (style == value ? "    Selected" : ""), () =>
            {
                if (style != value) apply(value);
                if (anchor.IsLoaded) anchor.Focus(FocusState.Programmatic);
            }, style == value ? "\uE73E" : null);
        Choice("Serif", style with { Sans = false });
        Choice("Sans serif", style with { Sans = true });
        menu.Divider();
        Choice("Narrow column", style with { Width = -1 });
        Choice("Standard column", style with { Width = 0 });
        Choice("Wide column", style with { Width = 1 });
        menu.Divider();
        Choice("Compact spacing", style with { Spacing = -1 });
        Choice("Standard spacing", style with { Spacing = 0 });
        Choice("Relaxed spacing", style with { Spacing = 1 });
        menu.Divider();
        menu.Option("Restore defaults", () =>
        {
            apply(default);
            if (anchor.IsLoaded) anchor.Focus(FocusState.Programmatic);
        }, "\uE777");
        OpenMenu(menu, anchor, "Reading preferences");
    }

    void ShowArticle(PageState page)
    {
        if (page.Article is not { } doc)
            return;
        if (localFind?.Page == page) DismissFind();
        var root = GridOf(null, [Auto, Auto, Star()]);
        var toolbar = GridOf([Star(), Auto, Auto, Auto, Auto, Auto, Auto]);
        toolbar.Padding = new(9, 4, 9, 4);
        toolbar.Background = Tile;
        var header = toolbar.Add(GridOf([Auto, Star()]));
        header.Padding = new(5, 0, 0, 0);
        header.ColumnSpacing = 12;
        header.Add(Text(page.TextMode ? "Text view" : "Reading mode", 13, Ink, true));
        int words = ReaderWords(doc.Items);
        var estimate = $"{Math.Max(1, (words + 219) / 220):N0} min read";
        var details = $"{estimate}  ·  {words:N0} {(words == 1 ? "word" : "words")}";
        var summary = header.Add(Text(details, 12, Muted), 1);
        Name(summary, details);
        var readable = new List<TextBlock>(doc.Items.Count + 1);
        var style = readerStyle;
        var content = Stack(18);
        content.Padding = new(32, 48, 32, 96);
        content.HorizontalAlignment = H.Stretch;
        var scroll = Scroller(content);
        var find = toolbar.Add(Tool("\uE721", "Find in article  Ctrl+F", () =>
        {
            FocusPane(page.Tab);
            FindOnPage();
        }, 31, 14), 1);
        var zoomText = Text("", 12, Ink, true);
        Button prefs = null!, smaller = null!, larger = null!, zoom = null!;
        prefs = toolbar.Add(Clickable(Text("Aa", 16, Ink, true), "Reading preferences", () =>
        {
            FocusPane(page.Tab);
            ReadingPreferences(prefs, style, value =>
            {
                if (page.Disposed || page.Surface.Child != root) return;
                style = readerStyle = value;
                Reflow();
            });
        }, 30), 2);
        prefs.Width = 38;
        smaller = toolbar.Add(Tool("\uE738", "Smaller text  Ctrl+−", () => Scale(-1), 30, 12), 3);
        zoom = toolbar.Add(Clickable(zoomText, "Reset text size  Ctrl+0", () => Scale(0), 30), 4);
        zoom.Width = 54;
        larger = toolbar.Add(Tool("\uE710", "Larger text  Ctrl++", () => Scale(1), 30, 12), 5);
        var done = toolbar.Add(Clickable(Text(page.TextMode ? "Full page" : "Done", 13, Accent, true),
            "Return to full page  Ctrl+Shift+R", () => ToggleReader(page.Tab), 30), 6);
        done.Margin = new(4, 0, 0, 0);
        root.SizeChanged += (_, e) =>
        {
            double width = e.NewSize.Width;
            header.Visible(width >= 395);
            summary.Visible(width >= 490 && words != 0);
            summary.Text = width >= 590 ? details : estimate;
            zoom.Visible(width >= 290);
            smaller.Visible(width >= 230);
            larger.Visible(width >= 230);
            find.Visible(width >= 170);
        };
        root.Tag = new ReadingSurface(readable, Scale, root.Add(new Border(), 0, 1));
        root.Add(toolbar);

        void Scale(int direction)
        {
            double next = ZoomStep(page.Tab.Zoom, direction);
            if (next == page.Tab.Zoom) return;
            page.Tab.Zoom = next;
            Reflow();
            Dirty();
        }

        void Reflow()
        {
            // Anchor the visible paragraph rather than a fraction of the entire
            // article. Paragraphs wrap differently when the typeface changes.
            double y = scroll.VerticalOffset;
            bool atEnd = y > 0 && y >= scroll.ScrollableHeight - 1;
            var anchor = y > 0 && !atEnd ? content.Children.OfType<FrameworkElement>()
                .FirstOrDefault(b => b.ActualOffset.Y + b.ActualHeight > y) : null;
            double within = anchor == null ? 0 : (y - anchor.ActualOffset.Y) / Math.Max(1, anchor.ActualHeight);
            double factor = page.Tab.Zoom;
            zoomText.Text = $"{Math.Round(factor * 100)}%";
            Name(zoom, $"Reset text size  Ctrl+0  ·  {zoomText.Text}");
            smaller.IsEnabled = factor > .5;
            larger.IsEnabled = factor < 3;
            content.MaxWidth = style.Width switch { -1 => 612, 1 => 930, _ => 770 };
            var latin = new FontFamily(style.Sans ? "Segoe UI Variable Text, Segoe UI" : "Georgia, Cambria");
            var arabic = new FontFamily(style.Sans ? "Segoe UI" : "Times New Roman, Calibri");
            readable[0].FontSize = 29 * factor;
            for (int i = 0; i < doc.Items.Count; i++)
            {
                var item = doc.Items[i];
                var line = readable[i + 1];
                bool rtl = line.FlowDirection == FlowDirection.RightToLeft;
                if (item.Link != null)
                {
                    line.FontSize = (rtl ? 18 : 15.5) * factor;
                    continue;
                }
                if (item.Level != 1) line.FontFamily = rtl ? arabic : latin;
                line.FontSize = (item.Level == 1 ? 22 : rtl ? 21 : 18) * factor;
                line.LineHeight = line.FontSize * ((rtl ? 1.88 : 1.6) + .2 * style.Spacing);
            }
            if (y > 0) DispatcherQueue.TryEnqueue(() =>
            {
                if (!scroll.IsLoaded || page.Disposed || page.Surface.Child != root) return;
                scroll.UpdateLayout();
                var target = atEnd ? scroll.ScrollableHeight :
                    anchor == null ? y : anchor.ActualOffset.Y + within * anchor.ActualHeight;
                scroll.ChangeView(null, Math.Clamp(target, 0, scroll.ScrollableHeight), null, true);
            });
        }

        var from = Text(Navigation.Authority(doc.Url), 12, Muted, true);
        content.Children.Add(from);
        var heading = Prose(doc.Title, 29, Ink);
        heading.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        heading.FlowDirection = Rtl(doc.Title) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        heading.IsTextSelectionEnabled = true;
        content.Children.Add(heading);
        readable.Add(heading);
        foreach (var item in doc.Items)
        {
            bool rtl = Rtl(item.Text);
            if (item.Link != null)
            {
                var name = Prose(item.Text, 15.5, Accent);
                readable.Add(name);
                name.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                var b = Clickable(name, item.Link, () => { FocusPane(page.Tab); _ = Navigate(page, item.Link); }, double.NaN);
                b.MinHeight = 23;
                b.Padding = new(0);
                b.HorizontalAlignment = rtl ? H.Right : H.Left;
                b.RightTapped += (_, e) =>
                {
                    e.Handled = true;
                    var menu = new SiftMenu();
                    menu.Option("Open in new tab", () => NewTab(item.Link, page.Tab.Private), "\uE710");
                    menu.Option("Copy link", () => CopyText(item.Link), "\uE8C8");
                    if (LinkDownload.Suggested(item.Link) != null)
                        menu.Option("Download link", () => { FocusPane(page.Tab); DownloadLink(item.Link); }, "\uE896");
                    OpenMenu(menu, b, "Link options");
                };
                content.Children.Add(b);
                continue;
            }
            var line = Prose(item.Text, 18, Ink);
            line.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            if (item.Level == 1)
                line.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            line.IsTextSelectionEnabled = true;
            content.Children.Add(line);
            readable.Add(line);
        }
        Reflow();
        root.Add(scroll, 0, 2);
        page.Content(root);
        Fade(root);
    }
}
