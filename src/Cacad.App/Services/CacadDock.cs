using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using SkiaSharp;

namespace Cacad;

/// <summary>cacad's own taskbar. The Windows taskbar is hidden and cacad draws its own in its place: Start and
/// search in one glass bubble, your apps plain in the middle, and Wi-Fi, battery, sound and notifications in
/// another bubble, all together in the middle of the screen. One glass highlight flows from icon to icon under
/// the cursor, stretching as it goes; the icon under it lifts, and a label slides in above it.
///
/// Nothing in Explorer is patched. The Windows taskbar is only set to auto-hide and hidden, and cacad's bar takes
/// its place as an "app bar", so maximised windows stop above it. All of it goes back when the feature is turned
/// off or cacad closes. If cacad dies without putting it back, a small guard (cacad.exe --taskbar-guard, which
/// waits for cacad to exit) does; and cacad also mends it the next time it starts.</summary>
public sealed partial class CacadDock : IDisposable
{
    public static CacadDock? Instance { get; private set; }
    public static bool Supported => Environment.OSVersion.Version.Build >= 10240;

    private readonly IslandWindow _w;
    private SettingsStore S => _w.Settings;
    private DockWindow? _win;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _last, _appsAt = -9, _sysAt = -9, _hideAt = -9, _fsAt = -9, _zAt = -9;
    private bool _on, _fullscreen;
    private IntPtr _tray;
    private double _eager = -9;                  // windows are coming and going: look often until then
    private int _errors;

    public CacadDock(IslandWindow w)
    {
        _w = w;
        Instance = this;
        _timer.Tick += (_, _) =>
        {
            try { Tick(); }
            catch (Exception ex) { if (_errors++ < 5) try { File.AppendAllText(Path.Combine(SettingsStore.DataDir, "dock.log"), $"{DateTime.Now:HH:mm:ss} {ex}" + Environment.NewLine); } catch { } }
        };
        CX2.Changed += () => { Wake(); _win?.Redraw(); };
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += NetChanged;
        // Mend what an earlier cacad left behind if it was killed with the bar on.
        if (!S.TaskbarDock && S.DockPid != 0) GiveBack(S);
        Apply();
    }

    public void Apply()
    {
        bool want = S.TaskbarDock && Supported;
        if (want && !_on) Start();
        else if (!want && _on) Stop();
        _win?.KeepOnTop();
        _win?.Redraw();
        Wake();
    }

    // ================= taking over and giving back =================

