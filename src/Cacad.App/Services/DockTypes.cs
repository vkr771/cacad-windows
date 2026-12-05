using SkiaSharp;

namespace Cacad;

/// <summary>The taskbar types that aren't a row along the bottom: Side (a dock down the left edge), Arc (a hand of
/// cards, see DockFan) and Orb (one glowing orb in the
/// corner that your apps bloom out of). They share the row types' hit targets, labels, volume slider and menus.</summary>
internal sealed partial class DockWindow
{
    private bool Side => Type == "side";
    private bool FreeType => Type is "side" or "arc" or "orb";


    // Orb
    private readonly Spring _bloom = new(0, (190, 2 * Math.Sqrt(190) * 0.72), 0.002);
    private double _bloomAt = -9;
    private SKPoint _orb;
    private float _orbR, _fanR;

    // Per target, for the free types: its centre, size and how far it's in.
    private readonly List<(float X, float Y, float K, float A, float Turn)> _spots = new();
    private readonly Spring _tipY = new(0, (260, 28), 0.2);

    /// <summary>How big the window must be for the free types (and how much screen they keep for themselves).</summary>
    private Rectangle FreeBounds(Rectangle scr, float icon, out int reserve)
    {
        float s = Scale;
        switch (Type)
        {
            case "side":
                reserve = _barH;
                return new Rectangle(scr.Left, scr.Top, _barH + (int)(260 * s), scr.Height);
            case "orb":
            {
                reserve = 0;
                float slot = icon * 1.45f, orbR = icon * 0.9f + 6 * s;
                float far = orbR + 16 * s + slot * 0.6f + 4 * slot * 1.12f + slot * 0.7f + 50 * s;
                int size = (int)Math.Min(far, Math.Min(scr.Width, scr.Height) * 0.9f);
                return new Rectangle(scr.Left, scr.Bottom - size, size, size);
            }
            default: // arc
            {
                reserve = (int)(CardH + 12 * s);
                int h = FanHeight(s);
                return new Rectangle(scr.Left, scr.Bottom - h, scr.Width, h);
            }
        }
    }

