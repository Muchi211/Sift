namespace Sift;

internal sealed partial class BrowserWindow
{
    async Task WindowsDefaultTests(Action<string, bool> verify)
    {
        if (!App.Testing) return;
        const string address = "https://example.org/search?q=one%20two&lang=ar#section";
        const string html = @"C:\Users\Example\Page with spaces.html";
        var web = WindowsLaunch.Parse("--open-url", address);
        var file = WindowsLaunch.Parse("--open-html", html);
        verify("Windows links preserve query strings and fragments", web is { Html: false, Target: address } &&
            WindowsLaunch.Parse("http://example.org/") != null);
        verify("Windows HTML uses the local viewer", file is { Html: true, Target: html } &&
            WindowsLaunch.Parse(@"C:\Docs\ملف.HTM")?.Html == true);
        verify("Reject unsafe or ambiguous shell arguments",
            WindowsLaunch.Parse("--open-url", html) == null && WindowsLaunch.Parse("--open-html", address) == null &&
            WindowsLaunch.Parse("--open-url", "https://a:b@example.org/") == null &&
            WindowsLaunch.Parse("--open-url", address, "--self-test") == null &&
            WindowsLaunch.Parse("javascript:alert(1)") == null && WindowsLaunch.Parse("search words") == null &&
            WindowsLaunch.Parse(@"\\host\share\file.html") == null && WindowsLaunch.Parse(@"C:\path\file.html.exe") == null &&
            WindowsLaunch.Parse(@"C:\path\file:stream.html") == null && WindowsLaunch.Parse("file:///C:/page.html") == null);
        verify("Windows default apps URI targets Sift's per-user registration",
            SiftDefaultsUri == "ms-settings:defaultapps?registeredAppUser=Sift" && DefaultBrowserStatus() == "Check Windows");
        // The child uses the same executable but a random diagnostic destination.
        // It has no profile and cannot deliver test links to a normal user window.
        var key = Guid.NewGuid();
        var received = new List<WindowsLaunch>();
        using var listener = new WindowsHandoff("Sift.Tests." + key.ToString("N"), launch => { received.Add(launch); return true; });
        using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
        {
            ArgumentList = { "--test-windows-handoff", key.ToString("N") },
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
            UseShellExecute = false
        });
        if (child != null) await Task.WhenAny(child.WaitForExitAsync(), Task.Delay(15000));
        verify("Separate Sift process delivers HTTPS and HTML to this window in order", listener.Listening &&
            child is { HasExited: true, ExitCode: 0 } && web != null && file != null && received.SequenceEqual([web, file]));
    }

    internal static int TestHandoffSender(Guid key)
    {
        string name = "Sift.Tests." + key.ToString("N");
        return WindowsHandoff.Send(name, new("https://example.org/search?q=one%20two&lang=ar#section", false))
            && WindowsHandoff.Send(name, new(@"C:\Users\Example\Page with spaces.html", true)) ? 0 : 1;
    }
}
