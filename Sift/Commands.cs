using Microsoft.UI.Windowing;
namespace Sift;

internal sealed partial class BrowserWindow
{
    readonly List<(string Action, string Keys)> keys = [];
    readonly Dictionary<(Key Key, VirtualKeyModifiers Modifiers), Action> shortcuts = [];
    static VirtualKeyModifiers KeyboardModifiers()
    {
        static bool Down(Key key) =>
            (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        VirtualKeyModifiers modifiers = 0;
        if (Down(Key.Control)) modifiers |= VirtualKeyModifiers.Control;
        if (Down(Key.Shift)) modifiers |= VirtualKeyModifiers.Shift;
        if (Down(Key.Menu)) modifiers |= VirtualKeyModifiers.Menu;
        if (Down(Key.LeftWindows) || Down(Key.RightWindows)) modifiers |= VirtualKeyModifiers.Windows;
        return modifiers;
    }
    bool QueueShortcut(Key key, VirtualKeyModifiers modifiers)
    {
        if (quitting || !shortcuts.TryGetValue((key, modifiers), out var action)) return false;
        if (overlay == "Customize layout" && key != Key.Escape) return true;
        // Let the key event unwind before removing a focused control or WebView.
        return DispatcherQueue.TryEnqueue(() =>
        {
            if (quitting) return;
            if (MenuOpen && key is not (Key.Escape or Key.F10) && !(key == Key.F && modifiers == VirtualKeyModifiers.Menu)) CloseMenu();
            action();
        });
    }
    bool acceleratorsReady;
    void AttachAccelerators()
    {
        if (quitting || acceleratorsReady) return;
        foreach (var (key, modifiers) in shortcuts.Keys)
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
            accelerator.Invoked += (_, e) => e.Handled = QueueShortcut(key, modifiers);
            root.KeyboardAccelerators.Add(accelerator);
        }
        acceleratorsReady = true;
    }

