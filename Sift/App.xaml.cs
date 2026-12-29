namespace Sift;

// Record CLR startup methods locally through the first layout. On a subsequent
// launch the runtime can compile those methods in parallel with WinUI startup.
internal static class LaunchCache
{
    static bool recording;
    internal static bool ReadRequested { get; private set; }
    internal static bool CacheFailed { get; private set; }

    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Prepare()
    {
        if (Environment.ProcessorCount < 2) return;
        try
        {
            var args = Environment.GetCommandLineArgs();
            bool test = args is [_, "--self-test"] && Environment.GetEnvironmentVariable("SIFT_TEST_STARTUP") == "cache";
            if (args.Length != 1 && !test) return;
            string folder = test ? Path.Combine(AppContext.BaseDirectory, "Sift-Diagnostics")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SiftBrowser");
            if (!test && Mutex.TryOpenExisting(App.InstanceName, out var active))
            {
                active.Dispose();
                return;
            }
            Directory.CreateDirectory(folder);
            var cache = Path.Combine(folder, "startup.jit");
            System.Runtime.ProfileOptimization.SetProfileRoot(folder);
            System.Runtime.ProfileOptimization.StartProfile("startup.jit");
            recording = true;
            if (Environment.ProcessorCount >= 4 && !AppContext.BaseDirectory.StartsWith(@"\\", StringComparison.Ordinal) &&
                (!File.Exists(cache) || File.GetLastWriteTimeUtc(cache) < File.GetLastWriteTimeUtc(Path.Combine(AppContext.BaseDirectory, "Sift.dll"))))
            {
                ReadRequested = true;
                ReadAhead();
            }
        }
        catch { CacheFailed = true; } // An optimization must never block launch.
    }
    // On a first launch or upgrade, read at most one 4 KiB page per runtime
    // library while WinUI starts. Only the normal loader executes these files.
    static void ReadAhead()
    {
        string[] files = [
            "Microsoft.WinUI.dll", "WinRT.Runtime.dll", "Microsoft.ui.xaml.dll",
            "Microsoft.UI.Windowing.Core.dll", "Microsoft.Internal.FrameworkUdk.dll",
            "Microsoft.Windows.SDK.NET.dll", "CoreMessagingXP.dll", "System.Collections.Concurrent.dll",
            "Microsoft.InteractiveExperiences.Projection.dll", "System.Private.Uri.dll",
            "System.Security.Cryptography.dll", "Microsoft.UI.Xaml.Controls.dll",
            "Microsoft.Windows.ApplicationModel.Resources.dll", "MRM.dll", "System.Linq.Expressions.dll",
            "System.Text.Json.dll", "Sift.Core.dll", "System.Linq.dll", "System.Numerics.Vectors.dll",
            "Microsoft.UI.Input.dll", "Microsoft.UI.Windowing.dll", "Microsoft.UI.Composition.OSSupport.dll",
            "dwmcorei.dll", "marshal.dll", "dcompi.dll", "wuceffectsi.dll", "Microsoft.InputStateManager.dll",
            "Microsoft.DirectManipulation.dll", "Microsoft.UI.dll", "Microsoft.UI.Xaml.Internal.dll",
            "WinUIEdit.dll", "System.Text.Encodings.Web.dll", "System.IO.Pipelines.dll"
        ];
        int next = -1;
        void Read()
        {
            Span<byte> first = stackalloc byte[4096];
            for (int i; (i = Interlocked.Increment(ref next)) < files.Length;)
            {
                try
                {
                    using var file = File.OpenHandle(Path.Combine(AppContext.BaseDirectory, files[i]),
                        FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    RandomAccess.Read(file, first, 0);
                }
                catch { } // Missing files and I/O errors go through the normal loader.
            }
        }
        for (int i = 0; i < 4; i++) _ = Task.Run(Read);
    }

    internal static void Finish()
    {
        if (!recording) return;
        recording = false;
        try { System.Runtime.ProfileOptimization.StartProfile(null!); }
        catch { }
    }
}


public partial class App : Application
{
    internal const string InstanceName = @"Local\SiftBrowser.InitialProfile.v1";
    Window? window;
    Mutex? instance;
    WindowsHandoff? handoff;
    readonly Queue<WindowsLaunch> incoming = [];
    bool opened;
    internal ProfileBook Profiles { get; private set; } = null!;
    readonly Dictionary<Guid, BrowserWindow> windows = [];
    internal static new App Current => (App)Application.Current;
    // Only a direct diagnostic launch can request a disposable test profile.
    internal static bool Testing { get; } = Environment.GetCommandLineArgs() is
        [_, "--self-test"] or [_, "--self-test", "--test-setup", _];
    internal static string Root
    {
        get;
    } = Testing
        ? Path.Combine(AppContext.BaseDirectory, "Sift-Diagnostics")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SiftBrowser");
    internal static void TraceCheck(string line)
    {
        if (Testing)
            File.AppendAllText(Path.Combine(Root, "result.log"), DateTimeOffset.Now.ToString("O") + "  " + line + Environment.NewLine);
    }
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, args) =>
        {
            if (Testing)
                TraceCheck("UNHANDLED " + args.Exception);
        };
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            if (Environment.GetCommandLineArgs() is [_, "--test-windows-handoff", var token] && Guid.TryParseExact(token, "N", out var key))
            {
                Environment.ExitCode = BrowserWindow.TestHandoffSender(key);
                Exit();
                return;
            }
            Directory.CreateDirectory(Root);
            if (!Testing)
            {
                var request = WindowsLaunch.Parse(Environment.GetCommandLineArgs()[1..]);
                if (request == null) { Exit(); return; }
                instance = new Mutex(true, InstanceName, out bool first);
                if (!first)
                {
                    if (!WindowsHandoff.Send(WindowsHandoff.Name, request))
                        throw new InvalidOperationException("Close any other running copy of Sift and try opening this link or file again.");
                    Exit();
                    return;
                }
                if (request.Target.Length > 0) incoming.Enqueue(request);
                ListenForWindows();
            }
            else
            {
                TraceCheck("START native WinUI checks");
                if (Environment.GetEnvironmentVariable("SIFT_TEST_QUICK_START") == "1")
                {
                    QuickTest = Guid.NewGuid();
                    ListenForWindows();
                }
            }
            Profiles = new ProfileBook(Testing ? Path.Combine(Root, "Run-" + Guid.NewGuid().ToString("N")) : Root);
            if (Testing || TermsAccepted())
                StartBrowsing();
            else
                ShowComponentTerms();
        }
        catch (Exception e)
        {
            if (Testing)
            {
                TraceCheck("FAIL startup " + e);
                Exit();
                return;
            }
            window = new Window
            {
                Title = "Sift",
                Content = new TextBlock
                {
                    Margin = new Thickness(40),
                    TextWrapping = TextWrapping.Wrap,
                    Text = "Sift could not start. Check that the application folder is intact and your local profile is writable.\n\n" + e.Message
                }
            };
            window.Activate();
        }
    }
    void StartBrowsing()
    {
        var browser = OpenProfile(Profiles.Default.Id, true);
        opened = true;
        while (incoming.TryDequeue(out var request)) browser.OpenFromWindows(request);
    }
    void ListenForWindows()
    {
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        handoff = new WindowsHandoff(QuickTest is Guid key ? "Sift.Quick.Tests." + key.ToString("N") : WindowsHandoff.Name, request => queue.TryEnqueue(() =>
        {
            if (handoff == null || exiting) return;
            if (!opened)
            {
                if (request.Target.Length > 0 && incoming.Count < 32) incoming.Enqueue(request);
                window?.Activate();
                return;
            }
            var browser = OpenProfile(Profiles.Default.Id);
            if (request.Target.Length > 0) browser.OpenFromWindows(request);
        }));
    }
    static string ConsentFile => Path.Combine(Root, "windows-components.accepted");
    internal static string ComponentTerms() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Notices", "WinAppSDK-License.txt"));
    static string TermsVersion() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ComponentTerms())));
    static bool TermsAccepted() => File.Exists(ConsentFile) && File.ReadAllText(ConsentFile) == TermsVersion();
    void ShowComponentTerms()
    {
        var terms = ComponentTerms();
        var version = TermsVersion();
        var welcome = new Window { Title = "Sift for Windows" };
        window = welcome;
        welcome.AppWindow.Resize(new Windows.Graphics.SizeInt32(740, 610));
        var panel = GridOf(null, [Auto, Auto, Star(), Auto]);
        panel.Padding = new(28, 20, 28, 24);
        panel.RowSpacing = 14;
        panel.Add(new TextBlock { Text = "Welcome to Sift", FontSize = 25, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var prompt = panel.Add(new TextBlock
        {
            Text = "No account is needed. To use the Microsoft Windows App SDK components included in Sift, review and agree to the Microsoft terms below. Other components keep their own licenses.",
            FontSize = 14, TextWrapping = TextWrapping.Wrap
        }, 0, 1);
        var text = new TextBlock { Text = terms, FontSize = 13, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap, Margin = new(4, 0, 12, 0) };
        panel.Add(Scroller(text), 0, 2);
        var actions = panel.Add(Stack(12, true), 0, 3);
        actions.HorizontalAlignment = H.Right;
        var decline = new Button { Content = "Exit" };
        var accept = new Button { Content = "I agree and open Sift" };
        actions.Children.Add(decline);
        actions.Children.Add(accept);
        decline.Click += (_, _) => welcome.Close();
        accept.Click += (_, _) =>
        {
            try
            {
                File.WriteAllText(ConsentFile, version);
                StartBrowsing();
                welcome.Close();
                window = null;
            }
            catch { prompt.Text = "Sift could not save your choice or open your profile. Check your local storage and try again."; }
        };
        welcome.Content = panel;
        welcome.Activate();
    }

    internal bool IsOpen(Guid id) => windows.ContainsKey(id);
    internal BrowserWindow OpenProfile(Guid id, bool runFirstCheck = false)
    {
        if (Profiles.ById(id).Archived)
            throw new InvalidOperationException("Restore this profile before opening it.");
        if (windows.TryGetValue(id, out var existing))
        {
            if (!Testing)
            {
                if (existing.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p &&
                   p.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized)
                    p.Restore();
                existing.Activate();
            }
            return existing;
        }
        Directory.CreateDirectory(Profiles.DirectoryFor(id));
        // SessionStore has no UI dependencies. Deserialize and validate saved
        // tabs while WinUI constructs the window on the foreground thread.
        var store = Profiles.StoreFor(id);
        var load = Task.Run(store.Load);
        var browser = new BrowserWindow(id, runFirstCheck, store, load);
        windows.Add(id, browser);
        browser.Closed += (_, _) =>
        {
            windows.Remove(id);
            if (windows.Count == 0) LastClosed();
        };
        if (Testing)
        {
            browser.AppWindow.Move(new(-19000, -19000));
            browser.AppWindow.Show(false);
        }
        else
            browser.Activate();
        if (idleHost != null) ReleaseIdleHost();
        return browser;
    }
    internal bool HasDownloads => windows.Values.Any(browser => browser.HasDownloads);
    internal void CloseForUpdate()
    {
        exiting = true;
        foreach (var browser in windows.Values.ToArray())
            browser.Close();
    }
    internal void RefreshProfiles()
    {
        foreach (var browser in windows.Values)
            browser.UpdateProfileButton();
    }
}
