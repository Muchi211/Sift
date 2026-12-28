using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Sift;

// Run text extraction only on demand. Use the open file stream, never a
// user-provided command line or URL. No extracted text is saved to disk.
internal static class PdfTextReader
{
    sealed record ExtractedPage(int Page, string Text);
    static readonly SemaphoreSlim ReaderSlot = new(1, 1);

    internal static async Task<string[]> Extract(FileStream bytes, int count, CancellationToken token)
    {
        if (count is <= 0 or > 10000)
            throw new InvalidDataException("Text search supports up to 10,000 pages.");
        await ReaderSlot.WaitAsync(token);
        try
        {
            return await Read(bytes, count, token);
        }
        finally { ReaderSlot.Release(); }
    }

    static async Task<string[]> Read(FileStream bytes, int count, CancellationToken token)
    {
        var launch = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Sift.PdfText.exe"))
        {
            WorkingDirectory = AppContext.BaseDirectory,
            CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        launch.Environment["DOTNET_GCHeapHardLimit"] = "10000000"; // 256 MiB
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        using var child = Process.Start(launch) ?? throw new IOException("Cannot start the PDF reader.");
        void Stop()
        {
            try { if (!child.HasExited) child.Kill(); } catch (Exception) { }
        }
        using var kill = timeout.Token.Register(Stop);
        async Task Send()
        {
            await using var input = child.StandardInput.BaseStream;
            // Read the same open handle at explicit offsets. The PDF renderer
            // can still seek or draw a page while the search worker starts.
            var buffer = new byte[65536];
            long position = 0;
            int n;
            while ((n = await RandomAccess.ReadAsync(bytes.SafeFileHandle, buffer, position, timeout.Token)) > 0)
            {
                await input.WriteAsync(buffer.AsMemory(0, n), timeout.Token);
                position += n;
            }
        }
        var send = Send();
        try
        {
            var texts = new string[count];
            int page = 0, length = 0;
            while (await child.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
            {
                if (line.Length > 1300000 || page >= count ||
                    JsonSerializer.Deserialize<ExtractedPage>(line) is not { Text.Length: <= 200000 } item ||
                    item.Page != page + 1 || (length += item.Text.Length) > 8000000)
                    throw new InvalidDataException("The text layer exceeds the search limits.");
                texts[page++] = item.Text;
            }
            await child.WaitForExitAsync(timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            if (child.ExitCode != 0 || page != count)
                throw new InvalidDataException(child.ExitCode switch
                {
                    3 => "Text extraction is unavailable for this protected PDF.",
                    4 or 5 or 6 => "This document is too large for text search.",
                    _ => "Couldn’t read this document’s text layer."
                });
            await send;
            return texts;
        }
        finally
        {
            Stop();
            try { await send; } catch { /* A parser failure can close the input pipe early. */ }
        }
    }
}
