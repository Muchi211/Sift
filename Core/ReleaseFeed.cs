using System.Net;

namespace Sift;

// No WebView, website cookies, token, referrer or Windows credentials are used.
public sealed class ReleaseFeed : IDisposable
{
    readonly HttpClient http;
    public ReleaseFeed(HttpMessageHandler? testTransport = null)
    {
        http = new HttpClient(testTransport ?? new HttpClientHandler
        {
            UseCookies = false,
            UseDefaultCredentials = false,
            AllowAutoRedirect = false
        }) { Timeout = TimeSpan.FromSeconds(40) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Sift-Windows-Updater/1");
        http.DefaultRequestHeaders.CacheControl = new() { NoCache = true };
    }

    static bool Redirect(HttpStatusCode code) => (int)code is 301 or 302 or 303 or 307 or 308;
    static Uri Location(HttpResponseMessage response, Uri from)
    {
        var location = response.Headers.Location ?? throw new InvalidDataException();
        return location.IsAbsoluteUri ? location : new Uri(from, location);
    }
    public async Task<Version> Latest(CancellationToken cancel)
    {
        var url = new Uri(SiftUpdate.Latest);
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        if (!Redirect(response.StatusCode))
            throw new InvalidDataException("The public release link is not available.");
        return SiftUpdate.FromReleasePage(Location(response, url).AbsoluteUri)
            ?? throw new InvalidDataException("Unexpected release destination.");
    }

    public async Task Download(Version version, string zipPath, IProgress<(long Bytes, long Total)> progress, CancellationToken cancel)
    {
        const long max = 250L * 1024 * 1024;
        var url = new Uri(SiftUpdate.Download(version));
        for (int hop = 0; hop <= 4; hop++)
        {
            cancel.ThrowIfCancellationRequested();
            if (!SiftUpdate.IsReleaseAsset(url.AbsoluteUri, version))
                throw new InvalidDataException("Unexpected download host or repository.");
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if (Redirect(response.StatusCode))
            {
                url = Location(response, url);
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentType?.MediaType == "text/html")
                throw new InvalidDataException("The setup archive was unavailable.");
            var total = response.Content.Headers.ContentLength ?? -1;
            if (total >= max || total == 0) throw new InvalidDataException();
            bool created = false;
            try
            {
                using var input = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
                using var output = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
                created = true;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                long bytes = 0, last = 0;
                var buffer = new byte[131072];
                while (true)
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(45));
                    int read = await input.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    bytes += read;
                    if (bytes >= max) throw new InvalidDataException();
                    await output.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                    if (Environment.TickCount64 - last >= 120)
                    {
                        progress.Report((bytes, total));
                        last = Environment.TickCount64;
                    }
                }
                if (bytes == 0 || total >= 0 && bytes != total) throw new InvalidDataException();
                await output.FlushAsync(cancel).ConfigureAwait(false);
                progress.Report((bytes, total));
                return;
            }
            catch
            {
                if (created) try { File.Delete(zipPath); } catch { }
                throw;
            }
        }
        throw new InvalidDataException("Too many update redirects.");
    }
    public void Dispose() => http.Dispose();
}
