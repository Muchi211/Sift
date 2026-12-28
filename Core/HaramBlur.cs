using System.Text.Json;

namespace Sift;

public static class HaramBlur
{
    public const string Version = "0.2.6";
    public const string Revision = "f47000ef21d2c067e0c0290e96c14968b56d459c";
    public const string Url = "https://codeload.github.com/alganzory/HaramBlur/zip/" + Revision;
    static readonly Dictionary<string, string> Expected = JsonSerializer.Deserialize<Dictionary<string, string>>(NoMusic.Resource("HaramBlur.files.json"))!;
    public static int FileCount => Expected.Count;
    static readonly VerifiedAddon Package = new("HaramBlur", Revision, Version, Url, 34 * 1024 * 1024, 6 * 1024 * 1024, Expected, "dist/content.js");
    public static string Folder(string profile) => Package.Folder(profile);
    public static bool Available(string profile) => Package.Available(profile);
    public static void CheckFiles(string folder) => Package.CheckFiles(folder);
    public static Task<byte[]> Fetch(CancellationToken token) => Package.Fetch(token);
    public static string Import(byte[] archive, string profile) => Package.Import(archive, profile);
}
