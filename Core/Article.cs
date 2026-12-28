using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace Sift;

public sealed record ParagraphData(string Text, int Level = 0, string? Link = null);
public sealed record Article(string Url, string Title, List<ParagraphData> Items)
{
    static readonly HttpClient Client = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        UseCookies = false,
        AllowAutoRedirect = false,
        UseDefaultCredentials = false
    })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };
    const int MaxBytes = 5 * 1024 * 1024;
    // Use the chosen provider's own no-script results when the reader is requested.
    public static string TextTarget(string address)
    {
        string prefix = Navigation.Engines["DuckDuckGo"];
        return address.StartsWith(prefix, StringComparison.Ordinal) && !address[prefix.Length..].Contains('&') ?
            "https://lite.duckduckgo.com/lite/?q=" + address[prefix.Length..] : address;
    }
    static string? SearchLink(Uri link)
    {
        if (link.Scheme == "https" && link.Host == "duckduckgo.com" && link.AbsolutePath == "/l/")
        {
            string? target = System.Web.HttpUtility.ParseQueryString(link.Query)["uddg"];
            return Navigation.Web(target) ? new Uri(target!).AbsoluteUri : null;
        }
        return Navigation.Web(link.AbsoluteUri) ? link.AbsoluteUri : null;
    }
    static Article? SearchResults(string url, HtmlNode root)
    {
        var uri = new Uri(url);
        if (uri.Scheme != "https" || uri.Host != "lite.duckduckgo.com" || uri.AbsolutePath != "/lite/")
            return null;
        var query = Navigation.Clean(System.Web.HttpUtility.ParseQueryString(uri.Query)["q"]);
        var results = new List<ParagraphData>();
        foreach (var row in root.Descendants("tr"))
        {
            if (results.Count >= 80)
                break;
            var anchor = row.Descendants("a").FirstOrDefault(a => a.HasClass("result-link") && a.Ancestors("tr").FirstOrDefault() == row);
            if (anchor == null)
                continue;
            var href = HtmlEntity.DeEntitize(anchor.GetAttributeValue("href", "")).Trim();
            if (!Uri.TryCreate(uri, href, out var resolved) || SearchLink(resolved) is not string target)
                continue;
            var label = Navigation.Clean(TextOf(anchor), 200);
            if (label.Length == 0)
                continue;
            results.Add(new(label, 0, target));
            var preview = row.SelectSingleNode("following-sibling::tr[1]//td[@class='result-snippet']");
            string detail = Navigation.Clean(TextOf(preview), 500);
            results.Add(new(Navigation.Authority(target) + (detail.Length == 0 ? "" : "   ·   " + detail)));
        }
        return results.Count > 0 ? new Article(url, query.Length > 0 ? query : "DuckDuckGo", results) : null;
    }
    // Retry a single stalled connection for a reader GET, within the same total deadline.
    static async Task<HttpResponseMessage> OpenText(Uri uri, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) SiftReader/0.2");
            req.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,text/plain");
            using var connection = CancellationTokenSource.CreateLinkedTokenSource(token);
            connection.CancelAfter(TimeSpan.FromSeconds(attempt == 0 ? 9 : 18));
            try
            {
                return await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, connection.Token);
            }
            catch (OperationCanceledException) when (attempt == 0 && !token.IsCancellationRequested) { }
            catch (HttpRequestException error) when (attempt == 0 && !token.IsCancellationRequested && error.HttpRequestError == HttpRequestError.ConnectionError) { }
        }
    }
    // Only called after the reader is chosen. No cookies, JS, images, forms or subrequests.
    public static async Task<Article> Fetch(string url, CancellationToken cancel = default)
    {
        if (!Navigation.Web(url))
            throw new ArgumentException("This reader only accepts web addresses.");
        var uri = new Uri(TextTarget(url));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        for (int i = 0; i < 7; i++)
        {
            using var res = await OpenText(uri, deadline.Token);
            if (res.StatusCode is HttpStatusCode.Moved or HttpStatusCode.Redirect or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (res.Headers.Location == null || !Uri.TryCreate(uri, res.Headers.Location, out var next) || !Navigation.Web(next.AbsoluteUri)
                    || uri.Scheme == "https" && next.Scheme != "https")
                    throw new InvalidDataException("The site returned an unsupported redirect.");
                uri = next;
                continue;
            }
            res.EnsureSuccessStatusCode();
            string? type = res.Content.Headers.ContentType?.MediaType;
            if (type is not ("text/html" or "application/xhtml+xml" or "text/plain"))
                throw new InvalidDataException("This file has no text view.");
            if (res.Content.Headers.ContentLength > MaxBytes)
                throw new InvalidDataException("The page is too large for text view.");
            using var buffer = new MemoryStream();
            await using var stream = await res.Content.ReadAsStreamAsync(deadline.Token);
            var part = new byte[16384];
            int count;
            while ((count = await stream.ReadAsync(part, deadline.Token)) != 0)
            {
                if (buffer.Length + count > MaxBytes)
                    throw new InvalidDataException("The page is too large for text view.");
                buffer.Write(part, 0, count);
            }
            Encoding enc = Encoding.UTF8;
            try
            {
                if (res.Content.Headers.ContentType?.CharSet is string cs)
                    enc = Encoding.GetEncoding(cs.Trim('"'));
            }
            catch (ArgumentException) { }
            var raw = enc.GetString(buffer.ToArray());
            if (type == "text/plain")
                return new(uri.AbsoluteUri, uri.Host, [new(raw[..Math.Min(raw.Length, 150000)])]);
            return await Task.Run(() => Extract(uri.AbsoluteUri, raw), deadline.Token);
        }
        throw new InvalidDataException("The site sent too many redirects.");
    }

    static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    static string TextOf(HtmlNode? n) => Whitespace.Replace(HtmlEntity.DeEntitize(n?.InnerText ?? ""), " ").Trim();
    public static Article Extract(string url, string html)
    {
        if (!Navigation.Web(url))
            throw new ArgumentException("Invalid source.");
        if (html.Length > MaxBytes)
            throw new InvalidDataException("The page is too large for text view.");
        var doc = new HtmlDocument { OptionMaxNestedChildNodes = 180 };
        doc.LoadHtml(html);
        var root = doc.DocumentNode;
        foreach (var unwanted in root.Descendants().Where(n => n.Name is "script" or "style" or "template" or "noscript" or "nav" or "aside" or "footer" or "form" or "iframe" or "svg" || n.GetAttributeValue("aria-hidden", "") == "true" || n.Attributes["hidden"] != null).ToList())
            unwanted.Remove();
        if (SearchResults(url, root) is { } search)
            return search;
        // Match the upstream Reader heuristic by favoring prose over link lists.
        var body = root.SelectSingleNode("//body") ?? root;
        var best = body.Descendants().Where(n => n.Name is "article" or "main" || n.GetAttributeValue("role", "") == "main").Take(24)
            .OrderByDescending(n => n.InnerText.Length - 2 * n.Descendants("a").Sum(a => a.InnerText.Length)).FirstOrDefault() ?? body;
        string title = TextOf(best.Descendants("h1").FirstOrDefault());
        if (title == "")
            title = TextOf(root.SelectSingleNode("//title"));
        if (title == "")
            title = Navigation.Authority(url);
        var list = new List<ParagraphData>();
        int length = 0;
        HashSet<string> linked = [];
        foreach (var node in best.Descendants().Where(n => n.Name is "h1" or "h2" or "h3" or "h4" or "p" or "li" or "pre" or "blockquote" or "a" or "dd" or "dt"))
        {
            if (list.Count >= 600 || length > 220000)
                break;
            if (node.Name == "a")
            {
                AddLink(node);
                continue;
            }
            if (node.Ancestors().Any(x => x.Name is "li" or "blockquote" or "pre"))
                continue;
            var text = TextOf(node);
            if (text.Length == 0 || text == title || node.ChildNodes.Count == 1 && node.FirstChild?.Name == "a")
                continue;
            if (text.Length > 16000)
                text = text[..16000];
            int level = node.Name.StartsWith('h') ? 1 : 0;
            list.Add(new(node.Name == "li" ? "•  " + text : text, level));
            length += text.Length;
        }
        void AddLink(HtmlNode a)
        {
            if (linked.Count >= 160)
                return;
            string text = TextOf(a);
            string target = HtmlEntity.DeEntitize(a.GetAttributeValue("href", "")).Trim();
            if (text.Length is 0 or > 220 || target.Length == 0 || target.StartsWith('#'))
                return;
            if (Uri.TryCreate(new Uri(url), target, out var dest) && Navigation.Web(dest.AbsoluteUri) && linked.Add(dest.AbsoluteUri))
                list.Add(new(text, 0, dest.AbsoluteUri));
        }
        if (list.Count == 0 && TextOf(best) is string remaining && remaining.Length > 0)
            list.Add(new(remaining[..Math.Min(remaining.Length, 16000)]));
        if (list.Count == 0)
            throw new InvalidDataException("No readable text was found on this page.");
        return new(url, Navigation.Clean(title), list);
    }
}
