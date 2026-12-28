using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Sift;

// Trusted paths and checksums are built into Sift. The archive provides only bytes.
// Store the two extensions separately so that neither sees the other's resources.
internal sealed class VerifiedAddon(string Name, string Revision, string Version, string Url,
    int Limit, int MaxFile, Dictionary<string, string> Expected, string? BuiltScript = null)
{
    readonly string Prefix = Name + "-" + Revision + "/";
    public string Folder(string profile) => Path.Combine(profile, Name, Revision);
    public bool Available(string profile) => File.Exists(Path.Combine(Folder(profile), "manifest.json"));

    byte[] Verified(string file, byte[] contents)
    {
        if (!Expected.TryGetValue(file, out var expected) || Convert.ToHexString(SHA256.HashData(contents)) != expected)
            throw new InvalidDataException("The files do not match the verified revision.");
        return contents;
    }
    void CheckLocal(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Use a local folder.");
    }
    public byte[] Read(string directory, string key)
    {
        var path = Path.Combine(directory, key);
        CheckLocal(directory);
        CheckLocal(Path.GetDirectoryName(path)!);
        CheckLocal(path);
        if (new FileInfo(path).Length > MaxFile)
            throw new InvalidDataException("Unexpected file length.");
        return Verified(key, File.ReadAllBytes(path));
    }
    public void CheckFiles(string folder)
    {
        CheckLocal(folder);
        void Walk(string dir)
        {
            foreach (var item in Directory.EnumerateFileSystemEntries(dir))
            {
                CheckLocal(item);
                string key = Path.GetRelativePath(folder, item).Replace(Path.DirectorySeparatorChar, '/');
                if (Directory.Exists(item) && Expected.Keys.Any(name => name.StartsWith(key + "/", StringComparison.Ordinal)))
                    Walk(item);
                else if (!Expected.ContainsKey(key) || !File.Exists(item))
                    throw new InvalidDataException("Unexpected extension component.");
            }
        }
        Walk(folder);
        foreach (var key in Expected.Keys)
            Read(folder, key);
    }
    public async Task<byte[]> Fetch(CancellationToken token)
    {
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false, UseDefaultCredentials = false, AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(60),
            MaxResponseContentBufferSize = Limit
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Sift/0.2");
        return await client.GetByteArrayAsync(Url, token);
    }

    public string Import(byte[] archive, string profile)
    {
        if (archive.Length > Limit)
            throw new InvalidDataException("Unexpected archive size.");
        using var zip = new ZipArchive(new MemoryStream(archive, false), ZipArchiveMode.Read);
        if (zip.Entries.Count > 160)
            throw new InvalidDataException("Unexpected extension package.");
        var entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var e in zip.Entries)
        {
            // Ignore repository-only files such as tests and compiler sources.
            if (!e.FullName.StartsWith(Prefix, StringComparison.Ordinal))
                continue;
            string name = e.FullName[Prefix.Length..];
            if (!Expected.ContainsKey(name) || name == BuiltScript)
                continue;
            total += e.Length;
            if (total > Limit || e.Length > MaxFile || entries.ContainsKey(name) || ((e.ExternalAttributes >> 16) & 0xf000) == 0xa000)
                throw new InvalidDataException("Unexpected extension file.");
            using var input = e.Open();
            byte[] buffer = new byte[checked((int)e.Length)];
            input.ReadExactly(buffer);
            if (input.ReadByte() != -1)
                throw new InvalidDataException("Unexpected content length.");
            entries.Add(name, Verified(name, buffer));
        }
        if (BuiltScript != null)
        {
            string file = Path.Combine(AppContext.BaseDirectory, "AddOns", Name, BuiltScript);
            if (new FileInfo(file).Length > MaxFile)
                throw new InvalidDataException("Unexpected bundle size.");
            entries.Add(BuiltScript, Verified(BuiltScript, File.ReadAllBytes(file)));
        }
        if (entries.Count != Expected.Count)
            throw new InvalidDataException("Missing required files.");
        using var manifest = JsonDocument.Parse(entries["manifest.json"]);
        if (manifest.RootElement.GetProperty("version").GetString() != Version ||
            manifest.RootElement.GetProperty("manifest_version").GetInt32() != 3)
            throw new InvalidDataException("Unexpected version.");
        var final = Folder(profile);
        var parent = Path.GetDirectoryName(final)!;
        Directory.CreateDirectory(parent);
        CheckLocal(parent);
        if (Directory.Exists(final))
        {
            CheckFiles(final);
            return final;
        }
        var staging = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        foreach (var key in Expected.Keys)
        {
            var path = Path.Combine(staging, key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(entries[key]);
        }
        CheckFiles(staging);
        Directory.Move(staging, final);
        return final;
    }
}