    private void Start()
    {
        _on = true;
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero)
        {
            // Remember how the Windows taskbar was set (once: a killed run may already have changed it).
            if (S.DockSavedState < 0 || S.DockPid == 0) S.DockSavedState = (int)AppBar(ABM_GETSTATE, tray);
            var d = Data(tray); d.lParam = (IntPtr)(ABS_AUTOHIDE | (S.DockSavedState & ABS_ALWAYSONTOP));
            SHAppBarMessage(ABM_SETSTATE, ref d);
            ShowWindow(tray, SW_HIDE);
        }
        S.DockPid = Environment.ProcessId;
        S.Save();
        StartGuard();
        _win = new DockWindow(this);
        _win.Place();
        _win.Show();
        _appsAt = _sysAt = -9;
        NetChanged(null, EventArgs.Empty);
        _timer.Interval = 15;
        _timer.Start();
    }

    private void Stop()
    {
        _on = false;
        _timer.Stop();
        try { _win?.Close(); _win?.Dispose(); } catch { }
        _win = null;
        Wallpaper.LetGo();
        GiveBack(S);
    }

    /// <summary>Shows the Windows taskbar again with its own settings (also used by the guard).</summary>
    public static void GiveBack(SettingsStore s)
    {
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero)
        {
            int state = s.DockSavedState >= 0 ? s.DockSavedState : ABS_ALWAYSONTOP;
            var d = Data(tray); d.lParam = (IntPtr)state;
            SHAppBarMessage(ABM_SETSTATE, ref d);
            ShowWindow(tray, SW_SHOWNA);
        }
        s.DockPid = 0;
        s.DockSavedState = -1;
        try { s.Save(); } catch { }
    }

    private static Process? _guard;

    private static void StartGuard()
    {
        try
        {
            if (_guard is { HasExited: false }) return;
            string? exe = Environment.ProcessPath;
            if (exe == null) return;
            _guard = Process.Start(new ProcessStartInfo(exe, $"--taskbar-guard {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true });
        }
        catch { }
    }

    /// <summary>The guard: waits for cacad <paramref name="pid"/> to exit, then gives the taskbar back if that
    /// cacad still held it (it didn't get to put it back itself).</summary>
    public static void Guard(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            // It only waits: hand back the memory the start-up touched.
            GC.Collect();
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
            p.WaitForExit();
        }
        catch { }
        Thread.Sleep(400);
        var s = SettingsStore.Load();
        if (s.DockPid == pid) GiveBack(s);
    }

    public void Restore() { if (_on) Stop(); }

    public void Dispose()
    {
        Restore();
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= NetChanged;
        _timer.Dispose();
        if (Instance == this) Instance = null;
    }

    // ================= the frame =================

    /// <summary>Something is about to move: frames at full speed from the next one on. It slows down again by itself.</summary>
    public void Wake() { if (_on && _timer.Interval > 30) _timer.Interval = 15; }

    /// <summary>A window opened, closed or came forward (Windows tells the bar).</summary>
    public void WindowsChanged()
    {
        // Now, and often for a moment: a new window has no icon, title or place yet when the word comes.
        _appsAt = -9;
        _eager = _clock.Elapsed.TotalSeconds + 1.5;
        Wake();
    }

    private void Tick()
    {
        if (_win == null) return;
        double now = _clock.Elapsed.TotalSeconds, dt = Math.Clamp(now - _last, 0.001, 0.05);
        // The first frame after a rest is an ordinary one, not a leap.
        if (_timer.Interval > 30) dt = Math.Min(dt, 0.016);
        _last = now;

        // Explorer shows its taskbar again now and then (the Start menu, a new screen): keep it hidden.
        if (now - _hideAt > 0.1)
        {
            _hideAt = now;
            if (!IsWindow(_tray)) _tray = FindWindow("Shell_TrayWnd", null);
            if (_tray != IntPtr.Zero && IsWindowVisible(_tray)) ShowWindow(_tray, SW_HIDE);
        }
        if (now - _fsAt > 0.5)
        {
            _fsAt = now;
            bool fs = Fullscreen.Active(Screen.PrimaryScreen!.Bounds);
            if (fs != _fullscreen) { _fullscreen = fs; if (fs) { _win.Hide(); _win.LetGo(); } else { _win.Show(); _win.Redraw(); } }
        }
        if (_fullscreen) { Pace(250); return; }
        if (now - _zAt > 1) { _zAt = now; _win.KeepOnTop(); }
        double since = now - _appsAt;
        if (since > (now < _eager ? 0.25 : CX2.TaskbarLook) || since > 0.1 && GetForegroundWindow() != Foreground) { _appsAt = now; RefreshApps(); }
        if (now - _sysAt > 2) { _sysAt = now; RefreshSystem(); }
        WatchOverflow(now);
        _win.Frame(now, dt);
        Pace(_win.Moving ? CX2.TaskbarMoving(_win.PaintMs) : (int)Math.Clamp(_win.Wait * 1000, 15, CX2.TaskbarRest));
    }

    private void Pace(int ms) { if (_timer.Interval != ms) _timer.Interval = ms; }

    /// <summary>Lets go of icons and lists that can be read again: what Command found, the pins looked up for the
    /// picker, icons of apps no longer on the bar. <paramref name="icons"/>: only the icons.</summary>
    public static void LetGo(bool icons = false)
    {
        var keep = new HashSet<SKImage>(ReferenceEqualityComparer.Instance);
        if (Instance is { } d)
        {
            if (d._picker is not { IsDisposed: false, Visible: true }) d._identities.Clear();
            if (d.Found.Count == 0)
            {
                d._foundCache.Clear();
                if (!icons) _allApps = null;
            }
            foreach (var a in d.Apps.Concat(d.Found)) if (a.Icon != null) keep.Add(a.Icon);
        }
        AppIcons.LetGo(keep);
    }

    // ================= apps =================

    public sealed class App
    {
        public string Key = "";
        public string Name = "";
        public string? Pin;          // what it is pinned by: a shortcut, a program, or shell:AppsFolder\<app id>
        public string? Exe;
        public string? Aumid;        // its app ID, which ties windows to it the way Windows does
        public readonly List<IntPtr> Windows = new();
        public SKImage? Icon;
        public bool Gone;
        // animation
        public readonly Spring Appear = new(0, (260, 2 * Math.Sqrt(260) * 0.8), 0.002);
        public readonly Spring Lift = new(0, (420, 2 * Math.Sqrt(420) * 0.55), 0.002);
        public readonly Spring Press = new(0, (700, 2 * Math.Sqrt(700) * 0.6), 0.002);
        public readonly Spring Wob = new(0, (520, 2 * Math.Sqrt(520) * 0.12), 0.002);   // jelly wobble
        public readonly Spring Run = new(0, (300, 2 * Math.Sqrt(300) * 0.9), 0.002);    // the dot: 0 none, 1 running, 2 active
        public float X;              // where its slot starts, this frame
        public readonly Spring Slide = new(double.NaN, (380, 2 * Math.Sqrt(380) * 0.82), 0.3);   // where it is drawn, sliding to X
    }

    public readonly List<App> Apps = new();

    /// <summary>Where the app in front sits on cacad's taskbar (screen x of its icon's middle), for the pet to walk
    /// to. Null when the bar is off, hidden, or isn't a row.</summary>
    public float? ActiveAppX()
    {
        if (_win == null || !_win.Visible || _fullscreen) return null;
        var a = Apps.Find(x => !x.Gone && x.Windows.Contains(Foreground));
        return a == null ? null : _win.AppScreenX(a);
    }
    public IntPtr Foreground;

    private static readonly string PinDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    private List<string> Pins()
    {
        if (S.DockPins == null)
        {
            // First time: the apps you pinned to the Windows taskbar.
            try { S.DockPins = Directory.Exists(PinDir) ? Directory.GetFiles(PinDir, "*.lnk").OrderBy(File.GetCreationTimeUtc).ToList() : new(); }
            catch { S.DockPins = new(); }
            S.Save();
        }
        return S.DockPins;
    }

    private void RefreshApps()
    {
        var pins = Pins();
        WatchWindowsPins(pins);
        var seen = new HashSet<string>();
        foreach (var a in Apps) a.Windows.Clear();

        // pinned
        foreach (var pin in pins.ToList())
        {
            bool shellApp = pin.StartsWith(ShellApps.Prefix, StringComparison.OrdinalIgnoreCase);
            if (!shellApp && !File.Exists(pin)) continue;
            string key = "pin:" + pin.ToLowerInvariant();
            if (Apps.Find(a => a.Key == key) is null)
            {
                var made = PinnedApp(key, pin);
                // The same app pinned twice (its shortcut and its Start menu entry): one is enough.
                if (Apps.Exists(a => seen.Contains(a.Key) && SamePin(a, made)))
                {
                    pins.Remove(pin);
                    S.Save();
                    continue;
                }
                Apps.Add(made);
            }
            seen.Add(key);
        }

        // running windows, in z-order (top first)
        IntPtr h = IntPtr.Zero;
        int guard = 0;
        while ((h = FindWindowEx(IntPtr.Zero, h, null, null)) != IntPtr.Zero && guard++ < 3000)
        {
            if (!IsTaskWindow(h)) continue;
            string? exe = WindowExe(h), aumid = ShellApps.WindowId(h) ?? PackageId(h);
            App? app = Match(exe, aumid);
            if (app == null)
            {
                string key = aumid != null ? "id:" + aumid.ToLowerInvariant() : exe != null ? "exe:" + exe.ToLowerInvariant() : "hwnd:" + h;
                seen.Add(key);
                app = Apps.Find(a => a.Key == key);
                if (app == null)
                {
                    // A Store app's program lives in WindowsApps: its name and icon come from the Start menu instead.
                    bool store = exe == null || exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase);
                    string? shellPath = aumid != null ? ShellApps.Prefix + aumid : null;
                    app = new App { Key = key, Exe = exe, Aumid = aumid };
                    app.Name = (store && shellPath != null ? ShellApps.DisplayName(shellPath) : null) ?? (exe != null ? Describe(exe) : Title(h));
                    app.Icon = (store && shellPath != null ? Image(shellPath) : null) ?? (exe != null && !store ? Image(exe) : null) ?? WindowIcon(h) ?? (exe != null ? Image(exe) : null);
                    Apps.Add(app);
                }
            }
            else seen.Add(app.Key);
            app.Windows.Add(h);
        }

        // An icon that wasn't ready (a shortcut or program still being written): try again until it is.
        if (Environment.TickCount64 - _iconsAt > 1000)
        {
            _iconsAt = Environment.TickCount64;
            foreach (var a in Apps)
                if (a.Icon == null && !a.Gone)
                    a.Icon = (a.Pin != null ? Image(a.Pin) : null) ?? (a.Exe != null ? Image(a.Exe) : null) ?? (a.Windows.Count > 0 ? WindowIcon(a.Windows[0]) : null);
        }

        foreach (var a in Apps)
        {
            bool keep = seen.Contains(a.Key);
            if (!keep && !a.Gone) a.Gone = true;
            if (keep && a.Gone) a.Gone = false;
            a.Appear.To(a.Gone ? 0 : 1);
        }
        Apps.RemoveAll(a => a.Gone && a.Appear.Value < 0.02);

        Foreground = GetForegroundWindow();
        foreach (var a in Apps) a.Run.To(a.Windows.Contains(Foreground) ? 2 : a.Windows.Count > 0 ? 1 : 0);
    }

    private long _iconsAt, _pinsAt;
    private HashSet<string>? _windowsPins;

    /// <summary>An app pinned to the Windows taskbar while cacad's is up (Start's "Pin to taskbar") is pinned here too.</summary>
    private void WatchWindowsPins(List<string> pins)
    {
        if (Environment.TickCount64 - _pinsAt < 1000) return;
        _pinsAt = Environment.TickCount64;
        try
        {
            var now = Directory.Exists(PinDir) ? new HashSet<string>(Directory.GetFiles(PinDir, "*.lnk"), StringComparer.OrdinalIgnoreCase) : new();
            if (_windowsPins != null)
            {
                bool any = false;
                foreach (var f in now)
                    if (!_windowsPins.Contains(f) && !pins.Contains(f, StringComparer.OrdinalIgnoreCase)) { pins.Add(f); any = true; }
                if (any) S.Save();
            }
            _windowsPins = now;
        }
        catch { }
    }

    private static bool Eq(string? a, string? b) => a != null && b != null && a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The app on the bar a window belongs to: by its app ID first, as Windows does it, then by its program.
    /// Pins are looked at before anything else.</summary>
    private App? Match(string? exe, string? aumid)
    {
        var live = Apps.Where(a => !a.Gone).OrderBy(a => a.Pin == null).ToList();
        App? hit = aumid != null ? live.Find(a => Eq(a.Aumid, aumid)) : null;
        if (hit != null || exe == null) return hit;
        hit = live.Find(a => Eq(a.Exe, exe));
        if (hit != null) return hit;
        string plain = Plain(exe);
        return live.Find(a => a.Pin != null && a.Exe != null && (Plain(a.Exe) == plain || Started(a, exe)));
    }

    private static readonly System.Text.RegularExpressions.Regex VersionDir =
        new(@"\\(app-|v)?\d+(\.\d+)+[^\\]*(?=\\)|\\current(?=\\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>A program's path without the version folder an update moves it out of (app-1.0.9, 126.0.1…).</summary>
    private static string Plain(string exe) => VersionDir.Replace(exe, "").ToLowerInvariant();

    /// <summary>Whether a pinned starter program (an updater, a launcher) is what runs <paramref name="exe"/>: both live
    /// in the same install folder, and the window's program carries the pin's name.</summary>
    private static bool Started(App pin, string exe)
    {
        string? a = Path.GetDirectoryName(pin.Exe), b = Path.GetDirectoryName(exe);
        if (a == null || b == null || a.Length < 12 || a.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) return false;
        bool within = (b + "\\").StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase) || (a + "\\").StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase);
        if (!within) return false;
        string name = Letters(pin.Name);
        return name.Length > 2 && (Letters(Path.GetFileNameWithoutExtension(exe)) == name || Letters(Describe(exe)) == name);
    }

    private static string Letters(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>Whether two pins are the same app.</summary>
    private static bool SamePin(App a, App b)
    {
        if (a.Pin == null || b.Pin == null) return false;
        if (a.Aumid != null && b.Aumid != null) return Eq(a.Aumid, b.Aumid);
        return a.Exe != null && b.Exe != null && Plain(a.Exe) == Plain(b.Exe)
            && (Eq(a.Name, b.Name) || a.Pin.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || b.Pin.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
    }

    private static readonly Dictionary<uint, string?> PidPackage = new();

    /// <summary>The app ID of the packaged app a window belongs to, when the window itself carries none.</summary>
    private static string? PackageId(IntPtr h)
    {
        if (ClassOf(h) == "ApplicationFrameWindow")
        {
            h = FindWindowEx(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
            if (h == IntPtr.Zero) return null;
        }
        GetWindowThreadProcessId(h, out uint pid);
        if (PidPackage.TryGetValue(pid, out var id)) return id;
        IntPtr p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (p != IntPtr.Zero) { id = ShellApps.ProcessId(p); CloseHandle(p); }
        if (PidPackage.Count > 400) PidPackage.Clear();
        return PidPackage[pid] = id;
    }

    /// <summary>An app from a pin: a shortcut, a program, or an entry of the Start menu's app list.</summary>
    private App PinnedApp(string key, string pin)
    {
        var app = new App { Key = key, Pin = pin };
        if (pin.StartsWith(ShellApps.Prefix, StringComparison.OrdinalIgnoreCase))
        {
            string id = pin[ShellApps.Prefix.Length..];
            app.Exe = ShellApps.ProgramOf(id);
            if (app.Exe == null) { app.Aumid = id; if (!id.StartsWith("Microsoft.AutoGenerated", StringComparison.OrdinalIgnoreCase)) app.Exe = ShellApps.Target(pin); }
            app.Name = ShellApps.DisplayName(pin) ?? id;
        }
        else if (pin.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { app.Exe = pin; app.Name = Describe(pin); }
        else
        {
            app.Exe = LinkTarget(pin);
            app.Aumid = ShellApps.FileId(pin);
            app.Name = Path.GetFileNameWithoutExtension(pin);
        }
        if (Eq(app.Aumid, "Microsoft.Windows.Explorer")) app.Exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        app.Icon = Image(pin) ?? (app.Exe != null ? Image(app.Exe) : null);
        return app;
    }

    public int IconPx => (int)Math.Round(S.DockIconSize * (_win?.Scale ?? 1) * 2);   // loaded at twice, drawn crisp

    private SKImage? Image(string path) => AppIcons.Get(path, Math.Max(64, IconPx));

    private static readonly Dictionary<string, string> Descriptions = new(StringComparer.OrdinalIgnoreCase);

    private static string Describe(string exe)
    {
        if (Descriptions.TryGetValue(exe, out var d)) return d;
        try { d = FileVersionInfo.GetVersionInfo(exe).FileDescription ?? ""; } catch { d = ""; }
        if (string.IsNullOrWhiteSpace(d)) d = Path.GetFileNameWithoutExtension(exe);
        return Descriptions[exe] = d.Trim();
    }

    /// <summary>Whether Windows would give this window a taskbar button.</summary>
    private static bool IsTaskWindow(IntPtr h)
    {
        if (!IsWindowVisible(h)) return false;
        long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
        bool app = (ex & WS_EX_APPWINDOW) != 0;
        if (!app && ((ex & WS_EX_TOOLWINDOW) != 0 || (ex & WS_EX_NOACTIVATE) != 0 || GetWindow(h, GW_OWNER) != IntPtr.Zero)) return false;
        if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0) return false;
        if (GetWindowTextLength(h) == 0) return false;
        string cls = ClassOf(h);
        return cls is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow");
    }

    private static readonly Dictionary<uint, string?> PidExe = new();

    private static string? WindowExe(IntPtr h)
    {
        // A store app's frame belongs to ApplicationFrameHost; the app itself is the core window inside it.
        if (ClassOf(h) == "ApplicationFrameWindow")
        {
            IntPtr core = FindWindowEx(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
            if (core == IntPtr.Zero) return null;
            h = core;
        }
        GetWindowThreadProcessId(h, out uint pid);
        if (PidExe.TryGetValue(pid, out var exe)) return exe;
        exe = null;
        IntPtr p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (p != IntPtr.Zero)
        {
            var sb = new StringBuilder(1024);
            int n = sb.Capacity;
            if (QueryFullProcessImageName(p, 0, sb, ref n)) exe = sb.ToString();
            CloseHandle(p);
        }
        if (PidExe.Count > 400) PidExe.Clear();
        return PidExe[pid] = exe;
    }

    private static string Title(IntPtr h)
    {
        var sb = new StringBuilder(256);
        GetWindowText(h, sb, 256);
        return sb.ToString();
    }

    private static string ClassOf(IntPtr h) { var sb = new StringBuilder(128); GetClassName(h, sb, 128); return sb.ToString(); }

    private static SKImage? WindowIcon(IntPtr h)
    {
        SendMessageTimeout(h, WM_GETICON, (IntPtr)1, IntPtr.Zero, SMTO_ABORTIFHUNG, 100, out IntPtr icon);
        if (icon == IntPtr.Zero) icon = GetClassLongPtr(h, GCLP_HICON);
        if (icon == IntPtr.Zero) return null;
        try
        {
            using var ic = System.Drawing.Icon.FromHandle(icon);
            using var bmp = ic.ToBitmap();
            using var ms = new MemoryStream();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            using var sk = SKBitmap.Decode(ms.ToArray());
            return sk == null ? null : AppIcons.Fit(sk, 96);
        }
        catch { return null; }
    }

    private static string? LinkTarget(string lnk)
    {
        try
        {
            var link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(lnk, 0);
            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            Marshal.FinalReleaseComObject(link);
            string t = sb.ToString();
            if (t.Contains('~')) t = Path.GetFullPath(t);
            return t.Length > 0 && t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? t : null;
        }
        catch { return null; }
    }

    // ================= what clicks do =================

    public void Click(App a)
    {
        if (a.Windows.Count == 0) { Launch(a); return; }
        IntPtr fg = GetForegroundWindow();
        int i = a.Windows.IndexOf(fg);
        if (a.Windows.Count == 1 && i == 0 && !IsIconic(fg)) { ShowWindowAsync(fg, SW_MINIMIZE); return; }
        // Several windows: each click brings the next one.
        Activate(i >= 0 ? a.Windows[(i + 1) % a.Windows.Count] : a.Windows[0]);
    }

    public void Launch(App a)
    {
        try
        {
            string? what = a.Pin ?? a.Exe ?? (a.Aumid != null ? ShellApps.Prefix + a.Aumid : null);
            if (what == null) return;
            if (what.StartsWith(ShellApps.Prefix, StringComparison.OrdinalIgnoreCase)) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + what + "\"") { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo(what) { UseShellExecute = true });
        }
        catch { }
    }

    /// <summary>Brings a window to the front. cacad's bar never takes focus, so Windows' focus rules would refuse a
    /// plain SetForegroundWindow; joining the input of the window in front for a moment lets it through.</summary>
    public static void Activate(IntPtr h)
    {
        if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
        IntPtr fg = GetForegroundWindow();
        uint me = GetCurrentThreadId(), them = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
        bool joined = them != 0 && them != me && AttachThreadInput(me, them, true);
        try
        {
            BringWindowToTop(h);
            SetForegroundWindow(h);
        }
        finally { if (joined) AttachThreadInput(me, them, false); }
        if (GetForegroundWindow() != h) SwitchToThisWindow(h, true);
    }

    public void Close(App a) { foreach (var h in a.Windows) PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }

    public bool Pinned(App a) => a.Pin != null;

    /// <summary>Puts <paramref name="a"/> before <paramref name="before"/> (or last), and remembers the order of the
    /// pinned ones.</summary>
    public void Move(App a, App? before)
    {
        if (a == before) return;
        Apps.Remove(a);
        int at = before == null ? Apps.Count : Apps.IndexOf(before);
        Apps.Insert(at < 0 ? Apps.Count : at, a);
        var pins = Pins();
        var ordered = Apps.Where(x => x.Pin != null).Select(x => x.Pin!).ToList();
        ordered.AddRange(pins.Where(p => !ordered.Contains(p, StringComparer.OrdinalIgnoreCase)));
        if (!ordered.SequenceEqual(pins)) { pins.Clear(); pins.AddRange(ordered); S.Save(); }
    }

    /// <summary>Whether a running app can be pinned: anything with a program or an app ID.</summary>
    public static bool CanPin(App a) => a.Pin != null || a.Exe != null || a.Aumid != null;

    public void TogglePin(App a)
    {
        if (a.Pin != null) Unpin(a.Pin);
        else
        {
            // A Store app (or anything without a program of its own to start) is pinned by its app ID, like Windows does.
            bool store = a.Exe == null || a.Exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase);
            string? pin = store && a.Aumid != null ? ShellApps.Prefix + a.Aumid : a.Exe ?? (a.Aumid != null ? ShellApps.Prefix + a.Aumid : null);
            if (pin != null) Pin(pin);
        }
    }

    /// <summary>Pins anything: a shortcut, a program, or shell:AppsFolder\&lt;app id&gt; (any app in the Start menu).</summary>
    public void Pin(string pin)
    {
        var pins = Pins();
        if (pins.Contains(pin, StringComparer.OrdinalIgnoreCase)) return;
        // Already there under another name (the Start menu's entry of a pinned shortcut)?
        var made = PinnedApp("pin:" + pin.ToLowerInvariant(), pin);
        if (Apps.Exists(a => SamePin(a, made))) return;
        AppIcons.Forget(pin);
        pins.Add(pin);
        Changed();
    }

    public void Unpin(string pin)
    {
        var gone = PinnedApp("", pin);
        var same = Apps.Where(a => a.Pin != null && SamePin(a, gone)).Select(a => a.Pin!).ToList();
        Pins().RemoveAll(p => p.Equals(pin, StringComparison.OrdinalIgnoreCase) || same.Contains(p));
        Changed();
    }

    private readonly Dictionary<string, App> _identities = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether it is pinned, in this form or another (a shortcut to the same app).</summary>
    public bool IsPinned(string pin)
    {
        if (Pins().Contains(pin, StringComparer.OrdinalIgnoreCase)) return true;
        if (!_identities.TryGetValue(pin, out var id)) _identities[pin] = id = PinnedApp("", pin);
        return Apps.Exists(a => SamePin(a, id));
    }

    private void Changed()
    {
        S.Save();
        // Rebuild, keeping what is on screen steady; the new pin grows in.
        var keep = Apps.ToDictionary(a => a.Key, a => a.Appear.Value);
        Apps.Clear();
        RefreshApps();
        foreach (var x in Apps) if (keep.TryGetValue(x.Key, out var v)) x.Appear.Snap(v);
        _win?.Redraw();
        Wake();
    }

    private PinPicker? _picker;

    /// <summary>The list of every app in the Start menu, to pin any of them.</summary>
    public void ShowPicker()
    {
        if (_picker is { IsDisposed: false }) { _picker.Activate(); return; }
        _picker = new PinPicker(this);
        _picker.Show();
        Activate(_picker.Handle);
    }

    public static void Keys(params byte[] vks)
    {
        foreach (var k in vks) keybd_event(k, 0, 0, UIntPtr.Zero);
        foreach (var k in vks.Reverse()) keybd_event(k, 0, 2, UIntPtr.Zero);
    }

    public static void ShowSettings()
    {
        var hwnd = Native.FindWindow(null, "cacad");
        if (hwnd != IntPtr.Zero) Native.PostMessage(hwnd, Native.WM_CACAD_SHOW_SETTINGS, IntPtr.Zero, IntPtr.Zero);
    }

    public static void Open(string uri) { try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { } }

    /// <summary>Windows' hidden-icons panel, opened above (x, y).</summary>
    public static void Overflow(int x, int y)
    {
        IntPtr o = FindWindow("NotifyIconOverflowWindow", null);
        if (o == IntPtr.Zero) return;
        if (IsWindowVisible(o)) { ShowWindow(o, SW_HIDE); return; }
        GetWindowRect(o, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        SetWindowPos(o, HWND_TOPMOST, x - w / 2, y - h, 0, 0, SWP_NOSIZE | SWP_SHOWWINDOW);
        SetForegroundWindow(o);
        _overflow = o;
        _overflowNear = -1;
    }

    private static IntPtr _overflow;
    private static double _overflowNear = -1;

    /// <summary>Closes the hidden-icons panel once the cursor has been away from it (and the arrow) a moment.</summary>
    private void WatchOverflow(double now)
    {
        if (_overflow == IntPtr.Zero) return;
        if (!IsWindowVisible(_overflow)) { _overflow = IntPtr.Zero; return; }
        var cur = Cursor.Position;
        bool near = GetWindowRect(_overflow, out var r) && cur.X >= r.Left - 20 && cur.X <= r.Right + 20 && cur.Y >= r.Top - 20 && cur.Y <= Screen.PrimaryScreen!.Bounds.Bottom;
        if (near || _overflowNear < 0) _overflowNear = now;
        else if (now - _overflowNear > 0.9) { ShowWindow(_overflow, SW_HIDE); _overflow = IntPtr.Zero; }
    }

    // ================= system state =================

    public string Net = "wifi";   // wifi | ethernet | off
    public float BatteryLevel = 1;
    public bool HasBattery, Charging;

    private int _netLooking;

    /// <summary>The network came, went or changed. Asking Windows which one it is takes a good 60 ms, so not on the
    /// window's thread.</summary>
    private void NetChanged(object? sender, EventArgs e)
    {
        if (!_on || Interlocked.Exchange(ref _netLooking, 1) == 1) return;
        Task.Run(async () =>
        {
            try { LookAtNet(); await Task.Delay(1500); LookAtNet(); }   // again once it has settled
            finally { Volatile.Write(ref _netLooking, 0); }
        });
    }

    private void LookAtNet()
    {
        try
        {
            var up = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                         && n.NetworkInterfaceType is not (System.Net.NetworkInformation.NetworkInterfaceType.Loopback or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel)
                         && !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) && !n.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase))
                .ToList();
            Net = up.Any(n => n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211) ? "wifi"
                : up.Any(n => n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ethernet) ? "ethernet" : "off";
        }
        catch { }
    }

    private int _netTurn;

    private void RefreshSystem()
    {
        // Windows says when the network changes; a look every half minute is for the times it doesn't.
        if (++_netTurn % 15 == 0) NetChanged(null, EventArgs.Empty);
        var ps = SystemInformation.PowerStatus;
        HasBattery = ps.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery && ps.BatteryChargeStatus != BatteryChargeStatus.Unknown;
        BatteryLevel = Math.Clamp(ps.BatteryLifePercent, 0, 1);
        Charging = ps.PowerLineStatus == PowerLineStatus.Online;
    }

    public float Volume => _w.Audio.Volume;
    public bool Muted => _w.Audio.Muted;
    public void Nudge(float d) { try { _w.Audio.Volume = Math.Clamp(_w.Audio.Volume + d, 0, 1); } catch { } }
    public void SetVolume(float v) { try { _w.Audio.Volume = Math.Clamp(v, 0, 1); if (v > 0 && _w.Audio.Muted) _w.Audio.Muted = false; } catch { } }
    public void ToggleMute() { try { _w.Audio.Muted = !_w.Audio.Muted; } catch { } }
    public SettingsStore Settings => S;

    // ================= app bar =================

    internal static void RegisterBar(IntPtr hwnd, Rectangle screen, int height, bool add, bool left = false)
    {
        if (left)
        {
            var l = Data(hwnd);
            if (add) { l.uCallbackMessage = RegisterWindowMessage("cacad-dock-appbar"); SHAppBarMessage(ABM_NEW, ref l); }
            l.uEdge = ABE_LEFT;
            l.rc = new RECT { Left = screen.Left, Right = screen.Left + height, Top = screen.Top, Bottom = screen.Bottom };
            SHAppBarMessage(ABM_QUERYPOS, ref l);
            l.rc.Right = l.rc.Left + height;
            SHAppBarMessage(ABM_SETPOS, ref l);
            return;
        }
        var d = Data(hwnd);
        if (add) { d.uCallbackMessage = RegisterWindowMessage("cacad-dock-appbar"); SHAppBarMessage(ABM_NEW, ref d); }
        d.uEdge = ABE_BOTTOM;
        d.rc = new RECT { Left = screen.Left, Right = screen.Right, Top = screen.Bottom - height, Bottom = screen.Bottom };
        SHAppBarMessage(ABM_QUERYPOS, ref d);
        d.rc.Top = d.rc.Bottom - height;
        SHAppBarMessage(ABM_SETPOS, ref d);
    }

    internal static void UnregisterBar(IntPtr hwnd) { var d = Data(hwnd); SHAppBarMessage(ABM_REMOVE, ref d); }

    private static APPBARDATA Data(IntPtr h) => new() { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = h };
    private static uint AppBar(uint msg, IntPtr h) { var d = Data(h); return (uint)SHAppBarMessage(msg, ref d).ToInt64(); }

    // ================= Win32 =================

    private const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3, ABM_GETSTATE = 4, ABM_SETSTATE = 10;
    private const int ABS_AUTOHIDE = 1, ABS_ALWAYSONTOP = 2, ABE_LEFT = 0, ABE_BOTTOM = 3;
    private const int SW_HIDE = 0, SW_SHOWNA = 8, SW_MINIMIZE = 6, SW_RESTORE = 9;
    private const int GWL_EXSTYLE = -20, GCLP_HICON = -14, DWMWA_CLOAKED = 14;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;
    private const uint GW_OWNER = 4, WM_GETICON = 0x7F, WM_CLOSE = 0x10, SMTO_ABORTIFHUNG = 2, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint SWP_NOSIZE = 0x1, SWP_SHOWWINDOW = 0x40;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public int uEdge; public RECT rc; public IntPtr lParam; }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class ShellLink { }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW { void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr data, uint flags); }

    [DllImport("shell32.dll")] private static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? name);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern IntPtr GetClassLongPtr(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern void SwitchToThisWindow(IntPtr h, bool alt);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr p, nint min, nint max);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr p, int flags, StringBuilder name, ref int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
}

