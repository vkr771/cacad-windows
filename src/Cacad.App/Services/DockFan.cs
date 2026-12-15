using SkiaSharp;

namespace Cacad;

/// <summary>Arc, as a card fan: your apps are cards held like a hand, pivoting on a point far below the middle of
/// the screen. The card under the cursor slides up out of the hand and its neighbours lean away to make room. Start
/// and search sit in a glass pill in the left corner, the tray in one in the right.</summary>
internal sealed partial class DockWindow
{
    private float FanR => 760 * Scale;
    private float CardW => _d.Settings.DockIconSize * Scale * 1.36f;
    private float CardH => _d.Settings.DockIconSize * Scale * 1.8f;
    private SKPoint _fanC;
    private float _fanStep;
    private readonly List<(int Target, float Angle)> _cards = new();
    private readonly Spring _fanHot = new(double.NaN, (300, 2 * Math.Sqrt(300) * 0.85), 0.002);
    private readonly Spring _fanOpen = new(0, (260, 2 * Math.Sqrt(260) * 0.7), 0.002);
    private int _fanHover = -1;
    private readonly Dictionary<CacadDock.App, Spring> _fanAng = new();

    /// <summary>Screen x of an app's icon middle (row types and the fan; null for Side and Orb).</summary>
    public float? AppScreenX(CacadDock.App a)
    {
        if (Type is "side" or "orb") return null;
        if (Type == "arc") return Left + a.X;
        float flat = (float)(double.IsNaN(a.Slide.Value) ? a.X : a.Slide.Value) + _slot * (float)a.Appear.Value / 2;
        return Left + Map(flat);
    }

    private int FanHeight(float s) => (int)(CardH + 22 * s + 46 * s + FanR * (1 - MathF.Cos(0.5f)) * 0.6f);

