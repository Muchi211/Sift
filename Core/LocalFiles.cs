
using System.Text;
using HtmlAgilityPack;

namespace Sift;

public enum FileKind { Pdf, Image, Audio, Video, Text, Html, Document }

public static class LocalFiles
{
    static readonly Dictionary<string, (FileKind Kind, string Mime)> Formats = new(StringComparer.OrdinalIgnoreCase)
    {
        [".docx"] = (FileKind.Document, "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
        [".epub"] = (FileKind.Document, "application/epub+zip"),
        [".pdf"] = (FileKind.Pdf, "application/pdf"),
        [".jpg"] = (FileKind.Image, "image/jpeg"), [".jpeg"] = (FileKind.Image, "image/jpeg"),
        [".jpe"] = (FileKind.Image, "image/jpeg"), [".jfif"] = (FileKind.Image, "image/jpeg"),
        [".png"] = (FileKind.Image, "image/png"), [".gif"] = (FileKind.Image, "image/gif"),
        [".bmp"] = (FileKind.Image, "image/bmp"), [".webp"] = (FileKind.Image, "image/webp"),
        [".tif"] = (FileKind.Image, "image/tiff"), [".tiff"] = (FileKind.Image, "image/tiff"),
        [".ico"] = (FileKind.Image, "image/x-icon"), [".avif"] = (FileKind.Image, "image/avif"),
        [".heic"] = (FileKind.Image, "image/heic"), [".heif"] = (FileKind.Image, "image/heif"),
        [".mp3"] = (FileKind.Audio, "audio/mpeg"), [".wav"] = (FileKind.Audio, "audio/wav"),
        [".m4a"] = (FileKind.Audio, "audio/mp4"), [".aac"] = (FileKind.Audio, "audio/aac"),
        [".flac"] = (FileKind.Audio, "audio/flac"), [".wma"] = (FileKind.Audio, "audio/x-ms-wma"),
        [".ogg"] = (FileKind.Audio, "audio/ogg"), [".opus"] = (FileKind.Audio, "audio/ogg"),
        [".oga"] = (FileKind.Audio, "audio/ogg"), [".ogv"] = (FileKind.Video, "video/ogg"),
        [".mp4"] = (FileKind.Video, "video/mp4"), [".m4v"] = (FileKind.Video, "video/mp4"),
        [".webm"] = (FileKind.Video, "video/webm"), [".mov"] = (FileKind.Video, "video/quicktime"),
        [".avi"] = (FileKind.Video, "video/x-msvideo"), [".mkv"] = (FileKind.Video, "video/x-matroska"),
        [".wmv"] = (FileKind.Video, "video/x-ms-wmv"), [".mpg"] = (FileKind.Video, "video/mpeg"),
        [".mpeg"] = (FileKind.Video, "video/mpeg"),
        [".html"] = (FileKind.Html, "text/html"), [".htm"] = (FileKind.Html, "text/html"),
        [".txt"] = (FileKind.Text, "text/plain"), [".log"] = (FileKind.Text, "text/plain"),
        [".md"] = (FileKind.Text, "text/plain"), [".csv"] = (FileKind.Text, "text/plain"),
        [".markdown"] = (FileKind.Text, "text/plain"), [".tsv"] = (FileKind.Text, "text/plain"),
        [".jsonl"] = (FileKind.Text, "text/plain"), [".ndjson"] = (FileKind.Text, "text/plain"),
        [".yaml"] = (FileKind.Text, "text/plain"), [".yml"] = (FileKind.Text, "text/plain"),
        [".toml"] = (FileKind.Text, "text/plain"),
        [".json"] = (FileKind.Text, "text/plain"), [".xml"] = (FileKind.Text, "text/plain"),
        [".srt"] = (FileKind.Text, "text/plain"), [".vtt"] = (FileKind.Text, "text/plain")
    };
    public static IEnumerable<string> Extensions => Formats.Keys;
    public static FileKind? Kind(string path) => Formats.TryGetValue(Path.GetExtension(path), out var f) ? f.Kind : null;
    public static string Mime(string path) => Formats[Path.GetExtension(path)].Mime;
    public static bool LooksLikePath(string value)
    {
        var s = value.Trim().TrimStart('"', '\'');
        return s.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || s.StartsWith('\\') ||
            s.Length >= 3 && char.IsAsciiLetter(s[0]) && s[1] == ':' && (s[2] == '\\' || s[2] == '/');
    }
    // Only a picker, shell drop or completed browser download can create a local tab.
    // No UNC shares, device namespaces, alternate streams, or executable file handlers.
    public static bool IsDrivePath(string path) => path.Length is >= 4 and <= 32760 && char.IsAsciiLetter(path[0])
        && path[1] == ':' && path[2] == '\\' && !path.AsSpan(2).ContainsAny(':', '/', '"')
        && !path.Any(c => char.IsControl(c) || Navigation.IsBidiControl(c))
        && path.Split('\\').Skip(1).All(s => s.Length > 0 && !s.EndsWith('.') && !s.EndsWith(' '));
    public static bool CanView(string path) => IsDrivePath(path) && Kind(path) != null;
    public static bool Available(string path)
    {
        if (!IsDrivePath(path))
            return false;
        try
        {
            var disk = new DriveInfo(path[..3]);
            if (disk.DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram))
                return false;
            for (var parent = Directory.GetParent(path); parent != null; parent = parent.Parent)
                if ((parent.Attributes & FileAttributes.ReparsePoint) != 0)
                    return false;
            return (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline)) == 0;
        }
        catch { return false; }
    }

    public static string Size(long bytes) => bytes switch
    {
        < 0 => "Unknown size",
        < 1024 => $"{bytes:N0} B",
        < 1048576 => $"{bytes / 1024d:0.#} KB",
        < 1073741824 => $"{bytes / 1048576d:0.#} MB",
        _ => $"{bytes / 1073741824d:0.##} GB"
    };
    public static string ReadText(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length > 8 * 1024 * 1024)
            throw new InvalidDataException("Text and HTML files can be up to 8 MB.");
        using var reader = new StreamReader(file, new UTF8Encoding(false, false), true);
        var text = reader.ReadToEnd();
        if (text.Contains('\0'))
            throw new InvalidDataException("This file does not look like plain text. Try saving it as UTF-8.");
        return text;
    }

    // Rebuild markup from a short list of presentation elements. The web control
    // also blocks every network request, runs without script and gets no file URL.
    static readonly HashSet<string> Presentation = new(("article section aside header footer main nav div p h1 h2 h3 h4 h5 h6 " +
        "br hr span strong b em i small mark sub sup blockquote pre code ul ol li dl dt dd figure figcaption " +
        "table caption thead tbody tfoot tr th td colgroup col u s ins del abbr address bdi bdo center details summary img").Split(' '));
    static readonly HashSet<string> Omit = new(["script","style","noscript","template","iframe","frame","object","embed",
        "svg","math","canvas","video","audio","link","base","meta","title","textarea","input","select","button"]);
    public sealed record Preview(string? Markup, string Text, int HeadingLength = 0);
    public static Preview Html(string source)
    {
        const string prefix = """
            <!doctype html><html><head><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:; base-uri 'none'; form-action 'none'; frame-src 'none'; connect-src 'none'; object-src 'none'; script-src 'none'">
            <meta name="referrer" content="no-referrer">
            <style>
            :root{color-scheme:light dark;--rule:color-mix(in srgb,CanvasText 13%,Canvas)}
            body{margin:2.6em auto;padding:0 clamp(16px,5vw,60px);max-width:52em;font:17px/1.65 system-ui;overflow-wrap:anywhere;color:CanvasText;background:Canvas}
            h1,h2,h3{line-height:1.23;letter-spacing:-.02em}h1{font-size:2em}h2{margin-top:1.6em}
            pre{white-space:pre-wrap;padding:1em;border:1px solid var(--rule);border-radius:10px}
            code,pre{font-family:"Cascadia Mono",Consolas,monospace;font-size:.94em}
            img,table{max-width:100%}table{border-collapse:collapse}td,th{padding:.45em .7em;border:1px solid var(--rule)}
            blockquote{margin-inline:0;padding-inline-start:1em;border-inline-start:3px solid var(--rule)}
            </style>
            """;
        var doc = new HtmlDocument { OptionMaxNestedChildNodes = 160 };
        doc.LoadHtml(source);
        var html = new StringBuilder(prefix);
        var plain = new StringBuilder();
        int headingLength = 0;
        // Retain embedded style sheets without permitting markup to leave the style tag.
        foreach (var node in doc.DocumentNode.Descendants("style"))
        {
            var css = node.InnerText;
            if (!css.Contains('<') && css.Length < 250000)
                html.Append("<style>").Append(css).Append("</style>");
        }
        html.Append("</head><body>");
        void Visit(HtmlNode node, int depth)
        {
            if (depth > 150 || node.NodeType == HtmlNodeType.Comment)
                return;
            if (node.NodeType == HtmlNodeType.Text)
            {
                string value = System.Net.WebUtility.HtmlDecode(node.InnerText);
                plain.Append(value);
                html.Append(System.Net.WebUtility.HtmlEncode(value));
                return;
            }
            var tag = node.Name;
            if (Omit.Contains(tag))
                return;
            if (tag == "a")
                tag = "span";
            if (tag is "html" or "body")
                tag = "div";
            bool allowed = Presentation.Contains(tag);
            if (allowed)
            {
                html.Append('<').Append(tag);
                foreach (var attr in node.Attributes)
                {
                    var name = attr.Name;
                    string value = attr.DeEntitizeValue ?? "";
                    if (name is "dir" or "lang" or "id" or "class" or "style" or "alt" or "colspan" or "rowspan" or "open" ||
                        tag == "img" && name == "src" && new[] { "png", "jpeg", "gif", "webp" }.Any(ext =>
                            value.StartsWith("data:image/" + ext + ";base64,", StringComparison.OrdinalIgnoreCase)))
                        html.Append(' ').Append(name).Append("=\"").Append(System.Net.WebUtility.HtmlEncode(value)).Append('"');
                }
                html.Append('>');
            }
            bool heading = tag == "h1" && plain.Length < 512 && string.IsNullOrWhiteSpace(plain.ToString());
            if (tag == "li") plain.Append("• ");
            foreach (var child in node.ChildNodes)
                Visit(child, depth + 1);
            if (heading && plain.Length <= 1024) headingLength = plain.ToString().Trim().Length;
            if (tag is "td" or "th") plain.Append('\t');
            if (allowed && tag is not ("img" or "hr" or "br" or "col"))
                html.Append("</").Append(tag).Append('>');
            if (tag is "br" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "div" or "li" or "p" or "tr" or "pre")
                plain.AppendLine();
        }
        Visit(doc.DocumentNode, 0);
        html.Append("</body></html>");
        return new(html.Length < 990000 ? html.ToString() : null, plain.ToString().Trim(), headingLength);
    }
}
