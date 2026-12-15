using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace Cacad;

/// <summary>Taskbar studio: restyles the Windows taskbar while cacad runs, and puts it back when cacad closes or the
/// feature is turned off.
///
///  - Look: clear, glass (blur), acrylic or a solid colour, through the same composition "accent" the taskbar uses
///    itself. The colour can be your own, the island theme's, the song's cover (fading between songs) or a slowly
///    drifting aurora, and can glow with the beat. It turns solid while a window is maximised, with a fade.
///  - Shape: rounded, floating, or a dock of three pills (Start, the app icons, the tray) that stretch as apps open
///    and close. Windows ignores a window region on the taskbar's own backdrop, so for a shape the taskbar is made
///    clear and cacad draws the shape itself in a window just beneath it (see <see cref="TaskbarBackdrop"/>), with
///    gradients that flow, a glow with the beat and springs on every edge.
///  - Icons: centred, sliding into place with a spring (smooth, snappy, bouncy or elastic). Windows 10 only:
///    Windows 11 centres its icons itself.
///
/// Explorer redraws the taskbar its own way now and then (the Start menu, a new app), so the look is re-applied a
/// few times a second and the icons' place is held each frame. Where the icons are is read through accessibility
/// (MSAA) on a background thread, so a busy Explorer never stalls the island.</summary>
public sealed class TaskbarStyler : IDisposable
{
    public static TaskbarStyler? Instance { get; private set; }
    public static bool Windows11 => Environment.OSVersion.Version.Build >= 22000;

    /// <summary>Other taskbar tools that would fight over the same taskbar, if running.</summary>
    public static string[] Rivals()
    {
        var names = new List<string>();
        foreach (var (proc, name) in new[] { ("TaskbarX", "TaskbarX"), ("TranslucentTB", "TranslucentTB"), ("RoundedTB", "RoundedTB") })
            try { if (System.Diagnostics.Process.GetProcessesByName(proc).Length > 0) names.Add(name); } catch { }
        return names.ToArray();
    }

    private readonly IslandWindow _w;
    private SettingsStore S => _w.Settings;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private double _last;
    private TaskbarBackdrop? _backdrop;

    // What we have touched, so it can all be put back.
    private readonly HashSet<IntPtr> _accented = new();
    private IntPtr _movedList;

    public TaskbarStyler(IslandWindow w)
    {
        _w = w;
        Instance = this;
        _timer.Tick += (_, _) => Tick();
        Apply();
        if (!Active) return;   // nothing to measure
        var t = new Thread(MeasureLoop) { IsBackground = true, Name = "taskbar-measure" };
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
    }

    private bool _restored;
    private bool Shaped => S.TaskbarShape != "full";
    // The Windows taskbar is left exactly as Windows draws it: all the looks are on cacad's own taskbar now. What an
    // earlier cacad changed on it (shapes, centred or hidden icons, its accent) is put back on start-up.
    private bool Active => false;
    private bool CenterOn => S.TaskbarCenter && !Windows11;
    private bool DockOn => S.TaskbarShape == "dock" && !Windows11;
    private bool BubblesOn => S.TaskbarShape == "bubbles" && !Windows11;

