using System.Text.RegularExpressions;
using Microsoft.Win32;
using SkiaSharp;

namespace Cacad;

/// <summary>The call you're on (Zoom, Teams, WhatsApp, Discord, Meet…) and its quick controls: mute, camera, show the
/// call, hang up. A call is a known calling app using the microphone, from Windows' own privacy record; any other app
/// with the microphone open (a video editor, a recorder, a game) isn't one. Muting is Windows' own microphone switch,
/// so it works in every app; the camera and hanging up press the app's own buttons, or its shortcut keys.</summary>
internal sealed class Calls : IDisposable
{
    public static Calls? Instance { get; private set; }

    private sealed record App(string Id, string Name, params string[] Match);

    // Matched against the program's file name or the Store package's name.
    private static readonly App[] Apps =
    {
        new("zoom", "Zoom", "zoom", "cpthost", "zoomvideocommunications.zoom"),
        new("teams", "Teams", "teams", "ms-teams", "msteams", "microsoftteams"),
        new("discord", "Discord", "discord", "discordptb", "discordcanary", "vesktop"),
        new("whatsapp", "WhatsApp", "whatsapp", "whatsapp.root", "5319275a.whatsappdesktop"),
        new("slack", "Slack", "slack", "91750d7e.slack"),
        new("skype", "Skype", "skype", "microsoft.skypeapp", "lync"),
        new("telegram", "Telegram", "telegram", "telegrammessengerllp.telegramdesktop", "unigram", "38833ff26ba1d.unigrampreview"),
        new("signal", "Signal", "signal"),
        new("webex", "Webex", "webex", "ciscocollabhost", "atmgr", "webexmta"),
        new("messenger", "Messenger", "messenger", "facebook.317180b0bb486"),
        new("viber", "Viber", "viber"),
        new("wechat", "WeChat", "wechat", "weixin", "wechatappex"),
        new("line", "LINE", "line"),
        new("phone", "Phone Link", "phoneexperiencehost", "microsoft.yourphone"),
        new("goto", "GoTo", "goto", "g2mcomm", "g2mlauncher"),
        new("jitsi", "Jitsi", "jitsi meet", "jitsi"),
        new("teamspeak", "TeamSpeak", "ts3client_win64", "teamspeak"),
        new("mumble", "Mumble", "mumble"),
        new("lark", "Lark", "lark", "feishu"),
        new("dingtalk", "DingTalk", "dingtalk"),
        new("voov", "VooV", "voovmeetingapp", "wemeetapp"),
        new("guilded", "Guilded", "guilded"),
        new("facetime", "FaceTime"),
        new("meet", "Google Meet"),
    };

    private static readonly HashSet<string> Browsers = new() { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "librewolf", "waterfox", "thorium", "zen", "msedgewebview2" };

    // A call in a browser tab, by the tab's title.
    private static readonly (string Id, Regex Title)[] Sites =
    {
        ("meet", new(@"^(\(\d+\) )?Meet( [-–—]|:)|Google Meet", RegexOptions.IgnoreCase)),
        ("teams", new(@"Microsoft Teams", RegexOptions.IgnoreCase)),
        ("zoom", new(@"Zoom (Meeting|Workplace|Webinar)|^Zoom\b|[-–] Zoom\b", RegexOptions.IgnoreCase)),
        ("whatsapp", new(@"WhatsApp", RegexOptions.IgnoreCase)),
        ("discord", new(@"Discord", RegexOptions.IgnoreCase)),
        ("slack", new(@"Slack", RegexOptions.IgnoreCase)),
        ("messenger", new(@"Messenger", RegexOptions.IgnoreCase)),
        ("webex", new(@"Webex", RegexOptions.IgnoreCase)),
        ("facetime", new(@"FaceTime", RegexOptions.IgnoreCase)),
        ("jitsi", new(@"Jitsi", RegexOptions.IgnoreCase)),
        ("telegram", new(@"Telegram Web", RegexOptions.IgnoreCase)),
    };

    public const string Mic = "call-mic", Cam = "call-cam", Show = "call-show", End = "call-end";
    public static readonly string[] Buttons = { Mic, Cam, Show, End };