/// <summary>The bar itself: a layered window along the bottom of the main screen, drawn with Skia. Fully clear
/// pixels let the mouse through; the bar's own strip is filled with an all-but-invisible colour so it takes
/// clicks like a taskbar, while the room above it (for the labels) stays click-through.</summary>
internal sealed partial class DockWindow : Form
{
    private readonly CacadDock _d;
    private IntPtr _memDC, _dib, _bits, _old;
    private SKSurface? _surface;
    private int _bw, _bh;
    private bool _registered;

    public float Scale = 1;
    private int _barH, _roomH;               // the bar's strip, and the room above it for labels
    private Rectangle _screen;

    // Hit targets, laid out each frame: (kind, rect in window px, app).
    private readonly List<(string Kind, SKRect R, CacadDock.App? App)> _targets = new();
    private int _hover = -1, _press = -1;
    private string _hoverKey = "";

    // The flowing highlight.
    private readonly Spring _hlL = new(0, (300, 30), 0.2), _hlR = new(0, (300, 30), 0.2), _hlA = new(0, (260, 26), 0.002);
    private readonly Spring _tipA = new(0, (300, 30), 0.002), _tipX = new(0, (260, 28), 0.2), _show = new(0, (170, 2 * Math.Sqrt(170) * 0.75), 0.002);
    private bool _hlInit;
    private string _tip = "";
    private bool _dirty = true;