    private void FrameFree(double now, double dt)
    {
        string type = Type;
        float s = Scale, icon = _d.Settings.DockIconSize * s;
        _icon = icon;
        float slot = MathF.Round(icon * 1.45f), sys = MathF.Round(icon * 1.2f);
        _slot = slot; _sys = sys;
        var apps = _d.Apps;
        _shown = apps;
        bool moving = false;
        foreach (var a in apps) { moving |= a.Appear.Step(dt); moving |= a.Lift.Step(dt); moving |= a.Press.Step(dt); moving |= a.Run.Step(dt); moving |= a.Wob.Step(dt); }
        _mag.Snap(0);

        var sysKinds = new List<string> { "overflow", "net" };
        if (_d.HasBattery) sysKinds.Add("battery");
        sysKinds.Add("volume"); sysKinds.Add("notify");

        _targets.Clear();
        _spots.Clear();
        _scales.Clear();
        _seps.Clear();
        var cur = Cursor.Position;
        float mx = cur.X - Left, my = cur.Y - Top;
        _mx = mx;
        bool over = false;

        void Add(string kind, CacadDock.App? app, float x, float y, float k, float a, float turn = 0)
        {
            float half = (kind == "app" ? slot : sys) * k / 2;
            _targets.Add((kind, new SKRect(x - half, y - half, x + half, y + half), app));
            _spots.Add((x, y, k, a, turn));
            _scales.Add(k);
        }

        if (type == "side")
        {
            // Top to bottom: Start, search | apps | tray; centred down the left edge.
            float cx = _barH / 2f, pad = 8 * s, gap = 12 * s;
            float appsH = apps.Sum(a => (float)a.Appear.Value * slot);
            float total = pad + 2 * sys + gap + appsH + gap + sysKinds.Count * sys + pad;
            float y = MathF.Round((Height - total) / 2);
            _leftB = new SKRect(cx - (_barH - 12 * s) / 2, y, cx + (_barH - 12 * s) / 2, y + total);
            _rightB = _leftB;
            y += pad;
            Add("start", null, cx, y + sys / 2, 1, 1); y += sys;
            Add("search", null, cx, y + sys / 2, 1, 1); y += sys;
            y += gap; _seps.Add(y - gap / 2);
            foreach (var a in apps)
            {
                float hgt = (float)a.Appear.Value * slot;
                a.X = y;
                if (double.IsNaN(a.Slide.Value)) a.Slide.Snap(y); else a.Slide.To(y);
                moving |= a.Slide.Step(dt);
                float ay = (float)a.Slide.Value + hgt / 2;
                if (!a.Gone) Add("app", a, cx, ay, 1, (float)a.Appear.Value);
                y += hgt;
            }
            y += gap; _seps.Add(y - gap / 2);
            foreach (var k in sysKinds) { Add(k, null, cx, y + sys / 2, 1, 1); y += sys; }
            over = mx >= 0 && mx <= _barH && my >= _leftB.Top - 20 * s && my <= _leftB.Bottom + 20 * s;
            PeekFrame(now, cur.X <= _screen.Left + 1, over);
        }
        else if (type == "arc")
        {
            over = FanFrame(dt, sysKinds, mx, my, sys, ref moving, (k, a, x, y, sc, al, th) => Add(k, a, x, y, sc, al, th));
            PeekFrame(now, cur.Y >= _screen.Bottom - 2, over);
        }
        else // orb
        {
            _orbR = icon * 0.9f + 6 * s;
            _orb = new SKPoint(_orbR + 16 * s, Height - _orbR - 16 * s);
            float dOrb = SKPoint.Distance(new SKPoint(mx, my), _orb);
            // Search and the tray first (nearest the orb), then the apps, ring after ring.
            var items = new List<(string Kind, CacadDock.App? App, float W)> { ("search", null, 1) };
            foreach (var k in sysKinds) items.Add((k, null, 1));
            foreach (var a in apps) if (!a.Gone) items.Add(("app", a, (float)a.Appear.Value));
            float b = (float)_bloom.Value;
            const float a0 = 0.1f, a1 = 1.47f;
            int i = 0, ring = 0;
            float far = _orbR;
            while (i < items.Count && ring < 6)
            {
                float r = _orbR + 16 * s + slot * 0.6f + ring * slot * 1.12f;
                int cap = Math.Max(1, (int)((a1 - a0) * r / (slot * 1.06f)) + 1);
                int take = Math.Min(cap, items.Count - i);
                for (int j = 0; j < take; j++, i++)
                {
                    float ang = take == 1 ? (a0 + a1) / 2 : cap == take ? a0 + (a1 - a0) * j / (take - 1) : a0 + (a1 - a0) * j / (cap - 1);
                    // Each flies out a moment after the one before.
                    float k = Math.Clamp(b * 1.5f - i * 0.03f, 0, 1);
                    float e = 1 - MathF.Pow(1 - k, 3);
                    float x = _orb.X + MathF.Cos(ang) * r * e, y = _orb.Y - MathF.Sin(ang) * r * e;
                    if (k > 0.02f) Add(items[i].Kind, items[i].App, x, y, 0.4f + 0.6f * e, k * items[i].W);
                }
                far = r;
                ring++;
            }
            _fanR = far + slot * 0.75f;
            bool onOrb = dOrb <= _orbR + 4 * s;
            over = onOrb || b > 0.4f && dOrb <= _fanR && mx >= -4 && my <= Height + 4;
            if (over || MenuOpen || _volOpen) _bloomAt = now;
            _bloom.To(now - _bloomAt < 0.45 && (b > 0.05 || onOrb) ? 1 : 0);
            moving |= _bloom.Step(dt);
            Add("orb", null, _orb.X, _orb.Y, (_orbR * 2) / sys, 1);
            PeekFrame(now, cur.X <= _screen.Left + 2 && cur.Y >= _screen.Bottom - 2, over);
        }
        moving |= _show.Step(dt);
        _ghost.To(1);

        // Hover: the target under the cursor.
        int hover = -1;
        if (_show.Value > 0.5 && type == "arc" && !_dragging) hover = FanHit(new Point((int)mx, (int)my));
        else if (_show.Value > 0.5)
            for (int i = _targets.Count - 1; i >= 0; i--)
            {
                var r = _targets[i].R;
                if (_targets[i].Kind == "orb" ? SKPoint.Distance(new SKPoint(mx, my), _orb) <= _orbR + 2 * s : r.Contains(mx, my)) { hover = i; break; }
            }
        if (hover != _hover)
        {
            if (Jelly && hover >= 0 && _targets[hover].App is { } ja) ja.Wob.Velocity += 7;
            _hover = hover; _dirty = true;
        }
        if (hover >= 0)
        {
            var t = _targets[hover];
            var r = t.R;
            if (!_hlInit || _hlA.Value < 0.05) { _hlL.Snap(Side ? r.Top : r.Left); _hlR.Snap(Side ? r.Bottom : r.Right); _hlInit = true; }
            (double k, double c) lead = (520, 2 * Math.Sqrt(520) * 0.78), trail = (190, 2 * Math.Sqrt(190) * 0.82);
            float l = Side ? r.Top : r.Left, rr = Side ? r.Bottom : r.Right;
            bool fwd = l > _hlL.Target;
            _hlL.To(l, fwd ? trail : lead);
            _hlR.To(rr, fwd ? lead : trail);
            _hlA.To(Side && !Jelly ? 1 : 0);
            string key = t.Kind + (t.App?.Key ?? "");
            if (key != _hoverKey) { _hoverKey = key; _tip = t.Kind == "orb" ? "Start" : TipFor(t); }
            float tx = Side ? r.Right + 10 * Scale : r.MidX, ty = Side ? r.MidY : r.Top;
            if (_tipA.Value < 0.05) { _tipX.Snap(tx); _tipY.Snap(ty); }
            _tipX.To(tx); _tipY.To(ty);
            _tipA.To(_tip.Length > 0 && !(_volOpen && t.Kind == "volume") ? 1 : 0);
        }
        else { _hlA.To(0); _tipA.To(0); _hoverKey = ""; }
        moving |= _hlL.Step(dt); moving |= _hlR.Step(dt); moving |= _hlA.Step(dt); moving |= _tipA.Step(dt); moving |= _tipX.Step(dt); moving |= _tipY.Step(dt);
        foreach (var a in apps)
        {
            bool on = hover >= 0 && _targets[hover].App == a;
            if (type != "arc") a.Lift.To(on ? 1 : 0);
            a.Press.To(on && _press == hover && MouseButtons != MouseButtons.None ? 1 : 0);
        }
        if (type == "orb") moving |= true;   // the orb breathes
        VolumeFrame(now, s, 0);
        moving |= _volA.Step(dt);
        NoteShape(HashCode.Combine(type, _targets.Count, (int)_leftB.Top, (int)_leftB.Bottom, (int)(_fanOpen.Value * 50), (int)(_fanHot.Value * 20), (int)(_bloom.Value * 50), (int)(_show.Value * 50)));
        GlassFrame(now, moving && !(type == "orb" && _bloom.IsSettled && _show.IsSettled));
        if (!moving && !_dirty && now - _paintAt < 0.5) return;
        if (type == "orb" && !_dirty && now - _paintAt < 1 / 30.0 && _bloom.IsSettled) return;
        _dirty = false;
        _paintAt = now;
        PaintFree(icon, s, now);
    }


