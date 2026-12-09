using SkiaSharp;

namespace Cacad;

/// <summary>Particles, Liquid and Eclipse.
/// Particles: the time is made of dots; when a minute turns they burst and fly to the new digits, and the pointer
/// pushes them aside. Liquid: the same dots melted into one glossy liquid, which wobbles and flows into each new
/// minute. Eclipse: thin numbers beside a sun that a moon crosses over the hour, total at half past.</summary>
public sealed partial class ClockFaces
{
    /// <summary>The pointer over the Clock tab (card coordinates), or null. Set by the panel each frame.</summary>
    public SKPoint? Pointer;

    private sealed class Swarm
    {
        public float[] X = Array.Empty<float>(), Y = Array.Empty<float>(), VX = Array.Empty<float>(), VY = Array.Empty<float>();
        public float[] TX = Array.Empty<float>(), TY = Array.Empty<float>();
        public string Key = "";
        public float Width;
        public bool Settled = true;
    }

    private readonly Swarm _pillSwarm = new(), _cardSwarm = new();
    private static readonly Dictionary<(string, float, float, bool), (float[] X, float[] Y, float W)> Shapes = new();

    /// <summary>The points that make up a string: the text drawn in bold and sampled on a grid. X from the left,
    /// Y from the baseline.</summary>
    private static (float[] X, float[] Y, float W) Shape(string s, float size, float step, bool thin)
    {
        var key = (s, size, step, thin);
        if (Shapes.TryGetValue(key, out var hit)) return hit;
        if (Shapes.Count > 24) Shapes.Clear();
        using var font = thin ? Fonts.Din(size, SKFontStyleWeight.Bold) : Fonts.Title(size);
        float w = font.MeasureText(s), asc = CapHeight(font);
        int bw = (int)Math.Ceiling(w) + 4, bh = (int)Math.Ceiling(asc) + 4;
        using var bmp = new SKBitmap(new SKImageInfo(bw, bh, SKColorType.Alpha8, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Transparent);
            using var p = new SKPaint { IsAntialias = true, Color = SKColors.White };
            c.DrawText(s, 2, 2 + asc, SKTextAlign.Left, font, p);
        }
        var px = bmp.GetPixelSpan();
        var xs = new List<float>();
        var ys = new List<float>();
        for (float y = step / 2; y < bh; y += step)
            for (float x = step / 2 + (((int)(y / step)) % 2) * step * 0.5f; x < bw; x += step)
                if (px[(int)y * bmp.RowBytes + (int)x] > 140) { xs.Add(x - 2); ys.Add(y - 2 - asc); }
        return Shapes[key] = (xs.ToArray(), ys.ToArray(), w);
    }

    /// <summary>Moves a swarm toward the shape of <paramref name="s"/>. A new shape shuffles the dots among the new
    /// places and throws them out, so they fly across to their new digits.</summary>
    private void Step(Swarm sw, string s, float size, float step, bool thin, float burst, SKPoint? push, float pushR)
    {
        string key = s + "|" + size + "|" + step;
        if (key != sw.Key)
        {
            var (tx, ty, w) = Shape(s, size, step, thin);
            int n = tx.Length, old = sw.X.Length;
            bool first = old == 0;
            var rnd = new Random(key.GetHashCode());
            Array.Resize(ref sw.X, n); Array.Resize(ref sw.Y, n); Array.Resize(ref sw.VX, n); Array.Resize(ref sw.VY, n);
            for (int i = old; i < n; i++)
            {
                // New dots come out of old ones (or, the first time, gather in from below).
                int from = old > 0 ? rnd.Next(old) : -1;
                sw.X[i] = from >= 0 ? sw.X[from] : (float)rnd.NextDouble() * w;
                sw.Y[i] = from >= 0 ? sw.Y[from] : size * 0.6f;
            }
            var order = Enumerable.Range(0, n).OrderBy(_ => rnd.Next()).ToArray();
            sw.TX = new float[n]; sw.TY = new float[n];
            for (int i = 0; i < n; i++) { sw.TX[i] = tx[order[i]]; sw.TY[i] = ty[order[i]]; }
            if (first && sw.Key.Length == 0 && burst == 0) { Array.Copy(sw.TX, sw.X, n); Array.Copy(sw.TY, sw.Y, n); }
            else
                for (int i = 0; i < n; i++)
                {
                    sw.VX[i] += ((float)rnd.NextDouble() - 0.5f) * burst;
                    sw.VY[i] += -(float)rnd.NextDouble() * burst * 0.8f;
                }
            sw.Key = key;
            sw.Width = w;
            sw.Settled = false;
            _busyUntil = Math.Max(_busyUntil, _t + 2.5);
        }
        float dt = Math.Clamp(_dt, 0.001f, 0.05f), damp = MathF.Exp(-7.5f * dt), moving = 0;
        for (int i = 0; i < sw.X.Length; i++)
        {
            float ax = (sw.TX[i] - sw.X[i]) * 70, ay = (sw.TY[i] - sw.Y[i]) * 70;
            if (push is { } q)
            {
                float dx = sw.X[i] - q.X, dy = sw.Y[i] - q.Y, d2 = dx * dx + dy * dy;
                if (d2 < pushR * pushR)
                {
                    float d = MathF.Sqrt(d2) + 0.5f, f = (1 - d / pushR) * 9000 / pushR;
                    ax += dx / d * f; ay += dy / d * f;
                }
            }
            sw.VX[i] = (sw.VX[i] + ax * dt) * damp;
            sw.VY[i] = (sw.VY[i] + ay * dt) * damp;
            sw.X[i] += sw.VX[i] * dt;
            sw.Y[i] += sw.VY[i] * dt;
            moving = Math.Max(moving, Math.Abs(sw.VX[i]) + Math.Abs(sw.VY[i]));
        }
        sw.Settled = moving < 2;
        if (!sw.Settled) _busyUntil = Math.Max(_busyUntil, _t + 0.2);
    }

