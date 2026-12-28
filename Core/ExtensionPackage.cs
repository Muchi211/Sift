using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Sift;

/// A fixed official release. No remote manifest supplies the destination,
/// hash or version. Extension code is never added to the Sift executable.
public sealed class ExtensionPackage
{
    public string Name
    {
        get;
    }
    public string Version
    {
        get;
    }
    public int Manifest
    {
        get;
    }
    public Uri Download
    {
        get;
    }
    public int Size
    {
        get;
    }
    public string Sha256
    {
        get;
    }
    readonly string archiveFolder;

    ExtensionPackage(string name, string version, int manifest, string link, int size, string sha, string root)
    {
        Name = name;
        Version = version;
        Manifest = manifest;
        Download = new Uri(link);
        Size = size;
        Sha256 = sha;
        archiveFolder = root;
    }
    public static ExtensionPackage Classic
    {
        get;
    } = new("uBlock Origin", "1.78.2", 2,
        "https://github.com/gorhill/uBlock/releases/download/1.78.2/uBlock0_1.78.2.chromium.zip",
        4523647, "2473A5C2DEA1258DF5E509A0AE952D605C970CEAA22170E9E6E3E01FD97A8863", "uBlock0.chromium");
    // Offered separately. A failed Classic install never switches editions.
    public static ExtensionPackage Lite
    {
        get;
    } = new("uBlock Origin Lite", "2026.1223.54", 3,
        "https://github.com/uBlockOrigin/uBOL-home/releases/download/2026.1223.54/uBOLite_2026.1223.54.edge.zip",
        9376302, "AAFC18859C7945EB4D1C93D6833C2E8F97A9328867B6DC0105EFF4CD9235BEF7", "");

    public async Task<byte[]> FetchAsync(CancellationToken cancellation)
    {
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false, UseDefaultCredentials = false, MaxAutomaticRedirections = 4 })
        {
            Timeout = TimeSpan.FromSeconds(60),
            MaxResponseContentBufferSize = Size + 1
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Sift/0.2");
        byte[] raw = await client.GetByteArrayAsync(Download, cancellation);
        Verify(raw);
        return raw;
    }

    public void Verify(byte[] bytes)
    {
        if (bytes.Length != Size || Convert.ToHexString(SHA256.HashData(bytes)) != Sha256)
            throw new InvalidDataException("The official release checksum did not match. Nothing was activated.");
    }
    public string Extract(byte[] bytes, string profileDirectory)
    {
        Verify(bytes);
        // Never merge untrusted files into a previously loaded extension directory.
        string parent = Path.GetFullPath(Path.Combine(profileDirectory, "Extensions"));
        Directory.CreateDirectory(parent);
        if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Use a local extension directory.");
        string staging = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
        if (zip.Entries.Count > 2000 || zip.Entries.Sum(z => z.Length) > 64 * 1024 * 1024)
            throw new InvalidDataException("Unexpected extension size.");
        foreach (var entry in zip.Entries)
        {
            string name = entry.FullName;
            if (name.Contains(':') || name.Contains('\\') || name.StartsWith('/') ||
               name.Split('/').Any(x => x == ".." || x == ".") || ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
                throw new InvalidDataException("Invalid name in extension archive.");
        }
        zip.ExtractToDirectory(staging, overwriteFiles: false);
        string folder = Path.Combine(staging, archiveFolder);
        var manifest = Path.Combine(folder, "manifest.json");
        using var info = JsonDocument.Parse(File.ReadAllText(manifest));
        if (info.RootElement.GetProperty("manifest_version").GetInt32() != Manifest ||
           info.RootElement.GetProperty("version").GetString() != Version ||
           !File.Exists(Path.Combine(folder, "dashboard.html")) || !File.Exists(Path.Combine(folder, "LICENSE.txt")))
            throw new InvalidDataException("This release has an unexpected manifest.");
        return folder;
    }
}
