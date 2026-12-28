using System.IO.Compression;
using System.Text;
using Sift;

internal static class DocumentChecks
{
    static void Package(string path, params (string Name, string Data)[] parts)
        => Package(path, CompressionLevel.Fastest, parts);

    static void Package(string path, CompressionLevel compression, params (string Name, string Data)[] parts)
    {
        using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);
        foreach (var (name, data) in parts)
        {
            using var stream = archive.CreateEntry(name, name == "mimetype" ? CompressionLevel.NoCompression : compression).Open();
            stream.Write(Encoding.UTF8.GetBytes(data));
        }
    }

    static bool Rejected(string path)
    {
        try { DocumentPreview.Read(path); return false; }
        catch (InvalidDataException) { return true; }
    }

    public static void Run(string dir, Action<string, bool> check)
    {
        Directory.CreateDirectory(dir);
        string doc = Path.Combine(dir, "Notes.DOCX"), book = Path.Combine(dir, "كتاب.epub");
        const string word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        const string body = "word/document.xml";
        string Word(string content) => $"<w:document xmlns:w='{word}'><w:body>{content}</w:body></w:document>";
        string Paragraph(string value) => $"<w:p><w:r><w:t>{value}</w:t></w:r></w:p>";
        bool Offsets(DocumentPreview preview) => preview.Sections.All(s => s.Offset >= 0 && s.Offset < preview.Text.Length &&
            (s.Offset == 0 || preview.Text[s.Offset - 1] == '\n') && preview.Text.AsSpan(s.Offset).StartsWith(s.Title, StringComparison.Ordinal)) &&
            preview.Sections.Zip(preview.Sections.Skip(1)).All(pair => pair.First.Offset < pair.Second.Offset);

        Package(doc, (body, Word("""
            <w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>Journal</w:t></w:r></w:p>
            <w:p><w:r><w:t xml:space="preserve">A </w:t></w:r><w:hyperlink><w:r><w:t>link</w:t></w:r></w:hyperlink>
            <w:r><w:tab/><w:t>entry</w:t><w:br/><w:t>Next line</w:t></w:r></w:p>
            <w:p><w:r><w:rPr><w:vanish/></w:rPr><w:t>private revision</w:t></w:r></w:p>
            <w:del><w:r><w:t>deleted</w:t></w:r></w:del><w:p><w:r><w:instrText>secret</w:instrText></w:r></w:p>
            <w:p><w:pPr><w:pStyle w:val="Localized"/></w:pPr><w:r><w:t>الشَّمْس</w:t></w:r></w:p>
            <w:tbl><w:tr><w:tc><w:p><w:r><w:t>اسم</w:t></w:r></w:p></w:tc>
            <w:tc><w:p><w:r><w:t>قيمة</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
            """)), ("word/styles.xml", $"<w:styles xmlns:w='{word}'><w:style w:styleId='Localized'><w:name w:val='heading 2'/></w:style></w:styles>"),
            ("word/_rels/document.xml.rels", "<Relationship Target='https://invalid.invalid/'/>"));
        var preview = DocumentPreview.Read(doc);
        check("DOCX preserves runs, breaks, table boundaries and Arabic marks",
            preview.Text == "Journal\nA link\tentry\nNext line\nالشَّمْس\nاسم\tقيمة");
        check("DOCX heading offsets match the corresponding paragraphs", Offsets(preview) &&
            preview.Sections.Select(s => s.Title).SequenceEqual(["Journal", "الشَّمْس"]));
        Package(doc, (body, Word("<w:p><w:pPr><w:outlineLvl w:val='0'/></w:pPr><w:r><w:t>Strict</w:t></w:r></w:p>")
            .Replace(word, "http://purl.oclc.org/ooxml/wordprocessingml/main")));
        check("Strict WordprocessingML with outline levels", DocumentPreview.Read(doc).Sections.Single() == new DocumentSection("Strict", 0));

        const string container = "<container><rootfiles><rootfile full-path='Book/content.opf' media-type='application/oebps-package+xml'/></rootfiles></container>";
        const string opf = """
            <package xmlns="http://www.idpf.org/2007/opf"><manifest>
                <item id="second" href="../Text/Part%202.xhtml" media-type="application/xhtml+xml"/>
                <item id="skip" href="bonus.xhtml" media-type="application/xhtml+xml"/>
                <item id="first" href="./start.xhtml" media-type="application/xhtml+xml"/>
            </manifest><spine><itemref idref="first"/><itemref idref="skip" linear="no"/><itemref idref="second"/></spine></package>
            """;
        const string first = """
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE html>
            <html xmlns="http://www.w3.org/1999/xhtml"><head><title>Metadata</title></head>
            <body><h1>Start</h1><p>A <em>quiet</em> place &amp; <a href="https://invalid.invalid">a link</a>.</p>
            <script>bad()</script><style>bad</style><svg><text>ignored</text></svg><p hidden="hidden">hidden</p>
            <table><tr><td><p>One</p></td><td>Two</td></tr></table></body></html>
            """;
        void Epub(string manifest = opf, string chapter = first, string root = container) =>
            Package(book, ("mimetype", "application/epub+zip"), ("META-INF/container.xml", root),
                ("Book/content.opf", manifest), ("Book/bonus.xhtml", "<html><body>Skip this</body></html>"),
                ("Text/Part 2.xhtml", "<html><body dir='rtl'><h1>البَابُ الثَّانِي</h1><p>نَصٌّ</p></body></html>"),
                ("Book/start.xhtml", chapter));
        Epub();
        var ebook = DocumentPreview.Read(book);
        check("EPUB follows linear spine order, strips active content and keeps tables",
            ebook.Text == "Start\nA quiet place & a link.\nOne\tTwo\nالبَابُ الثَّانِي\nنَصٌّ");
        check("EPUB section offsets preserve original Arabic spelling", Offsets(ebook) &&
            ebook.Sections.Select(s => s.Title).SequenceEqual(["Start", "البَابُ الثَّانِي"]));
        Epub(chapter: "<html><body><p>Opening line</p></body></html>");
        check("An EPUB chapter without headings remains navigable", DocumentPreview.Read(book).Sections[0] == new DocumentSection("Opening line", 0));
        foreach (var href in new[] { "https://invalid.invalid/book", "/etc/passwd", "file:///C:/x", "../../book", "%2e%2e/Start", "a%2Fb", @"..\a" })
        {
            Epub(opf.Replace("./start.xhtml", href));
            check("External or unsafe EPUB part reference rejected: " + href, Rejected(book));
        }
        Epub(opf.Replace("idref=\"first\"", "idref=\"missing\""));
        check("Missing EPUB spine item is rejected", Rejected(book));
        Epub(chapter: "<html><head><title>Metadata</title></head></html>");
        check("Missing XHTML body is an incomplete chapter", Rejected(book));
        Epub(root: container.Replace("Book/content.opf", "missing.opf"));
        check("Missing EPUB package rejected", Rejected(book));
        Epub(chapter: "<!DOCTYPE html [<!ENTITY x 'preview'>]><html><body>&x;</body></html>");
        check("No entity declarations in EPUB chapters", Rejected(book));
        Epub(root: "<!DOCTYPE container SYSTEM 'https://invalid.invalid/test'>" + container);
        check("No external DTD in EPUB containers", Rejected(book));
        Package(book, ("META-INF/encryption.xml", "<encryption/>"));
        check("Encrypted publications produce a local error", Rejected(book));
        Package(doc, (body, "<!DOCTYPE document [<!ENTITY x 'secret'>]>" + Word(Paragraph("&x;"))));
        check("DOCX DTD rejected", Rejected(doc));
        Package(doc, (body, Word(Paragraph("Safe"))), (body, Word(Paragraph("Duplicate"))));
        check("Duplicate document parts rejected", Rejected(doc));
        Package(doc, (body, Word(Paragraph("Safe"))), ("../outside.xml", "unused"));
        check("Traversal in unused ZIP members rejected", Rejected(doc));
        Package(doc, (body, Word(string.Concat(Enumerable.Repeat(
            "<w:p><w:pPr><w:pStyle w:val='Title'/></w:pPr><w:r><w:t>Title</w:t></w:r></w:p>", 1100)))));
        var many = DocumentPreview.Read(doc);
        check("Outline is capped without discarding readable paragraphs", many.Sections.Count == 1024 &&
            many.Text.Split('\n').Length == 1100 && Offsets(many));
        Package(doc, (body, Word(string.Concat(Enumerable.Repeat("<w:sdt>", 98)) + Paragraph("Deep") +
            string.Concat(Enumerable.Repeat("</w:sdt>", 98)))));
        check("XML nesting is bounded", Rejected(doc));
        Package(doc, CompressionLevel.NoCompression, (body, Word(Paragraph("Synthetic"))));
        var bytes = File.ReadAllBytes(doc);
        bytes[bytes.AsSpan().IndexOf("Synthetic"u8)] ^= 1;
        File.WriteAllBytes(doc, bytes);
        check("Damaged but well-formed stored XML fails CRC verification", Rejected(doc));
        Package(doc, (body, Word(Paragraph(new string('x', 4 * 1024 * 1024 + 1)))));
        check("Large text output is bounded", Rejected(doc));
        using (var zip = File.Create(doc)) zip.SetLength(128 * 1024 * 1024 + 1);
        check("Large source files rejected before opening the archive", Rejected(doc));
        Package(doc, (body, Word("")));
        check("No readable paragraphs produces a clear failure", Rejected(doc));
        File.WriteAllText(book, "Truncated");
        check("Non-ZIP content rejected", Rejected(book));
        bool cancelled = false;
        try { DocumentPreview.Read(doc, new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        check("Preview cancellation is not a file error", cancelled);
    }
}
