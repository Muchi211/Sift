using Sift;

int fails = 0, passes = 0;
void Check(string name, bool pass)
{
    if (pass)
        passes++;
    else
        fails++;
    Console.WriteLine((pass ? "PASS " : "FAIL ") + name);
}
var dir = Path.Combine(Path.GetTempPath(), "SiftTests", Guid.NewGuid().ToString("N"));
var store = new SessionStore(dir);
try
{
    FileChecks.Run(dir, Check);
    DocumentChecks.Run(dir, Check);
    ChromeAddonChecks.Run(Check);
    CheckLayouts(dir);
    var found = PdfLookup.Search(["Café au lait", "الشَّمْس اليوم", "Cafe cafe"], "CAFE");
    Check("PDF lookup uses page offsets and preserves diacritics", found.Count == 3 &&
        found[0] == new PdfMatch(0, 0, 4) && found[2] == new PdfMatch(2, 5, 4));
    var arabic = "الشَّمْس";
    Check("PDF lookup can match Arabic without vowel marks", PdfLookup.Search([arabic], "الشمس")
        .SingleOrDefault() == new PdfMatch(0, 0, arabic.Length));
    Check("PDF lookup bounds common terms and ignores empty queries",
        PdfLookup.Search([new string('a', 20000)], "a").Count == PdfLookup.MaxResults &&
        PdfLookup.Search(["text"], " ").Count == 0 && PdfLookup.Search(["text"], "\u0301").Count == 0);
    var custom = new Session { StartColor = "bad", Shortcuts = [
        new Link("safe", "https://example.com/", default), new Link("again", "https://example.com/", default),
        new Link("file", "file:///test.txt", default)] };
    custom.Normalize();
    Check("Start page rejects duplicates and file shortcuts", custom.StartColor == "Plain" && custom.Shortcuts is [{ Title: "safe" }]);
    await TransferChecks.Run(dir, Check, args.Contains("--network"));
    if (Array.IndexOf(args, "--update") is int index && index >= 0)
        UpdateChecks.Run(args[index + 1], dir, Check);
    Check("Public release version", SiftUpdate.FromReleasePage(SiftUpdate.Repo + "/releases/tag/v1.2.3") == new Version(1, 2, 3));
    Check("Release URL constrained", SiftUpdate.FromReleasePage("https://github.com.example.invalid/Muchi211/Sift/releases/tag/v1.2.3") == null && SiftUpdate.FromReleasePage(SiftUpdate.Repo + "/releases/tag/v1.2.3/path") == null);
    Check("Versioned asset", SiftUpdate.Download(new Version(1, 2, 3)) == SiftUpdate.Repo + "/releases/download/v1.2.3/Sift-Setup-1.2.3-x64.zip");
    Check("No beta or noncanonical tag", SiftUpdate.FromReleasePage(SiftUpdate.Repo + "/releases/tag/v0.1.2-beta") == null && SiftUpdate.FromReleasePage(SiftUpdate.Repo + "/releases/tag/v01.2.3") == null);
    var updateVersion = new Version(0, 2, 1);
    var realUrl = SiftUpdate.Download(updateVersion);
    Check("Official update location", SiftUpdate.IsReleaseAsset(realUrl, updateVersion) && SiftUpdate.IsReleaseAsset("https://release-assets.githubusercontent.com/github-production-release-asset/1515055408/fixture?name=asset", updateVersion));
    Check("Only expected repository and version", !SiftUpdate.IsReleaseAsset(realUrl, new Version(0, 2, 2)) && !SiftUpdate.IsReleaseAsset(realUrl.Replace("/Sift/", "/else/"), updateVersion) && !SiftUpdate.IsReleaseAsset("https://release-assets.githubusercontent.com/github-production-release-asset/999/fixture", updateVersion));
    Check("Only secure GitHub release hosts", !SiftUpdate.IsReleaseAsset(realUrl.Replace("https:", "http:"), updateVersion) && !SiftUpdate.IsReleaseAsset(realUrl.Replace("github.com", "github.com.invalid"), updateVersion) && !SiftUpdate.IsReleaseAsset(realUrl.Replace("github.com", "github.com:3000"), updateVersion));
    await FeedChecks.Run(dir, Check, args.Contains("--live-release"));
    var ordered = new Session();
    ordered.Normalize();
    Check("New regular profiles follow Windows with history off", ordered.Theme == "System" && !ordered.PrivateByDefault && !ordered.Remember && !ordered.Restore);
    var themes = new SessionStore(Path.Combine(dir, "theme-profiles"));
    Check("Empty profile starts in System mode", themes.Load().Theme == "System");
    foreach (var choice in new[] { "Light", "Dark", "System" })
    {
        var legacy = new Session { Theme = choice, SearchPreferencesVersion = 1 };
        themes.Save(legacy);
        var migrated = themes.Load();
        Check(choice + " mode survives the search preference migration", migrated.Theme == choice && migrated.SearchPreferencesVersion >= 2);
        themes.Save(migrated);
        Check(choice + " mode survives the next launch", themes.Load().Theme == choice);
    }
    var invalidTheme = new Session { Theme = "Unsupported" };
    invalidTheme.Normalize();
    Check("Unknown appearance falls back to Windows", invalidTheme.Theme == "System");
    Check("FQDN and path", Navigation.Resolve(" example.org/abc ") == "https://example.org/abc");
    Check("HTTP", Navigation.Resolve("http://example.org") == "http://example.org/");
    Check("localhost", Navigation.Resolve("localhost:4000/foo") == "http://localhost:4000/foo");
    Check("IPv4", Navigation.Resolve("127.0.0.1:80") == "http://127.0.0.1/");
    Check("IPv6", Navigation.Resolve("[::1]:8080") == "http://[::1]:8080/");
    Check("Query encoding", Navigation.Resolve("x + y") == "https://www.google.com/search?q=x%20%2B%20y");
    Check("Arabic query", Navigation.Resolve("كتاب الصلاة", "Bing")!.Contains("%D9%83"));
    Check("IDN display", Navigation.Host("https://مثال.إختبار/").StartsWith("xn--"));
    Check("Engine switch", Navigation.Resolve("ib exam", "DuckDuckGo") == "https://duckduckgo.com/?q=ib%20exam");
    string term = Navigation.Resolve("example domain", "DuckDuckGo")!;
    string lite = Article.TextTarget(term);
    Check("Text search uses DuckDuckGo Lite", lite == "https://lite.duckduckgo.com/lite/?q=example%20domain");
    Check("Text mode keeps selected provider", Article.TextTarget(Navigation.Resolve("example domain", "Bing")!).StartsWith("https://www.bing.com/"));
    var sample = Article.Extract(lite, """
        <table><tr><td><a class="result-link" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fexample.com%2Fx%3Fa%3D1%26b%3D2&amp;rut=test">Example</a></td></tr>
        <tr><td class="result-snippet">Preview</td></tr>
        <tr><td><a class="result-link" href="//duckduckgo.com/l/?uddg=javascript%3Aalert(1)">Ignore</a></td></tr></table>
        """);
    Check("Only validated web search links and preview text", sample.Items.Count == 2 && sample.Items[0].Link == "https://example.com/x?a=1&b=2" && sample.Items[1].Text.Contains("Preview"));
    foreach (var input in new[] { "file:///C:/windows", "javascript:alert(1)", "data:text/html,abc", "https://u:p@example.org", "ms-settings://x", "ftp://foo", "   ", "https://a\u202E.com", "bad:\\path", "https://" })
        Check("Refuse " + input, Navigation.Resolve(input) == null);
    const string trackedLink = "https://example.org/p?utm_source=news&part=a%2Bb&part=2&FBCLID=id#p?x";
    Check("Clean copy preserves repeated keys, encoding and fragments",
        LinkTools.CleanCopy(trackedLink) == "https://example.org/p?part=a%2Bb&part=2#p?x");
    Check("Encoded ad tags are removed without changing the page",
        LinkTools.CleanCopy("https://example.org/?%75tm_campaign=tag#one") == "https://example.org/#one");
    Check("Leave signed links, unknown keys and fragments untouched",
        new[] { "https://example.org/?token=secret&utm_source=t",
            "https://example.org/?%73ig=abc&gclid=anid", "https://example.org/?ref=x&custom=1",
            "https://example.org/#?utm_source=abc" }.All(x => LinkTools.CleanCopy(x) == x));
    Check("Offline decimal, percent and unary calculator", QuickMath.Evaluate("=200*12.5%") == "25" &&
        QuickMath.Evaluate("= 0.1 + .2") == "0.3" && QuickMath.Evaluate("= −(3 + 2) × 4 ÷ 2") == "-10");
    Check("Calculator rejects incomplete or excessive expressions",
        new[] { "1+2", "=", "=1/0", "=2+(", "=1e12", "=alert(0)", "=" + new string('(', 200) }
            .All(x => QuickMath.Evaluate(x) == null));
    long loadBytes = GC.GetAllocatedBytesForCurrentThread();
    Check("Supplementary rules loaded with base rules", Shield.Size > 195000);
    Console.WriteLine($"Filter initialization allocated {GC.GetAllocatedBytesForCurrentThread() - loadBytes:N0} bytes");
    var sourceDomains = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Filters", "multi-onlydomains.txt"))
        .Where(line => line.Length != 0 && line[0] != '#').ToArray();
    Check("Every verified domain matches the compact index", sourceDomains.Length == 195924 &&
        sourceDomains.All(domain => domain.All(c => c < 128 && !char.IsUpper(c)) &&
            Shield.Blocks(domain, "test.invalid") && !Shield.Blocks(domain, domain)));
    Check("Uppercase and prefixed hosts match only on DNS boundaries", sourceDomains.Where((_, i) => i % 131 == 0)
        .All(domain => Shield.Blocks("CDN." + domain.ToUpperInvariant() + ".", "test.invalid") &&
            !Shield.Blocks("cdn." + domain, "www." + domain)));
    Check("Ad server under YouTube", Shield.ShouldBlock(new Uri("https://www.youtube.com/pagead/interaction/"), "www.youtube.com", true));
    Check("Ad beacon on mobile", Shield.ShouldBlock(new Uri("https://m.youtube.com/api/stats/ads"), "m.youtube.com", true));
    Check("YouTube player preserved", !Shield.ShouldBlock(new Uri("https://www.youtube.com/youtubei/v1/player"), "www.youtube.com", true));
    Check("YouTube content CDN preserved", !Shield.ShouldBlock(new Uri("https://rr3.googlevideo.com/videoplayback"), "www.youtube.com", true));
    Check("YouTube logo preserved", !Shield.ShouldBlock(new Uri("https://i.ytimg.com/vi/example/hqdefault.jpg"), "www.youtube.com", true));
    Check("YouTube option disabled", !Shield.ShouldBlock(new Uri("https://www.youtube.com/api/stats/ads"), "www.youtube.com", false));
    Check("No unrelated player", !Shield.YouTubeHost("notyoutube.com") && !Shield.YouTubeHost("youtube.com.invalid") && Shield.YouTubeHost("www.youtube-nocookie.com"));
    Check("No filter collisions on essential services", new[] { "www.google.com", "accounts.google.com", "www.icloud.com", "www.bing.com", "www.wikipedia.org", "i.ytimg.com", "duckduckgo.com", "login.microsoftonline.com" }.All(h => !Shield.Blocks(h, "example.com")));
    var migration = new Session { Engine = "DuckDuckGo", ExtensionId = "prior", ExtensionEdition = "uBlock Origin" };
    migration.Normalize();
    Check("Update adopts Google and persistent website sign-ins", migration.Engine == "Google" && migration.ExtensionId == "prior" && !migration.PrivateByDefault);
    migration.Engine = "Bing";
    migration.Normalize();
    Check("Future search choice retained", migration.Engine == "Bing");
    Check("Subdomain blocked", Shield.Blocks("ad.doubleclick.net", "example.com"));
    Check("Mixed-case DNS labels and a trailing dot", Shield.Blocks("cdn.Ad.DOUBLECLICK.net.", "example.org"));
    Check("Similar-looking top site is third party", Shield.Blocks("cdn.doubleclick.net", "notdoubleclick.net"));
    Check("Case-insensitive first party", !Shield.Blocks("cdn.doubleclick.net", "www.DOUBLECLICK.NET"));
    Check("Empty site and root host stay unfiltered", !Shield.Blocks("doubleclick.net", "") && !Shield.Blocks(".", "example.org"));
    long beforeLookups = GC.GetAllocatedBytesForCurrentThread();
    int matches = 0;
    for (int i = 0; i < 10_000; i++)
        if (Shield.Blocks("asset.cdn.example.doubleclick.net", "example.com")) matches++;
    long lookupBytes = GC.GetAllocatedBytesForCurrentThread() - beforeLookups;
    Check("Ten thousand repeated host checks avoid per-label allocations", matches == 10_000 && lookupBytes < 1024);
    Check("Direct visit allowed", !Shield.Blocks("www.doubleclick.net", "doubleclick.net"));
    Check("Suffix boundary", !Shield.Blocks("notdoubleclick.net", "example.com"));
    Check("First party exemption", !Shield.Blocks("cdn.segment.com", "www.segment.com"));
    var s = store.Load();
    var one = s.Here;
    Check("No history or restore by default", !s.Remember && !s.Restore && !s.ShowRecent && s.StrictTracking && s.BlockPermissions && !s.PrivateByDefault);
    var migrationDir = Path.Combine(dir, "RegularTabs");
    Directory.CreateDirectory(migrationDir);
    File.WriteAllText(Path.Combine(migrationDir, "session.json"), """{"SearchPreferencesVersion":2,"PrivateByDefault":true,"Engine":"Bing"}""");
    var profileStore = new SessionStore(migrationDir);
    var existing = profileStore.Load();
    Check("Earlier profile gets regular tabs once with no change to search or saved history",
        existing.ChangedToRegular && !existing.PrivateByDefault && existing.Engine == "Bing" && !existing.Remember && !existing.Restore);
    existing.PrivateByDefault = true;
    profileStore.Save(existing);
    profileStore.Save(existing);
    Check("Repeated identical session does not rotate the backup", File.ReadAllText(Path.Combine(migrationDir, "session.json.bak")).Contains("Bing") &&
        !File.ReadAllText(Path.Combine(migrationDir, "session.json.bak")).Contains("ProfileDefaultsVersion"));
    existing.HomePage = "https://example.com/";
    profileStore.Save(existing);
    Check("Changed Home page persists", profileStore.Load().HomePage == existing.HomePage);
    existing.HomePage = "file:///private.txt";
    existing.Normalize();
    Check("Home page rejects local paths", existing.HomePage == "");
    var afterRestart = profileStore.Load();
    Check("Later explicit private default survives relaunch", afterRestart.PrivateByDefault && !afterRestart.ChangedToRegular);
    var privacy = new Session();
    privacy.Normalize();
    privacy.Here.Current.Url = "https://example.org/transient-visit";
    privacy.Record(privacy.Here.Current);
    Check("No address in default Sift snapshot", !System.Text.Encoding.UTF8.GetString(privacy.Snapshot()).Contains("transient-visit"));
    privacy.PrivateByDefault = true;
    privacy.Here.Add();
    privacy.PrepareBlankTabs();
    Check("Default private tabs", privacy.Here.Current.Private);
    privacy.Here.Current.Url = "https://example.org/never-saved";
    privacy.Remember = privacy.Restore = true;
    privacy.Record(privacy.Here.Current);
    Check("Private addresses omitted with restore on", !System.Text.Encoding.UTF8.GetString(privacy.Snapshot()).Contains("never-saved"));
    var normal = privacy.Here.Add("", false);
    Check("Explicit regular tab can coexist with private tabs", !normal.Private && privacy.Here.Tabs.Any(t => t.Private));
    var refuge = new Space();
    refuge.Normalize();
    privacy.Spaces.Add(refuge);
    privacy.Move(refuge.Current, refuge, privacy.Here);
    Check("Moving the last tab respects private default", refuge.Current.IsBlank && refuge.Current.Private);
    refuge.Remove(refuge.Current, privacy.PrivateByDefault);
    Check("Closing the last tab respects private default", refuge.Current.IsBlank && refuge.Current.Private);
    s.PrivateByDefault = false;
    s.Remember = true;
    s.Restore = true;
    Check("New installation", one.Current.IsBlank && one.Tabs.Count == 1);
    var original = one.Current;
    original.Url = "https://example.com/";
    s.Record(original);
    s.Record(original);
    s.ToggleBookmark(original);
    Check("History deduplication", s.History.Count == 1 && s.Bookmarks.Count == 1);
    one.Pin(original);
    var second = one.Add("https://www.iana.org/");
    Check("Pins", one.Tabs.First() == original && original.Pinned);
    var third = one.Add("https://example.org/", focus: false);
    Check("Background tab", one.Current == second);
    Check("Two panes", one.Split(third) && one.Visible.Count() == 2);
    Check("Third pane", one.Split(original) && !one.Split(original) && one.Visible.Count() == 3);
    var fourth = one.Add(focus: false);
    var fifth = one.Add(focus: false);
    Check("Pane cap", one.Split(fourth) && !one.Split(fifth) && one.Visible.Count() == 4);
    one.Remove(fourth);
    one.Remove(original);
    one.Remove(second);
    Check("Collapse split", one.Panes.Count == 0 && one.Current == third);
    one.Pin(third);
    var secret = one.Add("https://private.example/fingerprints", true);
    s.Record(secret);
    one.Pin(secret);
    Check("Private history", !secret.Pinned && !s.History.Any(l => l.Url == secret.Url));
    store.Save(s);
    var json = File.ReadAllText(Path.Combine(dir, "session.json"));
    Check("Private never serialized", !json.Contains("fingerprints") && !json.Contains(secret.Id.ToString()));
    var round = store.Load();
    Check("Restart", round.All.Count() == 2 && round.All.First().Pinned && round.History.Count == 1);
    round.Restore = false;
    store.Save(round);
    Check("Pins survive disabled restore", store.Load().Here.Tabs.Count == 1 && store.Load().Here.Current.Pinned);
    File.WriteAllText(Path.Combine(dir, "session.json"), "{damaged");
    round = store.Load();
    Check("Recover backup", store.Recovered && round.All.Count() == 2);
    round.History.Clear();
    store.Save(round, true);
    Check("Forget history in backup", !File.ReadAllText(Path.Combine(dir, "session.json.bak")).Contains("example.com/") || round.Bookmarks.Any(b => b.Url == "https://example.com/") && File.ReadAllText(Path.Combine(dir, "session.json.bak")).Contains("\"History\":[]"));
    var school = new Space { Name = "Study" };
    school.Normalize();
    round.Spaces.Add(school);
    var move = round.Here.Current;
    round.Move(move, round.Here, school);
    Check("Move to Space", school.Current == move && !round.Here.Tabs.Contains(move));
    round.MergeSpace(school, round.Spaces[0]);
    Check("Merge Spaces", round.Spaces.Count == 1 && round.All.Contains(move));
    s.Exceptions.Add("www.example.org");
    Check("Site-specific shield", !s.Protect("www.example.org") && s.Protect("example.net"));
    var article = Article.Extract("https://example.com/x", "<html><body><nav>Remove</nav><article><h1>سلام</h1><p>Visible &amp; readable</p><a href='/help'>Help</a><a href='javascript:alert(1)'>Ignore</a><script>evil</script></article></body></html>");
    Check("Reader extraction", article.Title == "سلام" && article.Items.Count == 2 && article.Items[0].Text == "Visible & readable" && article.Items[1].Link == "https://example.com/help");
    // Repeat a deterministic mixture of changes, including closing the last tab.
    var random = new Random(20261228);
    bool valid = true;
    for (int i = 0; i < 2500; i++)
    {
        var group = round.Here;
        var x = group.Tabs[random.Next(group.Tabs.Count)];
        switch (random.Next(8))
        {
            case 0:
            case 1:
                group.Add("https://example.org/" + i, i % 4 == 0);
                break;
            case 2:
            case 3:
                group.Remove(x);
                break;
            case 4:
                group.Pin(x);
                break;
            case 5:
                group.Select(x, true);
                break;
            case 6:
                group.Split(x);
                break;
            case 7:
                group.Reorder(x, group.Current);
                break;
        }
        valid &= group.Tabs.Count > 0 && group.Visible.Contains(group.Current) && group.Visible.Count() <= 4 && !group.Tabs.SkipWhile(t => t.Pinned).Any(t => t.Pinned);
        if (i % 100 == 0)
        {
            store.Save(round);
            round = store.Load();
            valid &= !round.All.Any(t => t.Private);
        }
    }
    Check("2500 tab actions and 25 restarts", valid);
    var profiles = new ProfileBook(dir);
    var first = profiles.Default;
    var alt = profiles.Save(null, "Alternate", 2);
    var aStore = profiles.StoreFor(first.Id);
    var bStore = profiles.StoreFor(alt.Id);
    var mainSession = aStore.Load();
    mainSession.PrivateByDefault = false;
    mainSession.Restore = true;
    mainSession.Remember = true;
    mainSession.Here.Current.Url = "https://example.com/";
    mainSession.Record(mainSession.Here.Current);
    mainSession.ToggleBookmark(mainSession.Here.Current);
    aStore.Save(mainSession);
    var altSession = bStore.Load();
    altSession.PrivateByDefault = false;
    altSession.Restore = true;
    Check("Alternate starts empty", altSession.Here.Current.IsBlank && altSession.History.Count == 0 && altSession.Bookmarks.Count == 0);
    altSession.Here.Name = "Alt study";
    altSession.Engine = "Bing";
    altSession.Here.Current.Url = "https://example.org/";
    bStore.Save(altSession);
    Check("Independent sessions", aStore.Load().Here.Current.Url == "https://example.com/" && bStore.Load().Here.Current.Url == "https://example.org/");
    Check("Different browser storage directories", profiles.WebViewFor(first.Id) != profiles.WebViewFor(alt.Id));
    var before = profiles.WebViewFor(alt.Id);
    profiles.Save(alt.Id, "../My other profile", 4);
    Check("Profile name cannot change data folder", profiles.WebViewFor(alt.Id) == before && profiles.StoreFor(alt.Id).Load().Here.Name == "Alt study");
    profiles.MakeDefault(alt.Id);
    profiles = new ProfileBook(dir);
    Check("Default profile persists", profiles.Default.Id == alt.Id && profiles.StoreFor(profiles.Default.Id).Load().Engine == "Bing");
    profiles.Archive(alt.Id, true);
    Check("Archived profiles excluded from startup", profiles.Default == first && profiles.Available.Count() == 1);
    bool prevented = false;
    try
    {
        profiles.Archive(first.Id, true);
    }
    catch (InvalidOperationException) { prevented = true; }
    Check("Last profile retained", prevented && profiles.Available.Count() == 1);
    profiles.Archive(alt.Id, false);
    Check("Archive and restore preserves data", profiles.Available.Count() == 2 && profiles.StoreFor(alt.Id).Load().Here.Name == "Alt study");
    bool duplicate = false;
    try
    {
        profiles.Save(null, "main", 1);
    }
    catch (ArgumentException) { duplicate = true; }
    Check("Prevent duplicate profile names", duplicate);
    var saved = aStore.Load();
    saved.ClearActivity();
    aStore.Save(saved, true);
    Check("Cleared saved activity", !aStore.Load().Restore && aStore.Load().History.Count == 0 && aStore.Load().Bookmarks.Count == 1);
    Check("History and last session purged from backup", new[] { "session.json", "session.json.bak" }.All(name =>
    {
        using var data = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(profiles.DirectoryFor(first.Id), name)));
        return data.RootElement.GetProperty("History").GetArrayLength() == 0 && data.RootElement.GetProperty("Spaces")[0].GetProperty("Tabs").GetArrayLength() == 0;
    }));
    Check("Clear activity retains other profiles", bStore.Load().Here.Current.Url == "https://example.org/");
    foreach (var who in profiles.Available)
    {
        var folder = profiles.DirectoryFor(who.Id);
        File.Delete(Path.Combine(folder, "session.json"));
        File.Delete(Path.Combine(folder, "session.json.bak"));
        Directory.Delete(folder);
    }
    Directory.Delete(Path.Combine(dir, "Profiles"));
    File.Delete(Path.Combine(dir, "profiles.json"));
    File.Delete(Path.Combine(dir, "profiles.json.bak"));
    if (args.Contains("--extensions"))
    {
        var raw = await NoMusic.Fetch(CancellationToken.None);
        string folderMusic = NoMusic.Import(raw, dir);
        Check("NoMusic profile-local download", NoMusic.Available(dir) && !NoMusic.Available(Path.Combine(dir, "unrelated")));
        Check("Official version and permission list", File.ReadAllText(Path.Combine(folderMusic, "manifest.json")).Contains("tabCapture") && File.Exists(Path.Combine(folderMusic, "LICENSE")));
        NoMusic.CheckFiles(folderMusic);
        Check("Verified NoMusic runtime file set", NoMusic.FileCount == 22 && NoMusic.Import(raw, dir) == folderMusic);
        foreach (bool useLite in new[] { false, true })
        {
            var script = NoMusic.Player(dir, useLite);
            Check("NoMusic offline local glue " + (useLite ? "Lite" : "Standard"), !script.Contains("__NO_MUSIC_INPUTS__") && script.Contains("sift-enhance") && script.Contains("rnnoise-processor") && !script.Contains("fetch(") && !script.Contains("getUserMedia"));
        }
        var model = Path.Combine(folderMusic, "assets", "fastenhancer_t.wasm");
        var data = File.ReadAllBytes(model);
        data[8] ^= 1;
        File.WriteAllBytes(model, data);
        bool changed = false;
        try
        {
            NoMusic.Player(dir, true);
        }
        catch (InvalidDataException) { changed = true; }
        Check("NoMusic refuses a changed model", changed);
        bool truncated = false;
        try
        {
            NoMusic.Import(raw[..^36], Path.Combine(dir, "malformed"));
        }
        catch (InvalidDataException) { truncated = true; }
        Check("NoMusic rejects partial download", truncated && !NoMusic.Available(Path.Combine(dir, "malformed")));
        var hb = await HaramBlur.Fetch(CancellationToken.None);
        var hbFolder = HaramBlur.Import(hb, dir);
        Check("HaramBlur compiled content and verified developer files", HaramBlur.FileCount == 31 && File.Exists(Path.Combine(hbFolder, "dist", "content.js")) && File.ReadAllText(Path.Combine(hbFolder, "manifest.json")).Contains("src/popup.html"));
        Check("HaramBlur models and license", File.Exists(Path.Combine(hbFolder, "src", "assets", "models", "nsfwjs", "model.json")) && File.ReadAllText(Path.Combine(hbFolder, "LICENSE")).Contains("GNU AFFERO"));
        Check("HaramBlur separate storage", HaramBlur.Available(dir) && HaramBlur.Import(hb, dir) == hbFolder && !HaramBlur.Available(Path.Combine(dir, "other")));
        bool refused = false;
        try
        {
            HaramBlur.Import(hb[..^72], dir);
        }
        catch (InvalidDataException) { refused = true; }
        Check("HaramBlur refuses a partial download", refused);
        File.AppendAllText(Path.Combine(hbFolder, "dist", "content.js"), "unexpected change");
        refused = false;
        try
        {
            HaramBlur.CheckFiles(hbFolder);
        }
        catch (InvalidDataException) { refused = true; }
        Check("HaramBlur rejects a changed bundle", refused);
        foreach (var package in new[] { ExtensionPackage.Classic, ExtensionPackage.Lite })
        {
            var download = await package.FetchAsync(CancellationToken.None);
            Check(package.Name + " direct release length and SHA-256", download.Length == package.Size);
            var folder = package.Extract(download, dir);
            using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
            Check(package.Name + " unpacked package and version", manifest.RootElement.GetProperty("version").GetString() == package.Version);
            Check(package.Name + " includes its license", File.ReadAllText(Path.Combine(folder, "LICENSE.txt")).Contains("GNU GENERAL PUBLIC LICENSE"));
            download[17] ^= 1;
            bool rejected = false;
            try
            {
                package.Verify(download);
            }
            catch (InvalidDataException) { rejected = true; }
            Check(package.Name + " changed file rejected", rejected);
        }
    }
    if (args.Contains("--network"))
    {
        try
        {
            var search = await Article.Fetch(term);
            Check("Live DuckDuckGo text results", search.Items.Any(p => p.Link != null && (Navigation.Host(p.Link) is "example.com" or "www.example.com")));
        }
        catch (Exception ex) { Check("Text search " + ex.Message, false); }
        foreach (var (url, expected) in new[] { ("https://example.com/", "Example Domain"), ("https://www.iana.org/help/example-domains", "Example Domains"), ("https://www.w3.org/", "Web") })
        {
            try
            {
                var a = await Article.Fetch(url);
                Check("HTTPS text reader " + url + " returned " + a.Title + " / " + a.Items.Count + " blocks", a.Items.Count > 0 && (a.Title + " " + string.Join(" ", a.Items.Select(n => n.Text))).Contains(expected, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) { Check(url + " " + ex.Message, false); }
        }
    }
}
catch (Exception error) { Check(error.ToString(), false); }
finally
{
    foreach (string path in new[] { "session.json", "session.json.bak", "session.json.new" })
        File.Delete(Path.Combine(dir, path));
    var scratch = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "SiftTests")) + Path.DirectorySeparatorChar;
    if (Directory.Exists(dir) && Path.GetFullPath(dir).StartsWith(scratch, StringComparison.Ordinal) && Guid.TryParseExact(Path.GetFileName(dir), "N", out _))
        Directory.Delete(dir, true);
}
Console.WriteLine($"{passes} passed, {fails} failed.");
return fails == 0 ? 0 : 1;

