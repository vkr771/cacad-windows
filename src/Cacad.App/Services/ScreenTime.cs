using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Cacad;

/// <summary>How long each app is in front of you. Every few seconds it notes the app whose window is in front and adds
/// the time since the last look. Time away doesn't count: nothing for a few minutes after the last key or mouse move
/// (unless a video is keeping the screen on), the lock screen, sleep, and the bare desktop. Only app names and
/// seconds are kept, in screentime.json in the data folder; never window titles, and it never leaves the PC.</summary>
public sealed class ScreenTime : IDisposable
{
    public sealed class AppInfo
    {
        public string Name { get; set; } = "";
        public string Path { get; set; } = "";   // what its icon comes from
    }

    public sealed class Day
    {
        public Dictionary<string, double> Apps { get; set; } = new();   // app → seconds
        public double[] Hours { get; set; } = new double[24];           // hour of the day → seconds
    }

    public sealed class Store
    {
        public Dictionary<string, AppInfo> Apps { get; set; } = new();
        public Dictionary<string, Day> Days { get; set; } = new();      // "yyyy-MM-dd"
    }

    public sealed record Use(string Name, string Path, double Seconds, string Key = "");

    /// <summary>One period, ready to draw: the bars (hours of today, or days), the apps (most used first), the total
    /// and the average over the days that have any time.</summary>
    public sealed record Report(double[] Bars, DateTime First, List<Use> Apps, double Total, double Average);

    public static ScreenTime? Instance { get; private set; }

    private const int TickMs = 5000, KeepDays = 90;
    private const double AwayAfter = 180, VideoLimit = 4 * 3600;

