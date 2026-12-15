using System.Globalization;
using System.Text;
using SkiaSharp;

namespace Cacad;

/// <summary>The Matrix taskbars: matte pods, dot-matrix type and one red accent. Board (one bar with a dot clock and
/// a scrolling LED display), Halftone (icons drawn in dots that part to show the real one), Dotfield (a field of dots
/// that swells under the cursor), Paper (the light one) and Modules (a row of separate blocks). They use the row's
/// layout, targets and menus; only what is drawn, and the extra blocks at either end, are their own.</summary>
internal sealed partial class DockWindow
{
    private bool Dots => Type is "board" or "halftone" or "dotfield" or "paper" or "modules";

    private static readonly SKColor Red = new(229, 52, 58);
    private SKColor Pod => Type == "paper" ? new SKColor(242, 240, 234) : new SKColor(11, 11, 12);
    private SKColor Ink => Type == "paper" ? new SKColor(22, 22, 22) : new SKColor(244, 244, 242);
    private SKColor Faint => Type == "paper" ? new SKColor(216, 212, 202) : new SKColor(36, 36, 39);

    private SKRect _startPod, _sysPod, _appsPod;
    private readonly Spring _actX = new(double.NaN, (260, 2 * Math.Sqrt(260) * 0.8), 0.2), _actA = new(0, (260, 2 * Math.Sqrt(260) * 0.9), 0.002);
    private readonly Spring _field = new(0, (120, 2 * Math.Sqrt(120) * 0.95), 0.002);

    private static MediaService? Media => IslandWindow.Instance?.Media;
    private static bool Playing => Media is { HasSession: true, IsPlaying: true };

