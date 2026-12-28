using Microsoft.UI.Windowing;
namespace Sift;

internal sealed partial class BrowserWindow
{
    readonly List<(string Action, string Keys)> keys = [];
    void Shortcuts()
    {
        const VirtualKeyModifiers ctrl = VirtualKeyModifiers.Control, alt = VirtualKeyModifiers.Menu, shift = VirtualKeyModifiers.Shift;
        void Bind(Key key, VirtualKeyModifiers modifiers, Action action, string label = "", string? display = null)
        {
            var a = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
            a.Invoked += (_, e) =>
            {
                e.Handled = true;
                DispatcherQueue.TryEnqueue(() => { if (!quitting) action(); });
            };
            root.KeyboardAccelerators.Add(a);
            var text = ((modifiers & ctrl) != 0 ? "Ctrl+" : "") + ((modifiers & alt) != 0 ? "Alt+" : "") + ((modifiers & shift) != 0 ? "Shift+" : "") + (display ?? key.ToString());
            if (label != "")
                keys.Add((label, text));
        }
        Bind(Key.F, ctrl | alt, ShowNoMusic, "NoMusic");
        Bind(Key.B, ctrl | alt, ShowHaramBlur, "HaramBlur");
        Bind(Key.P, ctrl | shift, OpenPasswords, "Open iCloud Passwords");
        Bind(Key.T, ctrl, () => NewTab(), "New tab");
        Bind(Key.N, ctrl, () => NewTab("", false), "Regular tab with profile sign-ins");
        Bind(Key.N, ctrl | shift, () => NewTab("", true), "New private tab");
        Bind(Key.W, ctrl, () => CloseTab(Current), "Close tab");
        Bind(Key.T, ctrl | shift, Undo, "Reopen closed tab");
        Bind(Key.L, ctrl, () => ShowAddress(), "Address bar");
        Bind(Key.F6, 0, () => ShowAddress());
        Bind(Key.K, ctrl, () => ShowAddress(true), "Search tabs");
        Bind(Key.M, ctrl | shift, ShowProfiles, "Profiles");
        Bind(Key.R, ctrl, Reload, "Reload or stop");
        Bind(Key.F5, 0, Reload);
        Bind(Key.R, ctrl | shift, () => ToggleReader(Current), "Reading mode");
        Bind(Key.S, ctrl, ToggleLayout, "Toggle sidebar");
        Bind(Key.H, ctrl, () => ShowPanel("History"), "History");
        Bind(Key.Y, ctrl, () => ShowPanel("History"));
        Bind(Key.J, ctrl, () => ShowPanel("Downloads"), "Downloads");
        Bind(Key.D, ctrl, ToggleBookmark, "Toggle bookmark");
        Bind(Key.B, ctrl | shift, () => ShowPanel("Bookmarks"), "Bookmarks");
        Bind((Key)188, ctrl, () => ShowPanel("Settings"), "Settings", ",");
        Bind(Key.F11, 0, ToggleFull, "Full screen");
        Bind(Key.N, ctrl | alt, () => AddPane(), "Add split pane");
        Bind(Key.Left, alt, () => Travel(-1), "Go back");
        Bind(Key.Right, alt, () => Travel(1), "Go forward");
        Bind(Key.Tab, ctrl, () => Step(1), "Next tab");
        Bind(Key.Tab, ctrl | shift, () => Step(-1), "Previous tab");
        Bind(Key.Escape, 0, () =>
        {
            if (overlay != null)
                Dismiss();
            else if (full)
                ToggleFull();
            else if (pages.GetValueOrDefault(Current.Id)?.Loading == true)
                Reload();
        });
        for (int i = 1; i <= 9; i++)
        {
            int n = i;
            Bind((Key)((int)Key.Number0 + i), ctrl, () =>
            {
                if (n == 9)
                    Select(Here.Tabs.Last());
                else if (Here.Tabs.Count >= n)
                    Select(Here.Tabs[n - 1]);
            });
        }
        keys.Add(("Select tab by number", "Ctrl+1–9"));
        keys.Add(("Find on a web page", "Ctrl+F"));
        keys.Add(("Zoom on a web page", "Ctrl+plus / minus"));
        keys.Add(("Close a panel", "Esc"));
        root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }
    void Step(int direction)
    {
        int n = Here.Tabs.Count;
        Select(Here.Tabs[(Here.Tabs.IndexOf(Current) + direction + n) % n]);
    }
    void ToggleFull()
    {
        Dismiss();
        full = !full;
        AppWindow.SetPresenter(full ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        RenderTabs();
        LayoutPages();
        if (full)
            Notify("Press F11 to leave full screen");
    }
}