    private static readonly SKColor Green = new(90, 220, 140), Red = new(255, 69, 58);

    private readonly IslandWindow _w;
    private App? _app;
    private string? _browser;        // the browser the call is in, if it's in one
    private DateTime _since;
    private bool _camOff, _busy, _looking, _gone;
    private readonly Dictionary<string, SKRect> _hits = new();

    public Calls(IslandWindow w) { _w = w; Instance = this; }

    public bool Active => _app != null;
    public string Name => _app?.Name ?? "";
    public string Length => G.FormatTime((DateTime.Now - _since).TotalSeconds);
    public bool Muted { get; private set; }

    // ---------- noticing calls ----------

    /// <summary>Every couple of seconds.</summary>
    public void Poll(bool on)
    {
        if (!on) { Set(null); return; }
        if (_looking) return;
        _looking = true;
        var (now, browser) = (_app, _browser);
        Task.Run(() =>
        {
            (App, string?, DateTime)? found = null;
            bool? muted = null;
            try { found = Look(now, browser); if (found != null) muted = _w.Audio.MicMuted; } catch { }
            try
            {
                _w.BeginInvoke(() =>
                {
                    _looking = false;
                    if (_gone) return;
                    if (muted is { } m) Muted = m;
                    Set(found);
                });
            }
            catch { _looking = false; }
        });
    }

    private void Set((App App, string? Browser, DateTime Since)? found)
    {
        if (found is not { } f)
        {
            if (_app == null) return;
            _app = null;
            _browser = null;
            _w.EndActivity("call");
            _w.Companion?.Pulse("callbye");
            _w.PanelsChanged();
            return;
        }
        bool fresh = _app?.Id != f.App.Id;
        (_app, _browser, _since) = f;
        if (fresh)
        {
            _camOff = false;
            Start();
            _w.Companion?.Pulse("callhello");
            _w.PanelsChanged();
        }
    }

    private static (App, string?, DateTime)? Look(App? now, string? browser)
    {
        const string root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        using var mic = Registry.CurrentUser.OpenSubKey(root);
        if (mic == null) return null;
        List<(IntPtr Hwnd, string Title, string Exe)>? windows = null;
        foreach (var (raw, since) in Using(mic))
        {
            string name = raw.ToLowerInvariant();
            foreach (var a in Apps)
                if (a.Match.Contains(name)) return (a, null, since);
            if (!Browsers.Contains(name)) continue;
            // A browser: only with a call in a tab. Once noticed it stays, whichever tab is in front.
            if (now != null && browser == name) return (now, name, since);
            windows ??= AppWindows.All();
            if (name == "msedgewebview2")
            {
                // The web engine inside another app: the calling app whose window is up.
                foreach (var w in windows)
                    if (Apps.FirstOrDefault(a => a.Id is "whatsapp" or "teams" && a.Match.Contains(w.Exe)) is { } inside) return (inside, name, since);
                continue;
            }
            foreach (var w in windows.Where(w => w.Exe == name))
                foreach (var (id, title) in Sites)
                    if (title.IsMatch(w.Title)) return (Apps.First(x => x.Id == id), name, since);
        }
        return null;
    }

    /// <summary>The apps using a microphone now (Windows keeps a start and stop time per app; a stop of 0 is "in use").</summary>
    private static List<(string Name, DateTime Since)> Using(RegistryKey mic)
    {
        var list = new List<(string, DateTime)>();
        void Add(RegistryKey parent, string sub, string name)
        {
            using var k = parent.OpenSubKey(sub);
            if (k?.GetValue("LastUsedTimeStop") is long stop && stop == 0 && k.GetValue("LastUsedTimeStart") is long start && start > 0)
                list.Add((name, DateTime.FromFileTime(start)));
        }
        using (var np = mic.OpenSubKey("NonPackaged"))
            if (np != null)
                foreach (var sub in np.GetSubKeyNames()) Add(np, sub, Path.GetFileNameWithoutExtension(sub.Replace('#', '\\')));
        foreach (var sub in mic.GetSubKeyNames())
            if (sub != "NonPackaged") Add(mic, sub, sub.Split('_')[0]);
        return list;
    }

