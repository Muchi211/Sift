namespace Sift;

public enum TransferState { Active, Paused, Interrupted, Cancelled, Complete }

public sealed class DownloadEntry(bool isPrivate, string path, string host)
{
    public bool Private { get; } = isPrivate;
    public string Path { get; set; } = path;
    public string Name => Navigation.Clean(System.IO.Path.GetFileName(Path), 256);
    public string Host { get; } = host;
    public long Received { get; set; }
    public long Total { get; set; } = -1;
    TransferState state;
    public TransferState State
    {
        get => state;
        set
        {
            if (state == value) return;
            state = value;
            sampledAt = null;
            BytesPerSecond = 0;
        }
    }
    long? sampledAt;
    long sampledBytes;
    public long BytesPerSecond { get; private set; }

    // Both download backends report cumulative bytes. Sample the existing
    // callbacks over at least half a second, without a timer per download.
    public void ReportProgress(long received, long total, long elapsedMilliseconds)
    {
        long previous = Received;
        Received = received;
        Total = total;
        if (!Active) return;
        if (sampledAt is not long start || received < previous || elapsedMilliseconds < start)
        {
            sampledAt = elapsedMilliseconds;
            sampledBytes = received;
            BytesPerSecond = 0;
            return;
        }
        long interval = elapsedMilliseconds - start;
        if (interval < 500) return;
        BytesPerSecond = (long)Math.Round((received - sampledBytes) * 1000d / interval);
        sampledAt = elapsedMilliseconds;
        sampledBytes = received;
    }
    public bool Resumable { get; set; }
    public bool Active => State == TransferState.Active;
    public bool Finished => !Active && !Resumable;
    public bool CanOpen => State == TransferState.Complete && LocalFiles.CanView(Path);
    public double Percent => Total > 0 ? Math.Clamp(100.0 * Received / Total, 0, 100) : 0;
    public bool Matches(bool priv, string term) => Private == priv &&
        (Name.Contains(term, StringComparison.OrdinalIgnoreCase) || Host.Contains(term, StringComparison.OrdinalIgnoreCase));
    public string Label => State switch
    {
        TransferState.Complete => "Saved",
        TransferState.Interrupted => "Interrupted",
        TransferState.Cancelled => "Cancelled",
        TransferState.Paused => "Paused",
        _ => Total > 0 ? $"{Percent:0}%" : "Downloading"
    };
    public string Description => Label + "  ·  " + LocalFiles.Size(Received) +
        (Total > 0 && State != TransferState.Complete ? " of " + LocalFiles.Size(Total) : "") +
        (Active && BytesPerSecond > 0 ? "  ·  " + LocalFiles.Size(BytesPerSecond) + "/s" : "");
    public static string Destination(string folder, string suggested)
    {
        // Retain WebView2's file type. Never overwrite a previous download or change a suffix.
        var file = System.IO.Path.GetFileName(suggested);
        if (string.IsNullOrWhiteSpace(file) || file.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 ||
            file.EndsWith('.') || file.EndsWith(' ') || file.Any(Navigation.IsBidiControl))
            throw new InvalidDataException();
        for (int i = 0; i < 1000; i++)
        {
            string candidate = System.IO.Path.Combine(folder, i == 0 ? file :
                $"{System.IO.Path.GetFileNameWithoutExtension(file)} ({i}){System.IO.Path.GetExtension(file)}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate) && !File.Exists(candidate + ".crdownload"))
                return candidate;
        }
        throw new IOException("Choose another folder.");
    }
}
