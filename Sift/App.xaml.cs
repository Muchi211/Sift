using System.Runtime.InteropServices;

namespace Sift;

public partial class App : Application
{
    Window? window;
    Mutex? instance;
    internal ProfileBook Profiles { get; private set; } = null!;
    readonly Dictionary<Guid, BrowserWindow> windows = [];
    internal static new App Current => (App)Application.Current;
    internal static bool Testing { get; } = Environment.GetCommandLineArgs().Contains("--self-test");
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
            Directory.CreateDirectory(Root);
            if (!Testing)
            {
                instance = new Mutex(true, @"Local\SiftBrowser.InitialProfile.v1", out bool first);
                if (!first)
                {
                    foreach (var proc in System.Diagnostics.Process.GetProcessesByName("Sift"))
                    {
                        if (proc.Id == Environment.ProcessId || proc.MainWindowHandle == IntPtr.Zero)
                            continue;
                        if (IsIconic(proc.MainWindowHandle))
                            ShowWindow(proc.MainWindowHandle, 9);
                        SetForegroundWindow(proc.MainWindowHandle);
                        break;
                    }
                    Exit();
                    return;
                }
            }
            else
                TraceCheck("START native WinUI checks");
            Profiles = new ProfileBook(Testing ? Path.Combine(Root, "Run-" + Guid.NewGuid().ToString("N")) : Root);
            OpenProfile(Profiles.Default.Id, true);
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
        var browser = new BrowserWindow(id, runFirstCheck);
        windows.Add(id, browser);
        browser.Closed += (_, _) => windows.Remove(id);
        if (Testing)
        {
            browser.AppWindow.Move(new(-19000, -19000));
            browser.AppWindow.Show(false);
        }
        else
            browser.Activate();
        return browser;
    }
    internal void CloseForUpdate()
    {
        foreach (var browser in windows.Values.ToArray())
            browser.Close();
    }
    internal void RefreshProfiles()
    {
        foreach (var browser in windows.Values)
            browser.UpdateProfileButton();
    }
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int cmd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
}
