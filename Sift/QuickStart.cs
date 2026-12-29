namespace Sift;

// For an already running copy, forward just the validated request before
// starting a second XAML dispatcher. The receiving process owns the window.
internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--test-quick-launch", var token] && Guid.TryParseExact(token, "N", out var key))
        {
            Environment.ExitCode = WindowsHandoff.Send("Sift.Quick.Tests." + key.ToString("N"), new("", false)) ? 0 : 1;
            return;
        }
        if (args is not ["--self-test", ..] && args is not ["--test-windows-handoff", ..])
        {
            try
            {
                if (Mutex.TryOpenExisting(App.InstanceName, out var peer))
                {
                    peer.Dispose();
                    var request = WindowsLaunch.Parse(args);
                    if (request != null && WindowsHandoff.Send(WindowsHandoff.Name, request)) return;
                }
            }
            catch { } // Normal activation handles contention and errors.
        }
        XamlGeneratedProgram.XamlGeneratedMain();
    }
}

public partial class App
{
    // Process-wide opt-in. The tray host has no tabs, web views or profiles.
    static string QuickFlag => Path.Combine(Root, "quick-start.enabled");
    internal bool QuickStartEnabled => File.Exists(QuickFlag);
    internal bool ChangeQuickStart(bool enabled)
    {
        try
        {
            if (enabled) File.WriteAllText(QuickFlag, "1");
            else File.Delete(QuickFlag);
            return QuickStartEnabled == enabled;
        }
        catch { return false; }
    }

    bool exiting;
    Window? idleHost;
    QuickStartTray? tray;
    DispatcherTimer? expiry;
    internal Guid? QuickTest { get; private set; }

    void LastClosed()
    {
        if (!exiting && (!Testing || QuickTest != null) && QuickStartEnabled && handoff?.Listening == true)
        {
            try
            {
                DispatcherShutdownMode = Microsoft.UI.Xaml.DispatcherShutdownMode.OnExplicitShutdown;
                idleHost = new Window { Title = "Sift Quick Start" };
                tray = new QuickStartTray(idleHost, ReopenFromTray, Expire, QuickTest != null);
                if (tray.Visible || QuickTest != null)
                {
                    // A headless test runner may not have Explorer. For real
                    // users always exit if the tray controls are unavailable.
                    expiry = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
                    expiry.Tick += OnIdleTimeout;
                    expiry.Start();
                    return;
                }
            }
            catch { }
            Expire();
            return;
        }
        handoff?.Dispose();
        handoff = null;
    }

    void OnIdleTimeout(object? sender, object e)
    {
        if (sender is DispatcherTimer timer && timer == expiry) Expire();
    }

    void ReleaseIdleHost()
    {
        if (expiry != null)
        {
            expiry.Stop();
            expiry.Tick -= OnIdleTimeout;
            expiry = null;
        }
        tray?.Dispose();
        tray = null;
        var host = idleHost;
        idleHost = null;
        if (host != null) host.Close();
        DispatcherShutdownMode = Microsoft.UI.Xaml.DispatcherShutdownMode.OnLastWindowClose;
    }

    void ReopenFromTray()
    {
        if (!exiting && idleHost != null && windows.Count == 0)
        {
            try { OpenProfile(Profiles.Default.Id); }
            catch { Expire(); }
        }
    }

    void Expire()
    {
        if (windows.Count != 0) return;
        exiting = true;
        handoff?.Dispose();
        handoff = null;
        ReleaseIdleHost();
        Exit();
    }
}
