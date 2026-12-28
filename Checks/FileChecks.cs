using Sift;

internal static class FileChecks
{
    public static void Run(string dir, Action<string, bool> check)
    {
        var root = Path.Combine(dir, "Local");
        Directory.CreateDirectory(root);
        var layout = new ReaderLayout(10000, 600, 900);
        layout.Arrange(836, 700, ReaderFit.Width, false);
        check("Fit PDF width leaves margins", layout.Bounds(0) is { Width: 800, Height: 1200, Top: 18 });
        var oldTop = layout.RowTop(9800);
        check("Mixed paper sizes change only later positions", layout.Measure(42, 900, 450)
            && !layout.Measure(42, 900, 450) && layout.Bounds(42).Height == 400 && layout.RowTop(9800) == oldTop - 800);
        check("Jump to a distant page without decoding the document",
            new uint[] { 0, 41, 42, 43, 9800, 9999 }.All(i => layout.PageAt(layout.RowTop(i)) == i)
            && layout.PageAt(-5) == 0 && layout.PageAt(layout.Height + 10) == 9999);
        layout.Arrange(836, 700, ReaderFit.Page, true);
        check("Rotate and fit mixed PDF pages", layout.Bounds(0).Width > layout.Bounds(0).Height &&
            layout.Bounds(42) is { Height: 664, Width: 332 } && layout.Bounds(43).Top > layout.Bounds(42).Top + 664);
        layout.Arrange(836, 700, ReaderFit.Original, true);
        check("Actual size reflects rotated dimensions", layout.Scale == 1 && layout.Bounds(0) is { Width: 900, Height: 600 });
        layout.Measure(15, 20000, 5);
        layout.Arrange(1000, 820, ReaderFit.Width, false);
        check("Tiny pages retain a minimum scroll distance", layout.RowTop(16) - layout.RowTop(15) >= 196);
        var icon = new ReaderLayout(1, 64, 64, true);
        icon.Arrange(1024, 768, ReaderFit.Automatic, false);
        check("Small images open at native dimensions", icon.Bounds(0).Width == 64 && icon.Scale == 1);
        icon.Arrange(1024, 768, ReaderFit.Page, false);
        check("Fit image can explicitly enlarge a small image", icon.Scale > 1 && icon.Bounds(0).Height == 732);
        var raster = ReaderLayout.Raster(6000, 8000, 16, 5);
        check("Reader raster limits account for nearby pages", raster.Width * raster.Height <= 2400000 &&
            Math.Abs((double)raster.Width / raster.Height - .75) < .002 && ReaderLayout.Raster(65000, 1, 32, 1) == (3200u, 1u));
        var pdf = Path.Combine(root, "Guide book 2026.PDF");
        check("Local file types", LocalFiles.Kind(pdf) == FileKind.Pdf && LocalFiles.Kind("p.JPEG") == FileKind.Image
            && LocalFiles.Kind("p.MKV") == FileKind.Video && LocalFiles.Kind("p.WAV") == FileKind.Audio
            && LocalFiles.Kind("p.HTM") == FileKind.Html && LocalFiles.Kind("p.txt") == FileKind.Text);
        check("Common containers", LocalFiles.Mime("abc.mp4") == "video/mp4" && LocalFiles.Mime("abc.m4a") == "audio/mp4" &&
            LocalFiles.Mime("abc.flac") == "audio/flac" && LocalFiles.Kind("abc.webp") == FileKind.Image);
        check("Read-only notes and structured data extensions", new[] { ".markdown", ".tsv", ".jsonl", ".ndjson", ".yaml", ".yml", ".toml" }
            .All(ext => LocalFiles.Kind("notes" + ext) == FileKind.Text && LocalFiles.Mime("notes" + ext) == "text/plain"));
        check("HEIF and Ogg use their local decoders", LocalFiles.Kind("a.Heif") == FileKind.Image &&
            LocalFiles.Kind("audio.oga") == FileKind.Audio && LocalFiles.Kind("movie.ogv") == FileKind.Video);
        check("Deny programs and deceptive file names", new[] { @"C:\t\pic.jpg.exe", @"D:\a.htm.lnk", @"C:\a.html:stream.txt",
            "C:\\t\\a\u202Em.exe.pdf", @"C:\..\x.pdf", @"\\?\C:\a.txt", @"\\host\b.pdf", "file:///C:/a.txt", "http://fake/p.pdf",
            @"C:\test\p.pdf.", @"Z:\c.png ", @"C:\t.bat", @"C:\t.scr", @"C:\t.msi" }.All(x => !LocalFiles.CanView(x)));
        check("Literal paths never become search queries", new[] { "\"C:\\my files\\a.txt\"", @"c:\my files\a.pdf", "file:///C:/test.txt",
            @"\\server\files\test.doc", "C:/private/study/video.mp4", "'D:\\private\\note.txt'" }.All(x => Navigation.Resolve(x) == null));
        check("File URL blocked even for a valid PDF", !Navigation.Web("file:///C:/a.pdf") && Navigation.Web("https://example.com/a.pdf"));
        var doc = Path.Combine(root, "كتاب.txt");
        File.WriteAllText(doc, "السلام عليكم\nText file");
        check("Local UTF-8 and non-Latin filenames", LocalFiles.ReadText(doc).StartsWith("السلام") &&
            (!OperatingSystem.IsWindows() || LocalFiles.Available(doc) && LocalFiles.CanView(doc)));
        File.WriteAllText(doc, "UTF-16", System.Text.Encoding.Unicode);
        check("Unicode BOM support", LocalFiles.ReadText(doc) == "UTF-16");
        File.WriteAllBytes(doc, [0, 2, 5]);
        bool Reject()
        {
            try { LocalFiles.ReadText(doc); return false; }
            catch (InvalidDataException) { return true; }
        }
        check("Binary data blocked from text preview", Reject());
        using (var file = File.Create(doc)) file.SetLength(8 * 1024 * 1024 + 1);
        check("Large text has a bounded preview", Reject());
        var sample = LocalFiles.Html("""
            <html dir="rtl"><head><meta http-equiv="refresh" content="0;url=https://example.com">
            <base href="file:///C:/"><style>h1{color:navy}</style><link href="remote.css"></head>
            <body onload="alert(1)"><h1>Title &amp; more</h1><em>Hi</em><script>secret()</script>
            <form action="https://example.org"><input value="No"></form>
            <img src="file:///C:/a.png" onerror="bad()"><iframe src="https://example.org"></iframe>
            <a href="javascript:test()">Click here</a><img src="data:image/png;base64,AAAA">
            <p title='&quot; onload="broken"' dir="rtl">مرحبا</p></body></html>
            """);
        var markup = sample.Markup!;
        check("Offline HTML retains formatting, inline image and text", markup.Contains("<h1>Title &amp; more</h1>") &&
            markup.Contains("<em>Hi</em>") && markup.Contains("data:image/png;base64,AAAA") && markup.Contains("h1{color:navy}") &&
            sample.Text.Contains("مرحبا") && sample.Text.Contains("Click here"));
        check("HTML omits active content and external references", new[] { "https:", "<script", "file:", "<iframe", "onload", "onerror", "secret()", "href=", "<input", "remote.css" }.All(x => !markup.Contains(x)));
        var readable = LocalFiles.Html("<h1>Hello &amp; welcome</h1><ul><li>Point</li></ul><table><tr><td>One</td><td>Two</td></tr></table>");
        check("HTML fallback preserves heading, bullets and cell boundaries", readable.Text[..readable.HeadingLength] == "Hello & welcome"
            && readable.Text.Contains("• Point") && readable.Text.Contains("One\tTwo"));
        check("No script, frame or network permissions", markup.Contains("default-src 'none'") && markup.Contains("connect-src 'none'") && markup.Contains("frame-src 'none'"));
        check("Offline HTML follows the profile theme", markup.Contains("color-scheme:light dark") && markup.Contains("color:CanvasText;background:Canvas"));
        check("Large HTML uses offline text fallback", LocalFiles.Html("<p>" + new string('x', 1010000) + "</p>").Markup == null);
        var state = new Session { Remember = true, PrivateByDefault = false, Restore = true };
        state.Normalize();
        var tab = state.Here.Add();
        tab.LocalPath = pdf;
        tab.Title = "Secret local document";
        state.Here.Pin(tab);
        check("Local is neither a pinned site nor a blank page", tab.Local && !tab.IsBlank && !tab.Pinned);
        state.Record(tab);
        state.ToggleBookmark(tab);
        state.Here.Split(state.Here.Tabs[0]);
        var snapshot = System.Text.Encoding.UTF8.GetString(state.Snapshot());
        check("No local names, paths or IDs in session, bookmarks, history or panes", state.History.Count + state.Bookmarks.Count == 0 &&
            !snapshot.Contains("Secret local document") && !snapshot.Contains("Guide book") && !snapshot.Contains(tab.Id.ToString()));
        var d = new DownloadEntry(true, @"C:\Downloads\Report.PDF", "example.com") { Total = 2000, Received = 1000 };
        check("Private downloads visible only in private context", d.Matches(true, "report") && !d.Matches(false, "") && d.Matches(true, "EXAMPLE"));
        check("Download progress, file cannot open early", d.Percent == 50 && d.Active && !d.CanOpen && !d.Finished);
        d.State = TransferState.Paused;
        d.Resumable = true;
        check("Paused downloads retained", !d.Active && !d.Finished && d.Label == "Paused");
        d.State = TransferState.Complete;
        d.Resumable = false;
        check("Completed PDF opens directly", d.Finished && d.CanOpen);
        d.Path = @"C:\Downloads\unknown.exe";
        check("No one-click executable handler", !d.CanOpen);
        d.Total = -1;
        check("Unknown network length", d.Percent == 0 && !d.Description.Contains(" of "));
        File.WriteAllText(pdf, "keep");
        string dest = DownloadEntry.Destination(root, pdf);
        check("Destination never overwrites an existing file", Path.GetFileName(dest) == "Guide book 2026 (1).PDF" && File.ReadAllText(pdf) == "keep");
        check("Destination stays in selected folder", Path.GetDirectoryName(DownloadEntry.Destination(root, Path.Combine(root, "..", "a.txt"))) == root);
    }
}
