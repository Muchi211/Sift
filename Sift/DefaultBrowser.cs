using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;

namespace Sift;

internal sealed partial class BrowserWindow
{
    const string SiftDefaultsUri = "ms-settings:defaultapps?registeredAppUser=Sift";
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int AssocQueryStringW(uint flags, uint query, string protocol, string? extra, StringBuilder output, ref uint chars);

    // Read the shell's effective selection. Never read or modify UserChoice.
    static bool? HandlesProtocol(string protocol)
    {
        const uint IsProtocol = 0x1000, ProgId = 20;
        var name = new StringBuilder(512);
        uint length = (uint)name.Capacity;
        if (AssocQueryStringW(IsProtocol, ProgId, protocol, null, name, ref length) != 0) return null;
        return string.Equals(name.ToString(), "SiftBrowser.URL", StringComparison.OrdinalIgnoreCase);
    }
    static string DefaultBrowserStatus()
    {
        if (App.Testing) return "Check Windows";
        try
        {
            using var apps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications");
            if (apps?.GetValue("Sift") as string != @"Software\Clients\StartMenuInternet\Sift\Capabilities")
                return "Install Sift";
            return (HandlesProtocol("http"), HandlesProtocol("https")) switch
            {
                (true, true) => "Default",
                (false, false) => "Set default",
                (null, _) or (_, null) => "Check Windows",
                _ => "Some links"
            };
        }
        catch { return "Check Windows"; }
    }
    async void OpenDefaultApps()
    {
        if (App.Testing || quitting) return;
        if (DefaultBrowserStatus() == "Install Sift")
        {
            Notify("Install Sift with the latest MSI first, then choose it in Windows Default apps.");
            return;
        }
        static async Task<bool> OpenSettingsUri(string value)
        {
            try { return await Launcher.LaunchUriAsync(new Uri(value)); }
            catch { return false; }
        }
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && await OpenSettingsUri(SiftDefaultsUri)) return;
        if (!quitting && !await OpenSettingsUri("ms-settings:defaultapps"))
            Notify("Open Windows Settings → Apps → Default apps and choose Sift.");
    }

    internal void OpenFromWindows(WindowsLaunch request)
    {
        if (quitting || request.Target.Length == 0) return;
        if (!ready)
        {
            void WhenLoaded(object sender, RoutedEventArgs e)
            {
                root.Loaded -= WhenLoaded;
                OpenFromWindows(request);
            }
            root.Loaded += WhenLoaded;
            return;
        }
        // Shell launches always use this profile's chosen default tab type.
        // Do not replace typed drafts, pinned pages or an open private tab.
        if (request.Html)
        {
            OpenFiles([request.Target], state.PrivateByDefault);
            return;
        }
        if (Current.IsBlank && !Current.Pinned && Current.Private == state.PrivateByDefault &&
            Here.Panes.Count == 0 && pages.GetValueOrDefault(Current.Id) is { Draft.Length: 0 } page)
        {
            Dismiss(false);
            _ = Navigate(page, request.Target);
        }
        else NewTab(request.Target, state.PrivateByDefault);
    }
}
