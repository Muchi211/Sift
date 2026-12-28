using Microsoft.UI.Xaml.Documents;
using System.Globalization;

namespace Sift;

internal sealed partial class BrowserWindow
{
    PageState? ToolPage => pages.GetValueOrDefault(Current.Id) is
        { Disposed: false, Failure: null, Tab.IsBlank: false, File: null or { Error: null } } page ? page : null;
    static ReadingSurface? Reading(PageState p) => (p.Surface.Child as FrameworkElement)?.Tag as ReadingSurface;
    static CoreWebView2? Printable(PageState p) => p.Article == null ? p.Core ?? p.File?.Html?.CoreWebView2 : null;
    bool CanFind => ToolPage is { } p && (Printable(p) != null || Reading(p) != null || p.File?.PlainText != null || p.File?.Pdf != null);
    bool CanPrint => ToolPage is { } p && Printable(p) != null;
    bool CanZoom => ToolPage is { } p && (p.Core != null || Reading(p) != null || p.File?.ZoomBy != null);
    string ZoomLabel
    {
        get
        {
            if (ToolPage is not { } p) return "100%";
            double scale = Reading(p) != null ? p.Tab.Zoom : p.File?.Scale?.Invoke() ?? p.WebZoom;
            return $"{Math.Round(scale * 100)}%";
        }
    }
    static double ZoomStep(double current, int direction)
    {
        if (direction == 0) return 1;
        return Math.Clamp(Math.Round(current + .1 * Math.Sign(direction), 2), .5, 3);
    }
    void ChangeZoom(int direction)
    {
        if (!CanZoom || ToolPage is not { } page)
        {
            Notify("Zoom is available on pages, text, images and PDFs.");
            return;
        }
        if (Reading(page) is { } reader) reader.Zoom(direction);
        else if (page.File?.ZoomBy is { } zoom) zoom(direction);
        else
        {
            page.WebZoom = ZoomStep(page.WebZoom, direction);
            ApplyWebZoom(page, true);
        }
        if (page.File?.PlainText != null || page.File == null) Notify("Zoom  ·  " + ZoomLabel);
    }

