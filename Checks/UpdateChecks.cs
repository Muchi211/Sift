using System.IO.Compression;
using System.Text.Json;
using Sift;

internal static class UpdateChecks
{
    public static void Run(string source, string dir, Action<string, bool> check)
    {
        var older = new Version(0, 1, 0);
        Version version = SiftUpdate.Verify(source, older);
        Directory.CreateDirectory(dir);
        using var original = ZipFile.OpenRead(source);
        var signed = original.GetEntry(SiftUpdate.Metadata)!;
        using var input = signed.Open();
        var info = JsonSerializer.Deserialize<UpdateInfo>(input)!;
        check("Release signed by the configured release identity", version == Version.Parse(info.Version));
        bool Reject(Action operation)
        {
            try
            {
                operation();
                return false;
            }
            catch (InvalidDataException) { return true; }
        }
        check("Same release cannot be installed again", Reject(() => SiftUpdate.Stage(source, version, version, dir)));
        check("Downgrade blocked", Reject(() => SiftUpdate.Stage(source, new Version(255, 0, 0), version, dir)));
        check("Wrong target version blocked", Reject(() => SiftUpdate.Stage(source, older, new Version(254, 1, 1), dir)));
        string staged = SiftUpdate.Stage(source, older, version, dir);
        using (var file = File.OpenRead(staged))
            check("Installer staged intact, never launched", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file)) == info.Sha256);
        void Tamper(string scenario, UpdateInfo manifest, bool duplicate = false)
        {
            string path = Path.Combine(dir, Guid.NewGuid() + ".zip");
            using (var output = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var data = output.CreateEntry(SiftUpdate.Metadata).Open())
                    JsonSerializer.Serialize(data, manifest);
                if (duplicate)
                    output.CreateEntry(SiftUpdate.Metadata);
                using var payload = output.CreateEntry(SiftUpdate.Installer, CompressionLevel.NoCompression).Open();
                using var originalBytes = original.GetEntry(SiftUpdate.Installer)!.Open();
                payload.WriteByte((byte)(originalBytes.ReadByte() ^ 1));
                originalBytes.CopyTo(payload);
            }
            check(scenario, Reject(() => SiftUpdate.Stage(path, older, version, dir)));
        }
        Tamper("Reject installer modified at constant length", info);
        Tamper("Reject modified signed version", info with
        {
            Version = "253.1.1"
        });
        Tamper("Reject duplicate metadata", info, true);
        check("No unverified installer left staged", Directory.GetFiles(dir, "*.msi", SearchOption.AllDirectories).Length == 1);
    }
}
