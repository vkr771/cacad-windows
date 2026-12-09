using System.Runtime.InteropServices;

namespace Cacad;

/// <summary>Every app Windows knows (the Start menu's "All apps", which is the shell's Apps folder: desktop
/// programs and Store apps alike), and the app ID (AppUserModelID) of windows and shortcuts, which is how Windows
/// itself ties a window to its taskbar pin.</summary>
public static class ShellApps
{
    public const string Prefix = @"shell:AppsFolder\";

    public sealed record Entry(string Name, string Id)
    {
        public string Path => Prefix + Id;
    }

    /// <summary>All the apps in the Start menu, sorted by name.</summary>
    public static List<Entry> All()
    {
        var list = new List<Entry>();
        try
        {
            var iid = typeof(IShellItem).GUID;
            if (SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, ref iid, out var folder) != 0 || folder == null) return list;
            var bhid = BHID_EnumItems;
            var eiid = typeof(IEnumShellItems).GUID;
            if (folder.BindToHandler(IntPtr.Zero, ref bhid, ref eiid, out var pEnum) != 0 || pEnum == IntPtr.Zero) return list;
            var items = (IEnumShellItems)Marshal.GetObjectForIUnknown(pEnum);
            Marshal.Release(pEnum);
            while (items.Next(1, out var item, out uint got) == 0 && got == 1)
            {
                string? name = Name(item, SIGDN_NORMALDISPLAY), id = Name(item, SIGDN_PARENTRELATIVEPARSING);
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id)) list.Add(new Entry(name!, id!));
                Marshal.ReleaseComObject(item);
            }
            Marshal.ReleaseComObject(items);
            Marshal.ReleaseComObject(folder);
        }
        catch { }
        return list.GroupBy(e => e.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The display name of any shell path ("shell:AppsFolder\…", a shortcut, a program).</summary>
    public static string? DisplayName(string path)
    {
        try
        {
            var iid = typeof(IShellItem).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var item) != 0 || item == null) return null;
            string? n = Name(item, SIGDN_NORMALDISPLAY);
            Marshal.ReleaseComObject(item);
            return n;
        }
        catch { return null; }
    }

    /// <summary>An Apps-folder ID like "{1AC14E77-…}\cmd.exe" is a known folder plus a path: the program itself.</summary>
    public static string? ProgramOf(string id)
    {
        if (id.Length < 40 || id[0] != '{' || id[37] != '}' || id[38] != '\\') return null;
        try
        {
            if (!Guid.TryParse(id[..38], out var g)) return null;
            if (SHGetKnownFolderPath(ref g, 0, IntPtr.Zero, out var p) != 0) return null;
            string root = Marshal.PtrToStringUni(p) ?? "";
            Marshal.FreeCoTaskMem(p);
            string full = System.IO.Path.Combine(root, id[39..]);
            return full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
        }
        catch { return null; }
    }

    /// <summary>The program an Apps-folder entry starts, if it is a desktop one.</summary>
    public static string? Target(string path)
    {
        string? t = FileValue(path, new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), 2);
        return t != null && t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? t : null;
    }

    /// <summary>Where a Store app is installed, and its small logo in there.</summary>
    public static string? InstallPath(string path) => FileValue(path, new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 15);
    public static string? SmallLogo(string path) => FileValue(path, new Guid("86D40B4D-9069-443C-819A-2A54090DCCEC"), 2);

    /// <summary>The app ID of a packaged app's process (Store apps whose windows carry none of their own).</summary>
    public static string? ProcessId(IntPtr process)
    {
        var sb = new System.Text.StringBuilder(260);
        uint n = 260;
        try { return GetApplicationUserModelId(process, ref n, sb) == 0 && sb.Length > 0 ? sb.ToString() : null; }
        catch { return null; }
    }

    /// <summary>The app ID a window carries, if it set one (Store apps, browsers, many modern apps do).</summary>
    public static string? WindowId(IntPtr hwnd)
    {
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return null;
            string? v = Read(store);
            Marshal.ReleaseComObject(store);
            return v;
        }
        catch { return null; }
    }

    /// <summary>The app ID a shortcut carries, if any.</summary>
    public static string? FileId(string path) => FileValue(path, new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    private static string? FileValue(string path, Guid fmt, uint pid)
    {
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out var store) != 0 || store == null) return null;
            string? v = Read(store, fmt, pid);
            Marshal.ReleaseComObject(store);
            return v;
        }
        catch { return null; }
    }

    private static string? Read(IPropertyStore store) => Read(store, new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    private static string? Read(IPropertyStore store, Guid fmt, uint pid)
    {
        var key = new PROPERTYKEY { fmtid = fmt, pid = pid };
        var pv = new PROPVARIANT();
        if (store.GetValue(ref key, out pv) != 0) return null;
        try { return pv.vt == 31 && pv.p != IntPtr.Zero ? Marshal.PtrToStringUni(pv.p) : null; }   // VT_LPWSTR
        finally { PropVariantClear(ref pv); }
    }

    private static string? Name(IShellItem item, uint sigdn)
    {
        if (item.GetDisplayName(sigdn, out var p) != 0 || p == IntPtr.Zero) return null;
        string? s = Marshal.PtrToStringUni(p);
        Marshal.FreeCoTaskMem(p);
        return s;
    }

    // ================= COM =================

    private const uint SIGDN_NORMALDISPLAY = 0, SIGDN_PARENTRELATIVEPARSING = 0x80018001;
    private static readonly Guid BHID_EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint sigdn, out IntPtr name);
        [PreserveSig] int GetAttributes(uint mask, out uint attribs);
        [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("70629033-e363-4a28-a567-0db78006e6d7")]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint celt, [MarshalAs(UnmanagedType.Interface)] out IShellItem item, out uint fetched);
        [PreserveSig] int Skip(uint celt);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out IEnumShellItems e);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint i, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int Commit();
    }

    [StructLayout(LayoutKind.Sequential)] private struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] private struct PROPVARIANT { public ushort vt, r1, r2, r3; public IntPtr p; public IntPtr p2; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);
    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bc, int flags, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, System.Text.StringBuilder id);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT pv);
}
