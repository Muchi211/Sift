using System.Diagnostics;

namespace Sift;

public partial class App
{
    internal bool WaitingForReopen => windows.Count == 0 && idleHost != null && expiry?.IsEnabled == true && handoff?.Listening == true;
    internal bool HasTrayIcon => tray?.Visible == true;
    internal BrowserWindow? Reopened => windows.Values.FirstOrDefault();
    internal void TestTrayActivation() { if (QuickTest != null) ReopenFromTray(); }
    internal void TestExpiry()
    {
        if (QuickTest == null || expiry == null) throw new InvalidOperationException("Idle timer missing");
        expiry.Stop();
        expiry.Interval = TimeSpan.FromMilliseconds(200);
        expiry.Start();
    }
}

internal sealed partial class BrowserWindow
{
    async Task TestQuickStart()
    {
        var app = App.Current;
        if (!App.Testing || app.QuickTest is not Guid id) return;
        int passed = 0;
        void Check(bool value, string name)
        {
            if (!value) throw new InvalidOperationException(name);
            passed++;
            App.TraceCheck("PASS " + name);
        }
        async Task<BrowserWindow> WaitForWindow()
        {
            var wait = Stopwatch.StartNew();
            while (wait.ElapsedMilliseconds < 15000)
            {
                if (app.Reopened is { ready: true } other && other.Current.IsBlank &&
                    other.pages.GetValueOrDefault(other.Current.Id)?.Input is { IsLoaded: true, IsEnabled: true, ActualWidth: > 0 })
                    return other;
                await Task.Delay(10);
            }
            throw new TimeoutException("No usable address field on reopen");
        }

        try
        {
            Check(!app.QuickStartEnabled, "Quick Start is off by default");
            ShowPanel("Settings");
            root.UpdateLayout();
            ToggleSwitch? FindToggle(DependencyObject node)
            {
                if (node is ToggleSwitch t && AutomationProperties.GetName(t) == "Quick Start") return t;
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); ++i)
                    if (FindToggle(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
                return null;
            }
            var toggle = FindToggle(sheet);
            Check(toggle != null && !toggle.IsOn && toggle.IsEnabled, "Quick Start is available in Settings");
            toggle!.IsOn = true;
            Check(app.QuickStartEnabled, "Quick Start requires an explicit choice");
            Dismiss(false);
            Check(app.ChangeQuickStart(false) && !app.QuickStartEnabled && app.ChangeQuickStart(true),
                "Full exit remains selectable");
            Check(!WebInput(" = 24/4") && !WebInput("  ") && WebInput("example.org"), "Local math never starts the engine");
            NewTab("", true);
            var priv = pages[Current.Id];
            bool live = Environment.GetEnvironmentVariable("SIFT_TEST_WEBVIEW") == "1";
            if (live)
            {
                priv.Input!.Text = "example";
                for (int i = 0; i < 120 && environment == null; i++) await Task.Delay(20);
                Check(environment != null && priv.Core == null && priv.Tab.IsBlank, "Typing prepares the engine without navigating");
                await InitializeWeb(priv).WaitAsync(TimeSpan.FromSeconds(25));
                Check(priv.Core != null && priv.Core.Profile.IsInPrivateModeEnabled, "Quick Start uses a disposable private controller");
            }
            Close();
            await Task.Delay(120);
            Check(quitting && priv.Disposed && priv.Core == null && priv.View == null && pages.Count == 0 &&
                environment == null && app.WaitingForReopen, "Closing the last window releases private tabs before waiting");
            App.TraceCheck(app.HasTrayIcon ? "PASS Hidden tray icon registered" : "INFO No tray available in test desktop");
            for (int i = 0; i < 4; i++)
            {
                var sw = Stopwatch.StartNew();
                using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
                {
                    ArgumentList = { "--test-quick-launch", id.ToString("N") },
                    WindowStyle = ProcessWindowStyle.Hidden, UseShellExecute = false
                })!;
                var reopened = await WaitForWindow();
                App.TraceCheck($"TIMING shortcut to ready address field {sw.ElapsedMilliseconds} ms");
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                Check(child.ExitCode == 0 && !app.WaitingForReopen && !app.HasTrayIcon &&
                    !reopened.Current.Private && reopened.pages.Values.All(p => !p.Tab.Private) &&
                    reopened.environment == null && !ReferenceEquals(reopened, this),
                    "Separate launch creates a fresh window with no private pages or running web views");
                reopened.Close();
                await Task.Delay(95);
                Check(app.WaitingForReopen, "Closing again re-arms the idle timer");
            }
            var watch = Stopwatch.StartNew();
            app.TestTrayActivation();
            var fromTray = await WaitForWindow();
            App.TraceCheck($"TIMING tray to ready address field {watch.ElapsedMilliseconds} ms");
            Check(!app.HasTrayIcon && !app.WaitingForReopen, "Tray opens Sift and stops the timer");
            fromTray.Close();
            await Task.Delay(95);
            Check(app.WaitingForReopen && app.ChangeQuickStart(false), "Idle browser can fully exit");
            App.TraceCheck($"END {passed} passed, 0 failed, 0 unavailable");
            Environment.ExitCode = 0;
            app.TestExpiry();
        }
        catch (Exception error)
        {
            App.TraceCheck("FAIL Quick Start " + error);
            app.ChangeQuickStart(false);
            Environment.ExitCode = 1;
            app.Exit();
        }
    }
}
