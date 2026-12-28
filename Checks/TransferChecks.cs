using Sift;

internal static class TransferChecks
{
    sealed class Report : IProgress<(long Received, long Total)>
    {
        public long Received;
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void ReportProgress((long Received, long Total) value)
        {
            Received = value.Received;
            Started.TrySetResult();
        }
        void IProgress<(long Received, long Total)>.Report((long Received, long Total) value) => ReportProgress(value);
    }
    sealed class Local(byte[] bytes, bool over = false) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new ByteArrayContent(bytes)
            };
            if (over) response.Content.Headers.ContentLength = LinkDownload.Limit + 1;
            return Task.FromResult(response);
        }
    }
    public static async Task Run(string dir, Action<string, bool> check, bool network)
    {
        const string link = "https://example.org/Downloads/Guide%20book.pdf?test=sample";
        const string repo = SiftUpdate.Repo;
        check("Update navigation only accepts canonical release targets", SiftUpdate.IsCheckPage(SiftUpdate.Latest) &&
            SiftUpdate.IsCheckPage(repo + "/releases/tag/v0.3.0") && !SiftUpdate.IsCheckPage(repo + "/releases/tag/v0.3.0?x=1") &&
            !SiftUpdate.IsCheckPage("https://github.com/Muchi211/Sift-other/releases/latest") && !SiftUpdate.IsCheckPage("file:///example.txt"));
        check("Only canonical update ZIP names offer verification", SiftUpdate.IsSetupName("Sift-Setup-0.3.0-x64.zip") &&
            !SiftUpdate.IsSetupName("Sift-Setup-0.3.0-x64.zip.exe") && !SiftUpdate.IsSetupName("other.zip"));
        check("Direct download names ignore query and preserve suffix", LinkDownload.Suggested(link) == "Guide book.pdf");
        check("Unsafe direct download links declined", new[] { "file:///C:/secret.pdf", "http://example.org/a.pdf", "https://example.org/a.exe",
            "https://example.org/a.pdf.exe", "https://example.org/x%5cfile.pdf", "https://user:pw@site.test/x.pdf", "https://example.org/aux.txt",
            "https://example.org/x%2fother.txt", "https://example.org/x%3astream.txt" }.All(x => LinkDownload.Suggested(x) == null));
        var folder = Path.Combine(dir, "downloads");
        Directory.CreateDirectory(folder);
        byte[] bytes = "Fixture data"u8.ToArray();
        var report = new Report();
        using (var job = new LinkDownload())
        {
            job.Pause();
            var task = job.Save(link, folder, report, new Local(bytes));
            await report.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            check("Paused transfer waits without writing data", job.Paused && !task.IsCompleted && report.Received == 0);
            job.Resume();
            var path = await task;
            check("Resume completes with exact bytes and progress", File.ReadAllBytes(path).SequenceEqual(bytes) && report.Received == bytes.Length);
            if (OperatingSystem.IsWindows())
                check("Windows Internet zone preserved", File.ReadAllText(path + ":Zone.Identifier").Contains("ZoneId=3"));
        }
        using (var job = new LinkDownload())
        {
            report = new Report();
            job.Pause();
            var task = job.Save(link, folder, report, new Local(bytes));
            await report.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            job.Cancel();
            bool cancelled = false;
            try { await task; } catch (OperationCanceledException) { cancelled = true; }
            check("Cancel cleans only its temporary file", cancelled && Directory.GetFiles(folder).Length == 1);
        }
        using (var job = new LinkDownload())
        {
            bool rejected = false;
            try { await job.Save(link, folder, new Report(), new Local(bytes, true)); } catch (InvalidDataException) { rejected = true; }
            check("Oversize response refused before file creation", rejected && Directory.GetFiles(folder).Length == 1);
        }
        if (network)
        {
            const string address = "https://www.w3.org/WAI/ER/tests/xhtml/testfiles/resources/pdf/dummy.pdf";
            async Task<string> Get()
            {
                using var job = new LinkDownload();
                return await job.Save(address, folder, new Report());
            }
            var first = await Get();
            var saved = File.ReadAllBytes(first);
            var second = await Get();
            check("Real HTTPS download returned a PDF", saved.AsSpan().StartsWith("%PDF-"u8));
            check("Second real download preserves first copy", first != second && File.ReadAllBytes(first).SequenceEqual(saved) && File.ReadAllBytes(second).SequenceEqual(saved));
        }
    }
}
