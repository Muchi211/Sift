using System.Text;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // Synthetic, offline files used only in the disposable --self-test profile.
    static void WriteSamplePdf(string path)
    {
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        void Object(string value)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{offsets.Count} 0 obj\n{value}\nendobj\n");
        }
        Object("<< /Type /Catalog /Pages 2 0 R >>");
        Object("<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>");
        for (int i = 0; i < 2; i++)
            Object("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 500 700] /Resources << /Font << /F1 5 0 R >> >> /Contents " + (6 + i) + " 0 R >>");
        Object("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        for (int i = 1; i <= 2; i++)
        {
            var body = $"BT /F1 24 Tf 42 616 Td (Page {i}) Tj ET\n";
            Object("<< /Length " + body.Length + " >>\nstream\n" + body + "endstream");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:0000000000} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        File.WriteAllText(path, pdf.ToString(), Encoding.ASCII);
    }
    static void WriteSilence(string path)
    {
        using var stream = File.Create(path);
        using var data = new BinaryWriter(stream);
        data.Write("RIFF"u8); data.Write(16036); data.Write("WAVEfmt "u8); data.Write(16);
        data.Write((short)1); data.Write((short)1); data.Write(8000); data.Write(16000);
        data.Write((short)2); data.Write((short)16); data.Write("data"u8); data.Write(16000);
        data.Write(new byte[16000]);
    }
    async Task FileTests(Action<string, bool> check)
    {
        var original = Current;
        var dir = Path.Combine(App.Root, "Files-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var pdf = Path.Combine(dir, "Reading.pdf");
        var text = Path.Combine(dir, "Private notes.txt");
        var html = Path.Combine(dir, "Offline.html");
        var picture = Path.Combine(dir, "Sift.png");
        var audio = Path.Combine(dir, "Silence.wav");
        var video = Path.Combine(dir, "Sample.mp4");
        WriteSamplePdf(pdf);
        File.WriteAllText(text, "Sample text for an offline file.\n\nThe contents stay in the local tab.");
        File.WriteAllText(html, "<h1>Local HTML</h1><p>Offline text.</p><script>throw 'blocked'</script><img src='https://invalid.invalid/missing'>");
        File.WriteAllBytes(picture, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="));
        WriteSilence(audio);
        // Two seconds of generated solid navy frames, 64 x 64, silent H.264.
        File.WriteAllBytes(video, Convert.FromBase64String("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"));
        var testFiles = new List<string> { text, pdf, html, picture, audio, video };
        check("Open files and keyboard shortcuts", root.AllowDrop && keys.Any(k => k.Keys == "Ctrl+O") && keys.Any(k => k.Keys == "Ctrl+J")
            && BrowserMenu().Items.OfType<MenuFlyoutItem>().Any(i => i.Text.StartsWith("Open files")));
        var closedBefore = closed.Count;
        OpenFiles(testFiles.Append(Path.Combine(dir, "untrusted.exe")), false);
        var tabs = Here.Tabs.Where(t => t.Local).ToList();
        check("Multi-file open is lazy and omits executable files", tabs.Count == testFiles.Count && Current == tabs[0] && !pages.ContainsKey(tabs[1].Id));
        foreach (var tab in tabs)
        {
            Select(tab);
            var page = pages[tab.Id];
            var end = DateTime.UtcNow.AddSeconds(24);
            while (page.Loading && DateTime.UtcNow < end) await Task.Delay(70);
            var file = page.File!;
            check("Isolated local " + tab.Title, !page.Loading && file.Error == null && page.View == null && page.Core == null && page.Surface.Child != null && tab.Url == "");
            if (file.Error != null) App.TraceCheck("File detail " + file.Error);
            if (tab.LocalPath == pdf && file.Turn != null)
            {
                check("PDF page count and first page", file.Pdf?.PageCount == 2 && file.Page == 0);
                await file.Turn(1);
                check("PDF page navigation", file.Page == 1);
                await Capture("pdf");
            }
            if (tab.LocalPath == text)
            {
                ToggleBookmark();
                check("Local filename and tab excluded from restore and bookmarks", !Encoding.UTF8.GetString(state.Snapshot()).Contains(tab.Title) &&
                    state.History.All(h => h.Title != tab.Title) && state.Bookmarks.All(h => h.Title != tab.Title));
                var before = file;
                Reload();
                while (page.Loading && DateTime.UtcNow < end) await Task.Delay(70);
                check("Reload releases the previous file view", before.Closed && before != page.File && page.File?.Error == null);
            }
            if (tab.LocalPath == html)
            {
                App.TraceCheck(file.Html == null ? "Offline HTML uses native text fallback" : "HTML uses restricted preview controller");
                await Capture("html");
            }
            if (tab.LocalPath == audio || tab.LocalPath == video)
            {
                for (int i = 0; i < 35 && file.Player != null && file.Player.PlaybackSession.NaturalDuration == TimeSpan.Zero && file.Error == null; i++)
                    await Task.Delay(100);
                check(tab.Title + " opens without autoplay", file.Error == null && file.Player != null && file.Player.PlaybackSession.NaturalDuration > TimeSpan.Zero && !page.Playing);
                if (file.Player != null)
                {
                    Mute(tab);
                    check("Local player mute", file.Player.IsMuted);
                    if (file.Error == null)
                    {
                        file.Player.Play();
                        await Task.Delay(420);
                        check(tab.Title + " plays locally", file.Player.PlaybackSession.Position > TimeSpan.Zero);
                        file.Player.Pause();
                    }
                }
            }
        }
        foreach (var t in tabs) CloseTab(t);
        Select(original);
        check("Closing local tabs releases viewers and skips recently closed", tabs.All(t => !pages.ContainsKey(t.Id)) && closed.Count == closedBefore);
        var item = new DownloadEntry(false, pdf, "example.org") { Received = 40960, Total = 40960, State = TransferState.Complete };
        var ongoing = new DownloadEntry(false, video, "example.org") { Received = 1300000, Total = 3700000 };
        var other = new DownloadEntry(true, text, "example.com") { State = TransferState.Complete };
        downloads.AddRange([ongoing, item, other]);
        DownloadLink("https://example.org/report.pdf");
        check("Direct link form does not start a network request", overlay == "Download link" && direct.Count == 0);
        Dismiss();
        toast.Visible(false);
        ShowDownloads();
        check("No update interference without a live transfer", !App.Current.HasDownloads);
        using (var simulated = new LinkDownload())
        {
            direct.Add(ongoing, simulated);
            check("Restart guard sees a live transfer", App.Current.HasDownloads);
            ControlDownload(ongoing, false);
            check("Paused transfer remains protected", simulated.Paused && App.Current.HasDownloads && ongoing.Resumable);
            ControlDownload(ongoing, false);
            check("Download manager resumes a paused transfer", !simulated.Paused && ongoing.Active);
            direct.Remove(ongoing);
        }
        check("Only active downloads get live progress", overlay == "Downloads" && progressRows.ContainsKey(ongoing) && !progressRows.ContainsKey(other));
        ongoing.Received += 200000;
        progressRows[ongoing]();
        await Capture("downloads");
        ClearFinished(false);
        check("Clear finished preserves active, private and saved files", downloads.Contains(ongoing) && downloads.Contains(other) && !downloads.Contains(item) && File.Exists(pdf));
        Dismiss();
        NewTab("", true);
        ShowDownloads();
        check("Private downloads omit regular progress", progressRows.Count == 0 && downloads.Contains(other));
        CloseTab(Current);
        check("Private downloads cleared without deleting file", downloads.Count == 1 && downloads.Contains(ongoing) && File.Exists(text));
        downloads.Clear();
        Select(original);
    }
}
