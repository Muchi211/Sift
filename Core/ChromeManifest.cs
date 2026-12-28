using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Sift;

public sealed partial class ChromeAddon
{
    public string Name { get; private set; } = "";
    public string Version { get; private set; } = "";
    public string FixedId { get; private set; } = "";
    public string OptionsPage { get; private set; } = "";
    public string PopupPage { get; private set; } = "";
    public string[] Permissions { get; private set; } = [];
    public string[] OptionalPermissions { get; private set; } = [];
    public string[] HostPermissions { get; private set; } = [];
    public string[] OptionalHostPermissions { get; private set; } = [];
    public string[] ContentMatches { get; private set; } = [];

    static JsonDocument ReadJson(string path, int limit)
    {
        using var input = File.OpenRead(LocalPath(path));
        if (input.Length > limit)
            throw new InvalidDataException("The extension metadata is too large.");
        var bytes = new byte[input.Length];
        input.ReadExactly(bytes);
        int bom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
        return JsonDocument.Parse(bytes.AsMemory(bom), new JsonDocumentOptions
        {
            AllowDuplicateProperties = false,
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
    }

    static InvalidDataException Invalid(string field) => new($"Check the extension's {field} in manifest.json.");

    static string Text(JsonElement element, string field, int limit = 2048)
    {
        if (element.ValueKind != JsonValueKind.String || element.GetString() is not { Length: > 0 } value ||
            value.Length > limit || value.Any(UnsafeChar) || value.Trim() != value)
            throw Invalid(field);
        return value;
    }

    static string Required(JsonElement element, string field, int limit = 2048)
    {
        if (!element.TryGetProperty(field, out var value))
            throw Invalid(field);
        return Text(value, field, limit);
    }

    static string[] Strings(JsonElement element, string field)
    {
        if (!element.TryGetProperty(field, out var list))
            return [];
        if (list.ValueKind != JsonValueKind.Array)
            throw Invalid(field);
        return list.EnumerateArray().Select(value => Text(value, field)).Distinct(StringComparer.Ordinal).ToArray();
    }

    static string[] Sites(JsonElement element, string field)
    {
        var sites = Strings(element, field);
        foreach (string site in sites)
        {
            if (site == "<all_urls>")
                continue;
            int scheme = site.IndexOf("://", StringComparison.Ordinal);
            if (scheme <= 0 || site.IndexOf('/', scheme + 3) < 0 || site.Contains("__MSG_", StringComparison.OrdinalIgnoreCase))
                throw Invalid(field);
        }
        return sites;
    }

    static bool ValidVersion(string version)
    {
        string[] parts = version.Split('.');
        return parts.Length is >= 1 and <= 4 && parts.Any(p => p != "0") &&
            parts.All(p => p.Length is >= 1 and <= 5 && (p.Length == 1 || p[0] != '0') &&
                ushort.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _));
    }

    // WebView2 replaces a previously registered extension with the same ID.
    // Restrict keys to plain, canonical base64 so Chromium sees the same bytes.
    static string ExtensionId(string key)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(key); }
        catch (FormatException) { throw Invalid("key"); }
        if (bytes.Length == 0 || Convert.ToBase64String(bytes) != key)
            throw Invalid("key");
        byte[] digest = SHA256.HashData(bytes);
        Span<char> id = stackalloc char[32];
        for (int i = 0; i < 16; ++i)
        {
            id[i * 2] = (char)('a' + (digest[i] >> 4));
            id[i * 2 + 1] = (char)('a' + (digest[i] & 15));
        }
        return new string(id);
    }

    string DisplayName(JsonElement manifest, HashSet<string> files)
    {
        string name = Required(manifest, "name", 128);
        if (!name.StartsWith("__MSG_", StringComparison.OrdinalIgnoreCase) || !name.EndsWith("__", StringComparison.Ordinal))
            return name;

        string locale = Required(manifest, "default_locale", 32);
        if (!locale.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || name.Length <= 8)
            throw Invalid("default_locale");
        string relative = $"_locales/{locale}/messages.json";
        if (!files.Contains(relative))
            throw Invalid("default_locale");
        using var messages = ReadJson(Path.Combine(Folder, relative), 2 * 1024 * 1024);
        foreach (var entry in messages.RootElement.EnumerateObject())
            if (entry.Name.Equals(name[6..^2], StringComparison.OrdinalIgnoreCase))
                return Required(entry.Value, "message", 128);
        throw Invalid("localized name");
    }

    void ReadManifest(HashSet<string> files)
    {
        // These paths are also used by the browser UI. Never accept a remote URL,
        // a pre-escaped path, or a reference absent from the reviewed snapshot.
        string Resource(string path)
        {
            if (path.StartsWith('/'))
                path = path[1..];
            else if (path.StartsWith("./", StringComparison.Ordinal))
                path = path[2..];
            if (path.Contains('%') || path.Contains('#') || !files.Contains(path))
                throw new InvalidDataException("An extension resource is missing or has an unsafe path.");
            return string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
        }

        string Page(string path)
        {
            // Some options pages route to a tab using a query or hash.
            int start = path.AsSpan().IndexOfAny('?', '#');
            string suffix = start < 0 ? "" : path[start..];
            if (suffix.Any(c => !char.IsAsciiLetterOrDigit(c) && !"-_./?&=+#~".Contains(c)))
                throw new InvalidDataException("The extension page has an invalid address.");
            if (start >= 0)
                path = path[..start];
            if (Path.GetExtension(path).ToLowerInvariant() is not (".html" or ".htm" or ".xhtml"))
                throw new InvalidDataException("An extension page must be a local HTML file.");
            return Resource(path) + suffix;
        }

        void Icons(JsonElement parent, string field)
        {
            if (!parent.TryGetProperty(field, out var icons))
                return;
            if (icons.ValueKind == JsonValueKind.String)
                Resource(Text(icons, field));
            else
                foreach (var icon in icons.EnumerateObject())
                    Resource(Text(icon.Value, field));
        }

        try
        {
            using var document = ReadJson(Path.Combine(Folder, ManifestFile), MaxManifest);
            var root = document.RootElement;
            if (!root.TryGetProperty("manifest_version", out var mv) || !mv.TryGetInt32(out int number) ||
                number != 3 || root.TryGetProperty("app", out _) || root.TryGetProperty("theme", out _) ||
                root.TryGetProperty("plugins", out _))
                throw new InvalidDataException("Choose a built Chrome extension that uses Manifest V3.");

            Name = DisplayName(root, files);
            Version = Required(root, "version", 23);
            if (!ValidVersion(Version))
                throw Invalid("version");
            if (root.TryGetProperty("key", out var key))
                FixedId = ExtensionId(Text(key, "key", 16384));

            Permissions = Strings(root, "permissions");
            OptionalPermissions = Strings(root, "optional_permissions");
            HostPermissions = Sites(root, "host_permissions");
            OptionalHostPermissions = Sites(root, "optional_host_permissions");
            foreach (string permission in Permissions.Concat(OptionalPermissions))
            {
                if (permission.Equals("nativeMessaging", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Sift does not import extensions that request native messaging.");
                if (permission.Any(char.IsWhiteSpace) || permission.Contains("__MSG_", StringComparison.OrdinalIgnoreCase))
                    throw Invalid("permissions");
            }

            var matches = new HashSet<string>(StringComparer.Ordinal);
            if (root.TryGetProperty("content_scripts", out var scripts))
            {
                foreach (var script in scripts.EnumerateArray())
                {
                    var sites = Sites(script, "matches");
                    var js = Strings(script, "js");
                    var css = Strings(script, "css");
                    if (sites.Length == 0 || js.Length + css.Length == 0)
                        throw Invalid("content_scripts");
                    matches.UnionWith(sites);
                    foreach (var file in js.Concat(css))
                        Resource(file);
                }
            }
            ContentMatches = matches.ToArray();

            if (root.TryGetProperty("background", out var background))
                Resource(Required(background, "service_worker"));
            if (root.TryGetProperty("declarative_net_request", out var declarative) &&
                declarative.TryGetProperty("rule_resources", out var rules))
                foreach (var rule in rules.EnumerateArray())
                    Resource(Required(rule, "path"));
            if (root.TryGetProperty("options_page", out var options))
                OptionsPage = Page(Text(options, "options_page"));
            if (root.TryGetProperty("options_ui", out var ui))
                OptionsPage = Page(Required(ui, "page"));
            Icons(root, "icons");
            if (root.TryGetProperty("action", out var action))
            {
                Icons(action, "default_icon");
                if (action.TryGetProperty("default_popup", out var popup) && popup.GetString() != "")
                    PopupPage = Page(Text(popup, "default_popup"));
            }
            if (root.TryGetProperty("devtools_page", out var devtools))
                Page(Text(devtools, "devtools_page"));
            if (root.TryGetProperty("side_panel", out var panel))
                Page(Required(panel, "default_path"));
            if (root.TryGetProperty("chrome_url_overrides", out var overrides))
                foreach (var item in overrides.EnumerateObject())
                    Page(Text(item.Value, "chrome_url_overrides"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("Check manifest.json and the extension's language files.", ex);
        }
    }
}
