namespace Sift;

// The lightweight reader has no WebView download operation. This separate
// path only saves explicit HTTPS links to supported files, without cookies.
public sealed class LinkDownload : IDisposable
{
    readonly CancellationTokenSource stop = new();
    readonly object gate = new();
    TaskCompletionSource? resume;
    public const long Limit = 2L * 1024 * 1024 * 1024;
    public bool Cancelled => stop.IsCancellationRequested;
    public bool Paused { get { lock (gate) return resume != null; } }
    public void Pause() { lock (gate) resume ??= new(TaskCreationOptions.RunContinuationsAsynchronously); }
    public void Resume() { lock (gate) { resume?.TrySetResult(); resume = null; } }
    public void Cancel() => stop.Cancel();
    public void Dispose() { stop.Cancel(); stop.Dispose(); }

    public static string? Suggested(string address)
    {
        if (!Navigation.Web(address) || !address.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
        var uri = new Uri(address);
        var name = Uri.UnescapeDataString(uri.Segments.Last());
        if (name.Length is 0 or > 160 || name.Contains('/') || name.Contains('\\') || name.Contains(':') ||
            name.Any(c => char.IsControl(c) || Navigation.IsBidiControl(c)) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.Trim() != name || name.StartsWith('.') || LocalFiles.Kind(name) == null)
            return null;
        var first = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (first is "CON" or "NUL" or "PRN" or "AUX" or "CLOCK$" or "CONIN$" or "CONOUT$" ||
            first.Length == 4 && (first.StartsWith("COM") || first.StartsWith("LPT")) && "0123456789¹²³".Contains(first[3]))
            return null;
        return name;
    }
    public async Task<string> Save(string address, string folder, IProgress<(long Received, long Total)> progress,
        HttpMessageHandler? testTransport = null)
    {
        var name = Suggested(address) ?? throw new InvalidDataException();
        var token = stop.Token;
        using var http = new HttpClient(testTransport ?? new HttpClientHandler
        {
            UseCookies = false, AllowAutoRedirect = true, MaxAutomaticRedirections = 5, UseDefaultCredentials = false
        }) { Timeout = TimeSpan.FromSeconds(40) };
        using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != System.Net.HttpStatusCode.OK || response.RequestMessage?.RequestUri?.Scheme != "https")
            throw new InvalidDataException("This link is unavailable.");
        var headers = response.Content.Headers;
        long total = headers.ContentLength ?? -1;
        if (total > Limit) throw new InvalidDataException("File exceeds the direct link limit.");
        if (string.Equals(headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase) && LocalFiles.Kind(name) != FileKind.Html)
            throw new InvalidDataException("The site returned a web page. Open the site to download.");
        using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".sift-part");
        bool created = false;
        try
        {
            long bytes = 0;
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                created = true;
                var buffer = new byte[65536];
                progress.Report((0, total));
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                long last = 0;
                while (true)
                {
                    Task? wait;
                    lock (gate) wait = resume?.Task;
                    if (wait != null) await wait.WaitAsync(token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    timeout.CancelAfter(TimeSpan.FromSeconds(60));
                    int read = await input.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false);
                    timeout.CancelAfter(Timeout.Infinite);
                    if (read == 0) break;
                    bytes += read;
                    if (bytes > Limit) throw new InvalidDataException();
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    if (Environment.TickCount64 - last > 120)
                    {
                        progress.Report((bytes, total));
                        last = Environment.TickCount64;
                    }
                }
            }
            if (total >= 0 && total != bytes) throw new InvalidDataException();
            // Fail closed if Windows cannot mark the file as downloaded from the Internet.
            if (OperatingSystem.IsWindows())
                await File.WriteAllTextAsync(temp + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n", token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var dest = DownloadEntry.Destination(folder, name);
            File.Move(temp, dest, false);
            created = false;
            progress.Report((bytes, total));
            return dest;
        }
        finally
        {
            if (created) { try { File.Delete(temp); } catch (IOException) { } }
        }
    }
}
