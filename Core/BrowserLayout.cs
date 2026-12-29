namespace Sift;

// Null means use the browser's automatic choices. Empty keeps an area clear.
// Only commands in the local catalogue can appear in a saved layout.
public sealed record BrowserLayout
{
    public List<string>? Toolbar { get; set; }
    public List<string>? Footer { get; set; }
    public List<string>? Start { get; set; }
    public string NewTab { get; set; } = "After";
    public bool SideRight { get; set; }
    public string StartPosition { get; set; } = "Center";
    public bool StartIcons { get; set; }

    public static IReadOnlyList<string> Allowed(string area) => area switch
    {
        "Toolbar" => ["new", "private", "search", "settings", "nomusic", "blur", "full", "passwords", "home", "downloads", "extensions", "profiles",
            "bookmarks", "history", "open", "split", "spaces", "theme", "sidebar", "back", "forward",
            "reload", "address", "bookmark", "shield"],
        "Tabs" => ["new", "private", "search", "settings", "nomusic", "blur", "full", "passwords", "spaces", "layout", "downloads", "extensions",
            "profiles", "bookmarks", "history", "open", "split", "theme", "home"],
        "Start" => ["new", "private", "search", "settings", "nomusic", "blur", "full", "passwords", "downloads", "extensions", "profiles", "bookmarks",
            "history", "open", "spaces", "split", "theme"],
        _ => []
    };
    public static int Limit(string area) => area switch { "Toolbar" => 13, "Tabs" => 4, "Start" => 6, _ => 0 };
    public IReadOnlyList<string> Items(string area, bool quiet) => area switch
    {
        "Toolbar" => Toolbar ?? (quiet
            ? ["sidebar", "back", "forward", "reload", "address", "shield", "downloads", "extensions"]
            : ["sidebar", "back", "forward", "reload", "home", "address", "bookmark", "shield", "downloads", "extensions", "theme", "profiles"]),
        "Tabs" => Footer ?? ["settings", "search", "spaces", "layout"],
        "Start" => Start ?? (quiet ? ["bookmarks", "history", "downloads", "open"] : ["open", "bookmarks", "downloads"]),
        _ => []
    };

    public BrowserLayout WithItems(string area, List<string>? items) => area switch
    {
        "Toolbar" => this with { Toolbar = items },
        "Tabs" => this with { Footer = items },
        "Start" => this with { Start = items },
        _ => this
    };

    // 'gap' is measured against the original row, before taking an item out.
    // This lets the drop marker and keyboard controls share insertion semantics.
    public BrowserLayout Place(string area, bool quiet, string id, int gap)
    {
        if (!Allowed(area).Contains(id)) return this;
        var items = Items(area, quiet).ToList();
        int old = items.IndexOf(id);
        if (gap < 0)
        {
            if (id == "address" || old < 0) return this;
            items.RemoveAt(old);
        }
        else
        {
            gap = Math.Min(gap, items.Count);
            if (old >= 0)
            {
                if (gap == old || gap == old + 1) return this;
                items.RemoveAt(old);
                if (old < gap) gap--;
            }
            if (items.Count >= Limit(area)) return this;
            items.Insert(gap, id);
        }
        return WithItems(area, items);
    }

    public BrowserLayout Replace(string area, bool quiet, string id, string target)
    {
        if (target == "address" || !Allowed(area).Contains(id)) return this;
        var items = Items(area, quiet).ToList();
        int index = items.IndexOf(target);
        if (index < 0 || items.Contains(id)) return this;
        items[index] = id;
        return WithItems(area, items);
    }

    public void Normalize()
    {
        static List<string>? Clean(string area, List<string>? items)
        {
            if (items == null) return null;
            var allowed = Allowed(area);
            var result = items.Where(allowed.Contains).Distinct().Take(Limit(area)).ToList();
            if (area == "Toolbar" && !result.Contains("address"))
            {
                if (result.Count == Limit(area)) result.RemoveAt(result.Count - 1);
                result.Insert(Math.Min(result.Count, 4), "address");
            }
            return result;
        }
        Toolbar = Clean("Toolbar", Toolbar);
        Footer = Clean("Tabs", Footer);
        Start = Clean("Start", Start);
        if (NewTab is not ("Before" or "Fixed" or "After")) NewTab = "After";
        if (StartPosition is not ("Upper" or "Center" or "Lower")) StartPosition = "Center";
    }
}