void CheckLayouts(string root)
{
    var first = Path.Combine(root, "layout-one");
    Directory.CreateDirectory(first);
    File.WriteAllText(Path.Combine(first, "session.json"), """{"Theme":"Dark","Quiet":false}""");
    var local = new SessionStore(first);
    var profile = local.Load();
    var defaults = profile.Layout;
    Check("Existing profiles keep automatic controls and their own theme", !local.Recovered &&
        profile.Theme == "Dark" && !profile.Quiet && defaults is
        { Toolbar: null, Footer: null, Start: null, NewTab: "After", SideRight: false, StartPosition: "Center", StartIcons: false });
    Check("Automatic controls follow the selected toolbar style",
        defaults.Items("Toolbar", false).Contains("home") && !defaults.Items("Toolbar", true).Contains("home") &&
        defaults.Items("Tabs", true) is ["settings", "search", "spaces", "layout"] &&
        defaults.Items("Start", false) is ["open", "bookmarks", "downloads"] && defaults.Items("Start", true) is ["bookmarks", "history", "downloads", "open"]);

    Check("A full row swaps a chosen tool without affecting the address",
        defaults.Replace("Tabs", true, "nomusic", "settings").Footer is ["nomusic", "search", "spaces", "layout"] &&
        defaults.Replace("Toolbar", true, "blur", "address") == defaults &&
        defaults.Replace("Tabs", true, "layout", "spaces") == defaults &&
        defaults.Replace("Start", true, "not-a-tool", "open") == defaults);
    var clear = new BrowserLayout { Toolbar = [], Footer = [], Start = [] };
    clear.Normalize();
    Check("An explicitly empty area stays empty except for the address",
        clear.Items("Toolbar", false) is ["address"] && clear.Items("Tabs", true) is [] && clear.Items("Start", false) is []);
    var row = clear.Place("Toolbar", true, "new", 0).Place("Toolbar", true, "downloads", 2);
    var moved = row.Place("Toolbar", true, "new", 3);
    Check("New tab can cross the address in both directions without modifying the previous layout",
        row.Toolbar is ["new", "address", "downloads"] && moved.Toolbar is ["address", "downloads", "new"] &&
        moved.Place("Toolbar", true, "new", 0).Toolbar is ["new", "address", "downloads"]);
    Check("Moving the address works but removing it is refused",
        row.Place("Toolbar", true, "address", 0).Toolbar is ["address", "new", "downloads"] &&
        row.Place("Toolbar", true, "address", -1) == row);
    Check("Removing a command leaves other areas untouched",
        row.Place("Toolbar", true, "downloads", -1) is { Toolbar: ["new", "address"], Footer: [], Start: [] });
    Check("Unchanged and invalid drops preserve automatic settings",
        defaults.Place("Tabs", true, "search", 2) == defaults &&
        defaults.Place("Tabs", true, "address", 1) == defaults &&
        defaults.Place("Start", true, "https://invalid.example/", 2) == defaults);
    Check("A full row permits reordering but refuses more commands",
        defaults.Place("Tabs", true, "settings", 4).Footer is ["search", "spaces", "layout", "settings"] &&
        defaults.Place("Tabs", true, "new", 0) == defaults);

    profile.Layout = new BrowserLayout
    {
        Toolbar = [null!, "new", "new", "../extension", "javascript:invalid", "address", "address", "open"],
        Footer = ["shield", "open", "open", "layout", "search", "spaces", "private"],
        Start = ["layout", "new", "settings", "private", "spaces", "history", "open", "downloads"],
        StartPosition = "outside", NewTab = "overlap"
    };
    local.Save(profile);
    var repaired = local.Load().Layout;
    Check("Loading saved layouts filters unknown, duplicate and misplaced controls in order",
        !local.Recovered && repaired.Toolbar is ["new", "address", "open"] &&
        repaired.Footer is ["open", "layout", "search", "spaces"] && repaired.Start is ["new", "settings", "private", "spaces", "history", "open"]);
    Check("Unsupported placements fall back to valid positions", repaired is { NewTab: "After", StartPosition: "Center" });
    var crowded = new BrowserLayout { Toolbar = BrowserLayout.Allowed("Toolbar").Where(id => id != "address").ToList() };
    crowded.Normalize();
    Check("A crowded saved toolbar reserves a slot for the address",
        crowded.Toolbar is { Count: 13 } controls && controls.Count(id => id == "address") == 1 &&
        crowded.Place("Toolbar", true, "address", 13).Toolbar is { Count: 13 } reordered && reordered[^1] == "address");

    profile.Layout = moved with { NewTab = "Fixed", StartIcons = true, StartPosition = "Lower", SideRight = true };
    local.Save(profile);
    var other = new SessionStore(Path.Combine(root, "layout-two"));
    var second = other.Load();
    Check("Layout changes stay in their own profile", second.Layout == new BrowserLayout());
    second.Layout = second.Layout.Place("Start", true, "new", 0);
    other.Save(second);
    Check("The snapshot preserves order, cleared rows and placement across restarts",
        new SessionStore(first).Load().Layout is { Toolbar: ["address", "downloads", "new"], Footer: [], Start: [],
            NewTab: "Fixed", StartIcons: true, StartPosition: "Lower", SideRight: true } &&
        other.Load().Layout.Start is ["new", "bookmarks", "history", "downloads", "open"]);
}