    /// <summary>After a settings change.</summary>
    public void Apply()
    {
        if (!Active)
        {
            if (!_restored)
            {
                // Once: undo whatever this or an earlier cacad did to the Windows taskbar.
                _restored = true;
                for (IntPtr b = IntPtr.Zero; (b = FindWindowEx(IntPtr.Zero, b, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero;) _accented.Add(b);
                if (FindWindow("Shell_TrayWnd", null) is var main && main != IntPtr.Zero) _accented.Add(main);
                try { RestoreIcons(force: true); } catch { }
                Restore();
            }
            _timer.Stop();
            return;
        }
        if (S.TaskbarStyle == "default" && !Shaped) RestoreLook();
        if (!Shaped) { _backdrop?.Dispose(); _backdrop = null; _dockInit = false; }
        if (!BubblesOn) RestoreBubbles();
        if (!CenterOn && !BubblesOn) RestoreIcons();
        _lookAt = -1;
        if (Active) _timer.Start(); else _timer.Stop();
    }

    // ================= the frame =================

    private double _findAt = -9, _lookAt = -1, _maxAt = -9, _fsAt = -9;
    private IntPtr _primary;
    private readonly List<IntPtr> _bars = new();
    private bool _maximized, _fullscreen;

    private void Tick()
    {
        if (_stop) return;
        try { Frame(); } catch { }
    }

    private void Frame()
    {
        double now = _clock.Elapsed.TotalSeconds, dt = Math.Clamp(now - _last, 0.001, 0.1);
        _last = now;
        if (now - _findAt > 2) { FindBars(); _findAt = now; }
        if (_primary == IntPtr.Zero) return;
        if (now - _maxAt > 0.4) { _maximized = AnyMaximized(); _maxAt = now; }

        var color = Color(now, dt);
        if (S.TaskbarStyle != "default" || Shaped) Look(now, color);
        if (BubblesOn) Bubbles(now, dt);
        else if (CenterOn) Icons(dt);
        if (Shaped) Backdrop(now, dt, color);
    }

    private void FindBars()
    {
        _bars.Clear();
        _primary = FindWindow("Shell_TrayWnd", null);
        if (_primary != IntPtr.Zero) _bars.Add(_primary);
        IntPtr h = IntPtr.Zero;
        while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) _bars.Add(h);
        lock (_measureLock) { _list = _primary == IntPtr.Zero ? IntPtr.Zero : TaskList(_primary); }
    }

    // ================= colour =================

    private float _r, _g, _b, _a;   // the colour shown, eased toward the target
    private bool _colorInit;

    public static readonly SKColor[] Aurora = { new(124, 92, 255), new(40, 200, 220), new(255, 90, 170), new(70, 220, 140) };

    /// <summary>The colour's source. The colour choices left the settings, so it is a neutral smoky glass for everyone
    /// (the theme / album / aurora code stays for now).</summary>
    private const string ColorSource = "night";

    private SKColor BaseColor(double now)
    {
        switch (ColorSource)
        {
            case "album":
                return _w.Media.Art?.Palette is { Length: > 0 } pal ? Mix(pal[0], pal.Length > 2 ? pal[2] : pal[0], 0.35f) : new SKColor(30, 30, 36);
            case "aurora":
            {
                double k = now / 15.0 % Aurora.Length;     // a full turn a minute
                int i = (int)k;
                float f = (float)(k - i);
                f = f * f * (3 - 2 * f);
                return Mix(Aurora[i], Aurora[(i + 1) % Aurora.Length], f);
            }
            case "theme":
                return _w.CurrentTheme.Accent;
            default:
                return new SKColor(20, 20, 24);
        }
    }

    /// <summary>The beat right now, 0..1 (0 unless pulsing to music).</summary>
    private float Beat => 0;   // pulsing with the music was taken out

    /// <summary>The colour and its strength (alpha), eased about a quarter second.</summary>
    private SKColor Color(double now, double dt)
    {
        var baseC = BaseColor(now);
        string style = S.TaskbarStyle;
        float tint = S.TaskbarTintPct / 100f;
        float alpha = style switch
        {
            "clear" => 0,
            "color" => 0.35f + 0.65f * tint,
            _ => tint * 0.8f,
        };
        float beat = Beat;
        if (beat > 0) { alpha = Math.Min(1, alpha + beat * 0.35f); baseC = Mix(baseC, SKColors.White, beat * 0.18f); }

        float k = 1 - MathF.Exp(-(float)dt * 12);
        if (!_colorInit) { _r = baseC.Red; _g = baseC.Green; _b = baseC.Blue; _a = alpha * 255; _colorInit = true; }
        _r += (baseC.Red - _r) * k; _g += (baseC.Green - _g) * k; _b += (baseC.Blue - _b) * k; _a += (alpha * 255 - _a) * k;
        return new SKColor((byte)_r, (byte)_g, (byte)_b, (byte)Math.Clamp(_a, 0, 255));
    }

    // ================= look (the taskbar's own backdrop) =================

    private SKColor _shown = new(1, 2, 3, 4);
    private int _shownState = -1;

    private void Look(double now, SKColor c)
    {
        // With a shape, the taskbar goes fully clear and cacad's backdrop beneath it carries the look.
        int state = Shaped ? 2 : S.TaskbarStyle switch { "clear" => 2, "blur" or "liquid" or "prism" => 3, "acrylic" or "frosted" => 4, _ => 2 };
        if (Shaped) c = new SKColor(0, 0, 0, 0);
        else if (state == 4 && c.Alpha < 8) c = c.WithAlpha(8);   // acrylic with no tint at all stutters on some PCs

        bool changed = state != _shownState || Math.Abs(c.Red - _shown.Red) + Math.Abs(c.Green - _shown.Green) + Math.Abs(c.Blue - _shown.Blue) + Math.Abs(c.Alpha - _shown.Alpha) > 1;
        // Explorer puts its own look back now and then: re-apply a few times a second even when nothing changed.
        if (!changed && now - _lookAt < 0.12) return;
        _lookAt = now;
        _shown = c;
        _shownState = state;
        foreach (var bar in _bars) { SetAccent(bar, state, c); _accented.Add(bar); }
    }

    private void RestoreLook()
    {
        foreach (var bar in _accented)
            if (IsWindow(bar))
            {
                SetAccent(bar, 0, default);
                // Ask the taskbar to draw itself its own way again.
                SendMessageTimeout(bar, WM_DWMCOMPOSITIONCHANGED, IntPtr.Zero, IntPtr.Zero, 2, 200, out _);
                SendMessageTimeout(bar, WM_THEMECHANGED, IntPtr.Zero, IntPtr.Zero, 2, 200, out _);
            }
        _accented.Clear();
        _colorInit = false;
        _shownState = -1;
    }

    // ================= icons =================

    private Spring? _pos;   // the task list's x inside its parent, in px

    /// <summary>The spring of each slide style: stiffness and damping.</summary>
    private (double k, double c) SlideSpec()
    {
        (double k, double z) = S.TaskbarEase switch { "snappy" => (520.0, 1.0), "bouncy" => (300.0, 0.42), "elastic" => (190.0, 0.22), _ => (130.0, 1.0) };
        return (k, 2 * Math.Sqrt(k) * z);
    }

    private int _iconsNow;   // where the app icons start on screen right now

    /// <summary>Slides the app icons to <paramref name="target"/> (their left edge on screen), or to the middle of the taskbar.</summary>
    private void Icons(double dt, int? target = null)
    {
        IntPtr list; int iconsL, iconsR, listAt; bool vertical;
        lock (_measureLock) { list = _list; iconsL = _iconsL; iconsR = _iconsR; vertical = _vertical; listAt = _listAt; }
        if (list == IntPtr.Zero || iconsR <= iconsL || vertical) return;
        IntPtr parent = GetParent(list);
        if (!GetWindowRect(list, out var lr) || !GetWindowRect(parent, out var pr) || !GetWindowRect(_primary, out var bar)) return;

        int curX = lr.Left - pr.Left;
        // Where the icons sit inside the list, and where the list must go to centre them on the taskbar, clamped so
        // they never run into the tray.
        int offset = iconsL - listAt, width = iconsR - iconsL;
        int want = (target ?? bar.Left + (bar.Right - bar.Left - width) / 2) - pr.Left - offset;
        want = Math.Clamp(want, 0, Math.Max(0, pr.Right - pr.Left - width - offset));

        // When Explorer lays the list out again (a new app, the Start menuâ€¦) it jumps back to the left; the spring
        // still holds where it was, so it goes straight back there and keeps sliding.
        _pos ??= new Spring(curX, SlideSpec(), 0.4);
        _pos.To(want, SlideSpec());
        _pos.Step(dt);
        int x = (int)Math.Round(_pos.Value);
        _iconsNow = pr.Left + x + offset;
        if (x == curX) return;
        SetWindowPos(list, IntPtr.Zero, x, lr.Top - pr.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
        _movedList = list;
    }

    private void RestoreIcons(bool force = false)
    {
        if (force && _movedList == IntPtr.Zero && FindWindow("Shell_TrayWnd", null) is var bar && bar != IntPtr.Zero) _movedList = TaskList(bar);
        if (_movedList != IntPtr.Zero && IsWindow(_movedList) && GetWindowRect(_movedList, out var lr) && GetWindowRect(GetParent(_movedList), out var pr))
            SetWindowPos(_movedList, IntPtr.Zero, 0, lr.Top - pr.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        _movedList = IntPtr.Zero;
        _pos = null;
    }

    // ================= shape: cacad's backdrop beneath the taskbar =================

    private readonly Spring[] _dock = Enumerable.Range(0, 6).Select(_ => new Spring(0, (300, 2 * Math.Sqrt(300) * 0.85), 0.3)).ToArray();
    private bool _dockInit;

    private void Backdrop(double now, double dt, SKColor color)
    {
        if (!GetWindowRect(_primary, out var r)) return;
        if (now - _fsAt > 0.5) { _fullscreen = Fullscreen.Active(Screen.FromHandle(_primary).Bounds); _fsAt = now; }
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        bool visible = IsWindowVisible(_primary) && !_fullscreen && w > 0 && h > 0;
        bool vertical = h > w;

        // The pills, in the taskbar's own pixels.
        var pills = new List<SKRect>();
        float thick = vertical ? w : h, m = MathF.Round(thick * 0.12f) + 1;
        switch (vertical ? (S.TaskbarShape == "rounded" ? "rounded" : "floating") : S.TaskbarShape)
        {
            case "rounded": pills.Add(SKRect.Create(0, 0, w, h)); break;
            case "floating": pills.Add(vertical ? SKRect.Create(m, m, w - 2 * m, h - 2 * m) : SKRect.Create(m * 2, m, w - 4 * m, h - 2 * m)); break;
            case "bubbles": pills.AddRange(_bubbles); break;
            case "dock":
                if (DockEdges(r, w, h, dt) is { } e)
                {
                    float gap = 3;
                    for (int i = 0; i < 3; i++)
                    {
                        float x1 = (float)e[i * 2] + gap, x2 = (float)e[i * 2 + 1] - gap;
                        if (x2 - x1 >= h - 2 * m) pills.Add(new SKRect(x1, m, x2, h - m));
                    }
                }
                break;
        }

        if (_backdrop is { IsDisposed: true }) _backdrop = null;
        _backdrop ??= new TaskbarBackdrop();
        _backdrop.Show(_primary, r, visible, pills, S.TaskbarShape == "rounded" ? thick * 0.32f : (thick - 2 * m) / 2,
            color, S.TaskbarStyle, ColorSource, Beat, now, _w.Media.Art?.Palette, glassBar: false);
    }

    /// <summary>The dock's three pills as edges (x, in the taskbar): Start and the buttons beside it, the app icons,
    /// the tray. Springs carry them as apps open, close and slide.</summary>
    private double[]? DockEdges(RECT r, int w, int h, double dt)
    {
        IntPtr rebar = FindWindowEx(_primary, IntPtr.Zero, "ReBarWindow32", null);
        IntPtr tray = FindWindowEx(_primary, IntPtr.Zero, "TrayNotifyWnd", null);
        if (rebar == IntPtr.Zero || tray == IntPtr.Zero || !GetWindowRect(rebar, out var rb) || !GetWindowRect(tray, out var tr)) return null;
        // Anything else sitting right of the app icons (the weather / news button, a toolbar) belongs to the tray pill.
        for (IntPtr c = GetWindow(_primary, GW_CHILD); c != IntPtr.Zero; c = GetWindow(c, GW_HWNDNEXT))
            if (c != tray && c != rebar && IsWindowVisible(c) && GetWindowRect(c, out var cr) && cr.Right > cr.Left && cr.Left >= rb.Right - 2 && cr.Left < tr.Left)
                tr.Left = cr.Left;
        int iconsL, iconsR;
        lock (_measureLock) { iconsL = _iconsL; iconsR = _iconsR; }
        int pad = (int)(h * 0.2);
        bool icons = iconsR > iconsL;
        double[] want =
        {
            0, rb.Left - r.Left + pad / 2,
            icons ? iconsL - r.Left - pad : rb.Left - r.Left, icons ? iconsR - r.Left + pad : rb.Left - r.Left,
            tr.Left - r.Left - pad / 2, w,
        };
        if (!_dockInit) { for (int i = 0; i < 6; i++) _dock[i].Snap(want[i]); _dockInit = true; }
        for (int i = 0; i < 6; i++) { _dock[i].To(want[i]); _dock[i].Step(dt); }
        return _dock.Select(s => s.Value).ToArray();
    }

    // ================= bubbles: Start + search, the apps and the tray, together in the middle =================
    //
    // Windows 10 only. Start and the search button are moved to sit just left of the app icons, the tray (the ^
    // arrow, the tray icons, the notification button) just right of them, and the three slide as one group, kept
    // in the middle. Task View, the weather / news button, the language indicator, the clock and "show desktop"
    // are hidden. Everything touched is remembered (where it was, whether it showed) and put back on stop.

    private readonly Dictionary<IntPtr, (int X, int Y, bool Visible)> _orig = new();
    private readonly List<IntPtr> _bLeft = new(), _bTray = new(), _bHide = new();
    private IntPtr _bTrayWnd, _bRebar;
    private double _classifyAt = -9, _raiseAt = -9;
    private Spring? _bL, _bT;
    private readonly List<SKRect> _bubbles = new();

    /// <summary>Where a window first was (inside its parent) and whether it showed, from the first time we met it.</summary>
    private (int X, int Y, bool Visible) Orig(IntPtr h)
    {
        if (_orig.TryGetValue(h, out var o)) return o;
        GetWindowRect(h, out var r);
        GetWindowRect(GetParent(h), out var pr);
        return _orig[h] = (r.Left - pr.Left, r.Top - pr.Top, IsWindowVisible(h));
    }

    private static string ClassOf(IntPtr h) { var sb = new StringBuilder(128); GetClassName(h, sb, 128); return sb.ToString(); }
    private static string TextOf(IntPtr h) { var sb = new StringBuilder(256); GetWindowText(h, sb, 256); return sb.ToString(); }
    private static int Width(IntPtr h) => GetWindowRect(h, out var r) ? r.Right - r.Left : 0;

    private static List<IntPtr> Children(IntPtr parent)
    {
        var list = new List<IntPtr>();
        for (IntPtr c = GetWindow(parent, GW_CHILD); c != IntPtr.Zero; c = GetWindow(c, GW_HWNDNEXT)) list.Add(c);
        return list;
    }

    // Explorer's control IDs for the pieces beside Start (Windows 10).
    private const int ID_SEARCH = 4103, ID_SEARCHBOX = 4100;

    /// <summary>Sorts the taskbar's pieces into the left bubble (Start, search), the tray bubble and the hidden ones
    /// (Task View, the weather / news button, the language, the clock, "show desktop").</summary>
    private void Classify()
    {
        _bLeft.Clear(); _bTray.Clear(); _bHide.Clear();
        _bRebar = FindWindowEx(_primary, IntPtr.Zero, "ReBarWindow32", null);
        _bTrayWnd = FindWindowEx(_primary, IntPtr.Zero, "TrayNotifyWnd", null);
        IntPtr start = FindWindowEx(_primary, IntPtr.Zero, "Start", null);
        if (_bRebar == IntPtr.Zero || _bTrayWnd == IntPtr.Zero || start == IntPtr.Zero) return;

        // Start's home is the bar's left edge and search's is beside it, whatever an earlier run left behind.
        if (!_orig.ContainsKey(start) && GetWindowRect(start, out var sr0) && GetWindowRect(_primary, out var br0)) _orig[start] = (0, sr0.Top - br0.Top, true);
        _bLeft.Add(start);
        // What to hide is decided by what a piece is, never by whether it shows right now: an earlier run that was
        // killed may have left it hidden, and Explorer shows it again later. Something hidden that showed before
        // (now, or in the saved list) is shown again on stop.
        foreach (var c in Children(_primary))
        {
            if (c == _bRebar || c == _bTrayWnd || c == start) continue;
            if (GetDlgCtrlID(c) is ID_SEARCH or ID_SEARCHBOX)
            {
                if (!IsWindowVisible(c)) continue;
                var o = Orig(c);
                if (o.X != Width(start)) _orig[c] = (Width(start), o.Y, true);
                _bLeft.Add(c);
            }
            else Hide(c);
        }

        Orig(_bTrayWnd);
        var tray = new List<(IntPtr h, int x)>();
        foreach (var c in Children(_bTrayWnd))
        {
            if (ClassOf(c) is "TrayInputIndicatorWClass" or "TrayClockWClass" or "TrayShowDesktopButtonWClass") Hide(c);
            else if (IsWindowVisible(c)) tray.Add((c, Orig(c).X));
        }
        tray.Sort((a, b) => a.x.CompareTo(b.x));
        _bTray.AddRange(tray.Select(e => e.h));

        // Remember what we hide, on disk, so it comes back even if cacad dies without putting it back.
        var keys = _bHide.Select(Key).ToList();
        if (!keys.All(S.TaskbarHidden.Contains)) { S.TaskbarHidden = S.TaskbarHidden.Union(keys).ToList(); S.Save(); }
    }

    /// <summary>Marks a piece to keep hidden. Only pieces that were showing (or that an earlier run hid) count, so
    /// one you turned off in Windows stays off after cacad puts things back.</summary>
    private void Hide(IntPtr c)
    {
        var o = Orig(c);
        bool showed = o.Visible || S.TaskbarHidden.Contains(Key(c));
        if (!showed) return;
        if (!o.Visible) _orig[c] = (o.X, o.Y, true);
        _bHide.Add(c);
    }

    /// <summary>A name for a taskbar piece that holds across Explorer restarts.</summary>
    private string Key(IntPtr h) => GetParent(h) == _bTrayWnd ? "tray:" + ClassOf(h) : "bar:" + ClassOf(h) + ":" + GetDlgCtrlID(h);

    /// <summary>Moves a child window to x (inside its parent), keeping its y; brings it above its siblings if asked.</summary>
    private static void Place(IntPtr h, int x, bool raise)
    {
        if (!GetWindowRect(h, out var r) || !GetWindowRect(GetParent(h), out var pr)) return;
        if (r.Left - pr.Left == x && !raise) return;
        SetWindowPos(h, IntPtr.Zero, x, r.Top - pr.Top, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS | (raise ? 0 : SWP_NOZORDER));
    }

    private void Bubbles(double now, double dt)
    {
        _bubbles.Clear();
        if (!GetWindowRect(_primary, out var bar)) return;
        int bw = bar.Right - bar.Left, bh = bar.Bottom - bar.Top;
        if (bh > bw) return;   // a taskbar on the side keeps its own layout
        if (now - _classifyAt > 2 || !IsWindow(_bTrayWnd)) { Classify(); _classifyAt = now; }
        if (_bTrayWnd == IntPtr.Zero || _bLeft.Count == 0) return;

        // Explorer shows its own pieces again now and then: keep them hidden.
        foreach (var h in _bHide) if (IsWindowVisible(h)) ShowWindowAsync(h, SW_HIDE);

        int leftW = _bLeft.Sum(Width), trayW = _bTray.Sum(Width);
        IntPtr list; int iconsL, iconsR; bool vertical;
        lock (_measureLock) { list = _list; iconsL = _iconsL; iconsR = _iconsR; vertical = _vertical; }
        int appsW = list != IntPtr.Zero && iconsR > iconsL && !vertical ? iconsR - iconsL : 0;

        // The group, centred: [Start search]  [apps]  [tray]
        int gap = (int)Math.Round(bh * 0.8);
        int total = leftW + gap + appsW + (appsW > 0 ? gap : 0) + trayW;
        double wantL = Math.Max(0, (bw - total) / 2), wantApps = wantL + leftW + gap, wantT = wantApps + appsW + (appsW > 0 ? gap : 0);
        var spec = SlideSpec();
        if (_bL == null || _bT == null)
        {
            // Slide in from where Windows had them.
            _bL = new Spring(GetWindowRect(_bLeft[0], out var sr) ? sr.Left - bar.Left : 0, spec, 0.4);
            _bT = new Spring(GetWindowRect(_bTrayWnd, out var tr) ? tr.Left - bar.Left : wantT, spec, 0.4);
        }
        _bL.To(wantL, spec); _bL.Step(dt);
        _bT.To(wantT, spec); _bT.Step(dt);

        // Above the task list in the stack, so they draw and take clicks where they now overlap it.
        bool raise = false;
        if (now - _raiseAt > 1)
        {
            _raiseAt = now;
            var order = Children(_primary);   // top first
            int reb = order.IndexOf(_bRebar);
            raise = _bLeft.Append(_bTrayWnd).Any(h => order.IndexOf(h) > reb);
        }
        int lx = (int)Math.Round(_bL.Value), x = lx;
        foreach (var h in _bLeft) { Place(h, x, raise); x += Width(h); }
        int tx = (int)Math.Round(_bT.Value), cx = 0;
        Place(_bTrayWnd, tx, raise);
        foreach (var h in _bTray) { Place(h, cx, false); cx += Width(h); }   // close the gaps the clock and ENG left

        if (appsW > 0) Icons(dt, bar.Left + (int)Math.Round(wantApps));

        // The bubbles, in the taskbar's own pixels.
        float m = MathF.Round(bh * 0.12f) + 1, pad = MathF.Round(bh * 0.1f);
        _bubbles.Add(new SKRect(lx - pad, m, lx + leftW + pad, bh - m));
        // The apps sit plain on the clear bar, with no bubble of their own.
        if (trayW > 0) _bubbles.Add(new SKRect(tx - pad, m, tx + trayW + pad, bh - m));
    }

    /// <summary>Whether Start sits anywhere but its home (a horizontal taskbar's left edge).</summary>
    private static bool StartAway(IntPtr bar)
    {
        IntPtr start = FindWindowEx(bar, IntPtr.Zero, "Start", null);
        return start != IntPtr.Zero && GetWindowRect(bar, out var br) && GetWindowRect(start, out var sr)
            && br.Right - br.Left > br.Bottom - br.Top && sr.Left != br.Left;
    }

    private void RestoreBubbles()
    {
        bool touched = _orig.Count > 0 || S.TaskbarHidden.Count > 0;
        foreach (var (h, o) in _orig)
            if (IsWindow(h))
            {
                SetWindowPos(h, IntPtr.Zero, o.X, o.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                if (o.Visible) ShowWindow(h, SW_SHOWNA);
            }
        // Then by name, whatever this run remembers: everything Bubbles hides is shown, Start goes back to the left
        // edge (this also mends what an earlier run left behind if cacad was killed).
        IntPtr bar0 = FindWindow("Shell_TrayWnd", null), tray0 = FindWindowEx(bar0, IntPtr.Zero, "TrayNotifyWnd", null);
        if (bar0 != IntPtr.Zero && (touched || StartAway(bar0)))
        {
            touched = true;
            foreach (var c in Children(bar0))
                if (!IsWindowVisible(c) && (S.TaskbarHidden.Contains("bar:" + ClassOf(c) + ":" + GetDlgCtrlID(c))))
                    ShowWindow(c, SW_SHOWNA);
            if (tray0 != IntPtr.Zero)
                foreach (var c in Children(tray0))
                    if (!IsWindowVisible(c) && ClassOf(c) is "TrayInputIndicatorWClass" or "TrayClockWClass" or "TrayShowDesktopButtonWClass")
                        ShowWindow(c, SW_SHOWNA);
            IntPtr start = FindWindowEx(bar0, IntPtr.Zero, "Start", null);
            if (StartAway(bar0) && GetWindowRect(bar0, out var br) && GetWindowRect(start, out var sr))
                SetWindowPos(start, IntPtr.Zero, 0, sr.Top - br.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }
        if (S.TaskbarHidden.Count > 0) { S.TaskbarHidden = new(); try { S.Save(); } catch { } }
        if (touched)
        {
            RestoreIcons(force: true);
            // Explorer lays the taskbar out its own way again: the tray grows back for the clock, Task View returns.
            IntPtr bar = FindWindow("Shell_TrayWnd", null);
            if (bar != IntPtr.Zero) SendMessageTimeout(bar, WM_SETTINGCHANGE, IntPtr.Zero, "TraySettings", 2, 500, out _);
        }
        _orig.Clear(); _bLeft.Clear(); _bTray.Clear(); _bHide.Clear(); _bubbles.Clear();
        _bTrayWnd = _bRebar = IntPtr.Zero;
        _bL = _bT = null;
        _classifyAt = -9;
    }

    // ================= measuring the icons (background) =================

    private readonly object _measureLock = new();
    private IntPtr _list;
    private int _iconsL, _iconsR, _listAt;
    private bool _vertical;
    private volatile bool _stop;

    private static IntPtr TaskList(IntPtr bar)
    {
        IntPtr rebar = FindWindowEx(bar, IntPtr.Zero, "ReBarWindow32", null);
        IntPtr sw = rebar == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(rebar, IntPtr.Zero, "MSTaskSwWClass", null);
        return sw == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(sw, IntPtr.Zero, "MSTaskListWClass", null);
    }

    private void MeasureLoop()
    {
        while (!_stop)
        {
            bool need = false;
            try
            {
                IntPtr list;
                lock (_measureLock) list = _list;
                need = (CenterOn || DockOn || BubblesOn) && list != IntPtr.Zero;
                if (need && GetWindowRect(list, out var lr) && Measure(list, out int l, out int r, out bool vertical))
                    lock (_measureLock) { _iconsL = l; _iconsR = r; _vertical = vertical; _listAt = lr.Left; }
            }
            catch { }
            Thread.Sleep(need ? 120 : 1000);
        }
    }

    /// <summary>The screen span of the app buttons on the taskbar, read through accessibility.</summary>
    private static bool Measure(IntPtr list, out int left, out int right, out bool vertical)
    {
        left = int.MaxValue; right = int.MinValue; vertical = false;
        var iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
        if (AccessibleObjectFromWindow(list, OBJID_CLIENT, ref iid, out var obj) != 0 || obj is not Accessibility.IAccessible acc) return false;
        try
        {
            // The list holds a toolbar ("Running applications") whose children are the buttons; walk down to it.
            var root = acc;
            for (int depth = 0; depth < 3; depth++)
            {
                int n = root.accChildCount;
                if (n <= 0) return false;
                var kids = new object[n];
                AccessibleChildren(root, 0, n, kids, out int got);
                Accessibility.IAccessible? container = null;
                int found = 0, top = int.MaxValue, bottom = int.MinValue;
                for (int i = 0; i < got; i++)
                {
                    int x, y, w, h;
                    if (kids[i] is Accessibility.IAccessible child)
                    {
                        int role = child.get_accRole(0) is int ro ? ro : 0;
                        if (role is ROLE_TOOLBAR or ROLE_GROUPING or ROLE_LIST) { container ??= child; continue; }
                        child.accLocation(out x, out y, out w, out h, 0);
                    }
                    else if (kids[i] is int id)
                    {
                        if ((root.get_accRole(id) is int r2 ? r2 : 0) is ROLE_TOOLBAR) continue;
                        root.accLocation(out x, out y, out w, out h, id);
                    }
                    else continue;
                    if (w <= 0 || h <= 0) continue;
                    left = Math.Min(left, x); right = Math.Max(right, x + w);
                    top = Math.Min(top, y); bottom = Math.Max(bottom, y + h);
                    found++;
                }
                if (found > 0) { vertical = bottom - top > (right - left) * 2 && found > 1; return true; }
                if (container == null) return false;
                root = container;
            }
            return false;
        }
        finally { Marshal.FinalReleaseComObject(acc); }
    }

    // ================= maximised windows =================

    /// <summary>"Solid when maximised" was taken out: the taskbar keeps its look whatever the windows do.</summary>
    private bool AnyMaximized() => false;

    // ================= lifecycle =================

    /// <summary>Put everything back the way Windows had it.</summary>
    public void Restore()
    {
        try { RestoreBubbles(); } catch { }
        try { RestoreIcons(); } catch { }
        try { _backdrop?.Dispose(); _backdrop = null; } catch { }
        try { RestoreLook(); } catch { }
    }

    public void Dispose()
    {
        _stop = true;
        _timer.Stop();
        _timer.Dispose();
        Restore();
        if (Instance == this) Instance = null;
    }

    public static SKColor Mix(SKColor a, SKColor b, float k) => new(
        (byte)(a.Red + (b.Red - a.Red) * k), (byte)(a.Green + (b.Green - a.Green) * k), (byte)(a.Blue + (b.Blue - a.Blue) * k), 255);

    // ================= Win32 =================

    private const int WCA_ACCENT_POLICY = 19, OBJID_CLIENT = -4, ROLE_TOOLBAR = 0x16, ROLE_GROUPING = 0x14, ROLE_LIST = 0x21;
    private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_ASYNCWINDOWPOS = 0x4000;
    private const uint WM_DWMCOMPOSITIONCHANGED = 0x31E, WM_THEMECHANGED = 0x31A, WM_SETTINGCHANGE = 0x1A;
    private const int SW_HIDE = 0, SW_SHOWNA = 8;
    private const int DWMWA_CLOAKED = 14;

    [StructLayout(LayoutKind.Sequential)] private struct AccentPolicy { public int State, Flags; public uint Color; public int Animation; }
    [StructLayout(LayoutKind.Sequential)] private struct CompositionData { public int Attribute; public IntPtr Data; public int Size; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

    private static void SetAccent(IntPtr hwnd, int state, SKColor c)
    {
        var accent = new AccentPolicy { State = state, Flags = state == 0 ? 0 : 2, Color = (uint)(c.Alpha << 24 | c.Blue << 16 | c.Green << 8 | c.Red) };
        int size = Marshal.SizeOf<AccentPolicy>();
        IntPtr p = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, p, false);
            var data = new CompositionData { Attribute = WCA_ACCENT_POLICY, Data = p, Size = size };
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    [DllImport("user32.dll")] private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref CompositionData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? name);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    private const uint GW_CHILD = 5, GW_HWNDNEXT = 2;
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr h);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromWindow(IntPtr h, int id, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object obj);
    [DllImport("oleacc.dll")] private static extern int AccessibleChildren([MarshalAs(UnmanagedType.Interface)] Accessibility.IAccessible container, int start, int count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] object[] children, out int obtained);
}

/// <summary>The taskbar's shape, drawn by cacad: a click-through layered window the size of the taskbar, kept
/// directly beneath it, painting the pills (the taskbar above it is clear, so its icons sit on them). Redrawn only
/// when something moved or changed, at up to 30 frames a second while it animates.</summary>
internal sealed class TaskbarBackdrop : Form
{
    private IntPtr _memDC, _dib, _bits, _old;
    private SKSurface? _surface;
    private int _bw, _bh;
    private double _drawnAt = -9, _zAt = -9;
    private string _key = "";
    private bool _shown;

    public TaskbarBackdrop()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "cacad taskbar";
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // layered, click-through, no taskbar button, never takes focus, on top (just under the taskbar)
            cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8;
            return cp;
        }
    }

    public void Show(IntPtr taskbar, TaskbarStyler.RECT r, bool visible, List<SKRect> pills, float radius, SKColor color,
        string style, string source, float beat, double now, SKColor[]? palette, bool glassBar = false)
    {
        if (!visible || pills.Count == 0)
        {
            if (_shown) { Hide(); _shown = false; }
            return;
        }
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        bool animates = source == "aurora" || beat > 0.01f;
        string key = $"{r.Left},{r.Top},{w},{h}|{string.Join(";", pills.Select(p => $"{p.Left:0},{p.Right:0},{p.Top:0},{p.Bottom:0}"))}|{color}|{style}|{source}|{(palette != null ? palette[0].ToString() : "")}|{glassBar}";
        bool due = key != _key || animates && now - _drawnAt > 1 / 24.0;
        if (!_shown) { base.Show(); _shown = true; due = true; }
        // Just beneath the taskbar in the stack (both are always-on-top), re-asserted now and then.
        if (now - _zAt > 0.5 || due && key != _key)
        {
            TaskbarStyler.SetWindowPos(Handle, taskbar, r.Left, r.Top, w, h, 0x10 | 0x40);   // NOACTIVATE | SHOWWINDOW
            _zAt = now;
        }
        if (!due) return;
        _key = key;
        _drawnAt = now;
        Ensure(w, h);
        var c = _surface!.Canvas;
        c.Clear(SKColors.Transparent);
        Paint(c, pills, radius, color, style, source, beat, now, palette, w, glassBar ? h : 0);
        c.Flush();
        Present(r.Left, r.Top, w, h);
    }

    private static void Paint(SKCanvas c, List<SKRect> pills, float radius, SKColor color, string style, string source, float beat, double now, SKColor[]? palette, int width, int barH = 0)
    {
        // How solid the pills are: never fully see-through, so the shape always reads.
        byte a = (byte)Math.Clamp(style == "clear" ? 40 + color.Alpha * 0.3f : 70 + color.Alpha * 0.73f, 0, 255);
        SKShader Fill(SKRect p)
        {
            if (source == "aurora")
            {
                // The aurora's colours flowing slowly along the whole taskbar.
                float shift = (float)(now * 40 % width);
                var cols = TaskbarStyler.Aurora.Concat(new[] { TaskbarStyler.Aurora[0] }).Select(x => x.WithAlpha(a)).ToArray();
                return SKShader.CreateLinearGradient(new SKPoint(-shift, 0), new SKPoint(width * 1.2f - shift, 0), cols, null, SKShaderTileMode.Repeat);
            }
            if (source == "album" && palette is { Length: >= 3 })
                return SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, 0),
                    new[] { palette[0].WithAlpha(a), palette[1].WithAlpha(a), palette[2].WithAlpha(a) }, null, SKShaderTileMode.Clamp);
            // A soft light from above.
            return SKShader.CreateLinearGradient(new SKPoint(0, p.Top), new SKPoint(0, p.Bottom),
                new[] { TaskbarStyler.Mix(color, SKColors.White, 0.14f).WithAlpha(a), color.WithAlpha(a) }, null, SKShaderTileMode.Clamp);
        }

