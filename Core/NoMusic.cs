using System.Text;
using System.Text.Json;

namespace Sift;

/// Downloads one upstream revision. Only exact, pre-reviewed runtime files
/// are written. No path, hash, model, or command comes from a web page.
public static class NoMusic
{
    public const string Version = "3.1.1";
    public const string Revision = "f1a346a8d3f6d467c44598f031c2cb1d6d2a536f";
    public const string Url = "https://codeload.github.com/mohamedsadiqaguenaou/NoMusic/zip/" + Revision;
    static readonly Dictionary<string, string> Expected = JsonSerializer.Deserialize<Dictionary<string, string>>(Resource("NoMusic.files.json"))!;
    public static int FileCount => Expected.Count;
    public static string Resource(string name)
    {
        using var stream = typeof(NoMusic).Assembly.GetManifestResourceStream("Sift.Core." + name) ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    static readonly VerifiedAddon Package = new("NoMusic", Revision, Version, Url, 8 * 1024 * 1024, 2 * 1024 * 1024, Expected);
    public static string Folder(string profile) => Package.Folder(profile);
    public static bool Available(string profile) => Package.Available(profile);
    public static void CheckFiles(string folder) => Package.CheckFiles(folder);
    public static Task<byte[]> Fetch(CancellationToken token) => Package.Fetch(token);
    public static string Import(byte[] archive, string profile) => Package.Import(archive, profile);
    // The local tab adaptation never gives the page a file path, a host object,
    // microphone access, the user's address history or a native callback.
    public static string Player(string profile, bool lite)
    {
        var folder = Folder(profile);
        var filter = Package.Read(folder, lite ? "assets/fastenhancer_t.wasm" : "assets/fastenhancer_s.wasm");
        var denoiser = Package.Read(folder, "assets/rnnoise.wasm");
        var worklet = Package.Read(folder, "rnnoise-worklet.js");
        return Resource("Player.js").Replace("__NO_MUSIC_INPUTS__", JsonSerializer.Serialize(new
        {
            lite,
            model = Convert.ToBase64String(filter),
            noise = Convert.ToBase64String(denoiser),
            post = Encoding.UTF8.GetString(worklet),
            pre = Resource("Enhance.js")
        }));
    }
}
