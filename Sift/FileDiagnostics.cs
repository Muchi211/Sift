using System.Text;
using Microsoft.UI.Xaml.Automation.Peers;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // Synthetic, offline files used only in the disposable --self-test profile.
    static void WriteSamplePdf(string path)
    {
        const int count = 12;
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        void Object(string value)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{offsets.Count} 0 obj\n{value}\nendobj\n");
        }
        Object("<< /Type /Catalog /Pages 2 0 R >>");
        var kids = string.Join(" ", Enumerable.Range(3, count).Select(i => i + " 0 R"));
        Object($"<< /Type /Pages /Kids [{kids}] /Count {count} >>");
        for (int i = 0; i < count; i++)
        {
            var size = i == 5 ? "800 700" : "500 700";
            Object($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {size}] /Resources << /Font << /F1 {3 + count} 0 R >> >> /Contents {4 + count + i} 0 R >>");
        }
        Object("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        for (int i = 1; i <= count; i++)
        {
            var body = $"""
                0.16 0.33 0.62 rg BT /F1 9 Tf 40 652 Td (OBSERVATION    /    {i:00}) Tj ET
                0.08 0.12 0.22 rg BT /F1 25 Tf 40 606 Td (Notes from the night sky) Tj ET
                0.10 0.16 0.29 rg 40 365 420 205 re f
                0.53 0.70 0.94 RG 0.6 w 97 452 m 153 478 l 232 461 l 282 498 l 348 469 l 400 514 l S
                0.90 0.96 1 rg 94 449 6 6 re 150 475 6 6 re 229 458 6 6 re 279 495 6 6 re 345 466 6 6 re 397 511 6 6 re f
                0.39 0.54 0.80 rg 87 525 2 2 re 187 538 2 2 re 106 403 2 2 re 208 429 2 2 re 328 412 2 2 re 356 535 2 2 re f
                0.08 0.12 0.22 rg BT /F1 15 Tf 40 326 Td (Field journal) Tj ET
                BT /F1 11 Tf 40 297 Td 18 TL (The last light left the western ridge at eight. A few minutes later,) Tj T*
                (a short row of stars came into view above the trees.) Tj T*
                (I marked the brightest points first, then filled in the smaller ones.) Tj ET
                0.16 0.33 0.62 rg BT /F1 10 Tf 40 42 Td (Page {i} of {count}) Tj ET

                """;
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
        async Task<bool> InvokeFileButton(FileView file, string name)
        {
            root.UpdateLayout();
            var button = file.Tools.Children.OfType<Button>().FirstOrDefault(b =>
                AutomationProperties.GetName(b).StartsWith(name, StringComparison.Ordinal));
            if (button is not { IsLoaded: true, IsEnabled: true, ActualWidth: > 0 } ||
                FrameworkElementAutomationPeer.CreatePeerForElement(button) is not ButtonAutomationPeer peer) return false;
            var center = button.TransformToVisual(null).TransformPoint(new(button.ActualWidth / 2, button.ActualHeight / 2));
            if (!InTree(VisualTreeHelper.FindElementsInHostCoordinates(center, root).FirstOrDefault(), button)) return false;
            peer.Invoke();
            await Task.Delay(110);
            return true;
        }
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
        File.Copy(Path.Combine(AppContext.BaseDirectory, "SiftMark.png"), picture);
        WriteSilence(audio);
        // Two seconds of generated solid navy frames, 64 x 64, silent H.264.
        File.WriteAllBytes(video, Convert.FromBase64String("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"));
        var testFiles = new List<string> { text, pdf, html, picture, audio, video };
        check("Open files and keyboard shortcuts", root.AllowDrop && keys.Any(k => k.Keys == "Ctrl+O") && keys.Any(k => k.Keys == "Ctrl+J")
            && BrowserMenu().Items.Any(i => i.Text.StartsWith("Open files")));
        var closedBefore = closed.Count;
        OpenFiles(testFiles.Append(Path.Combine(dir, "untrusted.exe")), false);
        toast.Visible(false);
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
            if (tab.LocalPath == pdf && file.Turn != null && file.Reader is { } reader)
            {
                check("PDF page count and first page", file.Pdf?.PageCount == 12 && file.Page == 0 && reader.Displayed);
                await file.Turn(1);
                check("PDF page navigation", file.Page == 1 && reader.Displayed && reader.Resident is >= 2 and <= 5);
                await Capture("pdf");
                check("Fit page button", await InvokeFileButton(file, "Fit page") && reader.Fit == ReaderFit.Page);
                check("Rotate visible page while preserving position", await InvokeFileButton(file, "Rotate clockwise")
                    && reader.Rotation == 90 && file.Page == 1);
                check("Rotate keyboard command", reader.HandleKey(Key.R) && reader.Rotation == 180);
                reader.HandleKey(Key.R);
                reader.HandleKey(Key.R);
                await file.Turn(5);
                check("PDF mixed paper sizes", file.Page == 5 && reader.Displayed);
                if (file.Page != 5 || !reader.Displayed)
                    App.TraceCheck($"Mixed PDF page {file.Page}, offset {reader.Viewport.VerticalOffset}, resident {reader.Resident}, displayed {reader.Displayed}");
                check("Fit width button", await InvokeFileButton(file, "Fit width") && reader.Fit == ReaderFit.Width);
                reader.HandleKey(Key.End);
                await Task.Delay(220);
                check("PDF jump to last page evicts old sheets", file.Page == 11 && reader.Resident <= 5);
                reader.HandleKey(Key.PageUp);
                await Task.Delay(120);
                check("PDF Page Up and Home", file.Page == 10 && reader.HandleKey(Key.Home) && file.Page == 0);
                await file.Turn(0);
                check("PDF keyboard navigation did not open the web engine", reader.Displayed && page.Core == null);
                var viewport = reader.Viewport;
                var reduced = state.ReduceMotion;
                try
                {
                    state.ReduceMotion = true;
                    file.ZoomBy?.Invoke(1);
                    await Task.Delay(100);
                    check("PDF toolbar and browser zoom agree", viewport.ZoomFactor > 1 && ZoomLabel == file.Tools.Children
                        .OfType<Button>().FirstOrDefault(b => AutomationProperties.GetName(b) == "Zoom and fit options")?.Content as string);
                    file.ZoomBy?.Invoke(-1);
                    file.ZoomBy?.Invoke(0);
                    await Task.Delay(100);
                    viewport.ChangeView(null, viewport.ScrollableHeight * .65, null, true);
                    await Task.Delay(165);
                    check("Continuous PDF scrolling advances the current page", file.Page > 2 && reader.Resident is >= 2 and <= 5);
                    // Reverse direction within a burst and between frames while
                    // the previous range may still be rendering. Do not use Turn
                    // here, since it would also force a synchronous refresh.
                    for (int burst = 0; burst < 3; burst++)
                    {
                        foreach (double fraction in new[] { .04, .84, .35, .93, .12 })
                            viewport.ChangeView(null, viewport.ScrollableHeight * (burst % 2 == 0 ? fraction : 1 - fraction), null, true);
                        await Task.Delay(16);
                    }
                    viewport.ChangeView(null, viewport.ScrollableHeight, null, true);
                    bool AtEnd() => file.Page + 1 == file.Pdf?.PageCount && reader.Displayed &&
                        Math.Abs(viewport.VerticalOffset - viewport.ScrollableHeight) <= 2;
                    for (int i = 0; i < 80 && !AtEnd(); i++) await Task.Delay(25);
                    await Task.Delay(80);
                    check("Rapid PDF scroll reversals settle on the rendered last page", AtEnd() && reader.Resident is >= 2 and <= 5);
                    await file.Turn(3);
                    page.Surface.Width = 365;
                    root.UpdateLayout();
                    await Task.Delay(190);
                    check("Narrow PDF pane reflows without losing the page", file.Page == 3 && viewport.ActualWidth <= 365 &&
                        await InvokeFileButton(file, "Zoom and fit options") && MenuOpen);
                }
                finally
                {
                    CloseMenu();
                    state.ReduceMotion = reduced;
                    page.Surface.Width = double.NaN;
                    root.UpdateLayout();
                }
                // Exercise rapid jumps while dimensions and rasters are changing.
                foreach (var index in new uint[] { 11, 2, 10, 4, 0, 9 }) _ = file.Turn(index);
                await file.Turn(7);
                check("Fast PDF jumps render only the final range", file.Page == 7 && reader.Displayed && reader.Resident <= 5);
                FindOnPage();
                var search = pdfFind;
                var expires = DateTime.UtcNow.AddSeconds(12);
                while (search != null && !search.Loaded && DateTime.UtcNow < expires) await Task.Delay(70);
                check("PDF text layer opens on demand", search?.Loaded == true && CanFind);
                if (search?.Loaded == true)
                {
                    search.Input.Text = "night";
                    search.Input.Text = "OBSERVATION";
                    for (int i = 0; i < 60 && search.Count != 12; i++) await Task.Delay(50);
                    check("PDF search counts every page and shows selectable original text", search.Count == 12 &&
                        search.Preview.Contains("OBSERVATION"));
                    await Capture("pdf-find");
                    uint currentPage = file.Page;
                    FindAgain(false);
                    for (int i = 0; i < 60 && file.Page == currentPage; i++) await Task.Delay(50);
                    check("PDF result navigation", file.Page == (currentPage + 1) % 12);
                    search.Input.Text = "Page 12 of 12";
                    for (int i = 0; i < 60 && (search.Count != 1 || file.Page != 11); i++) await Task.Delay(50);
                    check("PDF search jumps across the document", search.Count == 1 && file.Page == 11);
                    check("Close find releases PDF text", DismissFind() && !search.Loaded && search.Closed && file.FindSlot.Child == null);
                }
                FindOnPage();
                var cancellingSearch = pdfFind;
                var pending = file.Turn(1);
                Reload();
                await pending;
                while (page.Loading && DateTime.UtcNow < end) await Task.Delay(50);
                check("PDF reload cancels text extraction", cancellingSearch?.Closed == true && pdfFind == null);
                check("PDF reload cancels old renders and releases bitmaps", file.Closed && file.Stream == null && reader.Resident == 0 &&
                    page.File != file && page.File?.Reader?.Displayed == true);
            }
            if (tab.LocalPath == text)
            {
                check("Text wrap can turn off and back on", await InvokeFileButton(file, "Wrap long lines") && !file.WrapText &&
                    await InvokeFileButton(file, "Wrap long lines") && file.WrapText);
                check("File toolbar opens find", await InvokeFileButton(file, "Find in file") && localFind?.Page == page);
                DismissFind();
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
                check("HTML source view is selectable text without a browser", await InvokeFileButton(file, "View HTML source")
                    && file.Html == null && file.PlainText?.Contains("<script>") == true && file.RevealText != null);
                check("Return to offline HTML", await InvokeFileButton(file, "Show offline preview") &&
                    (file.Html != null || file.PlainText?.Contains("Offline text.") == true));
            }
            if (tab.LocalPath == picture && file.Reader is { } image)
            {
                check("Small image opens without upscaling", image.Fit == ReaderFit.Automatic && image.Displayed &&
                    image.Resident == 1 && file.Scale?.Invoke() == 1);
                check("Image rotation", await InvokeFileButton(file, "Rotate clockwise") && image.Rotation == 90);
                check("Image fit width", await InvokeFileButton(file, "Fit width") && image.Fit == ReaderFit.Width);
                file.ZoomBy?.Invoke(0);
                check("Image zoom reset keeps rotation", image.Fit == ReaderFit.Automatic && image.Rotation == 90);
                await Capture("image");
            }
            if (tab.LocalPath == audio || tab.LocalPath == video)
            {
                for (int i = 0; i < 35 && file.Player != null && file.Player.PlaybackSession.NaturalDuration == TimeSpan.Zero && file.Error == null; i++)
                    await Task.Delay(100);
                check(tab.Title + " opens without autoplay", file.Error == null && file.Player != null && file.Player.PlaybackSession.NaturalDuration > TimeSpan.Zero && !page.Playing);
                check(tab.Title + " playback rate, repeat and seek controls", file.Video?.TransportControls is
                    { IsPlaybackRateEnabled: true, IsRepeatEnabled: true, IsSkipForwardEnabled: true, IsSkipBackwardEnabled: true });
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
        foreach (string name in new[] { "Damaged.pdf", "Damaged.jpg", "Missing.txt" })
        {
            var bad = Path.Combine(dir, name);
            if (!name.StartsWith("Missing")) File.WriteAllText(bad, "Invalid content");
            OpenFiles([bad], false);
            var invalid = Current;
            if (!invalid.Local) { check(name + " reaches file viewer", false); continue; }
            var page = pages[invalid.Id];
            for (int i = 0; page.Loading && i < 100; i++) await Task.Delay(50);
            check(name + " shows a local error without navigation", !page.Loading && page.File?.Error != null &&
                page.Core == null && invalid.Url == "" && page.Surface.Child != null && page.File.Stream == null);
            if (name == "Damaged.pdf")
            {
                WriteSamplePdf(bad);
                Reload();
                for (int i = 0; page.Loading && i < 100; i++) await Task.Delay(50);
                check("A corrected file can be reopened from the error tab", page.File?.Reader?.Displayed == true);
            }
            CloseTab(invalid);
        }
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
        ongoing.ReportProgress(ongoing.Received, ongoing.Total, 1000);
        ongoing.ReportProgress(ongoing.Received + 200000, ongoing.Total, 1500);
        progressRows[ongoing]();
        check("Active downloads show speed beside progress", ongoing.Description.Contains("/s") && ongoing.BytesPerSecond == 400000);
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