    // ---------- the controls ----------

    public void Do(string what)
    {
        if (!Active) return;
        if (what == Mic)
        {
            if (!_w.Audio.HasMic) return;
            Muted = _w.Audio.ToggleMic();
        }
        else InApp(what);
        _w.Invalidate();
    }

    private static readonly Regex EndName = new(@"^(leave|hang ?up|end call|end meeting|disconnect)\b|^end$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NotEnd = new(@"team\b|group|channel|chat|server|community|workspace|organi[sz]ation|account|device", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CamName = new(@"^(turn (on|off) (your |my )?(camera|video)|turn (camera|video) (on|off)|(start|stop|enable|disable|toggle) (my )?(camera|video)|(camera|video) (on|off)|camera)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NotCam = new(@"setting|option|effect|select|choose|device|background|call", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Press the app's own button (or its keys, with its window in front). Off the UI thread: reading another
    /// app's window can take a second.</summary>
    private void InApp(string what)
    {
        if (_app is not { } app || _busy) return;
        _busy = true;
        string? browser = _browser;
        Task.Run(async () =>
        {
            bool done = false;
            IntPtr front = IntPtr.Zero;
            try
            {
                var windows = Windows(app, browser);
                front = windows.FirstOrDefault();
                if (what != Show)
                {
                    Func<string, bool> match = what == End ? n => EndName.IsMatch(n) && !NotEnd.IsMatch(n) : n => CamName.IsMatch(n) && !NotCam.IsMatch(n);
                    // Apps built on a browser only describe their buttons once asked, so ask again.
                    for (int i = 0; i < 4 && !done && windows.Count > 0; i++)
                    {
                        if (i > 0) await Task.Delay(350);
                        done = windows.Any(h => Uia.Press(h, match, buttonsOnly: true));
                    }
                }
            }
            catch { }
            try { _w.BeginInvoke(() => Finish(app, what, done, front)); }
            catch { _busy = false; }
        });
    }

    private async void Finish(App app, string what, bool done, IntPtr front)
    {
        try
        {
            if (done) { if (what == Cam) _camOff = !_camOff; return; }
            if (front == IntPtr.Zero) { _w.Toast("video-call", $"{app.Name}'s window isn't open"); return; }
            CacadDock.Activate(front);
            if (what == Show) return;
            if (Shortcut(app.Id, what) is not { } keys)
            {
                _w.Toast("video-call", what == End ? $"Couldn't reach the end button: press it in {app.Name}" : $"Couldn't reach the camera button: press it in {app.Name}", ms: 3500);
                return;
            }
            await Task.Delay(250);
            // Only into the call's own window, never whatever else is in front.
            if (Native.GetForegroundWindow() != front) return;
            Native.Chord(keys);
            if (what == Cam) _camOff = !_camOff;
        }
        catch { }
        finally { _busy = false; _w.Invalidate(); }
    }

    private static byte[]? Shortcut(string app, string what) => (app, what) switch
    {
        ("zoom", Cam) => new byte[] { 0x12, (byte)'V' },
        ("zoom", End) => new byte[] { 0x12, (byte)'Q' },            // Zoom asks to confirm
        ("teams", Cam) => new byte[] { 0x11, 0x10, (byte)'O' },
        ("teams", End) => new byte[] { 0x11, 0x10, (byte)'H' },
        ("meet", Cam) => new byte[] { 0x11, (byte)'E' },
        _ => null,
    };

    /// <summary>The call's windows, the likeliest (the one titled as a call) first.</summary>
    private static List<IntPtr> Windows(App app, string? browser)
    {
        var site = Sites.FirstOrDefault(s => s.Id == app.Id).Title;
        var call = new Regex(@"meeting|call|huddle|webinar|voice", RegexOptions.IgnoreCase);
        bool tab = browser != null && browser != "msedgewebview2";
        return AppWindows.All()
            .Where(w => tab ? w.Exe == browser && site?.IsMatch(w.Title) == true
                : app.Match.Contains(w.Exe) || w.Exe == "applicationframehost" && w.Title.Contains(app.Name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(w => call.IsMatch(w.Title))
            .Select(w => w.Hwnd).ToList();
    }

    // ---------- how the buttons look ----------

    /// <summary>A round call button.</summary>
    public static void Button(SKCanvas c, string what, float cx, float cy, float r, float a, float hover)
    {
        var me = Instance;
        bool off = what == Mic && me?.Muted == true || what == Cam && me?._camOff == true;
        var fill = what == End ? Red.WithAlpha(G.A((0.85f + 0.15f * hover) * a))
            : off ? G.Paper((0.85f + 0.15f * hover) * a) : G.White((0.14f + 0.12f * hover) * a);
        G.Circle(c, cx, cy, r, fill);
        Glyph(c, what, cx, cy, r * 1.05f, off ? Red.WithAlpha(G.A(a)) : G.White(a));
    }

    /// <summary>Just its icon.</summary>
    private static void Glyph(SKCanvas c, string what, float cx, float cy, float size, SKColor col)
    {
        var me = Instance;
        switch (what)
        {
            case Mic: Icons.Draw(c, me?.Muted == true ? "mic-off" : "mic", cx, cy, size, col, 2f); break;
            case Cam: Icons.Draw(c, me?._camOff == true ? "video-off" : "video-call", cx, cy, size, col, 2f); break;
            case Show: Icons.Draw(c, "external-link", cx, cy, size * 0.92f, col, 2f); break;
            case End:
                // The handset, turned over.
                c.Save();
                c.RotateDegrees(135, cx, cy);
                Icons.Draw(c, "phone", cx, cy, size, col, 2.2f);
                c.Restore();
                break;
        }
    }

    // ---------- in the pill ----------

    private void Start() => _w.StartActivity(new LiveActivity
    {
        Id = "call",
        Priority = 40,
        Icon = "mic",
        Color = Green,
        Title = () => Name,
        Value = () => Length,
        Width = 340,
        Interval = 0.25,
        Stop = ("End call", () => Do(End)),
        Menu = () => new (string, Action)[] { (Muted ? "Unmute microphone" : "Mute microphone", () => Do(Mic)), ("Camera on or off", () => Do(Cam)), ($"Show {Name}", () => Do(Show)) },
        ClickAt = p =>
        {
            foreach (var (what, r) in _hits)
                if (r.Contains(p)) { Do(what); return true; }
            return false;
        },
        Draw = DrawPill,
    });

    private void DrawPill(SKCanvas c, float w, float h, float a, double t)
    {
        float L = -w / 2, R = w / 2, cy = h / 2, r = Math.Min(13, h / 2 - 4);
        // A live dot (red while muted), the app and how long.
        var dot = Muted ? Red : Green;
        float pulse = 0.5f + 0.5f * MathF.Sin((float)t * 3);
        if (!Muted) G.Circle(c, L + 17, cy, 4 + 3 * pulse, dot.WithAlpha(G.A(0.25f * (1 - pulse) * a)));
        G.Circle(c, L + 17, cy, 4, dot.WithAlpha(G.A(a)));
        float x = R - 8 - r;
        for (int i = Buttons.Length - 1; i >= 0; i--)
        {
            var hit = SKRect.Create(x - r - 2, cy - r - 3, r * 2 + 4, r * 2 + 6);
            _hits[Buttons[i]] = hit;
            Button(c, Buttons[i], x, cy, r, a, _w.PointerOnIsland is { } p && hit.Contains(p) ? 1 : 0);
            x -= r * 2 + 6;
        }
        using var font = Fonts.Med(12.5f);
        using var mono = Fonts.Mono(11);
        string len = Length;
        float room = x + r - (L + 28);
        string name = G.Ellipsize(Name, font, room - G.Measure(mono, len) - 8);
        G.Text(c, name, L + 28, cy + 4.5f, font, G.Paper(a));
        G.Text(c, len, L + 28 + G.Measure(font, name) + 8, cy + 4.2f, mono, G.Paper(0.6f * a));
    }

    public void Dispose()
    {
        _gone = true;
        if (Instance == this) Instance = null;
    }
}
