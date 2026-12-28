namespace Sift;

public enum ReaderFit { Automatic, Page, Width, Original }

// Geometry in unzoomed device-independent pixels. Unseen pages use the first
// sheet's aspect ratio, so jumping to page 800 does not have to open 799 pages.
public sealed class ReaderLayout
{
    public readonly record struct Sheet(double Left, double Top, double Width, double Height);
    const double Gutter = 18;
    readonly uint count;
    readonly double width, height;
    readonly bool image;
    readonly SortedList<uint, double> exceptions = [];
    double[] correction = [];
    double viewport, firstRatio, rowHeight;
    bool rotated, fitPage;

    public ReaderLayout(uint count, double width, double height, bool image = false)
    {
        if (count == 0 || !(width > 0 && height > 0 && double.IsFinite(width + height)))
            throw new InvalidDataException("This file does not contain a readable page.");
        this.count = count;
        this.width = width;
        this.height = height;
        this.image = image;
    }

    public double Width { get; private set; }
    public double Height => RowTop(count);
    public double Scale => Width / (rotated ? height : width);

    public void Arrange(double availableWidth, double availableHeight, ReaderFit fit, bool rotate)
    {
        rotated = rotate;
        fitPage = fit == ReaderFit.Page || fit == ReaderFit.Automatic && image;
        firstRatio = rotated ? width / height : height / width;
        viewport = Math.Max(1, availableHeight - 2 * Gutter);
        var room = Math.Max(1, availableWidth - 2 * Gutter);
        Width = fit switch
        {
            ReaderFit.Original => rotated ? height : width,
            ReaderFit.Page => Math.Min(room, viewport / firstRatio),
            ReaderFit.Width => room,
            ReaderFit.Automatic when image => Math.Min(rotated ? height : width, Math.Min(room, viewport / firstRatio)),
            _ => Math.Min(room, 940)
        };
        Width = Math.Clamp(Width, 1, 32768);
        rowHeight = Row(firstRatio);
        Reflow();
    }

    public bool Measure(uint index, double w, double h)
    {
        double ratio = h / w;
        if (index >= count || !double.IsFinite(ratio) || ratio <= 0)
            throw new InvalidDataException("This page has invalid dimensions.");
        if (Math.Abs(ratio - height / width) < .0001 ||
            exceptions.TryGetValue(index, out var known) && ratio == known) return false;
        exceptions[index] = ratio;
        Reflow();
        return true;
    }

    double Ratio(double value) => rotated ? 1 / value : value;
    double SheetHeight(double ratio) => Math.Clamp(Width * ratio, 1, fitPage ? viewport : 32768);
    // Even a strip of exceptionally short pages must not allocate thousands
    // of image controls when viewed at minimum zoom.
    double Row(double ratio) => (fitPage ? viewport : Math.Max(viewport / 4, SheetHeight(ratio))) + Gutter;
    void Reflow()
    {
        if (exceptions.Count == 0) return;
        if (correction.Length < exceptions.Count) correction = new double[exceptions.Capacity];
        double delta = 0;
        for (int i = 0; i < exceptions.Count; i++)
            correction[i] = delta += Row(Ratio(exceptions.Values[i])) - rowHeight;
    }
    public double RowTop(uint index)
    {
        int low = 0, high = exceptions.Count;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (exceptions.Keys[mid] < index) low = mid + 1;
            else high = mid;
        }
        return Gutter + rowHeight * index + (low == 0 ? 0 : correction[low - 1]);
    }
    public double Offset(uint index) => RowTop(index) - Gutter;
    public uint PageAt(double offset)
    {
        uint low = 0, high = count;
        while (high - low > 1)
        {
            var mid = low + (high - low) / 2;
            if (RowTop(mid) - Gutter / 2 <= offset) low = mid;
            else high = mid;
        }
        return low;
    }
    public Sheet Bounds(uint index)
    {
        var ratio = exceptions.TryGetValue(index, out var actual) ? Ratio(actual) : firstRatio;
        var h = SheetHeight(ratio);
        var w = Math.Max(1, Math.Min(Width, h / ratio));
        var top = RowTop(index) + (Row(ratio) - Gutter - h) / 2;
        return new((Width - w) / 2, top, w, h);
    }

    // Target the monitor's resolution and leave room for neighbouring sheets.
    // A huge page, extreme aspect ratio or high zoom cannot request a huge bitmap.
    public static (uint Width, uint Height) Raster(double w, double h, double scale, int resident)
    {
        double budget = 12000000d / Math.Max(3, resident);
        double ratio = Math.Min(3200 / Math.Max(w, h), Math.Sqrt(budget / (w * h)));
        double factor = Math.Min(scale, ratio);
        return ((uint)Math.Clamp(w * factor, 1, 3200), (uint)Math.Clamp(h * factor, 1, 3200));
    }
}
