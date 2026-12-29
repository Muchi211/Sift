using Microsoft.UI.Xaml.Automation.Peers;

namespace Sift;

internal sealed partial class BrowserWindow
{
    async Task PageToolTests(Action<string, bool> verify)
    {
        var initial = Current;
        var sample = Path.Combine(App.Root, "Find-" + Guid.NewGuid().ToString("N") + ".txt");
        // First hit straddles a display block. Last hit lies beyond the initial excerpt.
        File.WriteAllText(sample, new string('a', 15998) + "MARK" + new string('b', 145000) + "mark");
        OpenFiles([sample], true);
        var file = Current;
        try
        {
            var page = pages[file.Id];
            for (int i = 0; page.Loading && i < 100; ++i) await Task.Delay(35);
            verify("Text files enable find and zoom without a network controller", CanFind && CanZoom && !CanPrint && page.Core == null);
            ChangeZoom(1);
            verify("File zoom and indicator agree", ZoomLabel == "110%");
            ChangeZoom(0);
            verify("File zoom resets to 100%", ZoomLabel == "100%");
            more.Focus(FocusState.Programmatic);
            bool routed = QueueShortcut(Key.F, VirtualKeyModifiers.Control);
            await Task.Delay(80);
            if (localFind is not { } s)
            {
                verify("Text find bar attached", false);
                return;
            }
            await Task.Delay(60);
            verify("Ctrl+F from toolbar focuses Find", routed && FocusManager.GetFocusedElement(root.XamlRoot) as TextBox == s.Input);
            verify("Find bar has room for a full query", s.Bar.IsLoaded && s.Bar.ActualWidth is >= 350 and <= 385 &&
                s.Input.ActualWidth >= 140);
            s.Input.Text = "Mark";
            UpdateLocalFind(s, 0);
            verify("Text file finds a match across a chunk boundary", s.Count == 2 && s.Position == 0 &&
                s.Highlight?.Text.Contains("MARK") == true && s.Highlight.TextHighlighters.Count == 1);
            more.Focus(FocusState.Programmatic);
            QueueShortcut(Key.F, VirtualKeyModifiers.Control);
            await Task.Delay(65);
            verify("Repeated Ctrl+F returns to the search field and selects the query",
                localFind == s && s.Input.SelectedText == "Mark" && FocusManager.GetFocusedElement(root.XamlRoot) as TextBox == s.Input);
            FindAgain(true);
            verify("Previous wraps to a match beyond the initial text excerpt", s.Position == 1 && s.Highlight?.Text.Contains("mark") == true);
            s.Slot.Width = 242;
            root.UpdateLayout();
            await Task.Delay(75);
            verify("Narrow find bar leaves room for text", s.Input.ActualWidth >= 140 && s.Bar.ActualWidth <= 242 &&
                s.Prev.Visibility == Visibility.Collapsed && s.Next.Visibility == Visibility.Collapsed);
            s.Slot.Width = double.NaN;
            root.UpdateLayout();
            await Task.Delay(75);
            verify("Match counter and arrows return when the pane widens", s.Status.Visibility == Visibility.Visible &&
                s.Next.Visibility == Visibility.Visible && s.Input.ActualWidth >= 140);
            FindAgain(false);
            verify("Next returns to previous text window", s.Position == 0 && s.Highlight?.Text.Contains("MARK") == true);
            s.Input.Text = "absent";
            UpdateLocalFind(s, 0);
            verify("Empty result disables find controls", s.Count == 0 && !s.Next.IsEnabled && !s.Prev.IsEnabled);
            verify("Dismiss removes only the find bar", DismissFind() && localFind == null && file == Current);
        }
        finally
        {
            DismissFind();
            if (file != initial) CloseTab(file);
            Select(initial);
        }

        NewTab("", true);
        var tab = Current;
        var savedStyle = readerStyle;
        readerStyle = default;
        try
        {
            var page = pages[tab.Id];
            tab.Url = "https://sift-test.invalid/read";
            page.TextMode = true;
            page.Article = new Article(tab.Url, "Reading",
                [new(string.Concat(Enumerable.Repeat("word ", 260))), new("Arabic نص"),
                    new("العَرَبِيَّةُ،لُغَةٌ جَمِيلَةٌ"), new("Last WORD")]);
            ShowArticle(page);
            verify("Reader counts Arabic words without splitting vowel marks", ReaderWords(page.Article.Items) == 267);
            verify("Reader has its own find and zoom controls", CanFind && CanZoom && !CanPrint);
            ChangeZoom(-1);
            verify("Reader zoom shrinks text independently", ZoomLabel == "90%" && page.WebZoom == 1);
            ChangeZoom(0);
            FindOnPage();
            if (localFind is not { } s)
            {
                verify("Reader find bar opens", false);
                return;
            }
            s.Input.Text = "Word";
            UpdateLocalFind(s, 0);
            FindAgain(true);
            verify("Reader navigates large sets of matches across paragraphs",
                s.Count == 261 && s.Position == 260 && s.Highlight?.Text == "Last WORD");
            s.Input.Text = "نص";
            UpdateLocalFind(s, 0);
            verify("Reader finds Arabic text", s.Count == 1 && s.Highlight?.Text == "Arabic نص");
            await Task.Delay(100);
            await Capture("find");
            var reader = Reading(page)!;
            var arabic = reader.Blocks[3];
            var article = (Grid)page.Surface.Child;
            var scroll = article.Children.OfType<ScrollViewer>().Single();
            var column = (StackPanel)scroll.Content;
            var preferences = Buttons(article).FirstOrDefault(b => AutomationProperties.GetName(b) == "Reading preferences");
            async Task<bool> Invoke(Button? button)
            {
                if (button is not { IsLoaded: true, ActualWidth: > 0, IsEnabled: true } ||
                    FrameworkElementAutomationPeer.CreatePeerForElement(button) is not ButtonAutomationPeer peer) return false;
                peer.Invoke();
                await Task.Delay(75);
                root.UpdateLayout();
                return true;
            }
            async Task<bool> Pick(string name)
            {
                if (!await Invoke(preferences) || !MenuOpen) return false;
                return await Invoke(menuButtons.FirstOrDefault(b => AutomationProperties.GetName(b) == name)) && !MenuOpen;
            }
            verify("Reader keeps Arabic paragraphs right to left with additional leading",
                arabic.FlowDirection == FlowDirection.RightToLeft && arabic.LineHeight > arabic.FontSize * 1.8);
            var originalHeight = arabic.LineHeight;
            var originalWidth = column.MaxWidth;
            var originalFont = reader.Blocks[1].FontFamily.Source;
            scroll.MaxHeight = 240;
            root.UpdateLayout();
            scroll.ChangeView(null, scroll.ScrollableHeight / 2, null, true);
            await Task.Delay(65);
            verify("Reader typeface menu works through the accessible button",
                await Pick("Sans serif") && reader.Blocks[1].FontFamily.Source != originalFont);
            verify("Column width and spacing reflow in place",
                await Pick("Narrow column") && column.MaxWidth < originalWidth &&
                await Pick("Relaxed spacing") && arabic.LineHeight > originalHeight);
            verify("Reader preferences retain the scroll position, zoom and active Find result",
                scroll.VerticalOffset > 0 && scroll.VerticalOffset < scroll.ScrollableHeight && ZoomLabel == "100%" &&
                localFind == s && s.Highlight == reader.Blocks[2] && s.Highlight.TextHighlighters.Count == 1);
            verify("Reader layout defaults restore without rebuilding the page",
                await Pick("Restore defaults") && Reading(page) == reader && readerStyle == default &&
                column.MaxWidth == originalWidth && arabic.LineHeight == originalHeight);
            Select(initial);
            verify("Switching tabs dismisses search and removes highlights", localFind == null && s.Highlight == null);
        }
        finally
        {
            CloseMenu();
            readerStyle = savedStyle;
            DismissFind();
            if (tab != initial) CloseTab(tab);
            Select(initial);
            toast.Visible(false);
        }
        verify("Zoom controls clamp and reset", ZoomStep(.5, -1) == .5 && ZoomStep(3, 1) == 3 && ZoomStep(.75, 0) == 1);
    }
}
