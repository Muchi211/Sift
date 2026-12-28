namespace Sift;

internal sealed partial class BrowserWindow
{
    void DisplayDocument(Grid area, PageState page, FileView view, DocumentPreview book)
    {
        area.Children.Clear();
        var body = Stack(11);
        body.Margin = new(26, 38, 26, 54);
        body.MaxWidth = 700;
        var scroll = area.Add(Scroller(body));
        scroll.SizeChanged += (_, e) => body.MinWidth = Math.Clamp(e.NewSize.Width - 52, 0, body.MaxWidth);
        var text = book.Text;
        var headings = book.Sections.Select(h => h.Offset).ToHashSet();
        var blocks = new List<(TextBlock Block, int Start, bool Heading)>();
        // Store only window offsets. Search and the outline can jump directly
        // to the end of a long book without creating every preceding control.
        var starts = new List<int> { 0 };
        int count = 0;
        int BreakAfter(int i)
        {
            int n = Math.Min(text.Length - i, 12000);
            int newline = text.IndexOf('\n', i, n);
            if (newline >= 0) return newline + 1;
            if (char.IsHighSurrogate(text[i + n - 1]) && i + n < text.Length) n--;
            return i + n;
        }
        for (int at = 0; at < text.Length;)
        {
            at = BreakAfter(at);
            if ((++count >= 90 || at - starts[^1] >= 24000) && at < text.Length)
            {
                starts.Add(at);
                count = 0;
            }
        }
        double scale = 1;
        view.PlainText = text;
        view.Scale = () => scale;
        if (headings.Count > 0)
        {
            var contents = Clickable("Contents", "Document contents", () =>
            {
                FocusPane(page.Tab);
                ShowContents(book.Sections, offset =>
                {
                    if (view.Closed || page != ToolPage) return;
                    var (block, _) = Locate(offset, 1);
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (block.IsLoaded && !view.Closed)
                            block.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0 });
                    });
                });
            }, 30);
            contents.FontSize = 13;
            contents.Foreground = Accent;
            view.Tools.Children.Add(contents);
            view.Tools.Children.Add(FileDivider());
        }
        var zoom = FileZoom(view, () => view.ZoomBy?.Invoke(0), "Reset zoom  Ctrl+0");
        view.Tools.Children.Add(FileDivider());
        view.Tools.Children.Add(Tool("\uE721", "Find in document  Ctrl+F", () =>
        {
            FocusPane(page.Tab);
            if (localFind?.Page == page) DismissFind();
            else FindOnPage();
        }));
        void SizeBlock(TextBlock block, bool heading)
        {
            bool arabic = block.FlowDirection == FlowDirection.RightToLeft;
            block.FontSize = (heading ? 27 : arabic ? 22 : 17) * scale;
            block.LineHeight = (heading ? 40 : arabic ? 35 : 29) * scale;
        }
        view.ZoomBy = direction =>
        {
            scale = ZoomStep(scale, direction);
            zoom.Content = $"{Math.Round(scale * 100)}%";
            foreach (var item in blocks) SizeBlock(item.Block, item.Heading);
        };
        void Window(int number, int target = -1, int length = 0)
        {
            body.Children.Clear();
            blocks.Clear();
            int start = starts[number];
            int limit = number + 1 == starts.Count ? text.Length : starts[number + 1];
            void Move(int step)
            {
                if (view.Closed) return;
                DismissFind();
                Window(number + step);
                scroll.ChangeView(null, 0, null, true);
            }
            if (number > 0)
                body.Children.Add(LabelButton("Previous section", () => Move(-1)));
            for (int at = start; at < limit;)
            {
                int end = Math.Min(BreakAfter(at), limit);
                // A single paragraph can span several controls, sometimes even
                // two windows. Keep the highlighted phrase in one control.
                if (at <= target && target < end && target + length > end)
                {
                    end = target + length;
                    if (end < text.Length && char.IsHighSurrogate(text[end - 1])) end++;
                }
                string line = text[at..end];
                if (target < at || target + length < end) line = line.TrimEnd('\n');
                bool heading = headings.Contains(at) && line.Length <= 240;
                var block = Prose(line, 17, Ink);
                block.IsTextSelectionEnabled = true;
                if (Rtl(line))
                {
                    block.FlowDirection = FlowDirection.RightToLeft;
                    block.FontFamily = new FontFamily("Calibri, Segoe UI");
                }
                if (heading)
                {
                    block.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                    block.Margin = new(0, at == start ? 0 : 15, 0, 3);
                }
                SizeBlock(block, heading);
                body.Children.Add(block);
                blocks.Add((block, at, heading));
                at = end;
            }
            if (number + 1 < starts.Count)
                body.Children.Add(LabelButton("Next section", () => Move(1)));
        }
        (TextBlock Block, int Offset) Locate(int index, int length)
        {
            int Find() => blocks.FindIndex(x => x.Start <= index && index + length <= x.Start + x.Block.Text.Length);
            int match = Find();
            if (match < 0)
            {
                int window = starts.BinarySearch(index);
                Window(window >= 0 ? window : ~window - 1, index, length);
                match = Find();
            }
            var item = blocks[match];
            return (item.Block, index - item.Start);
        }
        view.RevealText = Locate;
        Window(0);
    }

    void ShowContents(IReadOnlyList<DocumentSection> sections, Action<int> jump)
    {
        var panel = GridOf(null, [Auto, Auto, Star()]);
        var top = panel.Add(GridOf([Star(), Auto]));
        top.Padding = new(20, 14, 13, 10);
        top.Add(Text("Contents", 20, Ink, true));
        top.Add(Tool("\uE711", "Close panel", () => Dismiss()), 1);
        var search = panel.Add(new TextBox
        {
            PlaceholderText = "Filter headings", Margin = new(18, 4, 18, 10),
            IsSpellCheckEnabled = false, IsTextPredictionEnabled = false, MaxLength = 160, CornerRadius = new(8)
        }, 0, 1);
        Name(search, "Filter headings", false);
        var list = panel.Add(new ListView
        {
            SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, Margin = new(12, 0, 12, 12)
        }, 0, 2);
        Name(list, "Document headings", false);
        var empty = panel.Add(Text("No matching headings", 14, Muted), 0, 2);
        empty.Margin = new(22, 10, 22, 10);
        empty.VerticalAlignment = V.Top;
        var targets = new Dictionary<string, int>();
        void Filter()
        {
            targets.Clear();
            var filter = search.Text.Trim();
            for (int i = 0; i < sections.Count; i++)
            {
                var h = sections[i];
                if (h.Title.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    targets.Add($"{i + 1}    {h.Title}", h.Offset);
            }
            list.ItemsSource = targets.Keys.ToArray();
            empty.Visible(targets.Count == 0);
        }
        void Choose(int offset)
        {
            Dismiss(false);
            jump(offset);
        }
        list.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is string title && targets.TryGetValue(title, out int offset)) Choose(offset);
        };
        search.TextChanged += (_, _) => Filter();
        search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || targets.Count == 0) return;
            e.Handled = true;
            Choose(targets.Values.First());
        };
        Filter();
        Pop("Contents", panel, search);
    }
}
