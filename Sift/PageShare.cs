using Microsoft.UI.Xaml.Media.Imaging;
using Net.Codecrete.QrCodeGenerator;
using System.Text;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace Sift;

internal sealed partial class BrowserWindow
{
    void CopyCleanLink()
    {
        var tab = Current;
        if (tab.Local || !Navigation.Web(tab.Url)) return;
        string link = LinkTools.CleanCopy(tab.Url);
        if (link == tab.Url) { CopyAddress(); return; }
        if (CopyText(link, "Copied without tracking tags")) ShowCopied(tab);
    }

    static byte[]? MakePageCode(string address)
    {
        if (!Navigation.Web(address) || address.Any(Navigation.IsBidiControl)) return null;
        string escaped = new Uri(address).AbsoluteUri;
        var bytes = Encoding.UTF8.GetBytes(escaped);
        // Refuse an overly dense symbol instead of truncating or shortening online.
        if (bytes.Length > 1000) return null;
        var code = QrCode.EncodeBinary(bytes, QrCode.Ecc.Medium, omitEci: true);
        return code.ToPngBitmap(border: 4, scale: 5);
    }

    async void ShowPageCode()
    {
        var tab = Current;
        string address = tab.Url;
        if (tab.Local || !Navigation.Web(address)) return;
        var body = Stack(12);
        body.Margin = new(18, 12, 18, 18);
        var title = GridOf([Star(), Auto]);
        title.Add(Text("Scan on another device", 17, Ink, true));
        var close = title.Add(Tool("\uE711", "Close QR code", () => Dismiss()), 1);
        body.Children.Add(title);
        var canvas = new Image { Stretch = Stretch.Uniform, MaxWidth = 264, MaxHeight = 264 };
        var card = new Border
        {
            Background = Brush(0xffffff), Padding = new(7), Child = canvas, CornerRadius = new(13),
            HorizontalAlignment = H.Center, MaxWidth = 282
        };
        body.Children.Add(card);
        card.Visible(false);
        var host = Text(Navigation.Authority(address), 14, Ink, true);
        host.HorizontalAlignment = H.Center;
        body.Children.Add(host);
        var info = Prose("Creating a QR code on this device…", 12.5);
        info.TextAlignment = TextAlignment.Center;
        body.Children.Add(info);
        var clean = LinkTools.CleanCopy(address);
        var strip = GridOf([Star(), Star()]);
        strip.ColumnSpacing = 8;
        string selected = clean;
        byte[]? png = null;
        var copy = strip.Add(LabelButton("Copy link", () => CopyText(selected, "Address copied")));
        var save = strip.Add(LabelButton("Save PNG", async () =>
        {
            if (png is not { } bytes) return;
            try
            {
                var picker = new FileSavePicker { SuggestedFileName = "Sift-QR" };
                picker.FileTypeChoices.Add("PNG image", new List<string> { ".png" });
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                var file = await picker.PickSaveFileAsync();
                if (file == null || quitting) return;
                await FileIO.WriteBytesAsync(file, bytes);
                if (Current == tab) Notify("QR code saved");
            }
            catch { if (!quitting && Current == tab) Notify("Could not save the QR code."); }
        }, true), 1);
        var page = Scroller(body);
        int ticket = 0;
        async Task Render()
        {
            int version = ++ticket;
            string link = selected;
            png = null;
            save.IsEnabled = false;
            card.Visible(false);
            info.Text = "Creating a QR code on this device…";
            bool Active() => !quitting && version == ticket && sheet.Child == page && Current == tab;
            try
            {
                var bytes = await Task.Run(() => MakePageCode(link));
                if (!Active()) return;
                if (bytes == null)
                {
                    info.Text = "This link is too long or unsuitable for a QR code. You can still copy the address.";
                    return;
                }
                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(bytes);
                    await writer.StoreAsync();
                    writer.DetachStream();
                }
                stream.Seek(0);
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(stream);
                if (!Active()) return;
                canvas.Source = bitmap;
                Name(canvas, "QR code for " + Navigation.Authority(link), false);
                png = bytes;
                card.Visible(true);
                save.IsEnabled = true;
                info.Text = "Created offline. Anyone who scans this code can open the link, including any private access it grants.";
            }
            catch { if (Active()) info.Text = "Could not create a code. Copy the link instead."; }
        }
        if (clean != address)
            body.Children.Add(ChoiceButton("Link", ["Clean", "Original"], "Clean", choice =>
            {
                selected = choice == "Clean" ? clean : address;
                _ = Render();
            }));
        body.Children.Add(strip);
        Pop("Page QR", page, close);
        await Render();
    }
}