    /// <summary>Lays out the hand. Returns whether the cursor is over any of it.</summary>
    private bool FanFrame(double dt, List<string> sysKinds, float mx, float my, float sys, ref bool moving, Action<string, CacadDock.App?, float, float, float, float, float> add)
    {
        float s = Scale, R = FanR, cw = CardW, ch = CardH;
        var apps = _d.Apps.Where(a => !a.Gone || a.Appear.Value > 0.02).ToList();

        // The corners: [Start search] and [tray].
        float pad = 8 * s, pillH = MathF.Round(_d.Settings.DockIconSize * s + 14 * s), py = Height - 8 * s - pillH;
        _leftB = SKRect.Create(14 * s, py, 2 * sys + 2 * pad, pillH);
        _rightB = SKRect.Create(Width - 14 * s - (sysKinds.Count * sys + 2 * pad), py, sysKinds.Count * sys + 2 * pad, pillH);
        add("start", null, _leftB.Left + pad + sys / 2, _leftB.MidY, 1, 1, 0);
        add("search", null, _leftB.Left + pad + sys * 1.5f, _leftB.MidY, 1, 1, 0);
        for (int i = 0; i < sysKinds.Count; i++) add(sysKinds[i], null, _rightB.Left + pad + sys * (i + 0.5f), _rightB.MidY, 1, 1, 0);

        // The hand: a loose fan, closer together when there are many, so it never runs past ±0.5 rad.
        float n = apps.Sum(a => (float)a.Appear.Value);
        float step = Math.Min(cw * 0.86f / R, n > 1 ? 1.0f / (n - 1) : 1);
        _fanStep = step;
        // Raised so the outer cards stay mostly on screen: only a little of them tucks below the edge.
        float halfAll = Math.Max(0, (n - 1) / 2 * step);
        _fanC = new SKPoint(Width / 2f, Height - 6 * s - ch / 2 + R - R * (1 - MathF.Cos(halfAll)) * 0.6f);

        // Which card the cursor is over: by its angle round the pivot, within the hand's band.
        float dist = SKPoint.Distance(new SKPoint(mx, my), _fanC), ang = MathF.Atan2(mx - _fanC.X, _fanC.Y - my);
        float half = (n - 1) / 2 * step;
        bool inBand = dist > R - ch / 2 - 6 * s && dist < R + ch / 2 + 22 * s && MathF.Abs(ang) < half + step * 0.6f + 0.02f;
        _fanHover = -1;
        bool drag = _dragging && _dragApp != null && apps.Contains(_dragApp);
        if (inBand && !MenuOpen && !drag)
        {
            float pos = -half;
            float best = float.MaxValue;
            for (int i = 0; i < apps.Count; i++)
            {
                float w = (float)apps[i].Appear.Value, th = pos + (w - 1) * step / 2;
                pos += w * step;
                if (MathF.Abs(th - ang) < best) { best = MathF.Abs(th - ang); _fanHover = i; }
            }
        }
        if (_fanHover >= 0)
        {
            if (double.IsNaN(_fanHot.Value) || _fanOpen.Value < 0.05) _fanHot.Snap(_fanHover);
            _fanHot.To(_fanHover);
        }
        _fanOpen.To(_fanHover >= 0 ? 1 : 0);
        if (!double.IsNaN(_fanHot.Value)) moving |= _fanHot.Step(dt);   // (until the first hover it has no value, and would never settle)
        moving |= _fanOpen.Step(dt);
        float hot = double.IsNaN(_fanHot.Value) ? -99 : (float)_fanHot.Value, open = (float)_fanOpen.Value;

        // Where each card goes: its place in the hand, or, while one is dragged, the hand with a gap where the
        // dragged card would land. They glide there on springs.
        var others = drag ? apps.Where(x => x != _dragApp).ToList() : apps;
        int gapAt = -1;
        float dragTh = 0;
        _dropBefore = null;
        if (drag)
        {
            dragTh = Math.Clamp(ang, -half - step * 0.4f, half + step * 0.4f);
            gapAt = Math.Clamp((int)MathF.Round((dragTh + half) / step), 0, others.Count);
            _dropBefore = gapAt < others.Count ? others[gapAt] : null;
        }
        var order = new List<(CacadDock.App App, float Th, float W)>();
        float p = -half;
        for (int i = 0; i < others.Count; i++)
        {
            var a = others[i];
            if (i == gapAt) p += step;
            float w = (float)a.Appear.Value, th = p + (w - 1) * step / 2;
            p += w * step;
            if (!drag)
            {
                // The neighbours lean away from the card that's out.
                float d = i - hot;
                th += MathF.Sign(d) * (1 - MathF.Exp(-MathF.Abs(d) * 1.3f)) * step * 0.55f * open;
            }
            order.Add((a, th, w));
        }
        if (drag) order.Insert(Math.Min(gapAt, order.Count), (_dragApp!, dragTh, 1));

        _cards.Clear();
        foreach (var (a, target, w) in order)
        {
            if (!_fanAng.TryGetValue(a, out var sp)) _fanAng[a] = sp = new Spring(target, (380, 2 * Math.Sqrt(380) * 0.82), 0.0005);
            if (drag && a == _dragApp) sp.Snap(target); else sp.To(target);
            moving |= sp.Step(dt);
            float th = (float)sp.Value;
            a.X = _fanC.X + R * MathF.Sin(th);
            a.Lift.To(drag ? (a == _dragApp ? 1 : 0) : apps.IndexOf(a) == _fanHover ? 1 : 0);
            float r = R + (float)a.Lift.Value * 18 * s;
            float x = _fanC.X + r * MathF.Sin(th), y = _fanC.Y - r * MathF.Cos(th);
            _cards.Add((_targets.Count, th));
            add("app", a, x, y, ch / (_slot), w, th);
        }
        if (_fanAng.Count > apps.Count + 8) foreach (var k in _fanAng.Keys.Where(k => !apps.Contains(k)).ToList()) _fanAng.Remove(k);
        return inBand || _leftB.Contains(mx, my) || _rightB.Contains(mx, my);
    }