    // WinUI's WebView2 control does not expose CoreWebView2Controller.ZoomFactor.
    // Change only a numeric CSS scale on a web page. Leave local HTML script-free.
    async void ApplyWebZoom(PageState page, bool resetAllowed = false)
    {
        if (page.Core is not { } core || page.Disposed || page.Tab.Local || page.WebZoom == 1 && !resetAllowed) return;
        var scale = Math.Clamp(page.WebZoom, .5, 3).ToString("0.##", CultureInfo.InvariantCulture);
        try
        {
            await core.ExecuteScriptAsync($$"""
                (() => {
                  const root = document.documentElement;
                  if (!root) return;
                  const key = Symbol.for("sift.pageScale");
                  const scale = {{scale}};
                  if (scale === 1) {
                    if (root[key] !== undefined) {
                      root.style.zoom = root[key];
                      delete root[key];
                    }
                  } else {
                    if (root[key] === undefined) root[key] = root.style.zoom;
                    root.style.zoom = scale;
                  }
                })()
                """);
        }
        catch
        {
            if (!quitting && !page.Disposed && page.Tab == Current && resetAllowed)
                Notify("This page could not change zoom.");
        }
    }
    void PrintPage()
    {
        if (ToolPage is not { } page || Printable(page) is not { } core)
        {
            Notify("Open a full web page or HTML preview to print.");
            return;
        }
        DismissFind();
        Dismiss(false);
        if (App.Testing) return;
        try { core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); }
        catch { Notify("Print preview could not open for this page."); }
    }

    // Full pages use WebView2's own bar so matches include text inside frames.
    CoreWebView2Find? webFind;
    LocalSearch? localFind;
    bool DismissFind()
    {
        var pdf = pdfFind;
        pdfFind = null;
        pdf?.Dispose();
        var local = localFind;
        var web = webFind;
        webFind = null;
        localFind = null;
        if (web != null) try { web.Stop(); } catch { }
        if (local != null)
        {
            local.Delay.Stop();
            local.ClearHighlight();
            local.Slot.Child = null;
        }
        return local != null || web != null || pdf != null;
    }
    async void FindOnPage()
    {
        if (!CanFind || ToolPage is not { } page)
        {
            Notify("Find is available on web pages, reading mode, PDFs and text files.");
            return;
        }
        Dismiss(false);
        if (page.File is { Pdf: not null, Turn: not null } document)
        {
            if (pdfFind?.Page != page)
            {
                DismissFind();
                pdfFind = new PdfSearch(this, page, document);
                pdfFind.Start();
            }
            pdfFind.Focus();
            return;
        }
        if (localFind is { } current && current.Page == page)
        {
            current.Input.Focus(FocusState.Programmatic);
            current.Input.SelectAll();
            return;
        }
        DismissFind();
        if (Printable(page) is { } core)
        {
            try
            {
                (page.View ?? page.File?.Html)?.Focus(FocusState.Programmatic);
                var options = core.Environment.CreateFindOptions();
                options.SuppressDefaultFindDialog = false;
                options.ShouldHighlightAllMatches = true;
                options.FindTerm = "";
                var find = webFind = core.Find;
                await find.StartAsync(options);
            }
            catch
            {
                if (!page.Disposed && Current == page.Tab)
                {
                    webFind = null;
                    Notify("The web engine could not start Find. Try reading mode.");
                }
            }
            return;
        }
        OpenLocalFind(page);
    }
    void FindAgain(bool previous)
    {
        if (pdfFind != null) { pdfFind.Next(previous); return; }
        if (localFind is { } search)
        {
            UpdateLocalFind(search, previous ? -1 : 1);
            return;
        }
        if (ToolPage is { } page && Printable(page) is { } core)
        {
            try
            {
                var find = core.Find;
                if (find.MatchCount > 0)
                {
                    if (previous) find.FindPrevious();
                    else find.FindNext();
                    return;
                }
            }
            catch { }
        }
        FindOnPage();
    }

    // For a large text file retain one offset for every 256th match, rather than
    // allocating an object for each occurrence or eagerly creating offscreen controls.
    sealed class LocalSearch(PageState page, Border slot)
    {
        internal PageState Page { get; } = page;
        internal Border Slot { get; } = slot;
        internal readonly Border Bar = new();
        internal readonly TextBox Input = new() { PlaceholderText = "Find on page", MaxLength = 256, FontSize = 13, MinWidth = 30,
            IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
        internal readonly DispatcherTimer Delay = new() { Interval = TimeSpan.FromMilliseconds(150) };
        internal readonly TextBlock Status = new() { VerticalAlignment = V.Center, FontSize = 12, Margin = new(8, 0, 4, 0),
            TextAlignment = TextAlignment.Center, MinWidth = 36, MaxWidth = 96, TextTrimming = TextTrimming.CharacterEllipsis };
        internal Button Prev = null!, Next = null!;
        internal TextBlock? Highlight;
        internal int Count, Position;
        internal string Term = "";
        readonly List<(int Block, int Offset)> checkpoints = [];
        internal void ClearHighlight()
        {
            Highlight?.TextHighlighters.Clear();
            Highlight = null;
        }
        internal void Search(string term, IReadOnlyList<TextBlock>? reader)
        {
            Term = term;
            Count = Position = 0;
            checkpoints.Clear();
            if (term.Length == 0) return;
            for (int i = 0; i < (reader?.Count ?? 1); i++)
            {
                string text = reader == null ? Page.File!.PlainText! : reader[i].Text;
                int pos = 0;
                while ((pos = text.IndexOf(term, pos, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    if (Count++ % 256 == 0) checkpoints.Add((i, pos));
                    pos += term.Length;
                }
            }
        }
        internal (TextBlock, int) Target(IReadOnlyList<TextBlock>? reader)
        {
            var (i, index) = checkpoints[Position / 256];
            for (int skip = 0; skip < Position % 256; skip++)
            {
                string text = reader == null ? Page.File!.PlainText! : reader[i].Text;
                index = text.IndexOf(Term, index + Term.Length, StringComparison.OrdinalIgnoreCase);
                while (index < 0)
                    index = reader![++i].Text.IndexOf(Term, StringComparison.OrdinalIgnoreCase);
            }
            return reader == null ? Page.File!.RevealText!(index, Term.Length) : (reader[i], index);
        }
    }
    void OpenLocalFind(PageState page)
    {
        // A dedicated row keeps Find clear of both the toolbar and the first match.
        var slot = Reading(page)?.FindSlot ?? page.File?.FindSlot;
        if (slot == null) return;
        var s = localFind = new LocalSearch(page, slot);
        var row = GridOf([Star(), Auto, Auto, Auto, Auto]);
        s.Bar.Child = row;
        s.Bar.HorizontalAlignment = H.Stretch;
        s.Bar.VerticalAlignment = V.Top;
        s.Bar.Background = Ground;
        s.Bar.BorderBrush = Line;
        s.Bar.BorderThickness = new(1);
        s.Bar.CornerRadius = new(10);
        s.Bar.Padding = new(6);
        s.Bar.Margin = new(8, 6, 8, 6);
        s.Bar.MaxWidth = 380;
        row.Add(s.Input);
        Name(s.Input, "Find on page", false);
        row.Add(s.Status, 1);
        s.Status.Foreground = Muted;
        AutomationProperties.SetLiveSetting(s.Status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        s.Prev = row.Add(Tool("\uE70E", "Previous match  Shift+Enter", () => FindAgain(true)), 2);
        s.Next = row.Add(Tool("\uE70D", "Next match  Enter", () => FindAgain(false)), 3);
        s.Prev.IsEnabled = s.Next.IsEnabled = false;
        row.Add(Tool("\uE711", "Close find bar  Esc", () => DismissFind()), 4);
        s.Bar.SizeChanged += (_, e) =>
        {
            // In small split panes prefer a legible query. Enter and Shift+Enter
            // remain available when the arrow buttons no longer fit.
            s.Status.Visible(e.NewSize.Width >= 330);
            s.Prev.Visible(e.NewSize.Width >= 254);
            s.Next.Visible(e.NewSize.Width >= 254);
        };
        s.Delay.Tick += (_, _) => UpdateLocalFind(s, 0);
        s.Input.TextChanged += (_, _) =>
        {
            s.Delay.Stop();
            if (localFind != s) return;
            if (s.Input.Text.Length == 0) UpdateLocalFind(s, 0);
            else s.Delay.Start();
        };
        s.Input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                e.Handled = true;
                if (e.Key == Key.Escape) DismissFind();
                else FindAgain((Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Key.Shift) &
                    Windows.UI.Core.CoreVirtualKeyStates.Down) != 0);
            }
        };
        s.Input.Loaded += (_, _) =>
        {
            if (localFind == s) s.Input.Focus(FocusState.Programmatic);
        };
        slot.Child = s.Bar;
    }
    void UpdateLocalFind(LocalSearch s, int step)
    {
        s.Delay.Stop();
        if (localFind != s) return;
        var reader = Reading(s.Page)?.Blocks;
        if (s.Page != ToolPage || reader == null && s.Page.File?.PlainText == null)
        {
            DismissFind();
            return;
        }
        s.ClearHighlight();
        if (s.Input.Text != s.Term) s.Search(s.Input.Text, reader);
        else if (s.Count > 0) s.Position = (s.Position + step + s.Count) % s.Count;
        s.Prev.IsEnabled = s.Next.IsEnabled = s.Count > 0;
        s.Status.Text = s.Term.Length == 0 ? "" : s.Count == 0 ? "No matches" : $"{s.Position + 1} / {s.Count}";
        if (s.Count == 0) return;
        var (block, offset) = s.Target(reader);
        var mark = new TextHighlighter { Background = Brush(0xffd666), Foreground = Brush(0x161616) };
        mark.Ranges.Add(new TextRange(offset, s.Term.Length));
        block.TextHighlighters.Add(mark);
        s.Highlight = block;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (localFind != s || s.Highlight != block || !block.IsLoaded) return;
            var options = new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = .5 };
            try
            {
                block.UpdateLayout();
                var point = block.ContentStart.GetPositionAtOffset(offset + 1, LogicalDirection.Forward);
                if (point != null) options.TargetRect = point.GetCharacterRect(LogicalDirection.Forward);
            }
            catch { /* For a missing character rectangle, scroll the block itself into view. */ }
            block.StartBringIntoView(options);
        });
    }
}
