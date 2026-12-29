using System.Runtime.InteropServices;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;

namespace Sift;

// Owned by the hidden Quick Start window, on its UI thread. Explorer sends
// TaskbarCreated to top-level windows, including this unshown WinUI window.
internal sealed class QuickStartTray : IDisposable
{
    const uint Add = 0, Modify = 1, Delete = 2, SetFocus = 3, SetVersion = 4;
    const uint MessageFlag = 1, IconFlag = 2, TipFlag = 4, StateFlag = 8, ShowTipFlag = 0x80;
    const uint HiddenState = 1;
    const uint IconId = 1, Destroying = 0x0082, ContextMenu = 0x007B;
    const uint LeftUp = 0x0202, RightUp = 0x0205, Select = 0x0400, KeySelect = 0x0401;
    const uint OpenCommand = 1, ExitCommand = 2;

    // NOTIFYICONDATAW, including the timeout/version union and Vista tail.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct IconData
    {
        internal uint Size;
        internal nint Window;
        internal uint Id, Flags, CallbackMessage;
        internal nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
        internal uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Info;
        internal uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string InfoTitle;
        internal uint InfoFlags;
        internal Guid Identifier;
        internal nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point { internal int X, Y; }
    delegate nint Callback(nint hwnd, uint msg, nuint wParam, nint lParam, nuint id, nuint reference);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint hwnd, Callback proc, nuint id, nuint reference);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(nint hwnd, Callback proc, nuint id);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("shell32.dll", ExactSpelling = true)] static extern bool Shell_NotifyIconW(uint command, [In] ref IconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern nint LoadImageW(nint instance, string path, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern bool AppendMenuW(nint menu, uint flags, nuint id, string title);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint owner, nint rect);
    [DllImport("user32.dll")] static extern bool EndMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll", ExactSpelling = true)] static extern bool PostMessageW(nint hwnd, uint message, nuint wParam, nint lParam);

    readonly DispatcherQueue queue;
    readonly Callback procedure;
    readonly Action open, exit;
    readonly uint taskbarCreated;
    IconData data;
    bool attached, disposed, version4, pending, tracking;
    // Indicates successful registration, including a hidden test registration.
    internal bool Visible { get; private set; }

    internal QuickStartTray(Microsoft.UI.Xaml.Window host, Action open, Action exit, bool hiddenForTest = false)
    {
        this.open = open;
        this.exit = exit;
        queue = host.DispatcherQueue;
        procedure = Receive;
        try
        {
            taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
            data = new IconData
            {
                Size = (uint)Marshal.SizeOf<IconData>(),
                Window = WinRT.Interop.WindowNative.GetWindowHandle(host),
                CallbackMessage = RegisterWindowMessageW("Sift.QuickStartTray.v1"),
                Id = IconId, Flags = MessageFlag | IconFlag | TipFlag | ShowTipFlag | (hiddenForTest ? StateFlag : 0),
                State = hiddenForTest ? HiddenState : 0, StateMask = hiddenForTest ? HiddenState : 0,
                Tip = "Sift · Quick Start", Info = "", InfoTitle = "", Version = 4
            };
            if (data.Window == 0 || data.CallbackMessage == 0) return;
            // IMAGE_ICON, SM_CXSMICON / SM_CYSMICON, LR_LOADFROMFILE.
            data.Icon = LoadImageW(0, Path.Combine(AppContext.BaseDirectory, "Sift.ico"), 1,
                GetSystemMetrics(49), GetSystemMetrics(50), 0x10);
            if (data.Icon == 0) return;
            attached = SetWindowSubclass(data.Window, procedure, IconId, 0);
            if (attached) ShowIcon();
        }
        catch { } // The caller can close normally if the tray is unavailable.
        finally { if (!Visible) Dispose(); }
    }

    void ShowIcon()
    {
        if (disposed) return;
        bool restored = Shell_NotifyIconW(Add, ref data) || (Visible && Shell_NotifyIconW(Modify, ref data));
        Visible = restored;
        version4 = restored && Shell_NotifyIconW(SetVersion, ref data);
    }

    nint Receive(nint hwnd, uint msg, nuint wParam, nint lParam, nuint id, nuint reference)
    {
        try
        {
            if (msg == Destroying) Dispose();
            else if (!disposed && msg == taskbarCreated && taskbarCreated != 0)
                queue.TryEnqueue(ShowIcon);
            else if (!disposed && msg == data.CallbackMessage)
            {
                // Version 4 packs the event and icon ID into lParam. Legacy
                // shells put the ID in wParam and have no anchor coordinates.
                uint eventCode = (uint)lParam & 0xffff;
                if ((version4 ? ((uint)lParam >> 16) : (uint)wParam) != IconId || pending || tracking)
                    return 0;
                if (eventCode is Select or KeySelect or LeftUp) Dispatch(open);
                else if (eventCode == (version4 ? ContextMenu : RightUp))
                {
                    var point = new Point { X = (short)wParam, Y = (short)(wParam >> 16) };
                    if ((!version4 || (point.X == -1 && point.Y == -1)) && !GetCursorPos(out point)) return 0;
                    Dispatch(() => ShowMenu(point));
                }
                return 0;
            }
        }
        catch { } // Never unwind managed exceptions into the window procedure.
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    void Dispatch(Action action)
    {
        if (disposed || pending) return;
        pending = queue.TryEnqueue(() =>
        {
            pending = false;
            if (!disposed) action();
        });
    }

    void ShowMenu(Point point)
    {
        nint menu = CreatePopupMenu();
        if (menu == 0) return;
        uint choice;
        try
        {
            if (!AppendMenuW(menu, 0, OpenCommand, "&Open Sift") ||
                !AppendMenuW(menu, 0, ExitCommand, "E&xit Sift")) return;
            SetForegroundWindow(data.Window);
            tracking = true;
            // Return the command directly. Never route WM_COMMAND into WinUI.
            choice = TrackPopupMenu(menu, 0x100 | 0x80 | 0x02, point.X, point.Y, 0, data.Window, 0);
        }
        finally
        {
            tracking = false;
            DestroyMenu(menu);
            if (!disposed) PostMessageW(data.Window, 0, 0, 0);
        }
        if (disposed) return;
        if (choice == OpenCommand) Dispatch(open);
        else if (choice == ExitCommand) Dispatch(exit);
        else Shell_NotifyIconW(SetFocus, ref data);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (tracking) EndMenu();
        if (attached) RemoveWindowSubclass(data.Window, procedure, IconId);
        if (Visible) Shell_NotifyIconW(Delete, ref data);
        Visible = false;
        if (data.Icon != 0) DestroyIcon(data.Icon);
        data.Icon = 0;
    }
}
