using SkiaSharp;

namespace Cacad;

/// <summary>Daily time limits for apps, on top of <see cref="ScreenTime"/>: a nudge five minutes before one runs out, and
/// when it does, the pill says so (tap for 15 more minutes) and again every ten minutes while you keep going. It never
/// closes or blocks anything.</summary>
public sealed class AppLimits : IDisposable
{
    public static AppLimits? Instance { get; private set; }

    private const int ExtraMinutes = 15;
    private const double WarnAt = 5 * 60;

    /// <summary>What the − and + buttons step through, in minutes (0: no limit).</summary>
    private static readonly int[] Steps = { 0, 5, 10, 15, 20, 30, 45, 60, 90, 120, 150, 180, 240, 300, 360, 480 };

    private readonly IslandWindow _w;
    private readonly Dictionary<string, int> _extra = new();       // app → extra minutes, just for today
    private readonly HashSet<string> _warned = new();
    private readonly Dictionary<string, DateTime> _told = new();
    private DateTime _day = DateTime.Today, _hideAt;
    private string _shown = "";

    /// <summary>The app in front now is past its limit.</summary>
    public bool Over { get; private set; }

    public AppLimits(IslandWindow w)
    {
        _w = w;
        Instance = this;
        if (ScreenTime.Instance is { } st) st.Counted += Counted;
    }

    private Dictionary<string, int> Limits => _w.Settings.AppLimits;

    /// <summary>An app's limit today in seconds, any extra included (0: none).</summary>
    public double Limit(string app) => Limits.TryGetValue(app, out int m) && m > 0 ? (m + _extra.GetValueOrDefault(app)) * 60.0 : 0;

    /// <summary>Every app with a limit, the closest to running out first.</summary>
    public List<(string Key, string Name, string Path, double Used, double Limit)> All()
    {
        var st = ScreenTime.Instance;
        return Limits.Where(l => l.Value > 0)
            .Select(l => (l.Key, st?.Info(l.Key)?.Name ?? l.Key, st?.Info(l.Key)?.Path ?? "", st?.Today(l.Key) ?? 0, Limit(l.Key)))
            .OrderByDescending(x => x.Item4 / x.Item5).ToList();
    }

    public void Step(string app, int way)
    {
        int now = Limits.GetValueOrDefault(app);
        int next = way > 0 ? Steps.FirstOrDefault(s => s > now, Steps[^1]) : Steps.LastOrDefault(s => s < now, 0);
        if (next == 0) Limits.Remove(app); else Limits[app] = next;
        _extra.Remove(app);
        _warned.Remove(app);
        _told.Remove(app);
        if (_shown == app) Hide();
        _w.Settings.Save();
    }

    private void Counted(string app, double used)
    {
        var now = DateTime.Now;
        if (now.Date != _day) { _day = now.Date; _extra.Clear(); _warned.Clear(); _told.Clear(); }
        if (_shown.Length > 0 && (app != _shown || now > _hideAt)) Hide();
        double limit = app.Length > 0 ? Limit(app) : 0;
        Over = limit > 0 && used >= limit;
        if (limit <= 0) return;
        string name = ScreenTime.Instance?.Info(app)?.Name ?? app;
        if (Over)
        {
            if (_told.TryGetValue(app, out var at) && (now - at).TotalMinutes < 10) return;
            _told[app] = now;
            _warned.Add(app);
            Show(app, name);
            _w.Companion?.Pulse("limitover");
        }
        else if (limit - used <= WarnAt && _warned.Add(app))
        {
            _w.Toast("hourglass", $"{Math.Max(1, (int)Math.Ceiling((limit - used) / 60))} min left of {name} today", Amber, null, 4000);
            _w.Companion?.Pulse("limitwarn");
        }
    }

    private static readonly SKColor Amber = new(255, 190, 80), Red = new(255, 105, 97);

    private void Show(string app, string name)
    {
        _shown = app;
        _hideAt = DateTime.Now.AddSeconds(15);
        _w.StartActivity(new LiveActivity
        {
            Id = "limit",
            Priority = 45,
            Icon = "hourglass",
            Color = Red,
            Title = () => $"Time's up · {name}",
            Value = () => $"+{ExtraMinutes} min",
            Width = 320,
            Interval = 1,
            Click = () => { _extra[app] = _extra.GetValueOrDefault(app) + Math.Max(ExtraMinutes, (int)Math.Ceiling((ScreenTime.Instance?.Today(app) ?? 0) / 60 - Limit(app) / 60) + ExtraMinutes); _warned.Remove(app); _told.Remove(app); Over = false; Hide(); },
            Stop = ("Dismiss", Hide),
        });
    }

    private void Hide()
    {
        _shown = "";
        _w.EndActivity("limit");
    }

    public void Dispose()
    {
        if (ScreenTime.Instance is { } st) st.Counted -= Counted;
        if (Instance == this) Instance = null;
    }
}