    public DockWindow(CacadDock d)
    {
        _d = d;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = "cacad taskbar";
        _show.To(1);
        AllowDrop = true;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8;   // layered, toolwindow, no-activate, topmost
            return cp;
        }
    }

    private (string, bool, int) _placed;
    private Rectangle _want;
    private bool _registeredLeft;

    public void Place()
    {
        _screen = Screen.PrimaryScreen!.Bounds;
        Scale = DeviceDpi / 96f;
        if (IsHandleCreated) Scale = GetDpiForWindow(Handle) / 96f;
        float icon = _d.Settings.DockIconSize * Scale;
        _barH = (int)Math.Round(icon + 22 * Scale);
        _roomH = (int)Math.Round(46 * Scale + (_d.Settings.DockType == "mac" ? icon * MagMax : 0));
        int h = _barH + _roomH, reserve = _barH;
        _want = FreeType ? FreeBounds(_screen, icon, out reserve) : new Rectangle(_screen.Left, _screen.Bottom - h, _screen.Width, h);
        if (FreeType && !Side) _roomH = _want.Height - _barH;
        Bounds = _want;
        _placed = (_d.Settings.DockType, _d.Settings.DockPeek, _d.Settings.DockIconSize);
        // Peek (and the orb) take no room from windows: they only come out over them.
        if (IsHandleCreated && _registered && _registeredLeft != Side) { CacadDock.UnregisterBar(Handle); _registered = false; }
        if (IsHandleCreated && !_d.Settings.DockPeek && reserve > 0) { CacadDock.RegisterBar(Handle, _screen, reserve, !_registered, Side); _registered = true; _registeredLeft = Side; }
        else if (IsHandleCreated && _registered) { CacadDock.UnregisterBar(Handle); _registered = false; }
        _dirty = true;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _shellMsg = RegisterWindowMessage("SHELLHOOK");
        RegisterShellHookWindow(Handle);
        Place();
    }

    // Windows tells taskbars when windows open, close and come forward.
    private uint _shellMsg;

    protected override void WndProc(ref Message m)
    {
        if (_shellMsg != 0 && m.Msg == _shellMsg && ((int)m.WParam & 0x7FFF) is 1 or 2 or 4 or 13 or 14) _d.WindowsChanged();   // created, destroyed, activated, replaced
        base.WndProc(ref m);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (_registered) CacadDock.UnregisterBar(Handle);
        _registered = false;
        DeregisterShellHookWindow(Handle);
        base.OnHandleDestroyed(e);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); Place(); }

    public void KeepOnTop()
    {
        if (_screen != Screen.PrimaryScreen!.Bounds || Bounds != _want || _placed != (_d.Settings.DockType, _d.Settings.DockPeek, _d.Settings.DockIconSize)) Place();
        CacadDock.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);   // topmost, no move/size/activate
    }

    // ================= layout + animation =================

    private double _last;

    // The type of bar (see SettingsStore.DockType) and what goes with it.
    private string Type => _d.Settings.DockType;
    private bool OneBar => Type is "mac" or "capsule" or "ghost" or "liquid" or "board" or "halftone";
    private List<CacadDock.App> _shown = new();     // the apps on the bar: yours, or what Command found
    private bool Jelly => _d.Settings.DockHover == "jelly";

    // Mac: icons swell under the cursor. The layout is laid out flat and then stretched around the cursor: every
    // point x moves by the integral of the swelling up to it, so icons never overlap and the cursor's own spot
    // stays put.
    private const float MagMax = 0.85f;
    private readonly Spring _mag = new(0, (240, 2 * Math.Sqrt(240) * 0.9), 0.002);
    private float _magX, _icon = 30;
    private float Sigma => _icon * 1.5f;
    private float Map(float x)
    {
        float m = MagMax * (float)_mag.Value;
        return m < 0.0005f ? x : x + m * Sigma * 0.8862269f * Erf((x - _magX) / Sigma);
    }
    private float Swell(float x)
    {
        float m = MagMax * (float)_mag.Value, d = (x - _magX) / Sigma;
        return m < 0.0005f ? 1 : 1 + m * MathF.Exp(-d * d);
    }
    private static float Erf(float x)
    {
        float t = 1 / (1 + 0.3275911f * MathF.Abs(x));
        float y = 1 - (((((1.061405429f * t - 1.453152027f) * t) + 1.421413741f) * t - 0.284496736f) * t + 0.254829592f) * t * MathF.Exp(-x * x);
        return x >= 0 ? y : -y;
    }

    private readonly List<float> _scales = new();       // per target: how much it has swollen
    private readonly List<float> _seps = new();         // separator x's (one-bar types)
    private SKRect _leftB, _rightB;
    private float _bubbleH, _slot, _sys;
    private readonly Spring _ghost = new(0.5, (200, 2 * Math.Sqrt(200) * 0.9), 0.002);
    private double _peekAt = -9;
    public bool MenuOpen;

    public void Frame(double now, double dt)
    {
        _last = now;
        if (FreeType) { FrameFree(now, dt); return; }
        string type = Type;
        bool one = OneBar;
        float s = Scale, icon = _d.Settings.DockIconSize * s;
        _icon = icon;
        float slot = MathF.Round(icon * (type == "capsule" ? 1.32f : 1.5f)), sys = MathF.Round(icon * (type == "capsule" ? 1.05f : 1.15f));
        float bubbleH = MathF.Round(icon + (type == "capsule" ? 10 : type == "mac" ? 18 : 14) * s), top = _roomH + (_barH - bubbleH) / 2;
        float gap = MathF.Round((one ? 11 : 14) * s), pad = MathF.Round((type == "mac" ? 10 : one ? 8 : 6) * s);
        _slot = slot; _sys = sys; _bubbleH = bubbleH;
        bool cmd = type == "command";
        if (!cmd && Query.Length > 0) CloseCommand();
        var apps = cmd && Query.Length > 0 ? _d.Found : _d.Apps;
        _shown = apps;
        if (apps != _d.Apps && _dragging) { _dragging = false; _dragApp = null; }
        float searchW = cmd ? MathF.Round(Math.Max(200 * s, (_cmdBox != null ? 300 : 220) * s)) : sys;
        _searchW.To(searchW);
        bool moving = _searchW.Step(dt);
        if (double.IsNaN(_searchW.Value)) _searchW.Snap(searchW);
        searchW = (float)_searchW.Value;
        foreach (var a in apps) { moving |= a.Appear.Step(dt); moving |= a.Lift.Step(dt); moving |= a.Press.Step(dt); moving |= a.Run.Step(dt); moving |= a.Wob.Step(dt); }

        // [Start search]  apps  [^ wifi battery sound notifications]; the one-bar types put it all in one.
        float leftW = sys + searchW + (one ? pad : 2 * pad);
        var sysKinds = new List<string> { "overflow", "net" };
        if (_d.HasBattery) sysKinds.Add("battery");
        if (type == "paper") sysKinds.Remove("battery");   // it has a ring of its own
        sysKinds.Add("volume"); sysKinds.Add("notify");
        float rightW = sysKinds.Count * sys + (one ? pad : 2 * pad);
        float appsW = apps.Sum(a => (float)a.Appear.Value * slot);
        float total = leftW + gap + appsW + gap + rightW;
        // The Matrix types' own blocks at either end (left out if the bar wouldn't fit the screen).
        var (pre, post) = DotBlocks(bubbleH, s);
        float blockGap = DotGap, preW = pre.Sum(b => b.W + blockGap), postW = post.Sum(b => b.W + blockGap);
        if (total + preW + postW > Width - 12 * s) { pre.Clear(); post.Clear(); preW = postW = 0; }
        float x = MathF.Round((Width - total - preW - postW) / 2);

        _targets.Clear();
        _seps.Clear();
        float barLeft = x;
        foreach (var b in pre) { _targets.Add((b.Kind, SKRect.Create(x, top, b.W, bubbleH), null)); x += b.W + blockGap; }
        var leftBubble = new SKRect(x, top, x + leftW, top + bubbleH);
        _targets.Add(("start", SKRect.Create(x + pad, top, sys, bubbleH), null));
        _targets.Add(("search", SKRect.Create(x + pad + sys, top, searchW, bubbleH), null));
        x += leftW + gap;
        _seps.Add(x - gap / 2);
        float appsLeft = x;
        _dropBefore = null;
        bool gapPlaced = false;
        float dragCenter = 0;
        if (_dragging && _dragApp != null)
        {
            var cur0 = PointToClient(Cursor.Position);
            dragCenter = Math.Clamp(cur0.X - _dragOffset + slot / 2, appsLeft + slot / 2, appsLeft + appsW - slot / 2);
        }
        foreach (var a in apps)
        {
            float w = (float)a.Appear.Value * slot;
            if (_dragging && a == _dragApp) continue;
            if (_dragging && !gapPlaced && !a.Gone && x + w / 2 > dragCenter) { gapPlaced = true; _dropBefore = a; x += slot; }
            a.X = x;
            if (!a.Gone) _targets.Add(("app", SKRect.Create(x, top, w, bubbleH), a));
            x += w;
        }
        if (_dragging && _dragApp != null)
        {
            if (!gapPlaced) x += slot;
            _dragApp.X = dragCenter - slot / 2;
            _targets.Add(("app", SKRect.Create(_dragApp.X, top, slot, bubbleH), _dragApp));
        }
        foreach (var a in apps)
        {
            if (double.IsNaN(a.Slide.Value) || _dragging && a == _dragApp) a.Slide.Snap(a.X);
            else a.Slide.To(a.X);
            moving |= a.Slide.Step(dt);
        }
        x += gap;
        _seps.Add(x - gap / 2);
        var rightBubble = new SKRect(x, top, x + rightW, top + bubbleH);
        float sx0 = x + (one ? 0 : pad);
        _startPod = leftBubble; _sysPod = rightBubble;
        _appsPod = new SKRect(appsLeft - 5 * s, top, x - gap + 5 * s, top + bubbleH);
        float px = rightBubble.Right;
        foreach (var b in post) { px += blockGap; _targets.Add((b.Kind, SKRect.Create(px, top, b.W, bubbleH), null)); px += b.W; }
        if (Dots) { leftBubble.Left = barLeft; rightBubble.Right = px; }
        for (int i = 0; i < sysKinds.Count; i++) _targets.Add((sysKinds[i], SKRect.Create(sx0 + i * sys, top, sys, bubbleH), null));

        // Where the cursor is.
        var cur = Cursor.Position;
        float mx = cur.X - Left, my = cur.Y - Top;
        bool overBar = mx >= leftBubble.Left - slot && mx <= rightBubble.Right + slot && my <= Height
                       && my >= _roomH - (type == "mac" ? (float)_mag.Value * MagMax * icon : 0);

        // Mac: swell around the cursor, then stretch the layout to make room.
        if (type == "mac")
        {
            _mag.To(overBar && !_dragging && !MenuOpen ? 1 : 0);
            moving |= _mag.Step(dt);
            if (overBar) _magX = mx;
        }
        else _mag.Snap(0);
        _scales.Clear();
        for (int i = 0; i < _targets.Count; i++)
        {
            var t = _targets[i];
            _scales.Add(Swell(t.R.MidX));
            _targets[i] = (t.Kind, new SKRect(Map(t.R.Left), t.R.Top, Map(t.R.Right), t.R.Bottom), t.App);
        }
        leftBubble = new SKRect(Map(leftBubble.Left), leftBubble.Top, Map(leftBubble.Right), leftBubble.Bottom);
        rightBubble = new SKRect(Map(rightBubble.Left), rightBubble.Top, Map(rightBubble.Right), rightBubble.Bottom);
        for (int i = 0; i < _seps.Count; i++) _seps[i] = Map(_seps[i]);
        _leftB = leftBubble; _rightB = rightBubble;

        // Peek: tucked away until the cursor reaches the bottom edge, and while it's in use.
        if (_d.Settings.DockPeek)
        {
            bool near = cur.Y >= _screen.Bottom - 2 && cur.X >= _screen.Left && cur.X < _screen.Right
                        || _show.Value > 0.3 && overBar || _dragging || _volOpen || MenuOpen;
            if (near) _peekAt = now;
            _show.To(now - _peekAt < 0.6 ? 1 : 0);
        }
        else _show.To(1);
        moving |= _show.Step(dt);
        bool shown = _show.Value > 0.5;

        // Liquid: the glass bulges up toward the cursor, wobbling as it settles.
        if (type == "liquid")
        {
            _blobA.To(overBar && !_dragging && !MenuOpen ? 1 : 0);
            if (overBar) _blobX.To(mx);
            if (_blobA.Value < 0.02) _blobX.Snap(mx);
            moving |= _blobA.Step(dt); moving |= _blobX.Step(dt);
        }
        else _blobA.Snap(0);

        // Ghost: just the icons, faint until the cursor comes near.
        _ghost.To(overBar || MenuOpen || _volOpen ? 1 : 0.5);
        moving |= _ghost.Step(dt);

        int hover = -1;
        if (shown && my >= _roomH && my <= Height && mx >= 0 && mx <= Width)
            for (int i = 0; i < _targets.Count; i++)
                if (mx >= _targets[i].R.Left && mx < _targets[i].R.Right) { hover = i; break; }
        if (_dragging) hover = -1;
        if (hover != _hover)
        {
            if (Jelly && hover >= 0 && _targets[hover].App is { } ja) ja.Wob.Velocity += 7;
            _hover = hover; _dirty = true;
        }

        // The highlight flows to it: the leading edge is quick, the trailing one follows, so it stretches.
        bool flow = !Jelly && type != "mac";
        if (hover >= 0)
        {
            var r = _targets[hover].R;
            float inset = _targets[hover].Kind == "app" ? 0 : MathF.Round(1 * s);
            float l = r.Left + inset, rr = r.Right - inset;
            if (!_hlInit || _hlA.Value < 0.05) { _hlL.Snap(l); _hlR.Snap(rr); _hlInit = true; }
            bool right = l > _hlL.Target;
            (double k, double c) lead = (520, 2 * Math.Sqrt(520) * 0.78), trail = (190, 2 * Math.Sqrt(190) * 0.82);
            _hlL.To(l, right ? trail : lead);
            _hlR.To(rr, right ? lead : trail);
            _hlA.To(flow ? 1 : 0);
            string key = _targets[hover].Kind + (_targets[hover].App?.Key ?? "");
            if (key != _hoverKey) { _hoverKey = key; _tip = TipFor(_targets[hover]); }
            _tipX.To((l + rr) / 2);
            if (_tipA.Value < 0.05) _tipX.Snap((l + rr) / 2);
            _tipA.To(_tip.Length > 0 && !(_volOpen && _targets[hover].Kind == "volume") ? 1 : 0);
        }
        else { _hlA.To(0); _tipA.To(0); _hoverKey = ""; }
        moving |= _hlL.Step(dt); moving |= _hlR.Step(dt); moving |= _hlA.Step(dt); moving |= _tipA.Step(dt); moving |= _tipX.Step(dt);

        foreach (var a in apps)
        {
            bool over = hover >= 0 && _targets[hover].App == a || _dragging && a == _dragApp;
            a.Lift.To(over && type != "mac" ? 1 : 0);
            a.Press.To(over && _press == hover && MouseButtons != MouseButtons.None ? 1 : 0);
        }
        _mx = mx;
        if (Dots) moving |= DotFrame(dt, slot, type == "dotfield" && mx >= 0 && mx <= Width && my >= _roomH && my <= Height);

        VolumeFrame(now, s, top - (float)_mag.Value * MagMax * icon * 0.6f);
        moving |= _volA.Step(dt);
        NoteShape(HashCode.Combine(type, (int)leftBubble.Left, (int)leftBubble.Right, (int)rightBubble.Left, (int)rightBubble.Right, (int)(_show.Value * 50), (int)(_blobA.Value * 40), (int)_blobX.Value / 4));
        if (!Dots) GlassFrame(now, moving);
        if (!Due(now, moving, cur, my >= _roomH)) return;
        Paint(leftBubble, rightBubble, bubbleH, icon, sys, slot, s);
        Painted();
    }

    // ---------- when to draw ----------

    /// <summary>Something moves, or a hand is on the bar: frames at full speed. Otherwise the next one is wanted in
    /// <see cref="Wait"/> seconds.</summary>
    public bool Moving { get; private set; }
    public double Wait { get; private set; } = Never;
    /// <summary>How long a frame takes to draw here (ms, smoothed).</summary>
    public double PaintMs { get; private set; } = 2;

    private Point _cur;
    private double _lookAt = -9;
    private int _look;
    private long _paintStart;

    /// <summary>Draw the bar again soon, whatever it shows.</summary>
    public void Redraw() => _dirty = true;

    /// <summary>Whether this frame has anything new to draw. <paramref name="inReach"/>: the cursor's height is the bar's.</summary>
    private bool Due(double now, bool moving, Point cur, bool inReach)
    {
        bool hand = _dragging || _volDrag || cur != _cur && inReach && Bounds.Contains(cur);
        _cur = cur;
        if (hand) CX2.Touched();
        Moving = moving || _dirty || hand;
        Wait = _show.Value < 0.01 ? Never : Ambient;   // (tucked away: nobody sees it move)
        bool draw = Moving || now - _paintAt >= Wait - 0.004;
        if (!draw && now - _lookAt >= 0.5)
        {
            // Still: only if what it shows has changed (the time, the battery, an icon), with a frame now and then regardless.
            _lookAt = now;
            int look = Look();
            draw = look != _look || now - _paintAt > 10;
            _look = look;
        }
        if (!draw) return false;
        _dirty = false;
        _paintAt = now;
        _paintStart = Stopwatch.GetTimestamp();
        return true;
    }

    private void Painted() => PaintMs += (Stopwatch.GetElapsedTime(_paintStart).TotalMilliseconds - PaintMs) * 0.1;

    /// <summary>Everything the bar shows that doesn't move, as one number.</summary>
    private int Look()
    {
        var h = new HashCode();
        var set = _d.Settings;
        h.Add(Type); h.Add(set.TaskbarStyle); h.Add(set.TaskbarTintPct); h.Add(set.DockHover);
        h.Add(_d.Net); h.Add(_d.HasBattery); h.Add(_d.Charging); h.Add((int)Math.Round(_d.BatteryLevel * 100));
        h.Add(_d.Muted); h.Add((int)Math.Round(_d.Volume * 100));
        foreach (var a in _shown) { h.Add(a.Icon is { } i ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(i) : 0); h.Add(a.Windows.Count); }
        if (Dots)
        {
            var t = DateTime.Now;
            h.Add(t.Minute); h.Add(t.Hour); h.Add(t.Day);
            if (Type == "modules") h.Add(t.Second / 5);
            if (Type == "board") h.Add(DisplayText);
            h.Add(Playing);
        }
        return h.ToHashCode();
    }

    /// <summary>Hidden for now (a game, a film): its picture and its glass can go.</summary>
    public void LetGo()
    {
        DisposeGlass();
        Free();
        _dirty = true;
    }

    private float _mx;

    private double _paintAt = -9;

    // The volume slider: a glass pill that slides out above the sound icon.
    private readonly Spring _volA = new(0, (320, 2 * Math.Sqrt(320) * 0.7), 0.002);
    private bool _volOpen, _volDrag;
    private double _volNear;
    private SKRect _volR, _volTrack;

    private void VolumeFrame(double now, float s, float bubbleTop)
    {
        int vi = _targets.FindIndex(t => t.Kind == "volume");
        if (vi < 0) { _volOpen = false; return; }
        var icon = _targets[vi].R;
        float w = 190 * s, h = 36 * s;
        float x = Math.Clamp(icon.MidX - w / 2, 6 * s, Math.Max(6 * s, Width - w - 6 * s));
        _volR = Side ? SKRect.Create(icon.Right + 12 * s, icon.MidY - h / 2, w, h)
              : FreeType ? SKRect.Create(x, Math.Max(2, icon.Top - h - 8 * s), w, h)
              : SKRect.Create(x, bubbleTop - h - 8 * s, w, h);
        _volTrack = new SKRect(_volR.Left + 40 * s, _volR.MidY - 2 * s, _volR.Right - 46 * s, _volR.MidY + 2 * s);
        if (_volOpen)
        {
            var cur = PointToClient(Cursor.Position);
            var near = SKRect.Inflate(_volR, 14 * s, 14 * s);
            bool over = near.Contains(cur.X, cur.Y) || icon.Contains(cur.X, cur.Y) || _volDrag;
            if (over) _volNear = now;
            else if (now - _volNear > 1.2) _volOpen = false;
        }
        _volA.To(_volOpen ? 1 : 0);
    }

    private void PaintVolume(SKCanvas c, float s)
    {
        float a = (float)_volA.Value;
        if (a < 0.02f) return;
        var r = _volR;
        r.Offset(0, (1 - a) * 10 * s);
        byte al(float v) => (byte)Math.Clamp(v * a, 0, 255);
        using (var shadow = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(al(80)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 7 * s) })
            c.DrawRoundRect(SKRect.Create(r.Left, r.Top + 3 * s, r.Width, r.Height), r.Height / 2, r.Height / 2, shadow);
        using (var bg = new SKPaint { IsAntialias = true, Color = new SKColor(26, 26, 32, al(240)) })
            c.DrawRoundRect(r, r.Height / 2, r.Height / 2, bg);
        using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = SKColors.White.WithAlpha(al(36)) })
            c.DrawRoundRect(r, r.Height / 2, r.Height / 2, rim);
        float v = _d.Muted ? 0 : _d.Volume;
        Icons.Draw(c, v < 0.01f ? "volume-x" : v < 0.5f ? "volume-1" : "volume-2", r.Left + 22 * s, r.MidY, 17 * s, SKColors.White.WithAlpha(al(235)), 1.9f);
        var t = _volTrack; t.Offset(0, (1 - a) * 10 * s);
        using (var track = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(al(46)) })
            c.DrawRoundRect(t, t.Height / 2, t.Height / 2, track);
        var fill = new SKRect(t.Left, t.Top, t.Left + t.Width * v, t.Bottom);
        using (var fp = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(t.Left, 0), new SKPoint(t.Right, 0),
                   new[] { new SKColor(120, 190, 255, al(255)), new SKColor(170, 140, 255, al(255)) }, null, SKShaderTileMode.Clamp) })
            c.DrawRoundRect(fill, t.Height / 2, t.Height / 2, fp);
        float kx = t.Left + t.Width * v, kr = (_volDrag ? 8 : 7) * s;
        using (var kp = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(al(255)) })
            c.DrawCircle(kx, t.MidY, kr, kp);
        using var font = Fonts.Med(12 * s);
        using var tp = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(al(225)) };
        c.DrawText($"{(int)Math.Round(v * 100)}", r.Right - 18 * s, r.MidY + font.Size * 0.36f, SKTextAlign.Center, font, tp);
    }

    private void VolumeAt(float x)
    {
        _d.SetVolume(Math.Clamp((x - _volTrack.Left) / _volTrack.Width, 0, 1));
        _dirty = true;
    }

    private string TipFor((string Kind, SKRect R, CacadDock.App? App) t) => t.Kind switch
    {
        "start" => "Start",
        "search" => "Search",
        "overflow" => "Hidden icons",
        "net" => _d.Net switch { "wifi" => "Wi-Fi", "ethernet" => "Network", _ => "Not connected" },
        "battery" => $"{(int)Math.Round(_d.BatteryLevel * 100)}%{(_d.Charging ? " · charging" : "")}",
        "volume" => _d.Muted ? "Sound off" : $"Volume {(int)Math.Round(_d.Volume * 100)}%",
        "notify" => "Notifications",
        "clock" or "date" or "play" or "display" or "meter" => DotTip(t.Kind),
        _ => t.App == null ? "" : t.App.Windows.Count == 1 ? Clip(WindowTitle(t.App.Windows[0]) is { Length: > 0 } wt ? wt : t.App.Name)
            : t.App.Windows.Count > 1 ? $"{t.App.Name} · {t.App.Windows.Count} windows" : t.App.Name,
    };

    private static string Clip(string s) => s.Length > 48 ? s[..46] + "…" : s;

    private static string WindowTitle(IntPtr h)
    {
        var sb = new System.Text.StringBuilder(256);
        GetWindowText(h, sb, 256);
        return sb.ToString();
    }

    // ================= painting =================

    private void Paint(SKRect leftB, SKRect rightB, float bubbleH, float icon, float sys, float slot, float s)
    {
        int w = Width, h = Height;
        Ensure(w, h);
        var c = _surface!.Canvas;
        c.Clear(SKColors.Transparent);
        string type = Type;
        float show = (float)_show.Value;
        c.Save();
        c.Translate(0, (1 - show) * (_barH + 10 * s));

        // The bar's strip takes clicks (alpha 1: invisible) while it's out.
        if (show > 0.5f)
            using (var hit = new SKPaint { Color = new SKColor(0, 0, 0, 1) })
                c.DrawRect(0, _roomH, w, _barH, hit);

        if (Dots) DotBar(c, leftB, rightB, icon, slot, s);
        else PaintRow(c, leftB, rightB, icon, slot, s);
        PaintVolume(c, s);

        // The label, sliding in above (above the swollen icon, on a Mac dock).
        float ta = (float)_tipA.Value;
        if (ta > 0.02f && _tip.Length > 0)
        {
            using var font = Fonts.Med(12.5f * s);
            float tw = font.MeasureText(_tip), th = 26 * s;
            float tx = Math.Clamp((float)_tipX.Value - tw / 2 - 10 * s, 4, w - tw - 24 * s);
            float rise = _hover >= 0 && _hover < _scales.Count ? icon * (_scales[_hover] - 1) : 0;
            float ty = leftB.Top - rise - th - 8 * s + (1 - ta) * 6 * s;
            var tr = SKRect.Create(tx, ty, tw + 20 * s, th);
            using (var shadow = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha((byte)(70 * ta)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6 * s) })
                c.DrawRoundRect(SKRect.Create(tr.Left, tr.Top + 2 * s, tr.Width, tr.Height), th / 2, th / 2, shadow);
            using (var bg = new SKPaint { IsAntialias = true, Color = new SKColor(28, 28, 34, (byte)(235 * ta)) })
                c.DrawRoundRect(tr, th / 2, th / 2, bg);
            using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = SKColors.White.WithAlpha((byte)(30 * ta)) })
                c.DrawRoundRect(tr, th / 2, th / 2, rim);
            using var tp = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(240 * ta)) };
            c.DrawText(_tip, tr.Left + 10 * s, tr.MidY + font.Size * 0.36f, SKTextAlign.Left, font, tp);
        }
        c.Restore();
        c.Flush();
        Present();
    }

    /// <summary>The bar itself, in every type but the Matrix ones (see DockDots).</summary>
    private void PaintRow(SKCanvas c, SKRect leftB, SKRect rightB, float icon, float slot, float s)
    {
        string type = Type;
        // Ghost draws into a layer: a soft shadow under every icon, and faint until the cursor comes.
        bool ghost = type == "ghost";
        if (ghost)
        {
            using var lp = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(_ghost.Value, 0, 1))),
                ImageFilter = SKImageFilter.CreateDropShadow(0, 1.5f * s, 3 * s, 3 * s, SKColors.Black.WithAlpha(150)) };
            // Only as big as the icons and their shadows: over the whole window it took five times as long.
            c.Save();
            c.ClipRect(new SKRect(leftB.Left - 12 * s, leftB.Top - 26 * s, rightB.Right + 12 * s, leftB.Bottom + 12 * s));
            c.SaveLayer(lp);
        }

        byte glassA = (byte)Math.Clamp(110 + _d.Settings.TaskbarTintPct * 1.2f, 0, 235);
        var all = new SKRect(leftB.Left, leftB.Top, rightB.Right, leftB.Bottom);
        switch (type)
        {
            case "mac":
                Bubble(c, all, glassA, s, 16 * s);
                Seps(c, leftB, s);
                break;
            case "liquid":
                Liquid(c, all, glassA, s);
                break;
            case "capsule":
                Bubble(c, all, glassA, s);
                Seps(c, leftB, s);
                break;
            case "ghost": break;
            default:
                Bubble(c, leftB, glassA, s);
                Bubble(c, rightB, glassA, s);
                break;
        }

        // The flowing highlight.
        float ha = (float)_hlA.Value;
        if (ha > 0.01f)
        {
            var hr = new SKRect((float)_hlL.Value, leftB.Top + 3 * s, (float)_hlR.Value, leftB.Bottom - 3 * s);
            float rad = Math.Min(hr.Height / 2, 12 * s);
            using var sh = SKShader.CreateLinearGradient(new SKPoint(0, hr.Top), new SKPoint(0, hr.Bottom),
                new[] { SKColors.White.WithAlpha((byte)(60 * ha)), SKColors.White.WithAlpha((byte)(26 * ha)) }, null, SKShaderTileMode.Clamp);
            using var fill = new SKPaint { IsAntialias = true, Shader = sh };
            c.DrawRoundRect(hr, rad, rad, fill);
            using var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = SKColors.White.WithAlpha((byte)(46 * ha)) };
            c.DrawRoundRect(hr, rad, rad, rim);
        }

        // Start, search and the tray. Each swells from its foot (Mac) like the apps do.
        var white = new SKColor(245, 245, 250);
        float foot = leftB.MidY + icon / 2;
        for (int i = 0; i < _targets.Count; i++)
        {
            var t = _targets[i];
            if (t.Kind == "app") continue;
            float k = i < _scales.Count ? _scales[i] : 1, ic = icon * k;
            float cx = t.R.MidX, cy = foot - ic / 2 - Rise(cx);
            switch (t.Kind)
            {
                case "start": WindowsLogo(c, cx, cy, ic * 0.62f, white); break;
                case "search" when type == "command": SearchPill(c, t.R, icon, s); break;
                case "search": Icons.Draw(c, "search", cx, cy, ic * 0.72f, white, 2f); break;
                case "overflow": Icons.Draw(c, "chevron-up", cx, cy, ic * 0.62f, white, 2f); break;
                case "net": Icons.Draw(c, _d.Net == "wifi" ? "wifi" : _d.Net == "ethernet" ? "monitor" : "wifi-off", cx, cy, ic * 0.66f, white, 1.9f); break;
                case "battery": Battery(c, cx, cy, ic * 0.7f, white, s); break;
                case "volume": Icons.Draw(c, _d.Muted || _d.Volume < 0.01f ? "volume-x" : _d.Volume < 0.5f ? "volume-1" : "volume-2", cx, cy, ic * 0.66f, white, 1.9f); break;
                case "notify": Icons.Draw(c, "message-square", cx, cy, ic * 0.62f, white, 1.9f); break;
            }
        }

        // Apps, plain: lifted and grown a little under the cursor, pushed in when pressed.
        bool jelly = Jelly;
        foreach (var a in _shown.Where(x => x != _dragApp || !_dragging).Append(_dragging ? _dragApp : null))
        {
            if (a == null) continue;
            float appear = (float)a.Appear.Value;
            if (appear < 0.02f) continue;
            bool dragged = _dragging && a == _dragApp;
            float flat = (float)(double.IsNaN(a.Slide.Value) ? a.X : a.Slide.Value) + slot * appear / 2;
            float cx = Map(flat), k = Swell(flat);
            if (dragged)
            {
                using var sh = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(90), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6 * s) };
                c.DrawOval(cx, leftB.Bottom - 6 * s, icon * 0.45f, 3 * s, sh);
            }
            float lift = (float)a.Lift.Value, press = (float)a.Press.Value;
            float size = icon * k * appear * (jelly ? 1 + 0.06f * lift : 1 + 0.12f * lift - 0.1f * press);
            float y = foot - icon * k / 2 - lift * (jelly ? 2 : 4) * s + press * 1.5f * s - Rise(cx);
            if (type == "liquid" && a.Gone && appear < 0.98f)
            {
                // Closed: a drop pulls away from the glass and floats off.
                float up = (1 - appear) * 30 * s;
                using var drop = new SKPaint { IsAntialias = true, Color = new SKColor(60, 60, 72, (byte)(200 * appear)) };
                c.DrawCircle(cx, leftB.Top - up, icon * 0.3f * appear + 2 * s, drop);
            }
            float sxk = 1, syk = 1;
            if (jelly)
            {
                // Soft: squashes when pressed, wobbles when touched, leans toward the cursor.
                float wob = (float)a.Wob.Value;
                sxk = 1 + 0.16f * wob + 0.16f * press;
                syk = 1 - 0.16f * wob - 0.2f * press;
                float d = (_mx - cx) / (slot * 1.4f);
                cx += Math.Clamp(d, -1, 1) * MathF.Exp(-d * d * 0.5f) * 4 * s * (float)Math.Clamp(_ghost.Value * 2 - 0.9, 0, 1);
            }
            c.Save();
            float fy = y + size / 2;
            c.Scale(sxk, syk, cx, fy);
            if (a.Icon != null)
            {
                using var p = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(appear, 0, 1))) };
                c.DrawImage(a.Icon, SKRect.Create(cx - size / 2, y - size / 2, size, size), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
            }
            else
            {
                using var p = new SKPaint { IsAntialias = true, Color = new SKColor(120, 120, 140) };
                c.DrawRoundRect(SKRect.Create(cx - size / 2, y - size / 2, size, size), size * 0.22f, size * 0.22f, p);
            }
            c.Restore();
            // Running: a dot. In front: a wider, brighter bar.
            float run = (float)a.Run.Value;
            if (run > 0.02f)
            {
                float active = Math.Clamp(run - 1, 0, 1), on = Math.Clamp(run, 0, 1);
                float dw = (type == "mac" ? 4 + 2 * active : 4 + 12 * active) * s, dh = (type == "mac" ? 4 : 3) * s;
                var dr = SKRect.Create(cx - dw / 2, leftB.Bottom - (type == "mac" ? 3.5f : 2.5f) * s - dh, dw, dh);
                using var dp = new SKPaint { IsAntialias = true, Color = Lerp(new SKColor(200, 200, 210), new SKColor(120, 190, 255), active).WithAlpha((byte)(230 * on * appear)) };
                c.DrawRoundRect(dr, dh / 2, dh / 2, dp);
            }
        }

        if (ghost) { c.Restore(); c.Restore(); }
    }

    /// <summary>Thin lines between Start, the apps and the tray (one-bar types).</summary>
    private void Seps(SKCanvas c, SKRect bar, float s)
    {
        using var p = new SKPaint { IsAntialias = true, StrokeWidth = 1, Color = SKColors.White.WithAlpha(40) };
        foreach (var x in _seps) c.DrawLine(x, bar.Top + bar.Height * 0.26f, x, bar.Bottom - bar.Height * 0.26f, p);
    }

    private static SKColor Lerp(SKColor a, SKColor b, float k) => new((byte)(a.Red + (b.Red - a.Red) * k), (byte)(a.Green + (b.Green - a.Green) * k), (byte)(a.Blue + (b.Blue - a.Blue) * k), 255);

    private static void Plain(SKCanvas c, SKRect r, byte a, float s, float rad = -1)
    {
        if (rad < 0) rad = r.Height / 2;
        using (var shadow = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(50), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 5 * s) })
            c.DrawRoundRect(SKRect.Create(r.Left, r.Top + 1.5f * s, r.Width, r.Height), rad, rad, shadow);
        using (var sh = SKShader.CreateLinearGradient(new SKPoint(0, r.Top), new SKPoint(0, r.Bottom),
                   new[] { new SKColor(44, 44, 52, a), new SKColor(20, 20, 24, a) }, null, SKShaderTileMode.Clamp))
        using (var fill = new SKPaint { IsAntialias = true, Shader = sh })
            c.DrawRoundRect(r, rad, rad, fill);
        using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = SKColors.White.WithAlpha(34) })
            c.DrawRoundRect(r, rad, rad, rim);
        using var top = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f,
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, r.Top), new SKPoint(0, r.Top + r.Height * 0.5f), new[] { SKColors.White.WithAlpha(70), SKColors.White.WithAlpha(0) }, null, SKShaderTileMode.Clamp) };
        c.DrawRoundRect(r, rad, rad, top);
    }

    private static void WindowsLogo(SKCanvas c, float cx, float cy, float size, SKColor col)
    {
        float g = size * 0.08f, q = (size - g) / 2;
        using var p = new SKPaint { IsAntialias = true, Color = new SKColor(96, 170, 255) };
        float x0 = cx - size / 2, y0 = cy - size / 2;
        c.DrawRect(SKRect.Create(x0, y0, q, q), p);
        c.DrawRect(SKRect.Create(x0 + q + g, y0, q, q), p);
        c.DrawRect(SKRect.Create(x0, y0 + q + g, q, q), p);
        c.DrawRect(SKRect.Create(x0 + q + g, y0 + q + g, q, q), p);
    }

    private void Battery(SKCanvas c, float cx, float cy, float size, SKColor col, float s)
    {
        float bw = size, bh = size * 0.52f, x0 = cx - bw / 2 - 1 * s, y0 = cy - bh / 2;
        using var o = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f * s, Color = col };
        c.DrawRoundRect(SKRect.Create(x0, y0, bw, bh), 3 * s, 3 * s, o);
        using var nub = new SKPaint { IsAntialias = true, Color = col };
        c.DrawRoundRect(SKRect.Create(x0 + bw + 1 * s, cy - bh * 0.2f, 2 * s, bh * 0.4f), 1 * s, 1 * s, nub);
        float lvl = _d.BatteryLevel;
        var fc = _d.Charging ? new SKColor(110, 220, 140) : lvl < 0.2f ? new SKColor(255, 95, 95) : col;
        using var f = new SKPaint { IsAntialias = true, Color = fc };
        float inner = 2.4f * s;
        c.DrawRoundRect(SKRect.Create(x0 + inner, y0 + inner, Math.Max(1, (bw - 2 * inner) * lvl), bh - 2 * inner), 1.5f * s, 1.5f * s, f);
    }

    // ================= input =================

    private int TargetAt(Point p)
    {
        if (Type == "arc") return FanHit(p);
        if (FreeType)
        {
            for (int i = _targets.Count - 1; i >= 0; i--)
                if (_targets[i].Kind == "orb" ? SKPoint.Distance(new SKPoint(p.X, p.Y), _orb) <= _orbR + 2 * Scale : _targets[i].R.Contains(p.X, p.Y)) return i;
            return -1;
        }
        if (p.Y < _roomH) return -1;
        for (int i = 0; i < _targets.Count; i++) if (p.X >= _targets[i].R.Left && p.X < _targets[i].R.Right) return i;
        return -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _d.Wake();
        if (_volA.Value > 0.5 && SKRect.Inflate(_volR, 0, 4 * Scale).Contains(e.X, e.Y))
        {
            if (e.Button == MouseButtons.Left) { _volDrag = true; VolumeAt(e.X); }
            return;
        }
        _press = TargetAt(e.Location);
        _dirty = true;
        if (e.Button == MouseButtons.Left && _press >= 0 && _targets[_press].Kind == "app" && (!FreeType || Type == "arc") && Query.Length == 0)
        {
            _dragApp = _targets[_press].App;
            _dragStart = e.X;
            _dragOffset = e.X - _targets[_press].R.Left;
        }
    }

    // Dragging an app to a new place: past a few pixels the icon follows the cursor, the others slide aside to make
    // room, and on release it lands in the gap.
    private CacadDock.App? _dragApp, _dropBefore;
    private bool _dragging;
    private float _dragStart, _dragOffset;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _d.Wake();
        if (_volDrag) VolumeAt(e.X);
        if (_dragApp != null && !_dragging && MouseButtons == MouseButtons.Left && Math.Abs(e.X - _dragStart) > 6 * Scale)
        {
            _dragging = true;
            _press = -1;
            Cursor = Cursors.SizeWE;
        }
        if (_dragging) _dirty = true;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _d.Wake();
        if (_volDrag) { _volDrag = false; _dirty = true; return; }
        if (_dragging)
        {
            var app = _dragApp!;
            _dragging = false;
            _dragApp = null;
            Cursor = Cursors.Default;
            _press = -1;
            _d.Move(app, _dropBefore);
            _dirty = true;
            return;
        }
        _dragApp = null;
        int i = TargetAt(e.Location);
        int was = _press;
        _press = -1;
        _dirty = true;
        if (i < 0 && was < 0 && e.Button == MouseButtons.Right && (e.Y >= _roomH || FreeType)) { BarMenu(); return; }
        if (i < 0 || i != was) return;
        var t = _targets[i];
        var anchor = PointToScreen(new Point((int)t.R.MidX, (int)t.R.Top + _roomH / 6));
        if (e.Button == MouseButtons.Left)
        {
            switch (t.Kind)
            {
                case "start" or "orb": CacadDock.Keys(0x5B); break;        // Win
                case "search" when Type == "command": OpenCommand(t.R); break;
                case "search": CacadDock.Keys(0x5B, 0x53); break;          // Win+S
                case "overflow": CacadDock.Overflow(anchor.X, PointToScreen(new Point(0, (int)t.R.Top)).Y - (int)(8 * Scale)); break;
                case "net": CacadDock.Open("ms-availablenetworks:"); break;
                case "battery": CacadDock.Open("ms-settings:batterysaver"); break;
                case "volume": _volOpen = !_volOpen; _volNear = _last; break;
                case "notify": CacadDock.Keys(0x5B, 0x41); break;          // Win+A
                case "clock" or "date" or "play" or "display" or "meter": DotClick(t.Kind); break;
                case "app": _d.Click(t.App!); if (Query.Length > 0) CloseCommand(); break;
            }
        }
        else if (e.Button == MouseButtons.Middle)
        {
            if (t.Kind == "app") _d.Launch(t.App!);
            else if (t.Kind == "volume") _d.ToggleMute();
        }
        else if (e.Button == MouseButtons.Right)
        {
            if (t.Kind == "app") AppMenu(t.App!);

            else if (t.Kind is "start" or "orb") CacadDock.Keys(0x5B, 0x58);       // Win+X
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _d.Wake();
        int i = TargetAt(e.Location);
        bool onSlider = _volA.Value > 0.5 && SKRect.Inflate(_volR, 0, 4 * Scale).Contains(e.X, e.Y);
        if (onSlider || i >= 0 && _targets[i].Kind == "volume") { _d.Nudge(e.Delta > 0 ? 0.02f : -0.02f); if (i >= 0) _tip = TipFor(_targets[i]); _dirty = true; }
    }

    private void BarMenu()
    {
        var m = new ContextMenuStrip { ShowImageMargin = false };
        m.Items.Add("Pin an app…", null, (_, _) => _d.ShowPicker());
        m.Items.Add("Taskbar settings", null, (_, _) => CacadDock.ShowSettings());
        MenuOpen = true;
        m.Closed += (_, _) => { MenuOpen = false; BeginInvoke(() => m.Dispose()); };
        m.Show(Cursor.Position, ToolStripDropDownDirection.AboveRight);
    }

    // Drop a shortcut or a program on the bar to pin it.
    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        e.Effect = Droppable(e) is { Count: > 0 } ? DragDropEffects.Link : DragDropEffects.None;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        if (Droppable(e) is { } files) foreach (var f in files) _d.Pin(f);
    }

    private static List<string>? Droppable(DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] files) return null;
        return files.Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".url", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".appref-ms", StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void AppMenu(CacadDock.App a)
    {
        var m = new ContextMenuStrip { ShowImageMargin = false };
        m.Items.Add(new ToolStripLabel(a.Name) { Font = new Font(m.Font, FontStyle.Bold) });
        m.Items.Add(new ToolStripSeparator());
        if (CacadDock.CanPin(a)) m.Items.Add(a.Windows.Count > 0 ? "New window" : "Open", null, (_, _) => _d.Launch(a));
        if (CacadDock.CanPin(a)) m.Items.Add(_d.Pinned(a) ? "Unpin from taskbar" : "Pin to taskbar", null, (_, _) => _d.TogglePin(a));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Pin another app…", null, (_, _) => _d.ShowPicker());
        if (a.Windows.Count > 0) m.Items.Add(a.Windows.Count > 1 ? "Close all windows" : "Close window", null, (_, _) => _d.Close(a));
        MenuOpen = true;
        m.Closed += (_, _) => { MenuOpen = false; BeginInvoke(() => m.Dispose()); };
        m.Show(Cursor.Position, ToolStripDropDownDirection.AboveRight);
    }

    // ================= the layered surface =================

    private void Ensure(int w, int h)
    {
        if (_surface != null && _bw == w && _bh == h) return;
        Free();
        _bw = w; _bh = h;
        var bmi = new Native.BITMAPINFO { BmiHeader = new Native.BITMAPINFOHEADER { BiSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(), BiWidth = w, BiHeight = -h, BiPlanes = 1, BiBitCount = 32 } };
        _memDC = Native.CreateCompatibleDC(IntPtr.Zero);
        _dib = Native.CreateDIBSection(_memDC, ref bmi, Native.DIB_RGB_COLORS, out _bits, IntPtr.Zero, 0);
        _old = Native.SelectObject(_memDC, _dib);
        _surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), _bits, w * 4);
    }

    private void Present()
    {
        var dst = new Native.POINT { X = Left, Y = Top };
        var size = new Native.SIZE { Cx = _bw, Cy = _bh };
        var src = new Native.POINT();
        var blend = new Native.BLENDFUNCTION { BlendOp = Native.AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = Native.AC_SRC_ALPHA };
        Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, _memDC, ref src, 0, ref blend, Native.ULW_ALPHA);
    }

    private void Free()
    {
        _surface?.Dispose();
        _surface = null;
        if (_memDC != IntPtr.Zero)
        {
            if (_old != IntPtr.Zero) Native.SelectObject(_memDC, _old);
            Native.DeleteDC(_memDC);
            _memDC = _old = IntPtr.Zero;
        }
        if (_dib != IntPtr.Zero) { Native.DeleteObject(_dib); _dib = _bits = IntPtr.Zero; }
    }

    protected override void Dispose(bool disposing)
    {
        DisposeGlass();
        Free();
        base.Dispose(disposing);
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _d.Wake(); }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool RegisterShellHookWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool DeregisterShellHookWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
}
