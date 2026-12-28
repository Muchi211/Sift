using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Sift;

public sealed record UpdateInfo(string Version, long Bytes, string Sha256, string Signature);

public static class SiftUpdate
{
    public const string Repo = "https://github.com/Muchi211/Sift";
    public const string Latest = Repo + "/releases/latest";
    public const string SignIn = "https://github.com/login?return_to=https%3A%2F%2Fgithub.com%2FMuchi211%2FSift%2Freleases%2Flatest";
    const string RepositoryId = "1515055408";
    // Accept only the requested HTTPS release or GitHub's download for this repository.
    // A matching URL alone is never sufficient to run an installer.
    public static bool IsReleaseAsset(string address, Version expected)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var u) || u.Scheme != "https" || !u.IsDefaultPort ||
           u.UserInfo.Length != 0 || u.Fragment.Length != 0)
            return false;
        if (u.Host == "github.com")
            return u.GetLeftPart(UriPartial.Path).Equals(Download(expected), StringComparison.Ordinal);
        return u.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com"
            && u.AbsolutePath.StartsWith("/github-production-release-asset/" + RepositoryId + "/", StringComparison.Ordinal);
    }
    public static bool IsSetupName(string name)
    {
        const string prefix = "Sift-Setup-", suffix = "-x64.zip";
        return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
            name.Length > prefix.Length + suffix.Length && Parse(name[prefix.Length..^suffix.Length]) != null;
    }
    public static bool IsCheckPage(string url) =>
        url == Latest || FromReleasePage(url) != null;
    public static bool IsGitHubLogin(string address)
        => Uri.TryCreate(address, UriKind.Absolute, out var u) && u.Scheme == "https" && u.IsDefaultPort &&
            u.Host == "github.com" && u.UserInfo == "" && u.AbsolutePath is "/login" or "/session";
    public const string Installer = "Sift-Windows-x64.msi";
    public const string Metadata = "Sift-update.json";
    const long Limit = 250L * 1024 * 1024;

    public static Version? FromReleasePage(string url)
    {
        const string prefix = Repo + "/releases/tag/v";
        if (!url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return null;
        return Parse(url[prefix.Length..]);
    }
    static Version? Parse(string text)
    {
        if (!Version.TryParse(text, out var v) || v.Build < 0 || v.Revision >= 0 || v.ToString(3) != text ||
           v.Major > 255 || v.Minor > 255 || v.Build > 65535)
            return null;
        return v;
    }
    public static string Download(Version release) => Repo + "/releases/download/v" + release.ToString(3) + "/Sift-Setup-" + release.ToString(3) + "-x64.zip";
    static InvalidDataException Invalid() => new("This is not a verified Sift update for Windows x64.");
    static void Require(bool test)
    {
        if (!test)
            throw Invalid();
    }
    static UpdateInfo Read(ZipArchive zip)
    {
        Require(zip.Entries.Count <= 128);
        Require(zip.Entries.Count(e => string.Equals(e.FullName, Metadata, StringComparison.OrdinalIgnoreCase)) == 1);
        Require(zip.Entries.Count(e => string.Equals(e.FullName, Installer, StringComparison.OrdinalIgnoreCase)) == 1);
        var entry = zip.GetEntry(Metadata) ?? throw Invalid();
        Require(entry.Length is > 0 and <= 2048);
        using var input = entry.Open();
        var raw = new byte[(int)entry.Length];
        input.ReadExactly(raw);
        Require(input.ReadByte() == -1);
        var info = JsonSerializer.Deserialize<UpdateInfo>(raw) ?? throw Invalid();
        Require(info.Bytes > 0 && info.Bytes < Limit && info.Sha256?.Length == 64 && info.Signature?.Length == 88 && Parse(info.Version) != null);
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(NoMusic.Resource("UpdateKey.txt").Trim()), out _);
        var message = Encoding.UTF8.GetBytes(FormattableString.Invariant($"SiftWindows-x64\n{info.Version}\n{info.Bytes}\n{info.Sha256}"));
        Require(key.VerifyData(message, Convert.FromBase64String(info.Signature!), HashAlgorithmName.SHA256));
        return info;
    }
    // Only the two exact filenames are read. No archive path or release-provided command is used.
    public static Version Verify(string zipPath, Version current, string? stagingRoot = null)
    {
        using var file = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        Require(file.Length is > 0 and < Limit);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        var info = Read(zip);
        var version = Version.Parse(info.Version);
        var entry = zip.GetEntry(Installer) ?? throw Invalid();
        Require(entry.Length == info.Bytes);
        if (stagingRoot != null)
            Require(version > current);
        using var input = entry.Open();
        // Hash and copy from the same open stream into a fresh, private directory.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var output = stagingRoot == null ? Stream.Null : new FileStream(Path.Combine(stagingRoot, Installer), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[128 * 1024];
        long remaining = info.Bytes;
        while (remaining > 0)
        {
            int n = input.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            Require(n > 0);
            hash.AppendData(buffer, 0, n);
            output.Write(buffer, 0, n);
            remaining -= n;
        }
        Require(input.ReadByte() == -1 && Convert.ToHexString(hash.GetHashAndReset()) == info.Sha256);
        return version;
    }
    public static string Stage(string zipPath, Version current, Version expected, string updateRoot)
        => StageForRestart(zipPath, current, expected, updateRoot).Path;
    public static (string Path, string Sha256) StageForRestart(string zipPath, Version current, Version expected, string updateRoot)
    {
        using var locked = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        Require(locked.Length is > 0 and < Limit);
        using var package = new ZipArchive(locked, ZipArchiveMode.Read);
        var signed = Read(package);
        Require(expected > current);
        string temp = Path.Combine(updateRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string path = Path.Combine(temp, Installer);
        try
        {
            Require(Verify(zipPath, current, temp) == expected);
            return (path, signed.Sha256);
        }
        catch
        {
            if (File.Exists(path))
                File.Delete(path);
            throw;
        }
    }
}