    private static string ClockText
    {
        get
        {
            bool h24 = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H');
            return DateTime.Now.ToString(h24 ? "HH:mm" : "h:mm", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Seconds between frames for the types with something that moves by itself (never: for the rest). In
    /// Balanced the field of dots holds still, and swells only as the cursor moves over it.</summary>
    private double Ambient => Type switch
    {
        "orb" => CX2.Balanced ? Never : CX2.Away ? 0.1 : 1 / 30.0,
        "board" => !DisplayMoves ? Never : _displayGlides ? CX2.Balanced ? 1 / 10.0 : 1 / 30.0 : 1 / DisplaySpeed,
        "dotfield" => CX2.Balanced ? Never : _field.Value > 0.02 ? 1 / 60.0 : CX2.Away ? 1 / 5.0 : 1 / 20.0,
        "modules" => !Playing ? Never : CX2.Balanced ? 1 / 12.0 : 1 / 30.0,
        _ => Never,
    };
    private const double Never = 1e9;
    /// <summary>Columns a second the LED display moves by.</summary>
    private static double DisplaySpeed => CX2.Balanced ? 6 : 13;
    private bool _displayGlides;

    // ---------- layout ----------

    private static float ClockPitch(float h) => h * 0.078f;
    private static float ClockW(float h, float s) => Columns(ClockText).Length * ClockPitch(h) + 26 * s;

    /// <summary>The blocks before Start and after the tray: (what, width).</summary>
    private (List<(string Kind, float W)> Pre, List<(string Kind, float W)> Post) DotBlocks(float h, float s)
    {
        var pre = new List<(string, float)>();
        var post = new List<(string, float)>();
        switch (Type)
        {
            case "board": pre.Add(("clock", ClockW(h, s))); post.Add(("display", MathF.Round(h * 3.3f))); break;
            case "halftone" or "dotfield": post.Add(("clock", ClockW(h, s))); break;
            case "paper":
                pre.Add(("clock", ClockW(h, s)));
                if (_d.HasBattery) post.Add(("battery", h));
                post.Add(("play", h));
                break;
            case "modules":
                pre.Add(("clock", h));
                pre.Add(("date", MathF.Round(h * 1.15f)));
                post.Add(("meter", MathF.Round(h * 2.2f)));
                break;
        }
        return (pre, post);
    }

    private float DotGap => MathF.Round((Type is "board" or "halftone" ? 0 : 6) * Scale);

    private bool DotFrame(double dt, float slot, bool over)
    {
        var a = _d.Apps.Find(x => !x.Gone && x.Windows.Contains(_d.Foreground));
        if (a != null)
        {
            double x = (double.IsNaN(a.Slide.Value) ? a.X : a.Slide.Value) + slot / 2;
            if (double.IsNaN(_actX.Value) || _actA.Value < 0.05) _actX.Snap(x);
            else _actX.To(x);
        }
        _actA.To(a != null ? 1 : 0);
        _field.To(over ? 1 : 0);
        bool m = _actA.Step(dt);
        if (!double.IsNaN(_actX.Value)) m |= _actX.Step(dt);
        m |= _field.Step(dt);
        return m;
    }

    private static string DotTip(string kind)
    {
        if (kind is "clock" or "date") return DateTime.Now.ToString("D");
        return Media is { HasSession: true } m && m.Title.Length > 0 ? Clip((m.IsPlaying ? "Pause · " : "Play · ") + m.Title) : "Nothing playing";
    }

    private static void DotClick(string kind)
    {
        if (kind is "clock" or "date")
        {
            // The calendar.
            if (Environment.OSVersion.Version.Build >= 22000) CacadDock.Keys(0x5B, 0x4E);
            else CacadDock.Keys(0x5B, 0x12, 0x44);
        }
        else if (Media is { HasSession: true } m) m.TogglePlay();
    }

    // ---------- painting ----------

    private static void Dot(SKCanvas c, SKPaint p, float x, float y, float r, SKColor col)
    {
        if (r < 0.2f) return;
        p.Color = col;
        c.DrawCircle(x, y, r, p);
    }

    private void DotPod(SKCanvas c, SKRect r, float rad, float s, SKColor? color = null)
    {
        using (var shadow = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(70), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3 * s) })
            c.DrawRoundRect(SKRect.Create(r.Left, r.Top + 1.5f * s, r.Width, r.Height), rad, rad, shadow);
        using (var p = new SKPaint { IsAntialias = true, Color = color ?? Pod }) c.DrawRoundRect(r, rad, rad, p);
        using var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = SKColors.White.WithAlpha((byte)(Type == "paper" ? 120 : 22)) };
        c.DrawRoundRect(SKRect.Inflate(r, -0.5f, -0.5f), rad, rad, rim);
    }

