using System.Runtime.InteropServices;
using System.Text;

namespace Cacad;

/// <summary>Finding other apps' windows.</summary>
internal static class AppWindows
{
    /// <summary>Every visible, titled top-level window, front to back, with its program (lower case, no ".exe").</summary>
    public static List<(IntPtr Hwnd, string Title, string Exe)> All()
    {
        var list = new List<(IntPtr, string, string)>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            if (DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return true;
            string title = Title(h);
            if (title.Length == 0) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid != Environment.ProcessId) list.Add((h, title, Exe(pid)));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static string Title(IntPtr h)
    {
        var sb = new StringBuilder(300);
        GetWindowText(h, sb, 300);
        return sb.ToString();
    }

    public static string Exe(uint pid) => ScreenTime.ExeOf(pid) is { } path ? Path.GetFileNameWithoutExtension(path).ToLowerInvariant() : "";

    public static string PathOf(IntPtr h)
    {
        GetWindowThreadProcessId(h, out uint pid);
        return ScreenTime.ExeOf(pid) ?? "";
    }

    /// <summary>Windows on the Store-app layer (notification pop-ups, the action centre), which EnumWindows skips.</summary>
    public static List<IntPtr> CoreWindows()
    {
        var list = new List<IntPtr>();
        IntPtr h = IntPtr.Zero;
        while (list.Count < 100 && (h = FindWindowEx(IntPtr.Zero, h, "Windows.UI.Core.CoreWindow", null)) != IntPtr.Zero) list.Add(h);
        return list;
    }

    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
}