    private void PeekFrame(double now, bool atEdge, bool over)
    {
        if (_d.Settings.DockPeek)
        {
            if (atEdge || _show.Value > 0.3 && over || _volOpen || MenuOpen) _peekAt = now;
            _show.To(now - _peekAt < 0.6 ? 1 : 0);
        }
        else _show.To(1);
    }

    private void PaintFree(float icon, float s, double now)
    {
        int w = Width, h = Height;
        Ensure(w, h);
        var c = _surface!.Canvas;
        c.Clear(SKColors.Transparent);
        string type = Type;
        float show = (float)_show.Value;
        c.Save();
        if (type == "side") c.Translate(-(1 - show) * (_barH + 10 * s), 0);
        else c.Translate(0, (1 - show) * (type == "orb" ? _orbR * 2 + 40 * s : _barH + 10 * s));
        byte glassA = (byte)Math.Clamp(110 + _d.Settings.TaskbarTintPct * 1.2f, 0, 235);

        if (type == "side")
        {
            if (show > 0.5f) using (var hit = new SKPaint { Color = new SKColor(0, 0, 0, 1) }) c.DrawRect(0, 0, _barH, h, hit);
            Bubble(c, _leftB, glassA, s, 16 * s);
            using var sp = new SKPaint { IsAntialias = true, StrokeWidth = 1, Color = SKColors.White.WithAlpha(40) };
            foreach (var y in _seps) c.DrawLine(_leftB.Left + _leftB.Width * 0.26f, y, _leftB.Right - _leftB.Width * 0.26f, y, sp);
            float ha = (float)_hlA.Value;
            if (ha > 0.01f)
            {
                var hr = new SKRect(_leftB.Left + 4 * s, (float)_hlL.Value, _leftB.Right - 4 * s, (float)_hlR.Value);
                float rad = Math.Min(hr.Width / 2, 12 * s);
                using var fill = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(44 * ha)) };
                c.DrawRoundRect(hr, rad, rad, fill);
                using var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = SKColors.White.WithAlpha((byte)(46 * ha)) };
                c.DrawRoundRect(hr, rad, rad, rim);
            }
        }
        else if (type == "arc") PaintFan(c, icon, s, glassA);
        else // orb
        {
            float b = (float)_bloom.Value;
            if (b > 0.01f)
            {
                // The fan: glass behind the bloomed icons, a circle round the orb cut off by the screen's corner.
                // It also takes their clicks.
                float r = _orbR + (_fanR - _orbR) * Math.Clamp(b, 0, 1);
                c.Save();
                c.ClipRect(new SKRect(0, 0, w, h));
                using var fill = new SKPaint { IsAntialias = true, Shader = SKShader.CreateRadialGradient(_orb, r, new[] { new SKColor(28, 28, 36, (byte)(glassA * b)), new SKColor(20, 20, 26, (byte)(glassA * 0.92f * b)) }, null, SKShaderTileMode.Clamp) };
                using var circle = new SKPath();
                circle.AddCircle(_orb.X, _orb.Y, r);
                if (b < 0.98f || !GlassPath(c, circle, s)) c.DrawCircle(_orb, r, fill);
                using var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = SKColors.White.WithAlpha((byte)(40 * b)) };
                c.DrawCircle(_orb, r, rim);
                c.Restore();
            }
        }

        // Icons.
        var white = new SKColor(245, 245, 250);
        for (int i = 0; i < _targets.Count; i++)
        {
            var t = _targets[i];
            var (x, y, k, a, turn) = _spots[i];
            if (t.Kind == "orb") { Orb(c, x, y, _orbR, s, now, i == _hover); continue; }
            if (type == "arc" && t.Kind == "app") continue;   // drawn as cards
            float ic = icon * k;
            c.Save();
            if (turn != 0) c.RotateRadians(turn, x, y);
            if (t.Kind == "app") DrawApp(c, t.App!, x, y, ic, a, s);
            else
            {
                var col = white.WithAlpha((byte)(245 * a));
                switch (t.Kind)
                {
                    case "start": WindowsLogo(c, x, y, ic * 0.62f, col); break;
                    case "search": Icons.Draw(c, "search", x, y, ic * 0.72f, col, 2f); break;
                    case "overflow": Icons.Draw(c, "chevron-up", x, y, ic * 0.62f, col, 2f); break;
                    case "net": Icons.Draw(c, _d.Net == "wifi" ? "wifi" : _d.Net == "ethernet" ? "monitor" : "wifi-off", x, y, ic * 0.66f, col, 1.9f); break;
                    case "battery": Battery(c, x, y, ic * 0.7f, col, s); break;
                    case "volume": Icons.Draw(c, _d.Muted || _d.Volume < 0.01f ? "volume-x" : _d.Volume < 0.5f ? "volume-1" : "volume-2", x, y, ic * 0.66f, col, 1.9f); break;
                    case "notify": Icons.Draw(c, "message-square", x, y, ic * 0.62f, col, 1.9f); break;
                }
            }
            c.Restore();
        }

        PaintVolume(c, s);
        FreeTip(c, s);
        c.Restore();
        c.Flush();
        Present();
    }

    /// <summary>An app icon at (x, y): lifted under the cursor, squashed when pressed (or jelly), with its running dot.</summary>
    private void DrawApp(SKCanvas c, CacadDock.App a, float x, float y, float icon, float alpha, float s)
    {
        float lift = (float)a.Lift.Value, press = (float)a.Press.Value;
        bool jelly = Jelly;
        float size = icon * (jelly ? 1 + 0.06f * lift : 1 + 0.14f * lift - 0.1f * press);
        float sxk = 1, syk = 1;
        if (jelly)
        {
            float wob = (float)a.Wob.Value;
            sxk = 1 + 0.16f * wob + 0.16f * press;
            syk = 1 - 0.16f * wob - 0.2f * press;
        }
        float cy = Side ? y : y - lift * 3 * s;
        float cx = Side ? x + lift * 3 * s : x;
        c.Save();
        c.Scale(sxk, syk, cx, cy + size / 2);
        var r = SKRect.Create(cx - size / 2, cy - size / 2, size, size);
        if (a.Icon != null)
        {
            using var p = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(alpha, 0, 1))) };
            c.DrawImage(a.Icon, r, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
        }
        else
        {
            using var p = new SKPaint { IsAntialias = true, Color = new SKColor(120, 120, 140, (byte)(255 * alpha)) };
            c.DrawRoundRect(r, size * 0.22f, size * 0.22f, p);
        }
        c.Restore();
        float run = (float)a.Run.Value;
        if (run > 0.02f)
        {
            float active = Math.Clamp(run - 1, 0, 1), on = Math.Clamp(run, 0, 1);
            float len = (4 + 10 * active) * s, th = 3 * s;
            var dr = Side ? SKRect.Create(x - icon * 0.5f - 7 * s, y - len / 2, th, len)
                          : SKRect.Create(x - len / 2, y + icon * 0.5f + 3.5f * s, len, th);
            using var dp = new SKPaint { IsAntialias = true, Color = Lerp(new SKColor(200, 200, 210), new SKColor(120, 190, 255), active).WithAlpha((byte)(230 * on * alpha)) };
            c.DrawRoundRect(dr, th / 2, th / 2, dp);
        }
    }

    /// <summary>The orb: a glowing glass ball that breathes slowly and brightens under the cursor.</summary>
    private void Orb(SKCanvas c, float x, float y, float r, float s, double now, bool hot)
    {
        float breathe = 0.5f + 0.5f * MathF.Sin((float)now * 1.6f);
        float b = (float)_bloom.Value;
        float glow = 0.35f + 0.25f * breathe + (hot ? 0.3f : 0) + 0.2f * b;
        using (var halo = new SKPaint { IsAntialias = true, Color = new SKColor(120, 170, 255, (byte)(90 * glow)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 10 * s) })
            c.DrawCircle(x, y, r * (1.05f + 0.06f * breathe), halo);
        using (var ball = new SKPaint { IsAntialias = true, Shader = SKShader.CreateRadialGradient(new SKPoint(x - r * 0.3f, y - r * 0.35f), r * 1.5f,
                   new[] { new SKColor(150, 205, 255), new SKColor(110, 120, 255), new SKColor(70, 40, 150) }, new[] { 0f, 0.5f, 1f }, SKShaderTileMode.Clamp) })
            c.DrawCircle(x, y, r, ball);
        using (var spec = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(x, y - r), new SKPoint(x, y),
                   new[] { SKColors.White.WithAlpha(150), SKColors.White.WithAlpha(0) }, null, SKShaderTileMode.Clamp) })
            c.DrawOval(x, y - r * 0.45f, r * 0.62f, r * 0.4f, spec);
        using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, Color = SKColors.White.WithAlpha(90) })
            c.DrawCircle(x, y, r, rim);
        WindowsLogo(c, x, y + r * 0.08f, r * 0.62f, SKColors.White);
    }

    private void FreeTip(SKCanvas c, float s)
    {
        float ta = (float)_tipA.Value;
        if (ta < 0.02f || _tip.Length == 0) return;
        using var font = Fonts.Med(12.5f * s);
        float tw = font.MeasureText(_tip), th = 26 * s, bw = tw + 20 * s;
        float x = (float)_tipX.Value, y = (float)_tipY.Value;
        SKRect tr = Side ? SKRect.Create(x + (1 - ta) * -6 * s, y - th / 2, bw, th)
                         : SKRect.Create(Math.Clamp(x - bw / 2, 4, Width - bw - 4), Math.Max(2, y - th - 8 * s + (1 - ta) * 6 * s), bw, th);
        using (var shadow = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha((byte)(70 * ta)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6 * s) })
            c.DrawRoundRect(SKRect.Create(tr.Left, tr.Top + 2 * s, tr.Width, tr.Height), th / 2, th / 2, shadow);
        using (var bg = new SKPaint { IsAntialias = true, Color = new SKColor(28, 28, 34, (byte)(235 * ta)) })
            c.DrawRoundRect(tr, th / 2, th / 2, bg);
        using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = SKColors.White.WithAlpha((byte)(30 * ta)) })
            c.DrawRoundRect(tr, th / 2, th / 2, rim);
        using var tp = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(240 * ta)) };
        c.DrawText(_tip, tr.Left + 10 * s, tr.MidY + font.Size * 0.36f, SKTextAlign.Left, font, tp);
    }
}
