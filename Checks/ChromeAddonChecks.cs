using System.IO.Compression;
using Sift;

internal static class ChromeAddonChecks
{
    const string Basic = """{"manifest_version":3,"name":"Test","version":"1.0"}""";
    const string Review = """
        {
            "manifest_version": 3, "name": "__MSG_label__", "default_locale": "en", "version": "1.2.3.4",
            "key": "YWJj",
            "permissions": ["storage", "tabs"], "optional_permissions": ["bookmarks"],
            "host_permissions": ["https://example.org/*"], "optional_host_permissions": ["<all_urls>"],
            "content_scripts": [
                {"matches": ["https://*.example.org/*"], "js": ["app.js"]},
                {"matches": ["https://*.example.org/*", "https://example.net/*"], "css": ["app.css"]}
            ],
            "background": {"service_worker": "./app.js"},
            "action": {"default_popup": "popup.html"},
            "options_ui": {"page": "/pages/my options.html"}
        }
        """;

    static bool Rejected(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException) { return true; }
        return false;
    }

    static void Zip(string file, params (string Path, string Text, int? Attributes)[] items)
    {
        using var zip = new ZipArchive(File.Create(file), ZipArchiveMode.Create);
        foreach (var (name, text, flags) in items)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
            if (flags.HasValue)
                entry.ExternalAttributes = flags.Value;
            using var writer = new StreamWriter(entry.Open());
            writer.Write(text);
        }
    }

    public static void Run(Action<string, bool> check)
    {
        var root = Directory.CreateTempSubdirectory("Sift-Chrome-Tests-");
        var source = Directory.CreateDirectory(Path.Combine(root.FullName, "unpacked")).FullName;
        string profile = Path.Combine(root.FullName, "profile");
        string zip = Path.Combine(root.FullName, "package.zip");
        string imports = Path.Combine(profile, "ChromeImports");

        void Write(string name, string text)
        {
            string path = Path.Combine(source, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        bool Refuses(string path) => Rejected(() => ChromeAddon.Prepare(path, profile).Dispose()) &&
            !Directory.EnumerateFileSystemEntries(imports).Any();

        try
        {
            Write("manifest.json", Review);
            Write("_locales/en/messages.json", """{"label":{"message":"My local extension"}}""");
            Write("pages/my options.html", "<p>Options</p>");
            Write("popup.html", "<p>Popup</p>");
            Write("app.js", "// fixture");
            Write("app.css", "body { color: teal; }");

            string copy;
            string fingerprint;
            using (var candidate = ChromeAddon.Prepare(source, profile))
            {
                copy = candidate.Folder;
                fingerprint = candidate.Fingerprint;
                check("Extension preview resolves localized name and Chrome key ID",
                    candidate.Name == "My local extension" && candidate.Version == "1.2.3.4" &&
                    candidate.FixedId == "lkhibglpipabmpokebebeanofnkocccd");
                check("Extension preview groups required and optional API and host permissions",
                    candidate.Permissions.SequenceEqual(["storage", "tabs"]) &&
                    candidate.OptionalPermissions.SequenceEqual(["bookmarks"]) &&
                    candidate.HostPermissions.SequenceEqual(["https://example.org/*"]) &&
                    candidate.OptionalHostPermissions.SequenceEqual(["<all_urls>"]) &&
                    candidate.ContentMatches.SequenceEqual(["https://*.example.org/*", "https://example.net/*"]));
                check("Extension pages are escaped relative paths",
                    candidate.PopupPage == "popup.html" && candidate.OptionsPage == "pages/my%20options.html");
                Write("app.js", "// changed");
                candidate.Verify();
                check("Consent covers an independent snapshot of the selected files",
                    File.ReadAllText(Path.Combine(copy, "app.js")) == "// fixture" && candidate.Bytes > 0 &&
                    candidate.FileCount == 6 && ChromeAddon.ValidKey(candidate.FolderKey) && fingerprint.Length == 64);
                File.WriteAllText(Path.Combine(copy, "app.js"), "// altered");
                check("Changes while reviewing the extension stop installation", Rejected(candidate.Verify));
            }
            check("Declining import removes only the unregistered copy",
                !Directory.Exists(copy) && File.ReadAllText(Path.Combine(source, "app.js")) == "// changed");

            Write("app.js", "// fixture");
            ZipFile.CreateFromDirectory(source, zip, CompressionLevel.Fastest, includeBaseDirectory: true);
            string key;
            using (var installed = ChromeAddon.Prepare(zip, profile))
            {
                check("Wrapped ZIP and unpacked folder have identical snapshot identity", installed.Fingerprint == fingerprint);
                key = installed.FolderKey;
                installed.Verify();
                installed.Keep();
            }
            using (var loaded = ChromeAddon.Load(profile, key))
            {
                check("A retained extension reopens its verified options after restart",
                    loaded.OptionsPage == "pages/my%20options.html" && loaded.Fingerprint == fingerprint);
                copy = loaded.Folder;
            }
            string other = Path.Combine(root.FullName, "other");
            check("An extension's record is scoped to its profile",
                Rejected(() => ChromeAddon.Load(other, key).Dispose()) && !Directory.Exists(other) && Directory.Exists(copy));
            check("Only exact managed extension keys are accepted", !ChromeAddon.ValidKey(null) &&
                !ChromeAddon.ValidKey(key.ToLowerInvariant()) && !ChromeAddon.ValidKey(key[..^1]) &&
                Rejected(() => ChromeAddon.Remove(profile, "../../unpacked")) && Directory.Exists(source));
            File.WriteAllText(Path.Combine(copy, "extra.js"), "// unexpected");
            check("New files invalidate an installed extension snapshot",
                Rejected(() => ChromeAddon.Load(profile, key).Dispose()));
            ChromeAddon.Remove(profile, key);
            check("Removing an extension keeps the original ZIP and folder", !Directory.Exists(copy) &&
                File.Exists(zip) && Directory.Exists(source));

            Zip(zip, ("manifest.json", Basic[..^1] + ",\"options_page\":\"prefs.html\"}", null), ("prefs.html", "", null));
            using (var legacyPage = ChromeAddon.Prepare(zip, profile))
                check("A root ZIP can specify options_page without an action or fixed ID",
                    legacyPage.OptionsPage == "prefs.html" && legacyPage.FixedId == "" && legacyPage.PopupPage == "");

            Zip(zip, ("manifest.json", Basic[..^1] + ",\"options_page\":\"prefs.html?view=1#/options\"}", null),
                ("prefs.html", "Content for preferences", null));
            using (var routed = ChromeAddon.Prepare(zip, profile))
                check("Verified options pages can route to a settings tab", routed.OptionsPage == "prefs.html?view=1#/options");
            byte[] damaged = File.ReadAllBytes(zip);
            damaged[damaged.AsSpan().IndexOf("Content for preferences"u8)] ^= 1;
            File.WriteAllBytes(zip, damaged);
            check("Reject ZIP content that fails its declared CRC", Refuses(zip));
            File.WriteAllBytes(zip, damaged[..^1]);
            check("Reject a truncated ZIP before extraction", Refuses(zip));

            foreach (string path in new[] { "../escape", "C:/external", "/outside", @"dir\item.js", "file:stream",
                "path./sample", "con.txt", "aux/app.js", "file\u202Etxt", "install.cmd", "native.dll", "private.pem" })
            {
                Zip(zip, ("manifest.json", Basic, null), (path, "data", null));
                check("Reject unsafe ZIP entry and clean up " + path.Replace("\u202E", ""), Refuses(zip));
            }
            Zip(zip, ("manifest.json", Basic, null), ("link", "target", unchecked((int)0xA1FF0000)));
            check("Reject ZIP symbolic links", Refuses(zip));
            Zip(zip, ("manifest.json", Basic, null), ("shortcut", "target", (int)FileAttributes.ReparsePoint));
            check("Reject ZIP reparse points", Refuses(zip));
            Zip(zip, ("manifest.json", Basic, null), ("README", "first", null), ("readme", "second", null));
            check("Reject ZIP names that collide on Windows", Refuses(zip));
            Zip(zip, ("manifest.json", Basic, null), ("Sub/a", "", null), ("sub/b", "", null));
            check("Reject ambiguous ZIP directory casing", Refuses(zip));
            Zip(zip, ("manifest.json", Basic, null), ("file/in-folder", "", null), ("file", "", null));
            check("Reject ZIP file and folder collisions", Refuses(zip));
            Zip(zip, ("manifest.json", Basic, null), ("nested/manifest.json", Basic, null));
            check("Reject ambiguous ZIP manifest roots", Refuses(zip));
            Zip(zip, ("manifest.json", Basic, null), ("icon.png", "MZfixture", null));
            check("Reject disguised native executable headers", Refuses(zip));
            Zip(zip, ("manifest.json", Basic, null), ("file.dat", "", null));
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
                for (int i = 0; i < 4095; ++i)
                    archive.CreateEntry("item" + i);
            check("Reject excessive ZIP entry counts before copying", Refuses(zip));

            foreach (var (label, manifest) in new[]
            {
                ("obsolete manifest", Basic.Replace(":3", ":2")),
                ("malformed JSON", Basic[..^1]),
                ("duplicate properties", Review.Replace("\"key\":", "\"key\":\"YWJj\", \"key\":")),
                ("invalid version", Basic.Replace("1.0", "1.65536")),
                ("spoofed key", Review.Replace("YWJj", "YW Jj")),
                ("native messaging", Review.Replace("bookmarks", "nativeMessaging")),
                ("non-array permissions", Review.Replace("[\"bookmarks\"]", "\"bookmarks\"")),
                ("invalid host permissions", Review.Replace("<all_urls>", "everyone")),
                ("invalid content script matches", Review.Replace("https://example.net/*", "example.net")),
                ("missing icon", Basic[..^1] + ",\"icons\":{\"16\":\"missing.png\"}}"),
                ("remote developer page", Basic[..^1] + ",\"devtools_page\":\"https://example.org/dev.html\"}"),
                ("missing content script", Review.Replace("app.css", "missing.css")),
                ("missing worker", Review.Replace("./app.js", "missing.js")),
                ("remote popup", Review.Replace("popup.html", "https://example.org/popup.html")),
                ("encoded traversal", Review.Replace("/pages/my options.html", "%2e%2e/popup.html")),
                ("unsafe options", Review.Replace("/pages/my options.html", "../popup.html")),
                ("oversized manifest", Basic + new string(' ', 512 * 1024))
            })
            {
                Write("manifest.json", manifest);
                check("Reject " + label + " and discard staging files", Refuses(source));
            }
            Write("manifest.json", Basic);
            using (var oversized = File.Create(Path.Combine(source, "model.bin")))
                oversized.SetLength(32 * 1024 * 1024 + 1);
            check("Reject an excessive individual file before reading it", Refuses(source));
            bool canceled = false;
            try { ChromeAddon.Prepare(source, profile, new CancellationToken(true)).Dispose(); }
            catch (OperationCanceledException) { canceled = true; }
            check("Canceled preparation leaves no partial extension", canceled && !Directory.EnumerateFileSystemEntries(imports).Any());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
