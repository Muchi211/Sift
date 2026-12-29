using System.Text.Json;
using System.IO.Compression;
using System.Runtime.Loader;
using System.Security.Cryptography;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace Sift.PdfText;

internal static class Program
{
    const int MaxInput = 128 * 1024 * 1024;
    const int MaxPages = 10_000;
    const int MaxPageChars = 200_000;
    const int MaxTotalChars = 8_000_000;

    enum Result { Complete = 0, Pipe = 1, Invalid = 2, Encrypted = 3, InputLimit = 4, TextLimit = 5, Memory = 6 }

    static int Main(string[] args)
    {
        // Do not accept file names, URLs, or passwords. Keep parser diagnostics
        // (which may include PDF data) off both the JSON pipe and the console.
        if (args.Length != 0 || !Console.IsInputRedirected || !Console.IsOutputRedirected)
            return (int)Result.Pipe;
        // The two PDF libraries contain several megabytes of character maps
        // and font metrics. Only this isolated, on-demand reader needs them.
        try
        {
            LoadLibrary("UglyToad.PdfPig.Fonts");
            LoadLibrary("UglyToad.PdfPig");
            return ReadDocument();
        }
        catch { return (int)Result.Invalid; }
    }

    static void LoadLibrary(string name)
    {
        string path = Path.Combine(AppContext.BaseDirectory, name + ".dll.br");
        if (!File.Exists(path)) return; // Plain SDK publish keeps the regular DLLs.
        using var file = File.OpenRead(path);
        if (file.Length is <= 36 or > 8_388_608) throw new InvalidDataException();
        Span<byte> header = stackalloc byte[36];
        file.ReadExactly(header);
        int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > 8_388_608) throw new InvalidDataException();
        byte[] library = new byte[length];
        using var reader = new BrotliStream(file, CompressionMode.Decompress);
        reader.ReadExactly(library);
        if (reader.ReadByte() != -1 || !SHA256.HashData(library).AsSpan().SequenceEqual(header[4..]))
            throw new InvalidDataException();
        using var data = new MemoryStream(library, writable: false);
        if (AssemblyLoadContext.Default.LoadFromStream(data).GetName().Name != name)
            throw new InvalidDataException();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int ReadDocument()
    {
        try
        {
            using var input = Console.OpenStandardInput();
            using var output = Console.OpenStandardOutput();
            Console.SetOut(TextWriter.Null);
            Console.SetError(TextWriter.Null);
            using var pdf = new MemoryStream(65536);
            var buffer = new byte[65536];
            int count;
            while ((count = input.Read(buffer)) > 0)
            {
                if (pdf.Length + count > MaxInput)
                    return (int)Result.InputLimit;
                pdf.Write(buffer, 0, count);
            }
            return (int)Extract(pdf.GetBuffer().AsMemory(0, (int)pdf.Length), output);
        }
        catch (PdfDocumentEncryptedException) { return (int)Result.Encrypted; }
        catch (OutOfMemoryException) { return (int)Result.Memory; }
        catch (EndOfStreamException) { return (int)Result.Invalid; }
        catch (IOException) { return (int)Result.Pipe; }
        catch (Exception) { return (int)Result.Invalid; }
    }

    static Result Extract(ReadOnlyMemory<byte> pdf, Stream output)
    {
        if (pdf.Span[..Math.Min(1024, pdf.Length)].IndexOf("%PDF-"u8) < 0)
            return Result.Invalid;

        using var document = PdfDocument.Open(pdf, new ParsingOptions
        {
            UseActualText = true,
            SkipMissingFonts = true
        });
        if (document.IsEncrypted) return Result.Encrypted;
        if (document.NumberOfPages < 1) return Result.Invalid;
        if (document.NumberOfPages > MaxPages) return Result.TextLimit;

        int remaining = MaxTotalChars;
        using var json = new Utf8JsonWriter(output);
        for (int number = 1; number <= document.NumberOfPages; number++)
        {
            var page = document.GetPage(number);
            // Count UTF-16 units before constructing the page string. One glyph
            // may map to multiple characters, especially with ActualText.
            int allowed = Math.Min(MaxPageChars, remaining);
            int budget = allowed;
            foreach (var letter in page.Letters)
            {
                budget -= letter.Value?.Length ?? 0;
                if (budget < 0) return Result.TextLimit;
            }

            // Preserve the PDF's content order, including right-to-left runs.
            // PdfPig infers spaces and line breaks from glyph placement.
            string text = ContentOrderTextExtractor.GetText(page);
            if (text.Length > allowed) return Result.TextLimit;
            remaining -= text.Length;

            // Output is provisional until the process exits successfully.
            json.WriteStartObject();
            json.WriteNumber("Page", number);
            json.WriteString("Text", text);
            json.WriteEndObject();
            json.Flush();
            output.WriteByte((byte)'\n');
            json.Reset(output);
        }
        return Result.Complete;
    }
}
