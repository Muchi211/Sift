using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Sift;

public sealed record DocumentSection(string Title, int Offset);

// Only selected XML parts are read, directly from a local ZIP. No extraction,
// linked resources, office applications, scripts, macros or document URLs.
public sealed record DocumentPreview(string Text, IReadOnlyList<DocumentSection> Sections)
{
    const int MiB = 1024 * 1024, MaxEntries = 4096, MaxSections = 1024;
    const string TooLarge = "This document is too large or complex for a text preview.";
    const string Broken = "The document is damaged, incomplete or uses an unsupported format.";
    const string Encrypted = "Sift cannot preview encrypted or password-protected documents.";
    sealed class Rejected(string reason = Broken) : Exception(reason);

    public static DocumentPreview Read(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            bool book = Path.GetExtension(path).Equals(".epub", StringComparison.OrdinalIgnoreCase);
            if (!book && !Path.GetExtension(path).Equals(".docx", StringComparison.OrdinalIgnoreCase))
                throw new Rejected("Choose a DOCX or EPUB file.");
            if (OperatingSystem.IsWindows() && !LocalFiles.Available(path))
                throw new Rejected("Choose a readable document on a local drive.");
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            CheckDirectory(file);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            return new Parser(token).Parse(zip, book);
        }
        catch (Rejected error) { throw new InvalidDataException(error.Message); }
        catch (Exception error) when (error is XmlException or IOException or InvalidDataException or
            ArgumentException or NotSupportedException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            throw new InvalidDataException(Broken);
        }
    }

    // ZipArchive.Entries allocates the directory at once. Bound that allocation
    // first and exclude split archives and ZIP64 (neither needed at these sizes).
    static void CheckDirectory(Stream file)
    {
        if (file.Length > 128 * MiB) throw new Rejected("DOCX and EPUB previews support files up to 128 MB.");
        byte[] tail = new byte[Math.Min(file.Length, 22 + ushort.MaxValue)];
        file.Seek(-tail.Length, SeekOrigin.End);
        file.ReadExactly(tail);
        file.Position = 0;
        if (file.Length == tail.Length && tail.AsSpan().StartsWith(new byte[] { 0xd0, 0xcf, 0x11, 0xe0 }))
            throw new Rejected(Encrypted);
        int end = tail.AsSpan().LastIndexOf("PK\u0005\u0006"u8);
        if (end < 0 || tail.Length - end < 22) throw new Rejected();
        var record = tail.AsSpan(end);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(record[10..]);
        long size = BinaryPrimitives.ReadUInt32LittleEndian(record[12..]);
        long offset = BinaryPrimitives.ReadUInt32LittleEndian(record[16..]);
        if (count > MaxEntries || size > 2 * MiB) throw new Rejected(TooLarge);
        if (BinaryPrimitives.ReadUInt32LittleEndian(record[4..]) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(record[8..]) != count ||
            offset + size != file.Length - record.Length ||
            22 + BinaryPrimitives.ReadUInt16LittleEndian(record[20..]) != record.Length) throw new Rejected();
    }

    // Match the archive CRC against the actual bytes of every part we consume.
    static readonly uint[] Crc = Enumerable.Range(0, 256).Select(index =>
    {
        uint n = (uint)index;
        for (int bit = 0; bit < 8; bit++) n = (n >> 1) ^ ((n & 1) == 0 ? 0 : 0xedb88320u);
        return n;
    }).ToArray();

    static void CheckSegment(string name)
    {
        if (name.Length is 0 or > 512 || name is "." or ".." ||
            name.Any(c => c is '/' or '\\' or ':' or '?' or '#' or '\uFFFD' || char.IsControl(c) || Navigation.IsBidiControl(c)))
            throw new Rejected("The document contains an unsafe internal file name.");
    }

    // Resolve publication-relative references as ZIP names only. A package in
    // Books/ may refer to ../Text/, but references cannot leave the archive.
    static string Resolve(string package, string href)
    {
        if (href.Length is 0 or > 1024) throw new Rejected();
        var parts = package[..(package.LastIndexOf('/') + 1)].Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var raw in href.Split('/'))
        {
            if (raw == ".") continue;
            if (raw == ".." && parts.Count > 0) { parts.RemoveAt(parts.Count - 1); continue; }
            var part = Uri.UnescapeDataString(raw);
            CheckSegment(part);
            parts.Add(part);
        }
        return string.Join('/', parts);
    }

    sealed class Parser(CancellationToken token)
    {
        readonly Dictionary<string, ZipArchiveEntry> files = new(StringComparer.Ordinal);
        readonly StringBuilder text = new(), line = new();
        readonly List<DocumentSection> sections = [];
        long bytes;
        int nodes, paragraphs;
        bool chapterStart;

        internal DocumentPreview Parse(ZipArchive zip, bool book)
        {
            if (zip.Entries.Count > MaxEntries) throw new Rejected(TooLarge);
            foreach (var part in zip.Entries)
            {
                token.ThrowIfCancellationRequested();
                string name = part.FullName;
                if (part.IsEncrypted || name.Equals("META-INF/encryption.xml", StringComparison.OrdinalIgnoreCase))
                    throw new Rejected(Encrypted);
                if (name.Length is 0 or > 1024 || !files.TryAdd(name, part) ||
                    ((part.ExternalAttributes >> 16) & 0xf000) == 0xa000) throw new Rejected();
                if (name.EndsWith('/')) name = name[..^1];
                foreach (var segment in name.Split('/')) CheckSegment(Uri.UnescapeDataString(segment));
            }
            if (book) ReadBook();
            else ReadWord();
            token.ThrowIfCancellationRequested();
            if (text.Length == 0) throw new Rejected("No readable text was found. The document may contain only images or scanned pages.");
            return new(text.ToString(), sections.AsReadOnly());
        }

        byte[] Part(string name, int limit = 16 * MiB)
        {
            token.ThrowIfCancellationRequested();
            if (!files.TryGetValue(name, out var entry) || entry.Length <= 0) throw new Rejected();
            if (entry.Length > limit || (bytes += entry.Length) > 32 * MiB) throw new Rejected(TooLarge);
            using var input = entry.Open();
            var data = new byte[entry.Length];
            uint crc = uint.MaxValue;
            for (int at = 0; at < data.Length;)
            {
                token.ThrowIfCancellationRequested();
                int n = input.Read(data, at, Math.Min(32768, data.Length - at));
                if (n == 0) throw new Rejected();
                foreach (var b in data.AsSpan(at, n)) crc = Crc[(byte)(crc ^ b)] ^ (crc >> 8);
                at += n;
            }
            if (input.ReadByte() != -1 || ~crc != entry.Crc32) throw new Rejected();
            return data;
        }

        IEnumerable<XmlReader> Nodes(string name, string root, int limit = 16 * MiB)
        {
            var data = Part(name, limit);
            if (root == "html")
            {
                // Permit the inert HTML5 declaration, never an external identifier
                // or internal subset. XmlReader still prohibits all DTD processing.
                const string marker = "<!DOCTYPE html>";
                int start = Array.IndexOf(data, (byte)'<');
                if (start >= 0 && data.AsSpan(start).StartsWith("<?xml"u8))
                {
                    int end = data.AsSpan(start).IndexOf("?>"u8);
                    if (end > 0) start = Array.IndexOf(data, (byte)'<', start + end + 2);
                }
                if (start >= 0 && data.AsSpan(start).StartsWith("<!DOCTYPE html>"u8))
                    data.AsSpan(start, marker.Length).Fill((byte)' ');
            }
            using var reader = XmlReader.Create(new MemoryStream(data, false), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true,
                IgnoreProcessingInstructions = true, MaxCharactersInDocument = limit,
                MaxCharactersFromEntities = 1024, CloseInput = true
            });
            while (reader.Read())
            {
                token.ThrowIfCancellationRequested();
                if (++nodes > 1_000_000 || reader.Depth > 96 || reader.AttributeCount > 128) throw new Rejected(TooLarge);
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == 0 && reader.LocalName != root)
                    throw new Rejected();
                yield return reader;
            }
        }

        void Append(string value, bool collapse = false)
        {
            if (text.Length + line.Length + value.Length > 4 * MiB) throw new Rejected(TooLarge);
            if (!collapse) { line.Append(value); return; }
            for (int i = 0; i < value.Length; i++)
            {
                if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
                char c = value[i];
                if (!char.IsWhiteSpace(c)) line.Append(c);
                else if (line.Length > 0 && !char.IsWhiteSpace(line[^1])) line.Append(' ');
            }
        }
        void Flush(bool heading = false)
        {
            if (line.Length == 0) return;
            var paragraph = line.ToString().Trim();
            line.Clear();
            if (paragraph.Length == 0) return;
            if (++paragraphs > 100_000 || text.Length + paragraph.Length + (text.Length > 0 ? 1 : 0) > 4 * MiB)
                throw new Rejected(TooLarge);
            if (text.Length > 0) text.Append('\n');
            if ((heading || chapterStart) && sections.Count < MaxSections)
            {
                int n = Math.Min(paragraph.Length, 160);
                int firstLine = paragraph.AsSpan(0, n).IndexOfAny('\n', '\r', '\t');
                if (firstLine > 0) n = firstLine;
                if (char.IsHighSurrogate(paragraph[n - 1])) n--;
                sections.Add(new(paragraph[..n].TrimEnd(), text.Length));
            }
            chapterStart = false;
            text.Append(paragraph);
        }
        void EndCell()
        {
            while (line.Length > 0 && line[^1] == ' ') line.Length--;
            Append("\t");
        }

        static bool Word(XmlReader node) => node.NamespaceURI is
            "http://schemas.openxmlformats.org/wordprocessingml/2006/main" or
            "http://purl.oclc.org/ooxml/wordprocessingml/main";
        static string Value(XmlReader node) => node.GetAttribute("val", node.NamespaceURI) ?? "";
        static bool Heading(string style) => style.Equals("Title", StringComparison.OrdinalIgnoreCase) ||
            style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(style.AsSpan(7), out var level) && level is >= 1 and <= 9;
        static bool Outline(XmlReader node) => int.TryParse(Value(node), out var n) && n is >= 0 and <= 8;

        HashSet<string> HeadingStyles()
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (!files.ContainsKey("word/styles.xml")) return ids;
            string? id = null;
            foreach (var r in Nodes("word/styles.xml", "styles", 4 * MiB))
            {
                if (!Word(r)) continue;
                if (r.LocalName == "style")
                    id = r.NodeType == XmlNodeType.Element && !r.IsEmptyElement ? r.GetAttribute("styleId", r.NamespaceURI) : null;
                if (id != null && r.NodeType == XmlNodeType.Element &&
                    (r.LocalName == "name" && Heading(Value(r)) || r.LocalName == "outlineLvl" && Outline(r)))
                    ids.Add(id);
            }
            return ids;
        }

        void ReadWord()
        {
            var headings = HeadingStyles();
            int body = -1, hidden = -1, paragraph = -1, run = -1, runText = -1, row = -1;
            bool heading = false;
            foreach (var r in Nodes("word/document.xml", "document"))
            {
                int depth = r.Depth;
                string tag = r.LocalName;
                if (hidden >= 0)
                {
                    if (depth == hidden && r.NodeType == XmlNodeType.EndElement) hidden = -1;
                    continue;
                }
                if (runText >= 0 && depth == runText + 1 &&
                    r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    Append(r.Value);
                    continue;
                }
                if (!Word(r)) continue;
                bool start = r.NodeType == XmlNodeType.Element;
                if (tag == "body" && depth == 1)
                {
                    body = start && !r.IsEmptyElement ? depth : -1;
                    continue;
                }
                if (body < 0) continue;
                if (start)
                {
                    if (tag is "del" or "moveFrom" or "drawing" or "pict" or "object" or "altChunk" or "txbxContent" or
                        "instrText" or "delInstrText" or "pPrChange" or "rPrChange")
                    {
                        if (!r.IsEmptyElement) hidden = depth;
                        continue;
                    }
                    switch (tag)
                    {
                        case "p" when !r.IsEmptyElement:
                            if (paragraph >= 0) throw new Rejected();
                            paragraph = depth;
                            heading = false;
                            break;
                        case "tr" when !r.IsEmptyElement && row < 0: row = depth; break;
                        case "pStyle": heading |= Heading(Value(r)) || headings.Contains(Value(r)); break;
                        case "outlineLvl": heading |= Outline(r); break;
                        case "r" when !r.IsEmptyElement: run = depth; break;
                        case "vanish" or "webHidden" when run >= 0 && Value(r) is not ("0" or "false" or "off"):
                            hidden = run;
                            run = -1;
                            break;
                        case "t" when !r.IsEmptyElement && paragraph >= 0: runText = depth; break;
                        case "tab" when run >= 0: Append("\t"); break;
                        case "br" or "cr" when paragraph >= 0: Append(row >= 0 ? " " : "\n"); break;
                        case "noBreakHyphen": Append("\u2011"); break;
                    }
                }
                else if (r.NodeType == XmlNodeType.EndElement)
                {
                    if (depth == runText) runText = -1;
                    if (depth == run) run = -1;
                    if (depth == paragraph)
                    {
                        if (row < 0) Flush(heading);
                        else Append(" ");
                        paragraph = -1;
                    }
                    if (tag == "tc" && row >= 0) EndCell();
                    if (depth == row) { Flush(); row = -1; }
                }
            }
        }

        void ReadBook()
        {
            if (files.ContainsKey("mimetype") && Encoding.ASCII.GetString(Part("mimetype", 128)).Trim() != "application/epub+zip")
                throw new Rejected();
            string? package = null;
            bool roots = false;
            foreach (var r in Nodes("META-INF/container.xml", "container", 256 * 1024))
            {
                if (r.Depth == 1) roots = r.NodeType == XmlNodeType.Element && r.LocalName == "rootfiles";
                if (roots && r.NodeType == XmlNodeType.Element && r.LocalName == "rootfile" && r.Depth == 2 &&
                    r.GetAttribute("media-type") is null or "application/oebps-package+xml")
                    package ??= Resolve("", r.GetAttribute("full-path") ?? "");
            }
            if (string.IsNullOrEmpty(package)) throw new Rejected();

            var manifest = new Dictionary<string, (string Path, string? Type)>(StringComparer.Ordinal);
            var spine = new List<string>();
            string? group = null;
            foreach (var r in Nodes(package, "package", 2 * MiB))
            {
                if (r.Depth == 1) group = r.NodeType == XmlNodeType.Element ? r.LocalName : null;
                if (r.Depth != 2 || r.NodeType != XmlNodeType.Element) continue;
                if (group == "manifest" && r.LocalName == "item")
                {
                    var id = r.GetAttribute("id");
                    var href = r.GetAttribute("href");
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(href) ||
                        !manifest.TryAdd(id, (href, r.GetAttribute("media-type")))) throw new Rejected();
                    if (manifest.Count > MaxEntries) throw new Rejected(TooLarge);
                }
                if (group == "spine" && r.LocalName == "itemref" && r.GetAttribute("linear") != "no")
                {
                    spine.Add(r.GetAttribute("idref") ?? throw new Rejected());
                    if (spine.Count > MaxSections) throw new Rejected(TooLarge);
                }
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in spine)
            {
                if (!manifest.TryGetValue(id, out var item)) throw new Rejected();
                if (item.Type is not (null or "application/xhtml+xml" or "text/html")) continue;
                string chapter = Resolve(package, item.Path);
                if (!seen.Add(chapter)) throw new Rejected();
                chapterStart = true;
                ReadChapter(chapter);
            }
        }

        void ReadChapter(string name)
        {
            int body = -1, hidden = -1, row = -1, heading = -1;
            bool bodyFound = false;
            foreach (var r in Nodes(name, "html"))
            {
                int depth = r.Depth;
                if (hidden >= 0)
                {
                    if (depth == hidden && r.NodeType == XmlNodeType.EndElement) hidden = -1;
                    continue;
                }
                if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)
                {
                    if (body >= 0) Append(r.Value, true);
                    continue;
                }
                string tag = r.LocalName.ToLowerInvariant();
                bool open = r.NodeType == XmlNodeType.Element;
                if (tag == "body" && depth == 1)
                {
                    if (open && bodyFound) throw new Rejected();
                    bodyFound = true;
                    body = open && !r.IsEmptyElement ? depth : -1;
                    continue;
                }
                if (body < 0) continue;
                if (open && (tag is "script" or "style" or "noscript" or "template" or "iframe" or "object" or
                    "embed" or "svg" or "math" or "canvas" or "audio" or "video" or "input" or "button" or "textarea" ||
                    r.GetAttribute("hidden") != null || r.GetAttribute("aria-hidden") == "true"))
                {
                    if (!r.IsEmptyElement) hidden = depth;
                    continue;
                }
                if (tag == "tr")
                {
                    Flush();
                    row = open && !r.IsEmptyElement ? depth : -1;
                }
                else if (row >= 0)
                {
                    if (tag is "td" or "th" && (!open || r.IsEmptyElement)) EndCell();
                    if (tag is "p" or "br") Append(" ", true);
                }
                else if (tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
                {
                    Flush(heading == depth);
                    heading = open && !r.IsEmptyElement ? depth : -1;
                }
                else if (tag is "p" or "div" or "br" or "hr" or "section" or "article" or "li" or
                    "blockquote" or "dt" or "dd" or "pre" or "figcaption" or "header" or "footer")
                {
                    Flush();
                    if (open && tag == "li") Append("• ");
                }
            }
            if (!bodyFound) throw new Rejected();
            Flush();
        }
    }
}
