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
            var json = await p.Core.ExecuteScriptAsync("""
                (()=>{const container=document.querySelector("article, main, [role=main]")||document.body;
                if(!container)return "";
                return container.outerHTML.slice(0,3200000);})()
                """);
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
    void ShowArticle(PageState page)
    {
        if (page.Article is not { } doc)
            return;
        if (localFind?.Page == page) DismissFind();
        var root = GridOf(null, [Auto, Auto, Star()]);
        var toolbar = GridOf([Star(), Auto, Auto, Auto]);
        toolbar.Padding = new(14, 5, 14, 5);
        toolbar.Background = Tile;
        toolbar.Add(Text(page.TextMode ? "Text view" : "Reading mode", 12, Muted, true));
        var readable = new List<TextBlock>();
        var scroll = Scroller(new StackPanel());
        void Scale(int direction)
        {
            var fraction = scroll.ScrollableHeight > 0 ? scroll.VerticalOffset / scroll.ScrollableHeight : 0;
            var previous = page.Tab.Zoom;
            page.Tab.Zoom = ZoomStep(previous, direction);
            var scale = page.Tab.Zoom / previous;
            foreach (var text in readable)
            {
                text.FontSize *= scale;
                if (text.LineHeight > 0) text.LineHeight *= scale;
            }
            if (fraction > 0) DispatcherQueue.TryEnqueue(() =>
            {
                if (scroll.IsLoaded)
                {
                    scroll.UpdateLayout();
                    scroll.ChangeView(null, fraction * scroll.ScrollableHeight, null, true);
                }
            });
            Dirty();
        }
        root.Tag = new ReadingSurface(readable, Scale, root.Add(new Border(), 0, 1));
        toolbar.Add(Tool("\uE738", "Smaller text", () => Scale(-1)), 1);
        toolbar.Add(Tool("\uE710", "Larger text", () => Scale(1)), 2);
        toolbar.Add(Clickable(Text(page.TextMode ? "Full page" : "Done", 13, Accent, true), "Return to page", () => ToggleReader(page.Tab), 30), 3);
        root.Add(toolbar);
        var content = Stack(18);
        content.Padding = new(32, 48, 32, 96);
        content.MaxWidth = 770;
        content.HorizontalAlignment = H.Stretch;
        var from = Text(Navigation.Authority(doc.Url), 12, Muted, true);
        content.Children.Add(from);
        var heading = Prose(doc.Title, 29 * page.Tab.Zoom, Ink);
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
                var name = Prose(item.Text, 15.5 * page.Tab.Zoom, Accent);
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
            var line = Prose(item.Text, (item.Level == 1 ? 22 : rtl ? 21 : 18) * page.Tab.Zoom, Ink);
            line.FontFamily = new FontFamily(item.Level == 1 ? "Segoe UI Variable Display, Segoe UI" : rtl ? "Calibri, Segoe UI" : "Georgia, Cambria");
            line.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            if (item.Level == 1)
                line.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            line.LineHeight = line.FontSize * (rtl ? 1.88 : 1.6);
            line.IsTextSelectionEnabled = true;
            content.Children.Add(line);
            readable.Add(line);
        }
        scroll.Content = content;
        root.Add(scroll, 0, 2);
        page.Content(root);
        Fade(root);
    }
}
