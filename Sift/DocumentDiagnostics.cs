using System.IO.Compression;
using Microsoft.UI.Xaml.Automation.Peers;

namespace Sift;

internal sealed partial class BrowserWindow
{
    static void SampleBook(string path)
    {
        using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);
        void Write(string name, string value)
        {
            using var output = new StreamWriter(archive.CreateEntry(name).Open());
            output.Write(value);
        }
        if (path.EndsWith(".epub", StringComparison.Ordinal))
        {
            Write("mimetype", "application/epub+zip");
            Write("META-INF/container.xml", """<container><rootfiles><rootfile full-path="book.opf"/></rootfiles></container>""");
            Write("book.opf", """<package><manifest><item id="a" href="one.xhtml" media-type="application/xhtml+xml"/></manifest><spine><itemref idref="a"/></spine></package>""");
            Write("one.xhtml", "<html><body><h1>Journal</h1><p>From the ridge</p><script>SKIP</script>" +
                "<p>" + new string('x', 11996) + "a long line across blocks</p></body></html>");
            return;
        }
        static string Line(string text, bool title = false) => "<w:p>" +
            (title ? """<w:pPr><w:pStyle w:val="Heading1"/></w:pPr>""" : "") +
            "<w:r><w:t>" + text + "</w:t></w:r></w:p>";
        Write("word/document.xml",
            """<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>""" +
            Line("Notes from the night sky", true) +
            Line("We reached the ridge at dusk. The last light was still visible in the west, and in the east the brightest stars were beginning to appear.") +
            Line("وصلنا إلى قمة التل عند الغروب. كان آخر ضوء للشمس لا يزال ظاهرًا في الغرب، وبدأت ألمع النجوم تظهر في الشرق.") +
            Line("Finding north", true) +
            Line("On the first page of my notebook I drew a small circle for the horizon. I marked north in pencil and left enough room to add the trees and hills that cut into the sky.") +
            Line("رسمت في أول صفحة من دفتري دائرة صغيرة للأفق، وحددت اتجاه الشمال بقلم الرصاص.") +
            Line("The second sketch", true) +
            Line("An hour later, I traced the outline of the same hills. The stars had moved across the page. A point of light above the northern ridge was almost where I had left it.") +
            string.Concat(Enumerable.Range(1, 155).Select(i => Line($"Notebook entry {i}."))) +
            Line("Heading home", true) + Line("A distant lantern lit the path.") + "</w:body></w:document>");
    }

    async Task DocumentTests(Action<string, bool> check)
    {
        var original = Current;
        var theme = state.Theme;
        var dir = Directory.CreateDirectory(Path.Combine(App.Root, "Documents-" + Guid.NewGuid().ToString("N")));
        string word = Path.Combine(dir.FullName, "Field journal.docx"), book = Path.Combine(dir.FullName, "Reading.epub");
        SampleBook(word);
        SampleBook(book);
        var before = closed.Count;
        foreach (string path in new[] { word, book })
        {
            OpenFiles([path], path == book);
            var tab = Current;
            var page = pages[tab.Id];
            for (int i = 0; page.Loading && i < 160; i++) await Task.Delay(50);
            var file = page.File;
            check("Offline text preview " + tab.Title, !page.Loading && page.Core == null && page.View == null &&
                file is { Error: null, Html: null, PlainText.Length: > 0, RevealText: not null } && CanFind && CanZoom);
            if (file is { PlainText: { } text, RevealText: { } reveal })
            {
                if (path == word)
                {
                    ChooseAppearance("Light");
                    await Capture("document");
                    var arabic = text.IndexOf("وصلنا", StringComparison.Ordinal);
                    check("Document paragraph direction", arabic >= 0 && reveal(arabic, 5).Block.FlowDirection == FlowDirection.RightToLeft
                        && reveal(0, 5).Block.FlowDirection == FlowDirection.LeftToRight);
                    var button = file.Tools.Children.OfType<Button>().FirstOrDefault(b => AutomationProperties.GetName(b) == "Document contents");
                    if (button is { IsLoaded: true } && FrameworkElementAutomationPeer.CreatePeerForElement(button) is ButtonAutomationPeer peer)
                        peer.Invoke();
                    await Task.Delay(160);
                    var panel = sheet.Child as Grid;
                    var outline = panel?.Children.OfType<ListView>().FirstOrDefault();
                    check("Document contents button and outline", overlay == "Contents" && outline?.Items.Count == 4);
                    if (panel?.Children.OfType<TextBox>().FirstOrDefault() is { } filter)
                    {
                        filter.Text = "home";
                        await Task.Delay(100);
                        check("Filter headings in a long document", outline?.Items.Count == 1);
                    }
                    Dismiss(false);
                    ChooseAppearance("Dark");
                }
                else check("EPUB stays in private local tab and omits script", tab.Private && !text.Contains("SKIP"));
                string term = path == word ? "distant lantern" : "a long line across blocks";
                FindOnPage();
                if (localFind != null)
                {
                    localFind.Input.Text = term;
                    UpdateLocalFind(localFind, 0);
                }
                await Task.Delay(220);
                check("Search across " + (path == word ? "document windows" : "long paragraph boundaries"),
                    localFind is { Count: 1, Highlight: { IsLoaded: true } match } && match.Text.Contains(term));
                DismissFind();
                file.ZoomBy?.Invoke(1);
                check("Document zoom", file.Scale?.Invoke() == 1.1);
                file.ZoomBy?.Invoke(0);
            }
            CloseTab(tab);
            check("Close document releases text and skips recently closed",
                !pages.ContainsKey(tab.Id) && file is { Closed: true, PlainText: null, RevealText: null } && closed.Count == before);
        }
        ChooseAppearance(theme);
        Select(original);
    }
}
