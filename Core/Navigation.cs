using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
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
    static RuleIndex? supplement;
    static readonly HashSet<string> Domains = Load();

    // The pinned list is ASCII and lower case. Keep its verified bytes and
    // index them directly, without creating almost 200,000 managed strings.
    // Each slot holds a 24-bit offset and an 8-bit length. Zero means empty.
    sealed class RuleIndex
    {
        const int Mask = (1 << 19) - 1;
        readonly uint[] slots = new uint[Mask + 1];
        readonly byte[] data;
        public int Count { get; }
        static int Bucket(ReadOnlySpan<byte> key)
        {
            HashCode hash = new();
            hash.AddBytes(key);
            return hash.ToHashCode() & Mask;
        }
        public RuleIndex(byte[] bytes)
        {
            if (bytes.Length > 0xFFFFFF) throw new InvalidDataException("Domain list is too large.");
            data = bytes;
            ReadOnlySpan<byte> source = bytes;
            foreach (var range in source.Split((byte)'\n'))
            {
                var key = source[range].TrimEnd((byte)'\r');
                if (key.Length is < 3 or > 253 || key[0] == '#' || !key.Contains((byte)'.')) continue;
                if (Count >= slots.Length / 2) throw new InvalidDataException("Too many domains.");
                int i = Bucket(key);
                while (slots[i] != 0) i = (i + 1) & Mask;
                slots[i] = ((uint)key.Length << 24) | (uint)range.Start.Value;
                Count++;
            }
        }
        public bool Contains(ReadOnlySpan<char> host)
        {
            if (host.Length is < 3 or > 253) return false;
            Span<byte> key = stackalloc byte[host.Length];
            for (int j = 0; j < host.Length; j++)
            {
                char c = host[j];
                if (c > 127) return false;
                key[j] = (byte)(c is >= 'A' and <= 'Z' ? c + 32 : c);
            }
            for (int i = Bucket(key); slots[i] != 0; i = (i + 1) & Mask)
            {
                uint entry = slots[i];
                if (entry >> 24 == key.Length && data.AsSpan((int)(entry & 0xFFFFFF), key.Length).SequenceEqual(key))
                    return true;
            }
            return false;
        }
    }
    // SFD1 (Packaging/PackFilter.ps1) stores four Brotli streams. Read each
    // in small blocks directly into the original list's single backing array.
    sealed class FilterColumn : IDisposable
    {
        readonly byte[] buffer = new byte[16 * 1024];
        ReadOnlyMemory<byte> source;
        BrotliDecoder decoder;
        int cursor, end;
        bool done;
        public FilterColumn(ref ReadOnlyMemory<byte> input)
        {
            if (!BinaryPrimitives.TryReadInt32LittleEndian(input.Span, out int length) ||
                length <= 0 || length > input.Length - 4) throw new InvalidDataException();
            source = input.Slice(4, length);
            input = input[(4 + length)..];
        }
        bool Fill()
        {
            if (done) return false;
            var status = decoder.Decompress(source.Span, buffer, out int consumed, out end);
            source = source[consumed..];
            cursor = 0;
            done = status == OperationStatus.Done;
            if (done ? !source.IsEmpty : status != OperationStatus.DestinationTooSmall || end == 0)
                throw new InvalidDataException();
            return end != 0;
        }
        public int Read() => cursor < end || Fill() ? buffer[cursor++] : -1;
        public int CopyField(Span<byte> destination)
        {
            int length = 0;
            for (int b = Read(); b != '\n'; b = Read())
            {
                if (b < 0 || length >= destination.Length || length >= 253) throw new InvalidDataException();
                destination[length++] = (byte)b;
            }
            return length;
        }
        public void Dispose() => decoder.Dispose();
    }

    static bool UnpackFilter(ReadOnlyMemory<byte> input, Span<byte> bytes)
    {
        if (!input.Span.StartsWith("SFD1"u8))
        {
            // Releases before SFD1 used a single raw Brotli stream.
            using var legacy = new BrotliDecoder();
            return legacy.Decompress(input.Span, bytes, out int read, out int written) == OperationStatus.Done &&
                read == input.Length && written == bytes.Length;
        }
        const int header = 137, rows = 195_924;
        if (input.Length < 4 + header || bytes.Length < header) return false;
        input.Span.Slice(4, header).CopyTo(bytes);
        input = input[(4 + header)..];
        using var prefixes = new FilterColumn(ref input);
        using var stems = new FilterColumn(ref input);
        using var ends = new FilterColumn(ref input);
        using var starts = new FilterColumn(ref input);
        if (!input.IsEmpty) return false;

        int pos = header, previous = 0, previousLength = 0;
        for (int i = 0; i < rows; i++)
        {
            int shared = prefixes.Read();
            if ((uint)shared > (uint)previousLength) return false;
            int sub = starts.CopyField(bytes[pos..]);
            pos += sub;
            if (sub != 0)
            {
                if (pos == bytes.Length) return false;
                bytes[pos++] = (byte)'.';
            }
            if (bytes.Length - pos < shared) return false;
            bytes.Slice(previous, shared).CopyTo(bytes[pos..]);
            previous = pos;
            pos += shared;
            pos += stems.CopyField(bytes[pos..]);
            previousLength = pos - previous;
            if (pos == bytes.Length) return false;
            bytes[pos++] = (byte)'.';
            pos += ends.CopyField(bytes[pos..]);
            if (pos == bytes.Length) return false;
            bytes[pos++] = (byte)'\n';
        }
        return pos == bytes.Length && prefixes.Read() < 0 && stems.Read() < 0 && ends.Read() < 0 && starts.Read() < 0;
    }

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
                    if (!UnpackFilter(source, bytes)) return entries;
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
                    supplement = new RuleIndex(bytes);
                    entries.RemoveWhere(host => supplement.Contains(host));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { /* Keep the embedded base set. */ }
        return entries;
    }
    public static int Size => Domains.Count + (supplement?.Count ?? 0);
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
            if (lookup.Contains(suffix) || supplement?.Contains(suffix) == true)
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
