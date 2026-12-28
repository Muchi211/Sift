using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Sift;

/// <summary>
/// A local Manifest V3 snapshot. Preparing it never loads code into a browser.
/// Verify immediately before registration, then Keep only on successful install.
/// </summary>
public sealed partial class ChromeAddon : IDisposable
{
    const int MaxEntries = 4096;
    const int MaxFile = 32 * 1024 * 1024;
    const int MaxTotal = 128 * 1024 * 1024;
    const int MaxManifest = 512 * 1024;
    const string ManifestFile = "manifest.json";
    static readonly SearchValues<char> LowerHex = SearchValues.Create("0123456789abcdef");
    static readonly SearchValues<char> UpperHex = SearchValues.Create("0123456789ABCDEF");
    static readonly SearchValues<char> InvalidNameChars = SearchValues.Create("<>:\"/\\|?*");
    readonly string storage;
    bool retained;

    public string FolderKey { get; }
    public string Folder { get; }
    public string Fingerprint => FolderKey[33..];
    public long Bytes { get; }
    public int FileCount { get; }

    ChromeAddon(string storage, string key, Snapshot snapshot, bool installed)
    {
        this.storage = storage;
        retained = installed;
        FolderKey = key;
        Folder = Path.Combine(storage, key);
        FileCount = snapshot.Names.Count;
        Bytes = snapshot.Bytes;
        ReadManifest(snapshot.Names);
    }

    public static bool ValidKey(string? key) =>
        key is { Length: 97 } && key[32] == '.' &&
        !key.AsSpan(0, 32).ContainsAnyExcept(LowerHex) &&
        !key.AsSpan(33).ContainsAnyExcept(UpperHex);

    public static ChromeAddon Prepare(string source, string profileDirectory, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        source = LocalPath(source);
        var storage = Store(profileDirectory, create: true);
        var id = Guid.NewGuid().ToString("N");
        string staging = Path.Combine(storage, id);
        var directory = Directory.Exists(source);
        if (directory && staging.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose only the unpacked extension folder.");
        if (!directory && !source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose an unpacked extension folder or a ZIP archive.");

        Directory.CreateDirectory(staging);
        try
        {
            var snapshot = directory ? ReadFolder(source, staging, token) : ReadZip(source, staging, token);
            token.ThrowIfCancellationRequested();
            var key = id + "." + snapshot.Hash;
            var folder = Path.Combine(storage, key);
            Directory.Move(staging, folder);
            staging = folder;
            var result = new ChromeAddon(storage, key, snapshot, false);
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch
        {
            RollBack(storage, staging);
            throw;
        }
    }

    public static ChromeAddon Load(string profileDirectory, string folderKey)
    {
        ValidateKey(folderKey);
        string storage = Store(profileDirectory);
        var snapshot = VerifiedSnapshot(storage, folderKey);
        return new ChromeAddon(storage, folderKey, snapshot, true);
    }

    public void Verify() => VerifiedSnapshot(storage, FolderKey);
    public void Keep() => retained = true;

    public void Dispose()
    {
        if (!retained)
        {
            RollBack(storage, Folder);
            retained = true;
        }
    }

    public static void Remove(string profileDirectory, string folderKey)
    {
        ValidateKey(folderKey);
        try
        {
            string storage = Store(profileDirectory);
            DeleteSnapshot(storage, Path.Combine(storage, folderKey));
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException) { }
    }

    static void ValidateKey(string key)
    {
        if (!ValidKey(key))
            throw new InvalidDataException("This extension has no valid installation record.");
    }

    static Snapshot VerifiedSnapshot(string storage, string key)
    {
        var snapshot = ReadFolder(LocalPath(Path.Combine(storage, key)), null, default);
        if (snapshot.Hash != key[33..])
            throw new InvalidDataException("The extension files changed. Remove it and review a fresh copy.");
        return snapshot;
    }

    static void RollBack(string storage, string folder)
    {
        try { DeleteSnapshot(storage, folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
    }

    static void DeleteSnapshot(string storage, string folder)
    {
        // Only the generated direct child of this profile's managed folder is deletable.
        string path = LocalPath(folder);
        if (Path.GetDirectoryName(path) != storage)
            throw new InvalidDataException("Invalid extension directory.");
        Directory.Delete(path, recursive: true);
    }

    static string Store(string profileDirectory, bool create = false) =>
        LocalPath(Path.Combine(LocalPath(profileDirectory, create), "ChromeImports"), create);

    static string LocalPath(string path, bool create = false)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith('\\') || path.StartsWith("//", StringComparison.Ordinal))
            throw new InvalidDataException("Choose a folder or ZIP on a local drive.");
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string root = Path.GetPathRoot(full)!;
        if (root == full || OperatingSystem.IsWindows() && new DriveInfo(root).DriveType == DriveType.Network)
            throw new InvalidDataException("Choose a folder or ZIP on a local drive.");

        string current = root;
        foreach (string part in full[root.Length..].Split(Path.DirectorySeparatorChar))
        {
            CheckName(part);
            current = Path.Combine(current, part);
            if (create && !Directory.Exists(current))
                Directory.CreateDirectory(current);
            CheckAttributes(File.GetAttributes(current));
        }
        return full;
    }

    static void CheckAttributes(FileAttributes attributes)
    {
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device)) != 0)
            throw new InvalidDataException("Links, devices and online-only files are not allowed in extensions.");
    }

