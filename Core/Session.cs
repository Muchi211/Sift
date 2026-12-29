using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sift;

public sealed class BrowserTab
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public bool Pinned
    {
        get; set;
    }
    public bool Muted
    {
        get; set;
    }
    public bool KeepAwake
    {
        get; set;
    }
    public double Zoom { get; set; } = 1;
    [JsonIgnore]
    public bool Private
    {
        get; set;
    }
    [JsonIgnore] public string? LocalPath { get; set; }
    [JsonIgnore] public bool Local => LocalPath != null;
    [JsonIgnore] public bool IsBlank => !Local && Url.Length == 0;
    [JsonIgnore] public string Label => !string.IsNullOrWhiteSpace(Title) ? Title : IsBlank ? Private ? "Private tab" : "New tab" : Navigation.Authority(Url);
}
public sealed class Space
{
    public string Name { get; set; } = "Personal";
    public int Tint
    {
        get; set;
    }
    public List<BrowserTab> Tabs { get; set; } = [];
    public Guid Active
    {
        get; set;
    }
    public List<Guid> Panes { get; set; } = [];
    public List<double> Widths { get; set; } = [];
    [JsonIgnore] public BrowserTab Current => Tabs.First(t => t.Id == Active);
    [JsonIgnore] public IEnumerable<BrowserTab> Visible => Panes.Count >= 2 ? Panes.Select(id => Tabs.First(t => t.Id == id)) : [Current];
    public void Single()
    {
        Panes.Clear();
        Widths.Clear();
    }
    public void Select(BrowserTab tab, bool replacePane = false)
    {
        if (!Tabs.Contains(tab))
            return;
        if (Panes.Count > 1 && !Panes.Contains(tab.Id))
        {
            if (replacePane && Panes.IndexOf(Active) is int i && i >= 0)
                Panes[i] = tab.Id;
            else
                Single();
        }
        Active = tab.Id;
    }
    public void Remove(BrowserTab tab, bool privateReplacement = false)
    {
        int i = Tabs.IndexOf(tab);
        if (i < 0)
            return;
        Tabs.RemoveAt(i);
        if (Panes.Remove(tab.Id))
            Widths.Clear();
        if (Tabs.Count == 0)
            Tabs.Add(new()
            {
                Private = privateReplacement
            });
        if (Active == tab.Id)
            Active = Panes.Count == 0 ? Tabs[Math.Min(i, Tabs.Count - 1)].Id : Panes[0];
        if (Panes.Count < 2)
            Single();
    }
    public BrowserTab Add(string url = "", bool isPrivate = false, bool focus = true)
    {
        var t = new BrowserTab { Url = url, Private = isPrivate };
        Tabs.Add(t);
        if (focus || Tabs.Count == 1)
            Select(t);
        return t;
    }
    public bool Split(BrowserTab other)
    {
        if (!Tabs.Contains(other) || other.Id == Active || Panes.Contains(other.Id) || Panes.Count >= 4)
            return false;
        if (Panes.Count == 0)
            Panes.Add(Active);
        Panes.Add(other.Id);
        Active = other.Id;
        Widths.Clear();
        return true;
    }
    public void Pin(BrowserTab tab)
    {
        if (tab.Local || tab.Private || !Tabs.Remove(tab))
            return;
        tab.Pinned = !tab.Pinned;
        Tabs.Insert(Tabs.TakeWhile(t => t.Pinned).Count(), tab);
    }
    public void Reorder(BrowserTab tab, BrowserTab near)
    {
        if (tab == near || !Tabs.Contains(near) || tab.Pinned != near.Pinned)
            return;
        var dest = Tabs.IndexOf(near);
        if (Tabs.Remove(tab))
            Tabs.Insert(dest, tab);
    }
    public void Normalize()
    {
        Name = Navigation.Clean(Name, 36);
        if (Name.Length == 0)
            Name = "Personal";
        Tint = Math.Clamp(Tint, 0, 5);
        Tabs = (Tabs ?? []).Where(t => t != null && (t.Url == "" || Navigation.Web(t.Url))).OrderByDescending(t => t.Pinned).ToList();
        if (Tabs.Count == 0)
            Tabs.Add(new());
        foreach (var t in Tabs)
        {
            t.Title = Navigation.Clean(t.Title);
            t.Zoom = Math.Clamp(t.Zoom, 0.5, 3);
        }
        if (Tabs.All(t => t.Id != Active))
            Active = Tabs[0].Id;
        Panes = (Panes ?? []).Distinct().Where(id => Tabs.Any(t => t.Id == id)).Take(4).ToList();
        if (Widths == null || Widths.Count != Panes.Count || Widths.Any(d => d <= 0 || d > 100000))
            Widths = [];
        if (Panes.Count < 2 || !Panes.Contains(Active))
            Single();
    }
}
public sealed record Link(string Title, string Url, DateTimeOffset When);
public sealed class Session
{
    public List<Space> Spaces { get; set; } = [new()];
    public int Index
    {
        get; set;
    }
    public string Theme { get; set; } = "System";
    public int SearchPreferencesVersion
    {
        get; set;
    }
    public string Engine { get; set; } = "Google";
    public string NoMusicId { get; set; } = "";
    // A verified local installation is required. Never fetch models at startup.
    public bool AutoNoMusic { get; set; } = true;
    public bool NoMusicLite { get; set; }
    public string HaramBlurId { get; set; } = "";
    // Original / blur / blackout for media already flagged by HaramBlur.
    public int DetectedMediaMode { get; set; }
    public int MediaBlurRadius { get; set; } = 26;
    // Off / blur / hide / block. Keep the original hide preference at 2.
    public int MediaMask
    {
        get; set;
    }
    public bool QuickMotion { get; set; }
    public bool ReduceMotion
    {
        get; set;
    }
    public bool YouTubeProtection { get; set; } = true;
    public bool Quiet { get; set; } = true;
    public BrowserLayout Layout { get; set; } = new();
    public bool SidebarHidden { get; set; }
    public bool CustomStartColor { get; set; }
    public bool CompactControls { get; set; } = true;
    public bool TopTabs
    {
        get; set;
    }
    public bool Folded
    {
        get; set;
    }
    public bool ShieldOn { get; set; } = true;
    public bool Remember
    {
        get; set;
    }
    public bool Restore
    {
        get; set;
    }
    public bool ShowRecent
    {
        get; set;
    }
    public string StartColor { get; set; } = "Plain";
    public bool SimpleStart { get; set; }
    public bool? ShowRibbons { get; set; }
    public List<Link> Shortcuts { get; set; } = [];
    public bool PrivateByDefault { get; set; }
    public int ProfileDefaultsVersion { get; set; }
    [JsonIgnore] public bool ChangedToRegular { get; private set; }
    public void ApplySavedProfileDefaults()
    {
        // Only the old preview default migrates. Later explicit choices survive restarts.
        if (ProfileDefaultsVersion != 0) return;
        ChangedToRegular = PrivateByDefault;
        PrivateByDefault = false;
        ProfileDefaultsVersion = 1;
    }
    public string HomePage { get; set; } = "";
    public bool AskDownloadFolder { get; set; }
    public bool TextFirst
    {
        get; set;
    }
    public bool StrictTracking { get; set; } = true;
    public bool BlockPermissions { get; set; } = true;
    public string ExtensionId { get; set; } = "";
    public string ExtensionEdition { get; set; } = "";
    public Dictionary<string, string> ImportedExtensions { get; set; } = [];
    public int SleepMinutes { get; set; } = 30;
    public List<string> Exceptions { get; set; } = [];
    public List<Link> Bookmarks { get; set; } = [];
    public List<Link> History { get; set; } = [];
    public int WindowWidth { get; set; } = 1230;
    public int WindowHeight { get; set; } = 825;
    public double SideWidth { get; set; } = 232;
    [JsonIgnore] public Space Here => Spaces[Index];
    [JsonIgnore] public IEnumerable<BrowserTab> All => Spaces.SelectMany(s => s.Tabs);
    public void Normalize()
    {
        Spaces = (Spaces ?? []).Where(s => s != null).ToList();
        if (Spaces.Count == 0)
            Spaces.Add(new());
        Index = Math.Clamp(Index, 0, Spaces.Count - 1);
        HashSet<Guid> ids = [];
        foreach (var s in Spaces)
        {
            s.Normalize();
            bool repaired = false;
            foreach (var t in s.Tabs)
                if (t.Id == Guid.Empty || !ids.Add(t.Id))
                {
                    t.Id = Guid.NewGuid();
                    ids.Add(t.Id);
                    repaired = true;
                }
            if (repaired) s.Normalize();
        }
        ProfileDefaultsVersion = Math.Max(ProfileDefaultsVersion, 1);
        Layout ??= new();
        Layout.Normalize();
        if (!Navigation.Web(HomePage)) HomePage = "";
        HaramBlurId ??= "";
        ExtensionId ??= "";
        ExtensionEdition ??= "";
        NoMusicId ??= "";
        ImportedExtensions = (ImportedExtensions ?? [])
            .Where(x => x.Key.Length == 32 && x.Key.All(c => c is >= 'a' and <= 'p')
                && x.Key != ExtensionId && x.Key != NoMusicId && x.Key != HaramBlurId
                && ChromeAddon.ValidKey(x.Value))
            .DistinctBy(x => x.Value).ToDictionary();
        if (DetectedMediaMode is < 0 or > 2)
            DetectedMediaMode = 0;
        if (MediaBlurRadius is not (12 or 26 or 48))
            MediaBlurRadius = 26;
        if (MediaMask is < 0 or > 3)
            MediaMask = 0;
        // Search preference migration must leave the profile's appearance alone.
        if (SearchPreferencesVersion < 2 || Engine == null || !Navigation.Engines.ContainsKey(Engine))
            Engine = "Google";
        SearchPreferencesVersion = Math.Max(SearchPreferencesVersion, 2);
        if (PrivateByDefault)
            Restore = false;
        if (Theme is not ("Light" or "Dark" or "System"))
            Theme = "System";
        if (SleepMinutes is not (0 or 1 or 5 or 15 or 30 or 60))
            SleepMinutes = 30;
        Exceptions = (Exceptions ?? []).Where(h => !string.IsNullOrEmpty(h)).Distinct().ToList();
        if (StartColor is not ("Mist" or "Sage" or "Sand" or "Lilac" or "Plain")) StartColor = "Plain";
        Shortcuts = (Shortcuts ?? []).Where(Valid).DistinctBy(l => l.Url).Take(6)
            .Select(l => l with { Title = Navigation.Clean(l.Title, 50) }).ToList();
        Bookmarks = (Bookmarks ?? []).Where(Valid).ToList();
        History = (History ?? []).Where(Valid).Take(1500).ToList();
        WindowWidth = Math.Clamp(WindowWidth, 700, 7680);
        WindowHeight = Math.Clamp(WindowHeight, 480, 4320);
        SideWidth = Math.Clamp(SideWidth, 160, 440);
    }
    private static bool Valid(Link l) => l != null && l.Title != null && Navigation.Web(l.Url);
    public void Record(BrowserTab t)
    {
        if (!Remember || t.Local || t.Private || !Navigation.Web(t.Url))
            return;
        History.RemoveAll(l => l.Url == t.Url);
        History.Insert(0, new(Navigation.Clean(t.Label), t.Url, DateTimeOffset.Now));
        if (History.Count > 1500)
            History.RemoveRange(1500, History.Count - 1500);
    }
    public void ToggleBookmark(BrowserTab t)
    {
        if (t.Local || !Navigation.Web(t.Url))
            return;
        if (Bookmarks.RemoveAll(b => b.Url == t.Url) == 0)
            Bookmarks.Insert(0, new(Navigation.Clean(t.Label), t.Url, DateTimeOffset.Now));
    }
    public bool Protect(string host) => ShieldOn && host.Length > 0 && !Exceptions.Contains(host);
    public void PrepareBlankTabs()
    {
        if (!PrivateByDefault)
            return;
        foreach (var t in All.Where(t => t.IsBlank && !t.Pinned))
            t.Private = true;
    }
    public void ClearActivity()
    {
        History.Clear();
        Restore = false;
    }
    public void Move(BrowserTab t, Space source, Space destination)
    {
        if (source == destination || !source.Tabs.Contains(t) || !Spaces.Contains(destination))
            return;
        source.Remove(t, PrivateByDefault);
        destination.Tabs.Insert(t.Pinned ? destination.Tabs.TakeWhile(x => x.Pinned).Count() : destination.Tabs.Count, t);
        destination.Select(t);
    }
    public void MergeSpace(Space source, Space destination)
    {
        if (source == destination || !Spaces.Contains(destination) || !Spaces.Contains(source))
            return;
        destination.Tabs.AddRange(source.Tabs);
        destination.Tabs = destination.Tabs.OrderByDescending(t => t.Pinned).ToList();
        Spaces.Remove(source);
        Index = Spaces.IndexOf(destination);
    }
    public byte[] Snapshot()
    {
        var safe = (Session)MemberwiseClone();
        safe.Spaces = [];
        foreach (var s in Spaces)
        {
            var tabs = s.Tabs.Where(t => !t.Local && !t.Private && (Restore && !PrivateByDefault || t.Pinned)).ToList();
            var paneIds = s.Panes.Where(id => tabs.Any(t => t.Id == id)).ToList();
            var a = tabs.Exists(t => t.Id == s.Active) ? s.Active : paneIds.FirstOrDefault();
            safe.Spaces.Add(new Space { Name = s.Name, Tint = s.Tint, Tabs = tabs, Active = a, Panes = paneIds, Widths = s.Widths });
        }
        return JsonSerializer.SerializeToUtf8Bytes(safe);
    }
}
public sealed class SessionStore(string root)
{
    readonly string file = Path.Combine(root, "session.json");
    byte[]? savedDigest;
    DateTime savedAt;
    public bool Recovered
    {
        get; private set;
    }
    public Session Load()
    {
        foreach (var f in new[] { file, file + ".bak" })
        {
            if (!File.Exists(f))
                continue;
            try
            {
                var s = JsonSerializer.Deserialize<Session>(File.ReadAllBytes(f)) ?? throw new JsonException();
                s.ApplySavedProfileDefaults();
                s.Normalize();
                return s;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or ArgumentException) { Recovered = true; }
        }
        Session blank = new();
        blank.Normalize();
        return blank;
    }
    public void Save(Session state, bool clearBackup = false)
    {
        // With history and restore off, many navigation and selection events have
        // identical snapshots. Skip those disk writes without keeping another
        // copy of the user's session. Always perform explicit clears and repairs.
        var payload = state.Snapshot();
        var digest = System.Security.Cryptography.SHA256.HashData(payload);
        if (!clearBackup && !Recovered && savedDigest != null && digest.AsSpan().SequenceEqual(savedDigest) &&
            File.Exists(file) && File.GetLastWriteTimeUtc(file) == savedAt) return;
        Directory.CreateDirectory(root);
        string tmp = file + ".new";
        File.WriteAllBytes(tmp, payload);
        if (File.Exists(file) && !Recovered && !clearBackup)
            File.Replace(tmp, file, file + ".bak");
        else
            File.Move(tmp, file, true);
        if (clearBackup || Recovered)
            File.Copy(file, file + ".bak", true);
        savedAt = File.GetLastWriteTimeUtc(file);
        savedDigest = digest;
        Recovered = false;
    }
}