        if (barH > 0)
        {
            // Bubbles: the whole bar is tinted glass, and the bubbles are brighter glass on it.
            var full = SKRect.Create(0, 0, width, barH);
            using (var sh = Fill(full))
            using (var fill = new SKPaint { Shader = sh })
                c.DrawRect(full, fill);
            using (var edge = new SKPaint { Color = SKColors.White.WithAlpha(30), StrokeWidth = 1 })
                c.DrawLine(0, 0.5f, width, 0.5f, edge);
        }

        foreach (var p in pills)
        {
            var rr = new SKRoundRect(p, Math.Min(radius, p.Height / 2), Math.Min(radius, p.Height / 2));
            if (beat > 0.02f)
            {
                // A glow round the pill with the beat.
                using var glow = new SKPaint { IsAntialias = true, Color = TaskbarStyler.Mix(color, SKColors.White, 0.3f).WithAlpha((byte)(beat * 150)),
                    MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Outer, 3 + beat * 5) };
                c.DrawRoundRect(rr, glow);
            }
            if (barH > 0)
            {
                // A lighter pane of glass: white light from above, over the tint.
                using var sh = SKShader.CreateLinearGradient(new SKPoint(0, p.Top), new SKPoint(0, p.Bottom),
                    new[] { SKColors.White.WithAlpha(46), SKColors.White.WithAlpha(20) }, null, SKShaderTileMode.Clamp);
                using var fill = new SKPaint { IsAntialias = true, Shader = sh };
                c.DrawRoundRect(rr, fill);
            }
            else
                using (var sh = Fill(p))
                using (var fill = new SKPaint { IsAntialias = true, Shader = sh })
                    c.DrawRoundRect(rr, fill);
            if (barH > 0 || style is "blur" or "acrylic" or "clear")
            {
                // Glass: a bright edge along the top and a faint rim.
                using var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = SKColors.White.WithAlpha(34) };
                c.DrawRoundRect(rr, rim);
                using var top = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f,
                    Shader = SKShader.CreateLinearGradient(new SKPoint(0, p.Top), new SKPoint(0, p.Top + p.Height * 0.5f), new[] { SKColors.White.WithAlpha(70), SKColors.White.WithAlpha(0) }, null, SKShaderTileMode.Clamp) };
                c.DrawRoundRect(rr, top);
            }
        }
    }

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

    private void Present(int x, int y, int w, int h)
    {
        var dst = new Native.POINT { X = x, Y = y };
        var size = new Native.SIZE { Cx = w, Cy = h };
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
        Free();
        base.Dispose(disposing);
    }
}