    private void DotBar(SKCanvas c, SKRect leftB, SKRect rightB, float icon, float slot, float s)
    {
        string type = Type;
        float h = leftB.Height, mid = leftB.MidY;
        var all = new SKRect(leftB.Left, leftB.Top, rightB.Right, leftB.Bottom);
        using var p = new SKPaint { IsAntialias = true };

        // The ground.
        switch (type)
        {
            case "board": DotPod(c, all, 14 * s, s); break;
            case "halftone": DotPod(c, all, 18 * s, s); break;
            case "dotfield":
                Field(c, p, s);
                DotPod(c, _startPod, h / 2, s);
                DotPod(c, _sysPod, h / 2, s);
                break;
            case "paper":
                DotPod(c, _startPod, h / 2, s);
                DotPod(c, _sysPod, h / 2, s);
                if (_appsPod.Width > h / 2) DotPod(c, _appsPod, h / 2, s);
                break;
            case "modules":
                DotPod(c, _startPod, 14 * s, s);
                DotPod(c, _sysPod, 14 * s, s);
                break;
        }
        // The blocks' own pods go under the highlight.
        foreach (var t in _targets)
        {
            if (t.Kind == "clock" && (type is "dotfield" or "paper")) DotPod(c, t.R, h / 2, s);
            else if (type == "modules" && t.Kind is "clock" or "date" or "meter") DotPod(c, t.R, 14 * s, s);
            else if (type == "paper" && t.Kind == "battery") DotPod(c, t.R, h / 2, s);
            else if (t.Kind == "play") DotPod(c, t.R, h / 2, s, Red);
        }

        // The highlight, gliding from thing to thing.
        float ha = (float)_hlA.Value;
        bool onApp = _hover >= 0 && _hover < _targets.Count && _targets[_hover].Kind == "app";
        if (ha > 0.01f && !(onApp && (type is "halftone" or "dotfield" or "modules")))
        {
            var hr = new SKRect((float)_hlL.Value + 1 * s, leftB.Top + 4 * s, (float)_hlR.Value - 1 * s, leftB.Bottom - 4 * s);
            float rad = type is "paper" or "dotfield" ? Math.Min(hr.Width, hr.Height) / 2 : 11 * s;
            p.Color = Ink.WithAlpha((byte)(28 * Math.Clamp(ha, 0, 1)));
            c.DrawRoundRect(hr, rad, rad, p);
        }

        // Behind the app in front.
        float aa = (float)Math.Clamp(_actA.Value, 0, 1), ax = double.IsNaN(_actX.Value) ? 0 : (float)_actX.Value;
        if (_dragging) aa = 0;
        if (aa > 0.02f && type == "board")
        {
            float q = Math.Min(h - 8 * s, slot - 3 * s) * (0.8f + 0.2f * aa);
            p.Color = Ink.WithAlpha((byte)(255 * aa));
            c.DrawRoundRect(SKRect.Create(ax - q / 2, mid - q / 2, q, q), 11 * s, 11 * s, p);
        }
        else if (aa > 0.02f && type == "paper")
            Dot(c, p, ax, mid, Math.Min(h / 2 - 4 * s, slot / 2 - 1 * s) * (0.8f + 0.2f * aa), Ink.WithAlpha((byte)(255 * aa)));

        // Everything that isn't an app.
        foreach (var t in _targets)
        {
            float cx = t.R.MidX;
            switch (t.Kind)
            {
                case "start": StartDots(c, p, cx, mid, icon * 0.6f); break;
                case "search": Icons.Draw(c, "search", cx, mid, icon * 0.66f, Ink, 2f); break;
                case "overflow": Icons.Draw(c, "chevron-up", cx, mid, icon * 0.6f, Ink, 2f); break;
                case "net": Icons.Draw(c, _d.Net == "wifi" ? "wifi" : _d.Net == "ethernet" ? "monitor" : "wifi-off", cx, mid, icon * 0.62f, Ink, 2f); break;
                case "battery" when type == "paper": BatteryRing(c, p, t.R, s); break;
                case "battery": Battery(c, cx, mid, icon * 0.66f, Ink, s); break;
                case "volume": Icons.Draw(c, _d.Muted || _d.Volume < 0.01f ? "volume-x" : _d.Volume < 0.5f ? "volume-1" : "volume-2", cx, mid, icon * 0.62f, Ink, 2f); break;
                case "notify": Icons.Draw(c, "message-square", cx, mid, icon * 0.6f, Ink, 2f); break;
                case "clock" when type == "modules": Analog(c, p, t.R, s); break;
                case "clock": Centered(c, p, ClockText, cx, mid, ClockPitch(h), Ink, Faint); break;
                case "date":
                {
                    var now = DateTime.Now;
                    Centered(c, p, now.ToString("ddd", CultureInfo.InvariantCulture), cx, t.R.Top + h * 0.25f, h * 0.034f, new SKColor(160, 160, 164), SKColor.Empty);
                    Centered(c, p, now.Day.ToString("00"), cx, t.R.Top + h * 0.67f, h * 0.054f, Ink, SKColor.Empty);
                    Dot(c, p, t.R.Right - 7 * s, t.R.Top + 7 * s, 2 * s, Red);
                    break;
                }
                case "display": Display(c, p, t.R, s); break;
                case "play": Icons.Draw(c, Playing ? "pause" : "play", cx + (Playing ? 0 : 1 * s), mid, icon * 0.56f, SKColors.White, 2f); break;
                case "meter": Meter(c, p, t.R, s); break;
            }
        }

        // Apps.
        foreach (var a in _shown.Where(x => x != _dragApp || !_dragging).Append(_dragging ? _dragApp : null))
        {
            if (a == null || a.Appear.Value < 0.02) continue;
            float appear = (float)Math.Clamp(a.Appear.Value, 0, 1.2);
            float cx = (float)(double.IsNaN(a.Slide.Value) ? a.X : a.Slide.Value) + slot * appear / 2;
            float lift = (float)Math.Clamp(a.Lift.Value, 0, 1.3), press = (float)a.Press.Value, run = (float)a.Run.Value;
            float active = Math.Clamp(run - 1, 0, 1), on = Math.Clamp(run, 0, 1) * Math.Min(1, appear);
            float wob = Jelly ? (float)a.Wob.Value : 0;
            float y = mid - lift * 2.5f * s + press * 1.5f * s, size = icon * 0.9f * appear * (1 + 0.1f * lift - 0.1f * press);
            byte al = (byte)(255 * Math.Min(1, appear));

            if (type == "modules")
            {
                // Its own tile; the one in front is white.
                var tile = SKRect.Create(cx - (slot - 4 * s) * appear / 2, leftB.Top, (slot - 4 * s) * appear, h);
                DotPod(c, tile, 12 * s, s, Lerp(Lerp(Pod, new SKColor(44, 44, 48), Math.Clamp(lift, 0, 1)), Ink, active).WithAlpha(al));
                y = mid - 3 * s - lift * 1.5f * s;
                size *= 0.92f;
                int wins = Math.Min(3, a.Windows.Count);
                for (int i = 0; i < 3; i++)
                    Dot(c, p, cx + (i - 1) * 5.5f * s, leftB.Bottom - 6 * s, 1.5f * s * Math.Min(1, appear),
                        i < wins ? active > 0.5f ? Red : new SKColor(170, 170, 174) : Lerp(Faint, new SKColor(214, 214, 212), active));
            }
            else if (type == "dotfield")
            {
                float r = Math.Min(h / 2, slot / 2 - 1 * s) * appear * (1 + 0.05f * lift);
                Dot(c, p, cx, y, r, Pod.WithAlpha(al));
                using var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f * s, Color = Lerp(new SKColor(62, 62, 66), Red, active).WithAlpha(al) };
                c.DrawCircle(cx, y, Math.Max(0.1f, r - 0.7f * s), rim);
                size *= 0.86f;
                if (on > 0.02f && active < 0.95f) Dot(c, p, cx, y + r - 0.7f * s, 2.2f * s * on * (1 - active), Red);
            }

            c.Save();
            if (wob != 0) c.Scale(1 + 0.16f * wob, 1 - 0.16f * wob, cx, y + size / 2);
            float color = Math.Clamp(Math.Max(lift, active), 0, 1);
            if (type == "halftone") Halftone(c, p, a, cx, y - 1.5f * s, icon * 1.04f * appear, color, al);
            else MonoIcon(c, a, cx, y, size, color, al);
            c.Restore();

            if (on > 0.02f && active < 0.95f)
            {
                if (type is "board" or "paper") Dot(c, p, cx, leftB.Bottom - 4 * s, 1.8f * s * on * (1 - active), Red);
                else if (type == "halftone") Dot(c, p, cx, leftB.Bottom - 4.5f * s, 1.5f * s * on * (1 - active), new SKColor(160, 160, 164));
            }
        }
        if (aa > 0.02f && type == "halftone")
            for (int i = -1; i <= 1; i++) Dot(c, p, ax + i * 5 * s * aa, leftB.Bottom - 4.5f * s, 1.7f * s * aa, Red);
    }

    /// <summary>Start, as four dots.</summary>
    private void StartDots(SKCanvas c, SKPaint p, float cx, float cy, float size)
    {
        float q = size * 0.27f, r = size * 0.2f;
        for (int i = 0; i < 4; i++)
            Dot(c, p, cx + (i % 2 == 0 ? -q : q), cy + (i < 2 ? -q : q), r, i == 1 ? Red : Ink);
    }

    /// <summary>An icon in greys, coming into colour by <paramref name="k"/>.</summary>
    private static void MonoIcon(SKCanvas c, CacadDock.App a, float cx, float cy, float size, float k, byte alpha)
    {
        var r = SKRect.Create(cx - size / 2, cy - size / 2, size, size);
        using var p = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(alpha) };
        if (a.Icon == null)
        {
            p.Color = new SKColor(120, 120, 124, alpha);
            c.DrawRoundRect(r, size * 0.22f, size * 0.22f, p);
            return;
        }
        using var grey = k < 0.99f ? G.Saturation(k) : null;
        p.ColorFilter = grey;
        c.DrawImage(a.Icon, r, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
    }

    // ---------- Halftone ----------

    private const int Grid = 15;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SKImage, float[]> Halves = new();   // (gone with its icon)

    /// <summary>An icon as a grid of brightnesses (0 where there's nothing), stretched to use the whole range.</summary>
    private static float[] Half(SKImage img)
    {
        if (Halves.TryGetValue(img, out var hit)) return hit;
        using var bmp = new SKBitmap(new SKImageInfo(Grid, Grid, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Transparent);
            using var ip = new SKPaint();
            c.DrawImage(img, SKRect.Create(0, 0, Grid, Grid), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), ip);
        }
        var v = new float[Grid * Grid];
        float lo = 1, hi = 0;
        for (int i = 0; i < v.Length; i++)
        {
            var px = bmp.GetPixel(i % Grid, i / Grid);
            if (px.Alpha < 90) { v[i] = -1; continue; }
            v[i] = (0.299f * px.Red + 0.587f * px.Green + 0.114f * px.Blue) / 255f;
            lo = Math.Min(lo, v[i]); hi = Math.Max(hi, v[i]);
        }
        for (int i = 0; i < v.Length; i++)
            v[i] = v[i] < 0 ? 0 : hi - lo < 0.08f ? 0.8f : 0.15f + 0.85f * (v[i] - lo) / (hi - lo);
        Halves.AddOrUpdate(img, v);
        return v;
    }

    private static void Halftone(SKCanvas c, SKPaint p, CacadDock.App a, float cx, float cy, float size, float k, byte alpha)
    {
        if (a.Icon == null || k > 0.02f)
        {
            if (a.Icon == null) k = 1;
            MonoIcon(c, a, cx, cy, size * 0.92f * (0.8f + 0.2f * k), 1, (byte)(alpha * k));
        }
        if (k > 0.98f || a.Icon == null) return;
        var v = Half(a.Icon);
        float pitch = size / Grid, spread = 1 + 0.55f * k;
        for (int i = 0; i < v.Length; i++)
        {
            if (v[i] <= 0) continue;
            float dx = (i % Grid - Grid / 2) * pitch * spread, dy = (i / Grid - Grid / 2) * pitch * spread;
            byte g = (byte)(112 + 143 * v[i]);
            Dot(c, p, cx + dx, cy + dy, pitch * (0.22f + 0.28f * v[i]) * (1 - 0.5f * k), new SKColor(g, g, g, (byte)(alpha * (1 - k))));
        }
    }

    // ---------- Dotfield ----------

    private void Field(SKCanvas c, SKPaint p, float s)
    {
        float top = _roomH - 8 * s, bottom = _roomH + _barH;
        using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, _roomH + 14 * s),
                   new[] { new SKColor(12, 12, 14, 0), new SKColor(12, 12, 14, 236) }, null, SKShaderTileMode.Clamp))
        using (var bg = new SKPaint { Shader = shader })
            c.DrawRect(new SKRect(0, top, Width, bottom), bg);
        var cur = PointToClient(Cursor.Position);
        float mx = cur.X, my = cur.Y, near = (float)_field.Value, t = (float)(CX2.SurfaceTime(_last) % 3600), q = 9 * s;
        float ax = double.IsNaN(_actX.Value) ? -999 : (float)_actX.Value, aa = (float)_actA.Value, ay = _roomH + _barH / 2f;
        float r1 = 52 * s, r2 = 34 * s;
        for (float y = bottom - q * 0.5f; y > top; y -= q)
        {
            float e = Math.Clamp((y - top) / (bottom - top), 0, 1);
            for (float x = q / 2; x < Width; x += q)
            {
                float m = 0, n = 0;
                if (near > 0.01f && Math.Abs(x - mx) < r1 * 2.2f) m = near * MathF.Exp(-((x - mx) * (x - mx) + (y - my) * (y - my)) / (r1 * r1));
                if (aa > 0.01f && Math.Abs(x - ax) < r2 * 2.2f) n = aa * MathF.Exp(-((x - ax) * (x - ax) + (y - ay) * (y - ay)) / (r2 * r2));
                float w = 0.5f + 0.5f * MathF.Sin(x / (60 * s) + y / (30 * s) + t * 1.5f);
                float rad = (0.9f + w * 0.9f) * e + m * 2.4f + n * 2.2f;
                float al = (0.22f + 0.32f * w) * e + m * 0.6f;
                Dot(c, p, x, y, Math.Min(rad, 4.2f) * s, n > 0.3f ? Red.WithAlpha((byte)(255 * Math.Clamp(n + 0.2f, 0, 1))) : SKColors.White.WithAlpha((byte)(255 * Math.Clamp(al, 0, 1))));
            }
        }
    }

    // ---------- the extra blocks ----------

    private void BatteryRing(SKCanvas c, SKPaint p, SKRect r, float s)
    {
        const int n = 24;
        float rad = r.Height / 2 - 6 * s, lvl = _d.BatteryLevel;
        var lit = _d.Charging ? new SKColor(40, 150, 80) : lvl < 0.2f ? Red : Ink;
        for (int i = 0; i < n; i++)
        {
            float th = i / (float)n * MathF.Tau;
            Dot(c, p, r.MidX + rad * MathF.Sin(th), r.MidY - rad * MathF.Cos(th), 1.45f * s, i < lvl * n ? lit : Faint);
        }
        Centered(c, p, ((int)Math.Round(lvl * 100)).ToString(), r.MidX, r.MidY, r.Height * 0.034f, Ink, SKColor.Empty);
    }

    private void Analog(SKCanvas c, SKPaint p, SKRect r, float s)
    {
        var now = DateTime.Now;
        float rad = r.Height / 2 - 7 * s;
        for (int i = 0; i < 12; i++)
        {
            float th = i / 12f * MathF.Tau;
            Dot(c, p, r.MidX + rad * MathF.Sin(th), r.MidY - rad * MathF.Cos(th), 1.5f * s, i == now.Second / 5 ? Red : new SKColor(96, 96, 100));
        }
        using var hp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeWidth = 2.1f * s, Color = Ink };
        void Hand(float turn, float len) => c.DrawLine(r.MidX, r.MidY, r.MidX + len * MathF.Sin(turn * MathF.Tau), r.MidY - len * MathF.Cos(turn * MathF.Tau), hp);
        Hand((now.Hour % 12 + now.Minute / 60f) / 12f, rad * 0.5f);
        Hand(now.Minute / 60f, rad * 0.78f);
    }

    private readonly float[] _meter = new float[13];

    /// <summary>What's playing, as columns of dots.</summary>
    private void Meter(SKCanvas c, SKPaint p, SKRect r, float s)
    {
        const int rows = 5;
        int cols = _meter.Length;
        float px = (r.Width - 22 * s) / (cols - 1), py = (r.Height - 18 * s) / (rows - 1), dot = Math.Min(px, py) * 0.34f;
        bool play = Playing;
        var loop = IslandWindow.Instance?.Loopback;
        float t = (float)(_last % 3600);
        for (int i = 0; i < cols; i++)
        {
            float want = 0;
            if (play)
            {
                float b = i / (float)(cols - 1) * 3;
                int b0 = (int)b, b1 = Math.Min(3, b0 + 1);
                float wig = 0.72f + 0.28f * MathF.Sin(t * (5 + i % 4) + i * 1.9f);
                want = loop is { Fresh: true } ? (loop.Level(b0) + (loop.Level(b1) - loop.Level(b0)) * (b - b0)) * wig
                     : Math.Abs(MathF.Sin(i * 0.7f + t * 2.4f) * MathF.Sin(i * 0.3f - t * 1.3f));
            }
            _meter[i] += (want - _meter[i]) * (want > _meter[i] ? 0.6f : 0.22f);
            int lit = play ? 1 + (int)(Math.Clamp(_meter[i], 0, 1) * (rows - 0.6f)) : 1;
            for (int j = 0; j < rows; j++)
                Dot(c, p, r.Left + 11 * s + i * px, r.Bottom - 9 * s - j * py, dot, j >= lit ? Faint : !play ? new SKColor(110, 110, 114) : j == rows - 1 ? Red : Ink);
        }
    }

    // The LED display: the song while one plays, else the app in front, else the date.
    private string DisplayText
    {
        get
        {
            if (Playing && Media is { } m && m.Title.Length > 0) return m.Artist.Length > 0 ? m.Title + " - " + m.Artist : m.Title;
            var a = _d.Apps.Find(x => !x.Gone && x.Windows.Contains(_d.Foreground));
            return a?.Name ?? DateTime.Now.ToString("ddd d MMM", CultureInfo.InvariantCulture);
        }
    }

    private bool DisplayMoves;

    private void Display(SKCanvas c, SKPaint p, SKRect r, float s)
    {
        var box = new SKRect(r.Left + 6 * s, r.Top + 7 * s, r.Right - 8 * s, r.Bottom - 7 * s);
        p.Color = new SKColor(20, 20, 22);
        c.DrawRoundRect(box, 8 * s, 8 * s, p);
        string text = DisplayText;
        int letters = text.Count(char.IsLetter);
        // Writing the dots can't spell (Hindi, Japanese…): in a real font instead, scrolling all the same.
        if (text.Count(ch => char.IsLetter(ch) && Glyph(ch) == null) > letters / 3)
        {
            using var font = WorldText.Font(text, box.Height * 0.48f, Fonts.Medium);
            float tw = WorldText.Measure(font, text), lap = tw + 30 * s, y = box.MidY + font.Size * 0.34f;
            DisplayMoves = _displayGlides = tw > box.Width - 12 * s;
            c.Save();
            c.ClipRect(box, SKClipOperation.Intersect, true);
            float x = DisplayMoves ? box.Left + 6 * s - (float)(_last * 26 * s % lap) : box.MidX - tw / 2;
            WorldText.Draw(c, text, x, y, font, Red);
            if (DisplayMoves) WorldText.Draw(c, text, x + lap, y, font, Red);
            c.Restore();
            return;
        }
        const int rows = 9;
        float pitch = box.Height / (rows + 1.2f);
        int cols = Math.Max(8, (int)((box.Width - pitch) / pitch));
        float x0 = box.MidX - (cols - 1) * pitch / 2, y0 = box.MidY - (rows - 1) * pitch / 2;
        var bits = Columns(text);
        DisplayMoves = bits.Length > cols;
        _displayGlides = false;
        int lapC = bits.Length + 9, shift = DisplayMoves ? (int)(_last * DisplaySpeed % lapC) : 0, lead = DisplayMoves ? 0 : (cols - bits.Length) / 2;
        for (int x = 0; x < cols; x++)
        {
            int at = DisplayMoves ? (x + shift) % lapC : x - lead;
            int col = at >= 0 && at < bits.Length ? bits[at] << 1 : 0;
            for (int y = 0; y < rows; y++)
                Dot(c, p, x0 + x * pitch, y0 + y * pitch, pitch * 0.38f, (col >> y & 1) != 0 ? Red : new SKColor(38, 34, 35));
        }
    }

    // ---------- dot-matrix type ----------

    private static void Centered(SKCanvas c, SKPaint p, string text, float cx, float cy, float pitch, SKColor on, SKColor off)
    {
        var bits = Columns(text);
        float x0 = cx - (bits.Length - 1) * pitch / 2, y0 = cy - 3 * pitch;
        for (int x = 0; x < bits.Length; x++)
            for (int y = 0; y < 7; y++)
            {
                bool lit = (bits[x] >> y & 1) != 0;
                if (lit || off.Alpha > 0) Dot(c, p, x0 + x * pitch, y0 + y * pitch, pitch * (lit ? 0.44f : 0.36f), lit ? on : off);
            }
    }

    private static readonly Dictionary<string, int[]> TextCache = new();

    /// <summary>Text as columns of seven dots (bit 0 at the top), a blank column between letters.</summary>
    internal static int[] Columns(string text)
    {
        if (TextCache.TryGetValue(text, out var hit)) return hit;
        if (TextCache.Count > 60) TextCache.Clear();
        var list = new List<int>();
        foreach (char ch in text)
        {
            var g = Glyph(ch);
            if (g == null) continue;
            if (list.Count > 0) list.Add(0);
            list.AddRange(g);
        }
        return TextCache[text] = list.ToArray();
    }

    /// <summary>A character's columns (digits all five wide, so the clock doesn't jump), or null if there's none.</summary>
    internal static List<int>? Glyph(char ch)
    {
        ch = ch switch { '–' or '—' => '-', '’' or '‘' => '\'', '“' or '”' => '"', '·' or '•' => '.', _ => char.ToUpperInvariant(ch) };
        if (ch == ' ') return new List<int> { 0, 0 };
        if (char.IsSurrogate(ch)) return null;
        int i = ch - '!';
        if (i < 0 || (i + 1) * 10 > Font57.Length)
        {
            // An accented letter: its plain one.
            string d = ch.ToString().Normalize(NormalizationForm.FormD);
            return d.Length > 1 && d[0] < 128 ? Glyph(d[0]) : null;
        }
        var five = Enumerable.Range(0, 5).Select(k => Convert.ToInt32(Font57.Substring(i * 10 + k * 2, 2), 16)).ToList();
        if (char.IsDigit(ch)) return five;
        while (five.Count > 1 && five[0] == 0) five.RemoveAt(0);
        while (five.Count > 1 && five[^1] == 0) five.RemoveAt(five.Count - 1);
        return five;
    }

    // '!' to 'Z', five columns each, as hex.
    private const string Font57 =
        "00005F0000" + "0007000700" + "147F147F14" + "242A7F2A12" + "2313086462" + "3649562050" + "0005030000" +
        "001C224100" + "0041221C00" + "2A1C7F1C2A" + "08083E0808" + "0050300000" + "0808080808" + "0060600000" + "2010080402" +
        "3E5149453E" + "00427F4000" + "4261514946" + "2141454B31" + "1814127F10" + "2745454539" + "3C4A494930" + "0171090503" + "3649494936" + "064949291E" +
        "0036360000" + "0056360000" + "0814224100" + "1414141414" + "0041221408" + "0201510906" + "324979413E" +
        "7E1111117E" + "7F49494936" + "3E41414122" + "7F4141221C" + "7F49494941" + "7F09090901" + "3E4149497A" + "7F0808087F" + "00417F4100" +
        "2040413F01" + "7F08142241" + "7F40404040" + "7F020C027F" + "7F0408107F" + "3E4141413E" + "7F09090906" + "3E4151215E" + "7F09192946" +
        "4649494931" + "01017F0101" + "3F4040403F" + "1F2040201F" + "3F4038403F" + "6314081463" + "0708700807" + "6151494543";
}
