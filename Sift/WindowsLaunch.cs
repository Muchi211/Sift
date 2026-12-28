using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Sift;

// A shell activation is one validated address or one local HTML document.
// No search fallback, custom schemes, switches embedded in URLs or command execution.
internal sealed record WindowsLaunch(string Target, bool Html)
{
    internal static WindowsLaunch? Parse(params string[] args)
    {
        if (args.Length == 0) return new("", false);
        if (args.Length is not (1 or 2)) return null;
        string value = args[^1];
        if (value.Length is 0 or > 32760 || value.Contains('"') ||
            value.Any(c => char.IsControl(c) || Navigation.IsBidiControl(c))) return null;
        if ((args.Length == 1 || args[0] == "--open-html") &&
            LocalFiles.IsDrivePath(value) && LocalFiles.Kind(value) == FileKind.Html)
            return new(value, true);
        if ((args.Length == 1 || args[0] == "--open-url") &&
            (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
             value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) && Navigation.Web(value))
            return new(value, false);
        return null;
    }
}


// Each running copy has one message-only window on the interactive desktop.
// WM_COPYDATA copies one bounded string before returning. No URL is queued on
// disk. Only an ordinary HTTP(S) URL or a local HTML path can enter the UI.
internal sealed class WindowsHandoff : IDisposable
{
    internal const string Name = "SiftBrowser.Launch.v1";
    const uint CopyData = 0x004a, Protocol = 0x53465431;
    static readonly nint MessageOnly = -3;
    [StructLayout(LayoutKind.Sequential)]
    struct Message { internal nuint Id; internal int Size; internal nint Data; }

    delegate nint Callback(nint window, uint msg, nuint sender, nint data, nuint id, nuint reference);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint CreateWindowExW(uint styleEx, string kind, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint FindWindowExW(nint parent, nint after, string kind, string name);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint handle);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint handle, out uint process);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint process);
    [DllImport("user32.dll", ExactSpelling = true)]
    static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint sender, ref Message body, uint flags, uint timeout, out nuint reply);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint hwnd, Callback callback, nuint id, nuint reference);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(nint hwnd, Callback callback, nuint id);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint hwnd, uint msg, nuint sender, nint data);

    static bool SameCopy(nint handle, out uint pid)
    {
        pid = 0;
        if (handle == 0 || GetWindowThreadProcessId(handle, out pid) == 0 || pid == 0) return false;
        using var peer = Process.GetProcessById(checked((int)pid));
        using var self = Process.GetCurrentProcess();
        return peer.SessionId == self.SessionId && Environment.ProcessPath is string path &&
            string.Equals(peer.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase);
    }
    static nint Hidden(string title) => CreateWindowExW(0, "STATIC", title, 0, 0, 0, 0, 0, MessageOnly, 0, 0, 0);

    readonly Callback procedure;
    readonly Func<WindowsLaunch, bool> receive;
    nint window;

    internal WindowsHandoff(string name, Func<WindowsLaunch, bool> handler)
    {
        receive = handler;
        procedure = Receive;
        window = Hidden(name);
        if (window != 0 && !SetWindowSubclass(window, procedure, 1, 0)) Dispose();
    }
    internal bool Listening => window != 0;
    nint Receive(nint hwnd, uint msg, nuint sender, nint data, nuint id, nuint reference)
    {
        if (msg != CopyData) return DefSubclassProc(hwnd, msg, sender, data);
        try
        {
            if (data == 0 || !SameCopy((nint)sender, out _)) return 0;
            var body = Marshal.PtrToStructure<Message>(data);
            if (body.Id != Protocol || body.Size is < 0 or > 65520 || body.Size % 2 != 0) return 0;
            if (body.Size > 0 && body.Data == 0) return 0;
            var request = body.Size == 0 ? WindowsLaunch.Parse() :
                WindowsLaunch.Parse(Marshal.PtrToStringUni(body.Data, body.Size / 2));
            return request != null && receive(request) ? 1 : 0;
        }
        catch { return 0; } // A sending instance might already have exited.
    }
    internal static bool Send(string name, WindowsLaunch request)
    {
        if (request.Target.Length > 32760) return false;
        nint sender = 0, buffer = 0;
        try
        {
            nint target = 0;
            // A simultaneous startup may have created the mutex before the window.
            for (int i = 0; i < 40 && target == 0; i++)
            {
                target = FindWindowExW(MessageOnly, 0, "STATIC", name);
                if (target == 0) Thread.Sleep(40);
            }
            if (!SameCopy(target, out var pid)) return false;
            if (name == Name) AllowSetForegroundWindow(pid);
            sender = Hidden("");
            if (sender == 0) return false;
            buffer = Marshal.StringToHGlobalUni(request.Target);
            var body = new Message { Id = Protocol, Size = request.Target.Length * 2, Data = buffer };
            return SendMessageTimeoutW(target, CopyData, sender, ref body, 0x22, 4000, out var ack) != 0 && ack == 1;
        }
        catch { return false; }
        finally
        {
            if (buffer != 0) Marshal.FreeHGlobal(buffer);
            if (sender != 0) DestroyWindow(sender);
        }
    }
    public void Dispose()
    {
        if (window == 0) return;
        RemoveWindowSubclass(window, procedure, 1);
        DestroyWindow(window);
        window = 0;
    }
}
