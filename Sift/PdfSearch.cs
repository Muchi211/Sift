using Microsoft.UI.Xaml.Documents;

namespace Sift;

internal sealed partial class BrowserWindow
{
    PdfSearch? pdfFind;

    // Hold text only while Find is open, and only for the foreground document.
    sealed class PdfSearch : IDisposable
    {
        readonly BrowserWindow host;
        internal readonly PageState Page;
        readonly FileView file;
        readonly TextBlock status, selection;
        readonly ScrollViewer preview;
        readonly Button previous, next, pageText, copy;
        internal readonly TextBox Input;
        readonly CancellationTokenSource work = new();
        CancellationTokenSource? search;
        string[]? content;
        List<PdfMatch> results = [];
        int position = -1;
        bool expanded, closed;
        internal int Count => results.Count;
        internal bool Loaded => content != null;
        internal bool Closed => closed;
        internal string Preview => selection.Text;

        internal PdfSearch(BrowserWindow host, PageState page, FileView view)
        {
            this.host = host;
            Page = page;
            file = view;
            var bar = GridOf(null, [Auto, Auto]);
            bar.Background = host.Ground;
            bar.BorderBrush = host.Line;
            bar.BorderThickness = new(0, 0, 0, 1);
            bar.Padding = new(10, 5, 10, 5);
            var line = bar.Add(GridOf([Star(), Auto, Auto, Auto, Auto, Auto, Auto]));
            Input = line.Add(new TextBox
            {
                MaxLength = 256, FontSize = 13, PlaceholderText = "Find in PDF",
                IsSpellCheckEnabled = false, IsTextPredictionEnabled = false, MinWidth = 30,
                CornerRadius = new(8)
            });
            host.Name(Input, "Find in PDF", false);
            status = line.Add(host.Text("Reading text…", 12, host.Muted), 1);
            status.Margin = new(10, 0, 7, 0);
            AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            previous = line.Add(host.Tool("\uE70E", "Previous match  Shift+Enter", () => Next(true)), 2);
            next = line.Add(host.Tool("\uE70D", "Next match  Enter", () => Next(false)), 3);
            pageText = line.Add(host.Tool("\uE8A5", "Show selectable page text", () =>
            {
                expanded = !expanded;
                ShowText();
            }), 4);
            copy = line.Add(host.Tool("\uE8C8", "Copy text from this page", () =>
            {
                if (content != null && !closed) host.CopyText(content[file.Page], "Page text copied");
            }), 5);
            previous.IsEnabled = next.IsEnabled = copy.IsEnabled = pageText.IsEnabled = false;
            line.Add(host.Tool("\uE711", "Close PDF search  Esc", () => host.DismissFind()), 6);
            selection = host.Prose("", 13.5, host.Ink);
            selection.IsTextSelectionEnabled = true;
            selection.Margin = new(4, 7, 8, 7);
            preview = bar.Add(Scroller(selection), 0, 1);
            preview.IsTabStop = false;
            preview.Visible(false);
            bar.SizeChanged += (_, e) =>
            {
                var w = e.NewSize.Width;
                copy.Visible(w >= 495);
                previous.Visible(w >= 400);
                next.Visible(w >= 400);
                status.Visible(w >= 300);
                pageText.Visible(w >= 220);
            };
            Input.TextChanged += (_, _) => Query();
            Input.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    Next(KeyboardModifiers().HasFlag(VirtualKeyModifiers.Shift));
                }
                else if (e.Key == Key.Escape) { e.Handled = true; host.DismissFind(); }
            };
            file.PageChanged = ShowText;
            file.FindSlot.Child = bar;
        }
        internal void Focus()
        {
            Input.Focus(FocusState.Programmatic);
            Input.SelectAll();
        }
        internal async void Start()
        {
            try
            {
                var source = file.DocumentSource!;
                if (source.Length > 128 * 1024 * 1024)
                    throw new InvalidDataException("Search supports PDFs up to 128 MB.");
                int pages = checked((int)file.Pdf!.PageCount);
                var token = work.Token;
                var texts = await Task.Run(() => PdfTextReader.Extract(source, pages, token), token);
                if (closed) return;
                if (texts.All(string.IsNullOrWhiteSpace))
                    throw new InvalidDataException("No searchable text. This PDF may be a scan.");
                content = texts;
                pageText.IsEnabled = true;
                Query();
            }
            catch (Exception ex)
            {
                if (closed) return;
                status.Text = "Unavailable";
                selection.Text = ex switch
                {
                    InvalidDataException => ex.Message,
                    OperationCanceledException => "Text search timed out. You can still view the pages.",
                    _ => "Couldn’t open this text layer. You can still view the pages."
                };
                App.TraceCheck("PDF search " + ex.GetType().Name + " " + selection.Text + " " + ex.StackTrace);
                preview.MaxHeight = 68;
                preview.Visible(true);
            }
        }

        async void Query()
        {
            if (closed || content == null) return;
            search?.Cancel();
            search?.Dispose();
            search = CancellationTokenSource.CreateLinkedTokenSource(work.Token);
            var token = search.Token;
            var pages = content;
            var query = Input.Text.Trim();
            previous.IsEnabled = next.IsEnabled = false;
            results = [];
            position = -1;
            status.Text = query.Length == 0 ? "" : "Searching…";
            ShowText();
            if (query.Length == 0) return;
            try
            {
                await Task.Delay(150, token);
                var found = await Task.Run(() => PdfLookup.Search(pages, query, token), token);
                if (token.IsCancellationRequested || closed) return;
                results = found;
                if (Count == 0) { status.Text = "No matches"; return; }
                previous.IsEnabled = next.IsEnabled = true;
                int near = results.FindIndex(hit => hit.Page >= file.Page);
                ShowMatch(near < 0 ? 0 : near);
            }
            catch (OperationCanceledException) { }
            catch { if (!closed && !token.IsCancellationRequested) status.Text = "Search failed"; }
        }
        internal void Next(bool backwards)
        {
            if (closed || Count == 0) return;
            ShowMatch((position + (backwards ? -1 : 1) + Count) % Count);
        }
        async void ShowMatch(int target)
        {
            position = target;
            var match = results[target];
            status.Text = $"{target + 1} / {Count}" + (Count == PdfLookup.MaxResults ? "+" : "");
            try
            {
                if (file.Turn != null && file.Page != match.Page)
                    await file.Turn((uint)match.Page);
                if (!closed && position == target) ShowText();
            }
            catch { if (!closed) status.Text = "Page unavailable"; }
        }
        void ShowText()
        {
            if (closed || content == null) return;
            var text = content[file.Page];
            copy.IsEnabled = !string.IsNullOrWhiteSpace(text);
            pageText.Background = expanded ? host.ActiveTab : Clear;
            host.Name(pageText, expanded ? "Hide page text" : "Show selectable page text");
            selection.TextHighlighters.Clear();
            PdfMatch? match = position >= 0 && results[position].Page == file.Page ? results[position] : null;
            int offset = 0, end = text.Length;
            if (!expanded && match is { } nearby)
            {
                offset = Math.Max(0, nearby.Offset - 90);
                end = Math.Min(text.Length, nearby.Offset + nearby.Length + 100);
                if (offset > 0 && char.IsLowSurrogate(text[offset])) offset--;
                if (end < text.Length && char.IsLowSurrogate(text[end])) end++;
            }
            if (expanded || match != null)
            {
                string excerpt = text[offset..end];
                if (!expanded) excerpt = excerpt.Replace('\r', ' ').Replace('\n', ' ');
                selection.Text = string.IsNullOrWhiteSpace(text) ? "No embedded text on this page." : excerpt.TrimEnd();
                selection.FlowDirection = Rtl(selection.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                if (match is { } hit && hit.Offset + hit.Length - offset <= selection.Text.Length)
                {
                    var mark = new TextHighlighter { Background = Brush(0xffd666), Foreground = Brush(0x161616) };
                    mark.Ranges.Add(new TextRange(hit.Offset - offset, hit.Length));
                    selection.TextHighlighters.Add(mark);
                }
                preview.MaxHeight = expanded ? 165 : 74;
                preview.ChangeView(null, 0, null, true);
            }
            preview.Visible(expanded || match != null);
        }

        public void Dispose()
        {
            if (closed) return;
            closed = true;
            work.Cancel();
            search?.Dispose();
            work.Dispose();
            file.PageChanged = null;
            file.FindSlot.Child = null;
            selection.Text = "";
            content = null;
            results.Clear();
        }
    }
}
