using System.Globalization;

namespace Sift;

// Store offsets into the original page strings so combining marks, surrogate
// pairs and mixed right-to-left text remain selectable in the native preview.
public readonly record struct PdfMatch(int Page, int Offset, int Length);

public static class PdfLookup
{
    public const int MaxResults = 10000;
    public static List<PdfMatch> Search(IReadOnlyList<string> pages, string query, CancellationToken token = default)
    {
        List<PdfMatch> matches = [];
        var term = query.AsSpan().Trim();
        if (term.IsEmpty) return matches;
        var comparer = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions flags = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        for (int i = 0; i < pages.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var page = pages[i].AsSpan();
            for (int start = 0; start < page.Length;)
            {
                int index = comparer.IndexOf(page[start..], term, flags, out int length);
                if (index < 0 || length == 0) break;
                matches.Add(new(i, index + start, length));
                if (matches.Count >= MaxResults) return matches;
                start += index + length;
            }
        }
        return matches;
    }
}