    /// <summary>The target under p in the fan (the cards overlap, so it goes by angle, not by box).</summary>
    private int FanHit(Point p)
    {
        for (int i = 0; i < _targets.Count; i++)
            if (_targets[i].Kind != "app" && _targets[i].R.Contains(p.X, p.Y)) return i;
        float dist = SKPoint.Distance(new SKPoint(p.X, p.Y), _fanC), ang = MathF.Atan2(p.X - _fanC.X, _fanC.Y - p.Y);
        if (dist < FanR - CardH / 2 - 6 * Scale || dist > FanR + CardH / 2 + 22 * Scale) return -1;
        int best = -1;
        float bd = _fanStep * 0.9f + 0.02f;
        foreach (var (t, th) in _cards)
            if (MathF.Abs(th - ang) < bd) { bd = MathF.Abs(th - ang); best = t; }
        return best;
    }

    private void PaintFan(SKCanvas c, float icon, float s, byte glassA)
    {
        Bubble(c, _leftB, glassA, s);
        Bubble(c, _rightB, glassA, s);
        // Cards left to right, the one that's out on top.
        int top = -1;
        for (int i = 0; i < _cards.Count; i++)
        {
            if (_targets[_cards[i].Target].App is { } a && a.Lift.Value > 0.5) { top = i; continue; }
            Card(c, i, icon, s, glassA);
        }
        if (top >= 0) Card(c, top, icon, s, glassA);
    }

    private void Card(SKCanvas c, int i, float icon, float s, byte glassA)
    {
        var (ti, th) = _cards[i];
        var a = _targets[ti].App!;
        var (x, y, _, alpha, _) = _spots[ti];
        float cw = CardW, ch = CardH, rad = 9 * s, lift = (float)a.Lift.Value, press = (float)a.Press.Value;
        c.Save();
        c.RotateRadians(th, x, y);
        if (press > 0.01f) c.Scale(1 - 0.05f * press, 1 - 0.05f * press, x, y);
        var r = SKRect.Create(x - cw / 2, y - ch / 2, cw, ch);
        byte al(float v) => (byte)Math.Clamp(v * alpha, 0, 255);
        using (var shadow = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(al(70 + 40 * lift)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, (4 + 4 * lift) * s) })
            c.DrawRoundRect(SKRect.Create(r.Left, r.Top + 2 * s, r.Width, r.Height), rad, rad, shadow);
        using var path = new SKPath();
        path.AddRoundRect(r, rad, rad);
        if (!(alpha > 0.98f && GlassPath(c, path, s)))
        {
            using var fill = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(0, r.Top), new SKPoint(0, r.Bottom),
                new[] { new SKColor(48, 50, 60, al(Math.Max(glassA, (byte)200))), new SKColor(26, 27, 34, al(Math.Max(glassA, (byte)200))) }, null, SKShaderTileMode.Clamp) };
            c.DrawPath(path, fill);
        }
        using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = SKColors.White.WithAlpha(al(40 + 110 * lift)) })
            c.DrawPath(path, rim);
        float isz = icon * (0.82f + 0.08f * lift);
        var ir = SKRect.Create(x - isz / 2, r.Top + (ch - isz) * 0.34f, isz, isz);
        if (a.Icon != null)
        {
            using var ip = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(al(255)) };
            c.DrawImage(a.Icon, ir, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), ip);
        }
        else
        {
            using var ip = new SKPaint { IsAntialias = true, Color = new SKColor(120, 120, 140, al(255)) };
            c.DrawRoundRect(ir, isz * 0.22f, isz * 0.22f, ip);
        }
        // The running bar along the card's foot: brighter and wider for the app in front.
        float run = (float)a.Run.Value, active = Math.Clamp(run - 1, 0, 1), on = Math.Clamp(run, 0, 1);
        float bw = cw * (0.3f + 0.3f * active), bh = 3 * s;
        var br = SKRect.Create(x - bw / 2, r.Bottom - 8 * s, bw, bh);
        using (var bp = new SKPaint { IsAntialias = true, Color = on > 0.02f ? Lerp(new SKColor(200, 200, 210), new SKColor(120, 190, 255), active).WithAlpha(al(230 * on)) : SKColors.White.WithAlpha(al(30)) })
            c.DrawRoundRect(br, bh / 2, bh / 2, bp);
        c.Restore();
    }
}
