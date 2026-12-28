using System.Text.Json;

namespace Sift;

public sealed record LocalProfile(Guid Id, string Name, int Color, bool Archived = false);

/// Only display names, colors and IDs are shared. Each profile has a separate
/// WebView2 user data folder and a separate session store. Names never form paths.
public sealed class ProfileBook
{
    readonly string root;
    string FileName => Path.Combine(root, "profiles.json");
    public sealed record Catalog(List<LocalProfile> Profiles, Guid DefaultId);
    Catalog catalog;
    public IEnumerable<LocalProfile> Available => catalog.Profiles.Where(p => !p.Archived);
    public IEnumerable<LocalProfile> Archived => catalog.Profiles.Where(p => p.Archived);
    public LocalProfile Default => Available.FirstOrDefault(p => p.Id == catalog.DefaultId) ?? Available.First();
    public LocalProfile ById(Guid id) => catalog.Profiles.Single(p => p.Id == id);
    public string DirectoryFor(Guid id) => Path.Combine(root, "Profiles", id.ToString("N"));
    public string WebViewFor(Guid id) => Path.Combine(DirectoryFor(id), "WebView");
    public SessionStore StoreFor(Guid id) => new(DirectoryFor(id));
    public ProfileBook(string folder)
    {
        root = Path.GetFullPath(folder);
        Directory.CreateDirectory(root);
        catalog = Read(FileName) ?? Read(FileName + ".bak") ?? new([new(Guid.Empty, "Main", 0)], Guid.Empty);
    }

    static Catalog? Read(string file)
    {
        if (!File.Exists(file))
            return null;
        try
        {
            var saved = JsonSerializer.Deserialize<Catalog>(File.ReadAllBytes(file));
            if (saved?.Profiles == null || saved.Profiles.Count == 0)
                return null;
            var unique = new HashSet<Guid>();
            var result = new List<LocalProfile>();
            foreach (var p in saved.Profiles)
            {
                if (p == null || !unique.Add(p.Id))
                    continue;
                var safe = Navigation.Clean(p.Name, 32);
                result.Add(p with
                {
                    Name = safe == "" ? "Profile" : safe,
                    Color = Math.Clamp(p.Color, 0, 5)
                });
            }
            if (!result.Any(p => !p.Archived))
                return null;
            return saved with
            {
                Profiles = result
            };
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    void Commit(Catalog next)
    {
        if (next.Profiles.All(p => p.Archived))
            throw new InvalidOperationException("Keep at least one profile available.");
        if (!next.Profiles.Any(p => p.Id == next.DefaultId && !p.Archived))
            next = next with
            {
                DefaultId = next.Profiles.First(p => !p.Archived).Id
            };
        var path = FileName + ".new";
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(next));
        if (File.Exists(FileName))
            File.Replace(path, FileName, FileName + ".bak");
        else
            File.Move(path, FileName);
        catalog = next;
    }

    public LocalProfile Save(Guid? id, string value, int color)
    {
        string label = Navigation.Clean(value, 32);
        if (label.Length == 0)
            throw new ArgumentException("Enter a profile name.");
        if (catalog.Profiles.Any(p => p.Id != id && string.Equals(p.Name, label, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("This name is already used. Try another name.");
        var updated = new List<LocalProfile>(catalog.Profiles);
        LocalProfile profile;
        if (id is Guid existing)
        {
            var old = ById(existing);
            profile = old with
            {
                Name = label,
                Color = Math.Clamp(color, 0, 5)
            };
            updated[updated.IndexOf(old)] = profile;
        }
        else
        {
            profile = new(Guid.NewGuid(), label, Math.Clamp(color, 0, 5));
            updated.Add(profile);
        }
        Directory.CreateDirectory(DirectoryFor(profile.Id));
        Commit(catalog with
        {
            Profiles = updated
        });
        return profile;
    }
    public void MakeDefault(Guid id)
    {
        if (!ById(id).Archived)
            Commit(catalog with
            {
                DefaultId = id
            });
    }
    public void Archive(Guid id, bool archive)
    {
        var old = ById(id);
        var updated = catalog.Profiles.Select(p => p == old ? p with { Archived = archive } : p).ToList();
        Commit(catalog with
        {
            Profiles = updated
        });
    }
}