    private static void DrawParticles(SKCanvas c, Swarm sw, float ox, float oy, float r, float a, Theme theme)
    {
        var hot = Ramp(theme)[0];
        using var p = new SKPaint { IsAntialias = true };
        for (int i = 0; i < sw.X.Length; i++)
        {
            float sp = Math.Clamp((Math.Abs(sw.VX[i]) + Math.Abs(sw.VY[i])) / 260f, 0, 1);
            p.Color = Mix(G.PaperBase, hot, sp).WithAlpha(G.A(a * (1 - 0.2f * sp)));
            c.DrawCircle(ox + sw.X[i], oy + sw.Y[i], r * (1 - 0.3f * sp), p);
        }
    }

    /// <summary>Alpha below about half goes, above it stays: neighbouring blobs join into one edge.</summary>
    private static readonly Lazy<SKColorFilter> Cut = new(() =>
    {
        var cut = new byte[256];
        var same = new byte[256];
        for (int i = 0; i < 256; i++) { cut[i] = (byte)(255 * Math.Clamp((i - 118) / 22f, 0, 1)); same[i] = (byte)i; }
        return SKColorFilter.CreateTable(cut, same, same, same);
    });

    private static SKImage? _blob;
    private static float _blobR;

    /// <summary>The liquid: soft blobs at each dot, cut at half strength so neighbours melt into one surface, then
    /// filled with a glossy gradient and a light edge on top.</summary>
    private void DrawLiquid(SKCanvas c, Swarm sw, float ox, float oy, float r, float a, Theme theme, float top, float height, bool wobble)
    {
        if (_blob == null || Math.Abs(_blobR - r) > 0.01f)
        {
            _blob?.Dispose();
            int s = (int)Math.Ceiling(r * 6);
            using var surf = SKSurface.Create(new SKImageInfo(s, s, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var sh = SKShader.CreateRadialGradient(new SKPoint(s / 2f, s / 2f), s / 2f, new[] { SKColors.White, SKColors.White.WithAlpha(150), SKColors.White.WithAlpha(0) }, new[] { 0, 0.35f, 1 }, SKShaderTileMode.Clamp);
            using var bp = new SKPaint { Shader = sh, IsAntialias = true };
            surf.Canvas.Clear(SKColors.Transparent);
            surf.Canvas.DrawCircle(s / 2f, s / 2f, s / 2f, bp);
            _blob = surf.Snapshot();
            _blobR = r;
        }
        var light = theme.Accent == SKColors.White ? new SKColor(190, 236, 255) : Mix(theme.Accent, SKColors.White, 0.55f);
        var mid = theme.Accent == SKColors.White ? new SKColor(90, 200, 255) : theme.Accent;
        var deep = theme.Accent == SKColors.White ? new SKColor(43, 92, 255) : Mix(theme.Accent, SKColors.Black, 0.45f);
        float minX = float.MaxValue, maxX = float.MinValue;
        foreach (var x in sw.X) { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); }
        var bounds = new SKRect(ox + minX - r * 4, top - r * 4, ox + maxX + r * 4, top + height + r * 4);
        if (sw.X.Length == 0) return;
        float t = (float)_t, half = _blob.Width / 2f;
        c.SaveLayer(bounds, null);
        using (var cut = new SKPaint { ColorFilter = Cut.Value })
        {
            c.SaveLayer(bounds, cut);
            for (int i = 0; i < sw.X.Length; i++)
            {
                float y = sw.Y[i] + (wobble ? MathF.Sin(t * 2.2f + sw.X[i] * 0.09f) * r * 0.35f : 0);
                c.DrawImage(_blob, ox + sw.X[i] - half, oy + y - half);
            }
            c.Restore();
        }
        using (var sh = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, top + height), new[] { light, mid, deep }, new[] { 0, 0.5f, 1 }, SKShaderTileMode.Clamp))
        using (var fill = new SKPaint { Shader = sh, BlendMode = SKBlendMode.SrcIn })
            c.DrawRect(bounds, fill);
        // A highlight along the top of the liquid: the same shape, nudged down, cut out of a white wash.
        using (var gloss = new SKPaint { Color = SKColors.White.WithAlpha(G.A(0.35f)), BlendMode = SKBlendMode.SrcATop })
        using (var sh2 = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, top + height * 0.35f), new[] { SKColors.White.WithAlpha(110), SKColors.White.WithAlpha(0) }, null, SKShaderTileMode.Clamp))
        {
            gloss.Shader = sh2;
            c.DrawRect(bounds, gloss);
        }
        c.Restore();
    }

    private float SwarmPill(SKCanvas? c, bool liquid, DateTime now, float h, float k, float a, Theme theme, bool h24)
    {
        string s = Short(now, h24);
        float size = 23 * k, step = liquid ? 1.25f * k : 1.4f * k;
        using (var f = Fonts.Title(size)) if (c == null) return f.MeasureText(s);
        Step(_pillSwarm, s, size, step, false, 260 * k, null, 0);
        float ox = -_pillSwarm.Width / 2, oy = h / 2 + size * 0.36f;
        if (liquid) DrawLiquidLayer(c, _pillSwarm, ox, oy, step * 0.85f, a, theme, oy - size * 0.75f, size * 0.8f, false);
        else DrawParticles(c, _pillSwarm, ox, oy, step * 0.45f, a, theme);
        return _pillSwarm.Width;
    }

    private void DrawLiquidLayer(SKCanvas c, Swarm sw, float ox, float oy, float r, float a, Theme theme, float top, float height, bool wobble)
    {
        using var fade = new SKPaint { Color = SKColors.White.WithAlpha(G.A(a)) };
        c.SaveLayer(fade);
        DrawLiquid(c, sw, ox, oy, r, a, theme, top, height, wobble);
        c.Restore();
    }

    private void SwarmCard(SKCanvas c, bool liquid, DateTime now, bool h24, SKRect box, float a, Theme theme)
    {
        string s = Short(now, h24);
        float size = Math.Min(box.Height * 0.78f, box.Width / Math.Max(3, s.Length) * 1.45f), step = liquid ? 3.6f : 3.0f;
        float ox = box.MidX - Shape(s, size, step, false).W / 2, oy = box.Top + box.Height * 0.5f + size * 0.36f;
        // The pointer pushes the dots aside (in the swarm's own coordinates).
        SKPoint? push = Pointer is { } q && box.Contains(q) ? new SKPoint(q.X - ox, q.Y - oy) : null;
        Step(_cardSwarm, s, size, step, false, 520, push, size * 0.32f);
        if (liquid) DrawLiquidLayer(c, _cardSwarm, ox, oy, step * 0.78f, a, theme, oy - size * 0.75f, size * 0.8f, true);
        else DrawParticles(c, _cardSwarm, ox, oy, 1.25f, a, theme);
        if (!h24)
        {
            using var mono = Fonts.Mono(9.5f);
            Spaced(c, Ampm(now).ToUpperInvariant(), ox + _cardSwarm.Width + 8, oy - size * 0.62f, mono, G.Paper(0.45f * a), 1.4f);
        }
    }

    // =====================================================================================================
    // Eclipse: a sun with a moon crossing it over each hour, total at half past.
    // =====================================================================================================

    /// <summary>The sun as the moon leaves it: the part showing, a corona that brightens as the cover grows, and at
    /// totality a bright bead on the rim (the diamond ring).</summary>
    private void Eclipse(SKCanvas c, float cx, float cy, float r, DateTime now, float a, bool big)
    {
        float k = (now.Minute + now.Second / 60f) / 60f;
        float off = (1 - 2 * k) * r * 2.15f, mx = cx + off, my = cy - off * 0.12f;
        float d = MathF.Sqrt(off * off + off * 0.12f * off * 0.12f), cover = Math.Clamp(1 - d / (2 * r), 0, 1);
        var sun = new SKColor(255, 217, 160);
        float t = (float)_t;
        // The corona: a wide soft light, rays shimmering when the sun is nearly hidden.
        float glowR = r * (big ? 2.2f : 1.9f);
        using (var sh = SKShader.CreateRadialGradient(new SKPoint(cx, cy), glowR, new[] { sun.WithAlpha(G.A((0.18f + 0.45f * cover * cover) * a)), sun.WithAlpha(0) }, new[] { 0.42f, 1f }, SKShaderTileMode.Clamp))
        using (var gp = new SKPaint { IsAntialias = true, Shader = sh })
            c.DrawCircle(cx, cy, glowR, gp);
        if (big && cover > 0.6f)
        {
            using var ray = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
            for (int i = 0; i < 18; i++)
            {
                float ang = i / 18f * MathF.Tau + 0.2f * MathF.Sin(t * 0.3f + i), len = r * (0.25f + 0.35f * (0.5f + 0.5f * MathF.Sin(t * 0.8f + i * 2.1f)));
                ray.StrokeWidth = 1.2f;
                ray.Color = sun.WithAlpha(G.A((cover - 0.6f) * 0.8f * a));
                c.DrawLine(cx + MathF.Cos(ang) * r * 1.02f, cy + MathF.Sin(ang) * r * 1.02f, cx + MathF.Cos(ang) * (r + len), cy + MathF.Sin(ang) * (r + len), ray);
            }
        }
        // The sun, minus the moon.
        using (var disc = new SKPath())
        using (var moon = new SKPath())
        {
            disc.AddCircle(cx, cy, r);
            moon.AddCircle(mx, my, r * 1.01f);
            using var lit = disc.Op(moon, SKPathOp.Difference);
            using var sp = new SKPaint { IsAntialias = true, Color = sun.WithAlpha(G.A(a)) };
            if (lit != null) c.DrawPath(lit, sp);
            // The moon's edge, faintly, against the corona.
            using var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = big ? 1 : 0.7f, Color = SKColors.White.WithAlpha(G.A(0.12f * a)) };
            c.DrawCircle(mx, my, r * 1.01f, rim);
        }
        if (cover > 0.93f)
        {
            // The diamond ring: one bright bead where the last of the sun shows.
            float ang = MathF.Atan2(cy - my, cx - mx), bead = (cover - 0.93f) / 0.07f;
            float bx = cx + MathF.Cos(ang) * r, by = cy + MathF.Sin(ang) * r;
            using var bp = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(G.A(a * (1 - bead * 0.6f))), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, r * 0.08f) };
            c.DrawCircle(bx, by, r * (big ? 0.11f : 0.14f), bp);
        }
    }

    private float EclipsePill(SKCanvas? c, DateTime now, float h, float k, float a, bool h24)
    {
        using var f = Fonts.Din(18 * k, SKFontStyleWeight.Light, SKFontStyleWidth.Normal);
        string s = Short(now, h24);
        float r = 8 * k, total = 2 * r + 12 * k + f.MeasureText(s);
        if (c == null) return total;
        float x = -total / 2;
        Eclipse(c, x + r, h / 2, r, now, a, false);
        G.Text(c, s, x + 2 * r + 12 * k, h / 2 + CapHeight(f) / 2, f, G.Paper(a));
        return total;
    }

    private void EclipseCard(SKCanvas c, DateTime now, bool h24, SKRect box, float a)
    {
        float r = Math.Min(box.Height * 0.3f, box.Width * 0.13f);
        float cx = box.Right - r * 2.2f, cy = box.MidY;
        Eclipse(c, cx, cy, r, now, a, true);
        float size = Math.Min(box.Height * 0.44f, (cx - r * 2.2f - box.Left) * 0.55f);
        using var f = Fonts.Din(size, SKFontStyleWeight.ExtraLight, SKFontStyleWidth.Normal);
        float cap = CapHeight(f), gap = size * 0.16f, y1 = box.MidY - gap / 2, y2 = box.MidY + gap / 2 + cap;
        G.Text(c, Hours(now, h24).PadLeft(2, '0'), box.Left + 6, y1, f, G.Paper(a));
        G.Text(c, now.ToString("mm"), box.Left + 6, y2, f, new SKColor(255, 217, 160).WithAlpha(G.A(0.92f * a)));
        // How far through the hour the moon is, in words.
        float k = (now.Minute + now.Second / 60f) / 60f;
        string phase = k < 0.08f ? "FIRST CONTACT" : k < 0.45f ? "PARTIAL" : k < 0.55f ? "TOTALITY" : k < 0.92f ? "PARTIAL" : "LAST CONTACT";
        using var mono = Fonts.Mono(9);
        Spaced(c, phase, cx, box.Bottom - 2, mono, G.Paper(0.4f * a), 1.4f, center: true);
        if (!h24) Spaced(c, Ampm(now).ToUpperInvariant(), box.Left + 6 + f.MeasureText("00") + 8, y1 - cap + 9, mono, G.Paper(0.45f * a), 1.4f);
    }
}