    void Shortcuts()
    {
        const VirtualKeyModifiers ctrl = VirtualKeyModifiers.Control, alt = VirtualKeyModifiers.Menu, shift = VirtualKeyModifiers.Shift;
        void Bind(Key key, VirtualKeyModifiers modifiers, Action action, string label = "", string? display = null)
        {
            shortcuts.Add((key, modifiers), action);
            if (label.Length == 0) return;
            var text = ((modifiers & ctrl) != 0 ? "Ctrl+" : "") + ((modifiers & alt) != 0 ? "Alt+" : "") + ((modifiers & shift) != 0 ? "Shift+" : "") + (display ?? key.ToString());
            keys.Add((label, text));
        }
        Bind(Key.F, alt, MainMenu, "Browser menu");
        Bind(Key.L, ctrl | alt, () => CustomizeLayout("Toolbar"), "Customize layout");
        Bind(Key.F10, 0, MainMenu);
        Bind(Key.E, ctrl | shift, ShowAddons, "Manage extensions");
        Bind(Key.F, ctrl | alt, ShowNoMusic, "NoMusic");
        Bind(Key.B, ctrl | alt, ShowHaramBlur, "HaramBlur");
        Bind(Key.P, ctrl | shift, OpenPasswords, "Open iCloud Passwords");
        Bind(Key.T, ctrl, () => NewTab(), "New tab");
        Bind(Key.O, ctrl, ChooseFiles, "Open files");
        Bind(Key.N, ctrl, () => NewTab("", false), "Regular tab with profile sign-ins");
        Bind(Key.N, ctrl | shift, () => NewTab("", true), "New private tab");
        Bind(Key.W, ctrl, () => CloseTab(Current), "Close tab");
        Bind(Key.F4, ctrl, () => CloseTab(Current));
        Bind(Key.T, ctrl | shift, Undo, "Reopen closed tab");
        Bind(Key.K, ctrl | shift, () => DuplicateTab(Current), "Duplicate tab");
        Bind(Key.L, ctrl, () => ShowAddress(), "Address bar");
        Bind(Key.L, ctrl | shift, CopyAddress, "Copy address");
        Bind(Key.Home, alt, GoHome, "Home");
        Bind(Key.F6, 0, () => ShowAddress());
        Bind(Key.D, alt, () => ShowAddress(), "Focus address bar");
        Bind(Key.K, ctrl, () => ShowAddress(true), "Search tabs and tools");
        Bind(Key.M, ctrl | shift, ShowProfiles, "Profiles");
        Bind(Key.R, ctrl, Reload, "Reload or stop");
        Bind(Key.F5, 0, Reload);
        Bind(Key.R, ctrl | shift, () => ToggleReader(Current), "Reading mode");
        Bind(Key.S, ctrl, ToggleLayout, "Toggle sidebar");
        Bind(Key.S, ctrl | shift, FlipTabPosition, "Switch between sidebar and top tabs");
        Bind(Key.Left, ctrl | alt, () => StepPane(-1), "Focus pane to the left");
        Bind(Key.Right, ctrl | alt, () => StepPane(1), "Focus pane to the right");
        Bind(Key.U, ctrl | shift, ToggleAppearance, "Toggle light and dark mode");
        Bind(Key.H, ctrl, () => ShowPanel("History"), "History");
        Bind(Key.Delete, ctrl | shift, ShowClearData, "Clear browsing data");
        Bind(Key.J, ctrl, () => ShowPanel("Downloads"), "Downloads");
        Bind(Key.D, ctrl, ToggleBookmark, "Toggle bookmark");
        Bind(Key.D, ctrl | shift, BookmarkTabs, "Bookmark regular tabs");
        Bind(Key.B, ctrl | shift, () => ShowPanel("Bookmarks"), "Bookmarks");
        Bind(Key.F, ctrl, FindOnPage, "Find on page");
        Bind(Key.F3, 0, () => FindAgain(false), "Next match");
        Bind(Key.F3, shift, () => FindAgain(true), "Previous match");
        Bind(Key.P, ctrl, PrintPage, "Print");
        Bind((Key)187, ctrl, () => ChangeZoom(1), "Zoom in", "+");
        Bind((Key)187, ctrl | shift, () => ChangeZoom(1));
        Bind(Key.Add, ctrl, () => ChangeZoom(1));
        Bind((Key)189, ctrl, () => ChangeZoom(-1), "Zoom out", "−");
        Bind(Key.Subtract, ctrl, () => ChangeZoom(-1));
        Bind(Key.Number0, ctrl, () => ChangeZoom(0), "Reset zoom", "0");
        Bind(Key.NumberPad0, ctrl, () => ChangeZoom(0));
        Bind((Key)188, ctrl, () => ShowPanel("Settings"), "Settings", ",");
        Bind(Key.F11, 0, () => { if (full) LeaveFullScreen(); else ToggleFull(); }, "Full screen");
        Bind(Key.N, ctrl | alt, () => AddPane(), "Add split pane");
        Bind(Key.Left, alt, () => Travel(-1), "Go back");
        Bind(Key.Right, alt, () => Travel(1), "Go forward");
        Bind(Key.Tab, ctrl, () => Step(1), "Next tab");
        Bind(Key.Tab, ctrl | shift, () => Step(-1), "Previous tab");
        Bind(Key.PageDown, ctrl, () => Step(1));
        Bind(Key.PageUp, ctrl, () => Step(-1));
        Bind(Key.PageDown, ctrl | shift, () => MoveTab(1), "Move tab forward", "Page Down");
        Bind(Key.PageUp, ctrl | shift, () => MoveTab(-1), "Move tab back", "Page Up");
        Bind(Key.Escape, 0, () =>
        {
            if (MenuOpen) CloseMenu(true);
            else if (overlay != null)
                Dismiss();
            else if (DismissFind())
                return;
            else if (full)
                LeaveFullScreen();
            else if (!Current.Local && pages.GetValueOrDefault(Current.Id)?.Loading == true)
                Reload();
        });
        for (int i = 1; i <= 9; i++)
        {
            int n = i;
            Bind((Key)((int)Key.Number0 + i), alt, () =>
            {
                if (!ModalSheet && state.Spaces.Count >= n && state.Index != n - 1)
                    SwitchSpace(state.Spaces[n - 1]);
            });
            Bind((Key)((int)Key.Number0 + i), ctrl, () =>
            {
                if (n == 9)
                    Select(Here.Tabs.Last());
                else if (Here.Tabs.Count >= n)
                    Select(Here.Tabs[n - 1]);
            });
        }
        keys.Add(("Select tab by number", "Ctrl+1–9"));
        keys.Add(("Select Space by number", "Alt+1–9"));
        keys.Add(("Close a panel", "Esc"));
        root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        // Text fields and the page can consume keys before accelerators bubble
        // up to the window. Reserve tab commands on the XAML preview path.
        root.PreviewKeyDown += (_, e) =>
        {
            if (e.Handled) return;
            // The map is already usable while native accelerators are being
            // deferred until the first input field is laid out.
            bool tabCommand = e.Key is Key.W or Key.T or Key.F4 or Key.Tab or Key.PageUp or Key.PageDown;
            if (acceleratorsReady && !tabCommand) return;
            var mods = KeyboardModifiers();
            if (acceleratorsReady && (mods & ctrl) == 0) return;
            if (e.Key is Key.W or Key.F4 && mods == ctrl && e.KeyStatus.WasKeyDown)
            {
                e.Handled = true; // A held close key should never empty the window.
                return;
            }
            e.Handled = QueueShortcut(e.Key, mods);
        };
    }
    void MoveTab(int direction)
    {
        int index = Here.Tabs.IndexOf(Current) + direction;
        if (index < 0 || index >= Here.Tabs.Count || Here.Tabs[index].Pinned != Current.Pinned)
            return;
        Here.Reorder(Current, Here.Tabs[index]);
        RenderTabs();
        Dirty();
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