    // The shell's own surfaces: not apps anyone "uses".
    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "lockapp.exe", "logonui.exe", "startmenuexperiencehost.exe", "searchhost.exe", "searchapp.exe", "searchui.exe",
        "shellexperiencehost.exe", "textinputhost.exe", "applicationframehost.exe",
    };

    private readonly SettingsStore _s;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = TickMs };
    private Store _data;
    private long _last = Environment.TickCount64, _savedAt = Environment.TickCount64;
    private bool _dirty;
    private int _version;
    private (int days, int version, DateTime day) _reportKey;
    private Report? _report;

    private static string FilePath => System.IO.Path.Combine(SettingsStore.DataDir, "screentime.json");

    public ScreenTime(SettingsStore s)
    {
        _s = s;
        _data = Load();
        Instance = this;
        _timer.Tick += (_, _) => { try { Tick(); } catch { } };
        _timer.Start();
    }

    private ScreenTime(Store data) { _s = new(); _data = data; }

    /// <summary>One holding the given data, that doesn't track (for rendering test pictures).</summary>
    internal static ScreenTime Sample(Store data) => new(data);

    public bool On => _s.ScreenTime;

    private static Store Load()
    {
        if (!File.Exists(FilePath)) return new();
        try { return JsonSerializer.Deserialize<Store>(File.ReadAllText(FilePath)) ?? new(); }
        catch
        {
            // Unreadable: start again, but keep the old file rather than writing over it.
            try { File.Copy(FilePath, FilePath + ".bak", true); } catch { }
            return new();
        }
    }

    private void Save()
    {
        if (!_dirty) return;
        _savedAt = Environment.TickCount64;
        try
        {
            // Through a second file, so a crash half way can't cost the history.
            File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(_data));
            File.Move(FilePath + ".tmp", FilePath, true);
            _dirty = false;
        }
        catch { }
    }

    public void Clear()
    {
        _data = new();
        _version++;
        _dirty = true;
        Save();
    }

    private void Tick()
    {
        long now = Environment.TickCount64;
        double secs = (now - _last) / 1000.0;
        _last = now;
        if (now - _savedAt > 60_000) Save();
        // A long gap is the PC waking from sleep.
        if (!_s.ScreenTime || secs <= 0 || secs > 20 || Away()) return;
        if (Front() is not { } app) { Counted?.Invoke("", 0); return; }

        var t = DateTime.Now;
        string key = t.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        bool fresh = !_data.Days.TryGetValue(key, out var day);
        if (fresh || day == null) _data.Days[key] = day = new Day();
        if (day.Hours is not { Length: 24 }) day.Hours = new double[24];
        day.Apps[app] = day.Apps.GetValueOrDefault(app) + secs;
        day.Hours[t.Hour] += secs;
        if (fresh) Prune(t);   // a new day: drop the oldest (after this app is in it, so its name isn't dropped too)
        _version++;
        _dirty = true;
        Counted?.Invoke(app, day.Apps[app]);
    }

    /// <summary>An app was just in front: its key and its seconds today ("" when nothing that counts is).</summary>
    public event Action<string, double>? Counted;

    /// <summary>How long an app has been in front today, in seconds.</summary>
    public double Today(string app) =>
        _data.Days.TryGetValue(DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), out var d) ? d.Apps.GetValueOrDefault(app) : 0;

    public AppInfo? Info(string app) => _data.Apps.GetValueOrDefault(app);

    private void Prune(DateTime now)
    {
        string oldest = now.Date.AddDays(-KeepDays).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var k in _data.Days.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToList()) _data.Days.Remove(k);
        var used = _data.Days.Values.SelectMany(d => d.Apps.Keys).Concat(_s.AppLimits.Keys).ToHashSet();
        foreach (var k in _data.Apps.Keys.Where(k => !used.Contains(k)).ToList()) _data.Apps.Remove(k);
    }

    private static bool Away()
    {
        double idle = Features.IdleSeconds();
        if (idle < AwayAfter) return false;
        // Nobody touching anything: still here if something (a film, a call) is keeping the screen on.
        if (idle > VideoLimit) return true;
        return CallNtPowerInformation(16 /* SystemExecutionState */, IntPtr.Zero, 0, out uint state, 4) != 0 || (state & 2 /* ES_DISPLAY_REQUIRED */) == 0;
    }

    /// <summary>The app in front, as its key in the store (noting its name and icon the first time), or null.</summary>
    private string? Front()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        var cls = new StringBuilder(64);
        Native.GetClassName(hwnd, cls, 64);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == Environment.ProcessId) return null;
        string? exe = ExeOf(pid);
        if (exe == null) return null;
        string file = System.IO.Path.GetFileName(exe);

        // Store apps run inside a frame host; the window says which app it really is.
        if (file.Equals("applicationframehost.exe", StringComparison.OrdinalIgnoreCase))
        {
            if (ShellApps.WindowId(hwnd) is not { Length: > 0 } id) return null;
            if (!_data.Apps.ContainsKey(id))
                _data.Apps[id] = new AppInfo { Name = ShellApps.DisplayName(ShellApps.Prefix + id) ?? id.Split('!')[0], Path = ShellApps.Prefix + id };
            return id;
        }
        if (Skip.Contains(file)) return null;

        // By file name, so an app that installs each version in a new folder stays one app.
        string key = file.ToLowerInvariant();
        if (!_data.Apps.TryGetValue(key, out var info) || !info.Path.Equals(exe, StringComparison.OrdinalIgnoreCase))
            _data.Apps[key] = new AppInfo { Name = NameOf(exe), Path = exe };
        return key;
    }

    private static string NameOf(string exe)
    {
        try
        {
            string? d = FileVersionInfo.GetVersionInfo(exe).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(d)) return d.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? d[..^4] : d;
        }
        catch { }
        return System.IO.Path.GetFileNameWithoutExtension(exe);
    }

    internal static string? ExeOf(uint pid)
    {
        var p = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (p == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int n = sb.Capacity;
            return QueryFullProcessImageName(p, 0, sb, ref n) ? sb.ToString() : null;
        }
        finally { CloseHandle(p); }
    }

    /// <summary>The last <paramref name="days"/> days, today included (1 = today, by the hour).</summary>
    public Report Get(int days)
    {
        var today = DateTime.Today;
        var key = (days, _version, today);
        if (_report != null && _reportKey == key) return _report;
        var bars = new double[days == 1 ? 24 : days];
        var apps = new Dictionary<string, double>();
        double total = 0;
        int active = 0;
        for (int i = 0; i < days; i++)
        {
            string k = today.AddDays(i - days + 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (!_data.Days.TryGetValue(k, out var d)) continue;
            double sum = d.Apps.Values.Sum();
            if (sum > 0) active++;
            total += sum;
            if (days > 1) bars[i] = sum;
            else if (d.Hours is { Length: 24 }) d.Hours.CopyTo(bars, 0);
            foreach (var (a, s) in d.Apps) apps[a] = apps.GetValueOrDefault(a) + s;
        }
        var list = apps.OrderByDescending(p => p.Value)
            .Select(p => _data.Apps.TryGetValue(p.Key, out var i) ? new Use(i.Name, i.Path, p.Value, p.Key) : new Use(p.Key, "", p.Value, p.Key)).ToList();
        _report = new Report(bars, today.AddDays(1 - days), list, total, active > 0 ? total / active : 0);
        _reportKey = key;
        return _report;
    }

    /// <summary>"3h 24m", "45m", "&lt;1m".</summary>
    public static string Format(double seconds)
    {
        int m = (int)(seconds / 60);
        if (m < 1) return seconds > 0 ? "<1m" : "0m";
        return m < 60 ? $"{m}m" : m % 60 == 0 ? $"{m / 60}h" : $"{m / 60}h {m % 60}m";
    }

    public void Dispose()
    {
        _timer.Dispose();
        Save();
        if (Instance == this) Instance = null;
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr p, int flags, StringBuilder name, ref int size);
    [DllImport("powrprof.dll")] private static extern uint CallNtPowerInformation(int level, IntPtr inBuf, uint inLen, out uint outBuf, uint outLen);
}
