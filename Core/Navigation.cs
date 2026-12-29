using System.Net;
using System.Text.RegularExpressions;

namespace Sift;

public static partial class Navigation
{
    // Address.swift and Engine.swift, adapted to a web-only address field.
    public static readonly Dictionary<string, string> Engines = new()
    {
        ["Google"] = "https://www.google.com/search?q=",
        ["DuckDuckGo"] = "https://duckduckgo.com/?q=",
        ["Bing"] = "https://www.bing.com/search?q=",
        ["Brave"] = "https://search.brave.com/search?q=",
        ["Ecosia"] = "https://www.ecosia.org/search?q=",
        ["Startpage"] = "https://www.startpage.com/sp/search?query="
    };
    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9+.-]*:", RegexOptions.CultureInvariant)]
    private static partial Regex Scheme();
    [GeneratedRegex(@"^(\[[\da-fA-F:.]+\]|[\w.-]+):\d+([/?#]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex HostWithPort();

    public static bool Web(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 32768 || value.Any(char.IsControl)
            || value.Contains('\\') || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length != 0 || uri.Host.Length == 0)
            return false;
        try
        {
            return !string.IsNullOrEmpty(uri.IdnHost) && !uri.Host.Any(IsBidiControl);
        }
        catch (UriFormatException) { return false; }
    }
    public static bool IsBidiControl(char c) => c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069' or '\u200e' or '\u200f' or '\u061c';
    public static string Clean(string? text, int max = 160) =>
        string.IsNullOrEmpty(text) ? "" : new string(text.Where(c => !IsBidiControl(c) && !char.IsControl(c)).Take(max).ToArray()).Trim();
    public static string Host(string? uri) => Web(uri) ? new Uri(uri!).IdnHost.TrimEnd('.').ToLowerInvariant() : "";
    public static string Authority(string? url)
    {
        if (!Web(url))
            return "";
        var uri = new Uri(url!);
        var host = uri.HostNameType == UriHostNameType.IPv6 ? uri.Host : uri.IdnHost;
        return host + (uri.IsDefaultPort ? "" : ":" + uri.Port);
    }
    public static string? Resolve(string typed, string engine = "Google")
    {
        var text = typed.Trim();
        if (text.Length is 0 or > 32768 || text.Any(c => IsBidiControl(c) || char.IsControl(c)) || LocalFiles.LooksLikePath(text))
            return null;
        if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return Web(text) ? new Uri(text).AbsoluteUri : null;
        if (text.StartsWith("//"))
            return Web("https:" + text) ? new Uri("https:" + text).AbsoluteUri : null;
        bool port = HostWithPort().IsMatch(text);
        if (!port && (Scheme().IsMatch(text) && !text.Split(':', 2)[1].StartsWith(' ') ||
                     text.StartsWith('\\') || text.StartsWith('/') || text.Contains("://") && !text.Contains(' ')))
            return null;
        var head = text.Split(['/', '?', '#'], 2)[0];
        if (!head.Any(char.IsWhiteSpace) && !head.Contains('@') && (head.Contains('.') || port || head.StartsWith('[') || head.Equals("localhost", StringComparison.OrdinalIgnoreCase)))
        {
            if (!Web("https://" + text))
                return null;
            var candidate = new Uri("https://" + text);
            return candidate.IsLoopback ? new Uri("http://" + text).AbsoluteUri : candidate.AbsoluteUri;
        }
        if (text.Contains('@') && text.Contains(':') && !text.Contains(' '))
            return null;
        return Engines.GetValueOrDefault(engine, Engines["Google"]) + Uri.EscapeDataString(text);
    }
}

public static class Shield
{
    // The built-in network rules in Office Commun's Shield.swift.
    static readonly HashSet<string> Domains = Load();
    static HashSet<string> Load()
    {
        using var stream = typeof(Shield).Assembly.GetManifestResourceStream("Sift.Core.Blocklist.txt")!;
        using var reader = new StreamReader(stream);
        var entries = reader.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            string data = Path.Combine(AppContext.BaseDirectory, "Filters", "multi-onlydomains.txt");
            // The repository retains the original list. Release builds store
            // the same bytes with Brotli compression. Cap the decoded size
            // before allocating and verify the original SHA-256 in both cases.
            const int expected = 3_900_401;
            var packed = data + ".br";
            if (File.Exists(packed) || File.Exists(data))
            {
                byte[] bytes = new byte[expected];
                if (File.Exists(packed))
                {
                    using var file = File.OpenRead(packed);
                    if (file.Length is < 1 or > expected) return entries;
                    var source = new byte[(int)file.Length];
                    file.ReadExactly(source);
                    if (!System.IO.Compression.BrotliDecoder.TryDecompress(source, bytes, out int wrote) ||
                        wrote != expected) return entries;
                }
                else
                {
                    using var file = File.OpenRead(data);
                    if (file.Length != expected) return entries;
                    file.ReadExactly(bytes);
                }
                if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) ==
                    "B208BCF7739705CBEA9FFE0C90907588025B79FD84D62CA34CFB6011D924D930")
                {
                    // Reserve room for the verified list once instead of
                    // repeatedly expanding and rehashing it during startup.
                    entries.EnsureCapacity(210_000);
                    using var list = new StringReader(System.Text.Encoding.UTF8.GetString(bytes));
                    while (list.ReadLine() is { } domain)
                        if (domain.Length is > 2 and < 254 && domain[0] != '#' && domain.Contains('.'))
                            entries.Add(domain.Trim());
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Keep the embedded base set. */ }
        return entries;
    }
    public static int Size => Domains.Count;
    public static bool YouTubeHost(string host)
    {
        string h = host.TrimEnd('.');
        return h.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) || h.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)
            || h.Equals("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase) || h.EndsWith(".youtube-nocookie.com", StringComparison.OrdinalIgnoreCase);
    }
    public static bool ShouldBlock(Uri target, string top, bool youtube)
    {
        if (target.Scheme is not ("https" or "http") || top.Length == 0)
            return false;
        string host = target.IdnHost.TrimEnd('.');
        if (Blocks(host, top))
            return true;
        if (!youtube || !YouTubeHost(top) || !YouTubeHost(host))
            return false;
        var path = target.AbsolutePath;
        return path.StartsWith("/pagead/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/stats/ads/", StringComparison.OrdinalIgnoreCase) ||
            path is "/api/stats/ads" or "/get_midroll_info" or "/get_video_ads" or "/youtubei/v1/player/ad_break" or "/youtubei/v1/player/advertiser_info";
    }
    public static bool Blocks(string host, string top)
    {
        var suffix = host.AsSpan().TrimEnd('.');
        if (top.Length == 0 || suffix.IsEmpty)
            return false;
        // Requests run on the UI thread. Look up slices of the original
        // host without allocating substrings for each DNS label.
        var lookup = Domains.GetAlternateLookup<ReadOnlySpan<char>>();
        while (!suffix.IsEmpty)
        {
            if (lookup.Contains(suffix))
            {
                int start = top.Length - suffix.Length;
                bool sameSite = start >= 0 && (start == 0 || top[start - 1] == '.') &&
                    top.AsSpan(start).Equals(suffix, StringComparison.OrdinalIgnoreCase);
                return !sameSite;
            }
            int dot = suffix.IndexOf('.');
            if (dot < 0)
                break;
            suffix = suffix[(dot + 1)..];
        }
        return false;
    }
}