    static bool UnsafeChar(char c) => char.IsControl(c) || c is '\u2028' or '\u2029' ||
        char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;

    static void CheckName(string part)
    {
        if (part.Length is 0 or > 255 || part.EndsWith('.') || part.EndsWith(' ') || part.Contains('\ufffd') ||
            part.AsSpan().ContainsAny(InvalidNameChars) || part.Any(UnsafeChar))
            throw new InvalidDataException("Unsafe file name in extension package.");

        var stem = part.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
            && "0123456789¹²³".Contains(stem[3]))
            throw new InvalidDataException("Windows device names are not allowed.");
    }

    static void CheckRelative(string path)
    {
        if (path.Length > 512)
            throw new InvalidDataException("An extension file path is too long.");
        var parts = path.Split('/');
        if (parts.Length > 24 || parts.Any(part => part.StartsWith('.')))
            throw new InvalidDataException("Choose a built extension without hidden files or nested projects.");
        foreach (var part in parts)
            CheckName(part);
    }

    static readonly HashSet<string> ForbiddenFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".dll", ".sys", ".msi", ".msp", ".msix", ".appx", ".scr", ".cpl", ".ocx",
        ".pif", ".lnk", ".url", ".scf", ".hta", ".cmd", ".bat", ".ps1", ".psm1", ".reg", ".vbs",
        ".vbe", ".wsf", ".wsh", ".wsc", ".jse", ".jar", ".sh", ".node", ".so", ".dylib", ".apk", ".crx",
        ".msixbundle", ".appxbundle", ".appref-ms", ".application", ".inf", ".sct", ".xll", ".jnlp",
        ".psd1", ".py", ".pyw", ".pyc", ".pl", ".rb", ".command", ".desktop", ".bash", ".zsh",
        ".key", ".pem", ".pfx", ".p12", ".zip", ".7z", ".rar", ".iso", ".dmg", ".vhd", ".vhdx"
    };

    sealed record Entry(string Path, long Size, Func<Stream> Open, uint? Crc = null);
    sealed record Snapshot(HashSet<string> Names, long Bytes, string Hash);

    static Snapshot ReadFolder(string source, string? target, CancellationToken token)
    {
        var files = new List<Entry>();
        int count = 0;
        Stream OpenFile(string path)
        {
            // Re-check the local tree as files are opened. The absolute drive and
            // profile ancestors were already checked once at the import boundary.
            for (string? current = path; current != null; current = Path.GetDirectoryName(current))
            {
                CheckAttributes(File.GetAttributes(current));
                if (current == source)
                    return File.OpenRead(path);
            }
            throw new InvalidDataException("An extension file is outside the selected folder.");
        }
        void Walk(DirectoryInfo directory, string prefix)
        {
            foreach (var item in directory.EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if (++count > MaxEntries)
                    throw new InvalidDataException("The extension contains too many files or folders.");
                CheckAttributes(item.Attributes);
                var name = prefix + item.Name;
                CheckRelative(name);
                if (item is DirectoryInfo subfolder)
                    Walk(subfolder, name + "/");
                else
                    files.Add(new Entry(name, ((FileInfo)item).Length, () => OpenFile(item.FullName)));
            }
        }
        Walk(new DirectoryInfo(source), "");
        return Transfer(files, target, token);
    }

    static Snapshot ReadZip(string source, string target, CancellationToken token)
    {
        using var stream = File.OpenRead(source);
        CheckZipSize(stream);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        if (zip.Entries.Count > MaxEntries)
            throw new InvalidDataException("The extension ZIP contains too many entries.");

        var files = new List<Entry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var name = entry.FullName;
            bool directory = name.EndsWith('/');
            if (directory)
                name = name[..^1];
            CheckRelative(name);
            CheckAttributes((FileAttributes)entry.ExternalAttributes);
            int kind = (entry.ExternalAttributes >> 16) & 0xf000;
            if (entry.IsEncrypted || !seen.Add(name) || directory && entry.Length != 0 ||
                kind != 0 && kind != (directory ? 0x4000 : 0x8000))
                throw new InvalidDataException("The ZIP has an encrypted, duplicate or unsupported entry.");
            if (!directory)
                files.Add(new Entry(name, entry.Length, entry.Open, entry.Crc32));
        }

        // Accept the common release layout with one enclosing directory.
        int slash = files.Count == 0 ? -1 : files[0].Path.IndexOf('/');
        if (slash >= 0)
        {
            string prefix = files[0].Path[..(slash + 1)];
            if (files.All(f => f.Path.StartsWith(prefix, StringComparison.Ordinal)))
                files = files.ConvertAll(f => f with { Path = f.Path[prefix.Length..] });
        }
        return Transfer(files, target, token);
    }

    // ZipArchive materializes the entire central directory when Entries is read.
    // Bound that allocation first. Split archives and ZIP64 are outside our limits.
    static void CheckZipSize(Stream stream)
    {
        if (stream.Length > MaxTotal)
            throw new InvalidDataException("The extension ZIP exceeds 128 MB.");
        const int endSize = 22;
        byte[] tail = new byte[Math.Min(stream.Length, endSize + ushort.MaxValue)];
        stream.Seek(-tail.Length, SeekOrigin.End);
        stream.ReadExactly(tail);
        stream.Position = 0;
        int end = tail.AsSpan().LastIndexOf("PK\u0005\u0006"u8);
        if (end < 0 || end + endSize > tail.Length)
            throw new InvalidDataException("Choose a complete extension ZIP.");
        var info = tail.AsSpan(end);
        int entries = BinaryPrimitives.ReadUInt16LittleEndian(info[10..]);
        long size = BinaryPrimitives.ReadUInt32LittleEndian(info[12..]);
        long offset = BinaryPrimitives.ReadUInt32LittleEndian(info[16..]);
        if (BinaryPrimitives.ReadUInt32LittleEndian(info[4..]) != 0 ||
            entries != BinaryPrimitives.ReadUInt16LittleEndian(info[8..]) || entries > MaxEntries ||
            size > 4 * 1024 * 1024 || size + offset != stream.Length - info.Length ||
            endSize + BinaryPrimitives.ReadUInt16LittleEndian(info[20..]) != info.Length)
            throw new InvalidDataException("Choose one standard ZIP with up to 4,096 entries.");
    }

    // ZipArchive exposes the expected CRC32 but does not check it when reading.
    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(item =>
    {
        uint value = (uint)item;
        for (int i = 0; i < 8; i++)
            value = (value >> 1) ^ ((value & 1) == 0 ? 0 : 0xEDB88320u);
        return value;
    }).ToArray();

    static Snapshot Transfer(List<Entry> files, string? target, CancellationToken token)
    {
        if (!files.Any(f => f.Path == ManifestFile) ||
            files.Count(f => Path.GetFileName(f.Path).Equals(ManifestFile, StringComparison.OrdinalIgnoreCase)) != 1)
            throw new InvalidDataException("Choose one built extension with manifest.json at its root.");

        long bytes = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (!names.Add(file.Path) || folders.Contains(file.Path) || ForbiddenFiles.Contains(Path.GetExtension(file.Path)))
                throw new InvalidDataException("Duplicate, executable or private files are not allowed.");
            for (int i = file.Path.IndexOf('/'); i >= 0; i = file.Path.IndexOf('/', i + 1))
            {
                string parent = file.Path[..i];
                if (names.Contains(parent) || folders.TryGetValue(parent, out var previous) && previous != parent)
                    throw new InvalidDataException("The extension contains conflicting folder names.");
                folders.Add(parent);
            }
            if (names.Count + folders.Count > MaxEntries)
                throw new InvalidDataException("The extension contains too many files or folders.");
            if (file.Size < 0 || file.Size > (file.Path == ManifestFile ? MaxManifest : MaxFile) ||
                (bytes += file.Size) > MaxTotal)
                throw new InvalidDataException("Extensions may use up to 128 MB and 32 MB per file. Manifests must fit in 512 KB.");
        }

        var buffer = new byte[65536];
        using var tree = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            using var input = file.Open();
            using var output = target == null ? null : CreateFile(target, file.Path);
            long remaining = file.Size;
            uint crc = uint.MaxValue;
            while (remaining > 0)
            {
                token.ThrowIfCancellationRequested();
                int take = (int)Math.Min(remaining, buffer.Length);
                input.ReadExactly(buffer, 0, take);
                if (remaining == file.Size && Executable(buffer.AsSpan(0, take)))
                    throw new InvalidDataException("Native executables are not supported.");
                if (file.Crc.HasValue)
                    foreach (byte b in buffer.AsSpan(0, take))
                        crc = (crc >> 8) ^ CrcTable[(byte)(crc ^ b)];
                output?.Write(buffer, 0, take);
                digest.AppendData(buffer, 0, take);
                remaining -= take;
            }
            if (input.ReadByte() != -1)
                throw new InvalidDataException("The file size does not match the package.");
            if (file.Crc is uint expected && ~crc != expected)
                throw new InvalidDataException("The extension ZIP is damaged. Try a fresh copy.");
            // Bind both file names and bytes to the review, independent of ZIP order.
            tree.AppendData(Encoding.UTF8.GetBytes(file.Path));
            tree.AppendData([0]);
            tree.AppendData(digest.GetHashAndReset());
        }
        return new Snapshot(new HashSet<string>(names, StringComparer.Ordinal), bytes, Convert.ToHexString(tree.GetHashAndReset()));
    }

    static bool Executable(ReadOnlySpan<byte> bytes) => bytes.StartsWith("MZ"u8) ||
        bytes.Length >= 4 && BinaryPrimitives.ReadUInt32BigEndian(bytes) is
            0x7f454c46 or 0xfeedface or 0xfeedfacf or 0xcefaedfe or 0xcffaedfe or
            0xcafebabe or 0xbebafeca or 0xcafebabf or 0xbfbafeca;

    static FileStream CreateFile(string root, string relative)
    {
        var path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("The extension path is outside the installation directory.");
        if (Path.GetDirectoryName(path) is string parent && parent != root)
        {
            Directory.CreateDirectory(parent);
            CheckAttributes(File.GetAttributes(parent));
        }
        return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }
}
