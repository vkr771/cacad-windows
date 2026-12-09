using SkiaSharp;

namespace Cacad;

/// <summary>Glass, Pixel, Dot matrix, Paper plane, Ink, Blueprint and Feather. They share the classic pointer and hand
/// shapes (Paper plane and Feather bring their own pointer) and each paints them in its own material.</summary>
public static partial class CursorSkins
{
    private static readonly string[] MoreSkins = { "glass", "pixel", "dots", "plane", "ink", "blueprint", "feather" };

    private static readonly SKColor Blue = new(47, 123, 255), Red = new(255, 59, 64), Quill = new(58, 51, 40), Cream = new(246, 240, 228);

    private static SKPoint More(SKCanvas c, string skin, Role role, float spin)
    {
        var tip = skin switch { "plane" => new SKPoint(2.4f, 2.4f), "feather" => new SKPoint(2.4f, 2.4f), _ => new SKPoint(3.0f, 2.6f) };
        void Pointer()
        {
            if (skin == "plane") { Plane(c); return; }
            if (skin == "feather") { Feather(c); return; }
            using var a = Arrow("chrome");
            Paint(c, skin, a);
            if (skin == "blueprint") Measure(c);
            if (skin == "ink") Splatter(c);
        }
        switch (role)
        {
            case Role.Arrow:
                Pointer();
                return tip;
            case Role.Working:
                c.Save(); c.Scale(0.8f, 0.8f, tip.X, tip.Y); Pointer(); c.Restore();
                Spinner(c, skin, 23.5f, 23.5f, 5.0f, 2.2f, spin, true);
                return tip;
            case Role.Wait:
                Spinner(c, skin, 16, 16, 10, 3.4f, spin, false);
                return new SKPoint(16, 16);
            case Role.Help:
            {
                c.Save(); c.Scale(0.8f, 0.8f, tip.X, tip.Y); Pointer(); c.Restore();
                using var font = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold), 13);
                using var q = font.GetTextPath("?", new SKPoint(20.5f, 30.0f));
                Paint(c, skin, q);
                return tip;
            }
            case Role.Hand:
            {
                if (skin == "plane")
                {
                    // The plane, nosing up, with speed lines behind it.
                    using (var lines = new SKPaint { IsAntialias = true, Color = new SKColor(34, 34, 40), Style = SKPaintStyle.Stroke, StrokeWidth = 1.1f, StrokeCap = SKStrokeCap.Round })
                    {
                        c.DrawLine(18, 27, 24, 27, lines); c.DrawLine(22, 23.5f, 29, 23.5f, lines);
                    }
                    c.Save(); c.Translate(1.5f, 0); c.Scale(0.92f, 0.92f, 2.4f, 2.4f); Plane(c); c.Restore();
                    return new SKPoint(3.6f, 2.2f);
                }
                using var hand = Hand(skin == "feather" ? "thorn" : "chrome", out var at, out var creases);
                Paint(c, skin, hand);
                if (creases.Length > 0 && skin is not ("pixel" or "dots"))
                {
                    var col = skin switch { "glass" => new SKColor(110, 130, 170), "ink" => new SKColor(255, 255, 255, 170), "blueprint" => Blue, "feather" => Quill, _ => new SKColor(40, 40, 46) };
                    using var crease = new SKPaint { IsAntialias = true, Color = col, Style = SKPaintStyle.Stroke, StrokeWidth = 0.7f, StrokeCap = SKStrokeCap.Round };
                    for (int k = 0; k + 3 < creases.Length; k += 4) c.DrawLine(creases[k], creases[k + 1], creases[k + 2], creases[k + 3], crease);
                }
                return at;
            }
            default: // No
            {
                using var outer = new SKPath(); outer.AddCircle(16, 16, 10);
                using var inner = new SKPath(); inner.AddCircle(16, 16, 6.8f);
                using var o = outer.Op(inner, SKPathOp.Difference) ?? new SKPath();
                using var bar = new SKPath();
                bar.MoveTo(9.0f, 11.2f); bar.LineTo(11.2f, 9.0f); bar.LineTo(23.0f, 20.8f); bar.LineTo(20.8f, 23.0f); bar.Close();
                using var all = o.Op(bar, SKPathOp.Union);
                if (all != null) Paint(c, skin, all);
                return new SKPoint(16, 16);
            }
        }
    }

    /// <summary>A shape in the skin's material.</summary>
    private static void Paint(SKCanvas c, string skin, SKPath path)
    {
        var b = path.Bounds;
        switch (skin)
        {
            case "glass":
            {
                // Frosted glass: a soft shadow, a dark hairline so it shows on white, a cool see-through fill, a white
                // rim and a glint.
                using (var sh = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(70), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 0.9f) })
                { c.Save(); c.Translate(0.6f, 1.0f); c.DrawPath(path, sh); c.Restore(); }
                using (var edge = new SKPaint { IsAntialias = true, Color = new SKColor(20, 30, 50, 120), Style = SKPaintStyle.Stroke, StrokeWidth = 2.3f, StrokeJoin = SKStrokeJoin.Round })
                    c.DrawPath(path, edge);
                using (var f = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(b.Left, b.Top), new SKPoint(b.Right, b.Bottom),
                           new[] { new SKColor(255, 255, 255, 235), new SKColor(214, 228, 255, 170), new SKColor(170, 200, 255, 120) }, new[] { 0, 0.55f, 1 }, SKShaderTileMode.Clamp) })
                    c.DrawPath(path, f);
                using (var rim = new SKPaint { IsAntialias = true, Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 1.0f, StrokeJoin = SKStrokeJoin.Round })
                    c.DrawPath(path, rim);
                c.Save();
                c.ClipPath(path, antialias: true);
                using (var glint = new SKPaint { IsAntialias = true, Color = SKColors.White, StrokeWidth = 1.3f, StrokeCap = SKStrokeCap.Round })
                    c.DrawLine(b.Left + 2.0f, b.Top + 4.5f, b.Left + 2.0f, b.Top + Math.Max(6, b.Height * 0.42f), glint);
                c.Restore();
                break;
            }
            case "pixel":
                Cells(c, path, 1.6f, false);
                break;
            case "dots":
                Cells(c, path, 2.0f, true);
                break;
            case "ink":
            {
                // A brush stroke: rough edges, solid black, a white rim so it shows on dark windows.
                using var rough = SKPathEffect.CreateDiscrete(1.4f, 0.32f, 7);
                using (var rim = new SKPaint { IsAntialias = true, Color = SKColors.White, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = 2.2f, StrokeJoin = SKStrokeJoin.Round, PathEffect = rough })
                    c.DrawPath(path, rim);
                using (var f = new SKPaint { IsAntialias = true, Color = new SKColor(12, 12, 14), Style = SKPaintStyle.StrokeAndFill, StrokeWidth = 0.6f, StrokeJoin = SKStrokeJoin.Round, PathEffect = rough })
                    c.DrawPath(path, f);
                break;
            }
            case "blueprint":
            {
                using (var rim = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(170), Style = SKPaintStyle.Stroke, StrokeWidth = 2.6f, StrokeJoin = SKStrokeJoin.Round })
                    c.DrawPath(path, rim);
                using (var f = new SKPaint { IsAntialias = true, Color = Blue.WithAlpha(60) }) c.DrawPath(path, f);
                using (var s = new SKPaint { IsAntialias = true, Color = Blue, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, StrokeJoin = SKStrokeJoin.Round })
                    c.DrawPath(path, s);
                break;
            }
            case "feather":
            {
                // Cream paper inked in dark brown, like the quill's.
                using (var ink = new SKPaint { IsAntialias = true, Color = Quill, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = 1.8f, StrokeJoin = SKStrokeJoin.Round }) c.DrawPath(path, ink);
                using (var f = new SKPaint { IsAntialias = true, Color = Cream }) c.DrawPath(path, f);
                break;
            }
            default: // plane: folded white paper
            {
                using (var s = new SKPaint { IsAntialias = true, Color = new SKColor(34, 34, 40), Style = SKPaintStyle.StrokeAndFill, StrokeWidth = 1.8f, StrokeJoin = SKStrokeJoin.Round }) c.DrawPath(path, s);
                using (var f = new SKPaint { IsAntialias = true, Color = SKColors.White }) c.DrawPath(path, f);
                break;
            }
        }
    }

    /// <summary>A shape set on a grid: Pixel as white squares with a black outline, Dot matrix as red LED dots.</summary>
    private static void Cells(SKCanvas c, SKPath path, float cell, bool dots)
    {
        int n = (int)Math.Ceiling(32 / cell) + 1;
        var on = new bool[n + 2, n + 2];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                on[x + 1, y + 1] = path.Contains((x + 0.5f) * cell, (y + 0.5f) * cell);
        using var p = new SKPaint { IsAntialias = dots };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float px = x * cell, py = y * cell;
                if (dots)
                {
                    if (!on[x + 1, y + 1]) continue;
                    p.Color = new SKColor(20, 6, 8, 200);
                    c.DrawCircle(px + cell / 2, py + cell / 2, cell * 0.62f, p);
                    p.Color = Red;
                    c.DrawCircle(px + cell / 2, py + cell / 2, cell * 0.44f, p);
                    continue;
                }
                bool inside = on[x + 1, y + 1];
                bool edge = !inside && (on[x, y + 1] || on[x + 2, y + 1] || on[x + 1, y] || on[x + 1, y + 2]);
                if (!inside && !edge) continue;
                p.Color = inside ? SKColors.White : new SKColor(10, 10, 12);
                c.DrawRect(px, py, cell, cell, p);
            }
    }

    /// <summary>The busy ring, in each skin's way.</summary>
    private static void Spinner(SKCanvas c, string skin, float cx, float cy, float r, float w, float spin, bool small)
    {
        float Rad(float deg) => deg * MathF.PI / 180;
        using var p = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round };
        switch (skin)
        {
            case "glass":
            {
                p.Style = SKPaintStyle.Stroke;
                p.StrokeWidth = w + 1.4f; p.Color = new SKColor(20, 30, 50, 90); c.DrawCircle(cx, cy, r, p);
                p.StrokeWidth = w; p.Color = new SKColor(255, 255, 255, 110); c.DrawCircle(cx, cy, r, p);
                using var arc = new SKPath();
                arc.AddArc(SKRect.Create(cx - r, cy - r, 2 * r, 2 * r), spin - 90, 110);
                p.Color = SKColors.White; c.DrawPath(arc, p);
                break;
            }
            case "pixel":
            case "dots":
            {
                int n = small ? 8 : 10, lead = (int)(spin / 360 * n) % n;
                float cell = small ? 2.2f : 3.0f;
                for (int i = 0; i < n; i++)
                {
                    float ang = Rad(i * 360f / n - 90);
                    float x = cx + r * MathF.Cos(ang), y = cy + r * MathF.Sin(ang);
                    int age = (lead - i + n) % n;
                    float k = age == 0 ? 1 : Math.Max(0.15f, 1 - age / (float)n * 1.3f);
                    if (skin == "dots")
                    {
                        p.Color = new SKColor(20, 6, 8, 200); c.DrawCircle(x, y, cell * 0.62f, p);
                        p.Color = Red.WithAlpha((byte)(255 * k)); c.DrawCircle(x, y, cell * 0.46f, p);
                    }
                    else
                    {
                        x = MathF.Round(x - cell / 2); y = MathF.Round(y - cell / 2);
                        p.IsAntialias = false;
                        p.Color = new SKColor(10, 10, 12); c.DrawRect(x - 0.8f, y - 0.8f, cell + 1.6f, cell + 1.6f, p);
                        p.Color = age == 0 ? SKColors.White : new SKColor(90, 200, 255).WithAlpha((byte)(255 * k)); c.DrawRect(x, y, cell, cell, p);
                    }
                }
                break;
            }
            case "ink":
            {
                // A brush swirl: thick where it is fresh, thinning to a dry tail.
                for (int i = 0; i < 64; i++)
                {
                    float k = i / 63f, ang = Rad(spin - 90 - k * 250);
                    p.Color = SKColors.White; c.DrawCircle(cx + r * MathF.Cos(ang), cy + r * MathF.Sin(ang), (w * 0.62f) * (1 - k * 0.75f) + 0.8f, p);
                }
                for (int i = 0; i < 64; i++)
                {
                    float k = i / 63f, ang = Rad(spin - 90 - k * 250);
                    p.Color = new SKColor(12, 12, 14); c.DrawCircle(cx + r * MathF.Cos(ang), cy + r * MathF.Sin(ang), (w * 0.62f) * (1 - k * 0.75f), p);
                }
                break;
            }
            case "blueprint":
            {
                p.Style = SKPaintStyle.Stroke;
                p.StrokeWidth = 2.2f; p.Color = SKColors.White.WithAlpha(150); c.DrawCircle(cx, cy, r, p);
                p.StrokeWidth = 0.9f; p.Color = Blue;
                using (var dash = SKPathEffect.CreateDash(new[] { 1.6f, 1.8f }, 0)) { p.PathEffect = dash; c.DrawCircle(cx, cy, r, p); p.PathEffect = null; }
                float ang = Rad(spin - 90), ex = cx + r * MathF.Cos(ang), ey = cy + r * MathF.Sin(ang);
                p.StrokeWidth = 2.6f; p.Color = SKColors.White.WithAlpha(150); c.DrawLine(cx, cy, ex, ey, p);
                p.StrokeWidth = 1.3f; p.Color = Blue; c.DrawLine(cx, cy, ex, ey, p);
                if (!small) { p.StrokeWidth = 0.8f; c.DrawLine(cx - 4, cy, cx + 4, cy, p); c.DrawLine(cx, cy - 4, cx, cy + 4, p); }
                p.Style = SKPaintStyle.Fill; c.DrawCircle(ex, ey, small ? 1.3f : 2.0f, p);
                break;
            }
            case "feather":
            {
                // The quill writing a circle: an inked trail, the feather at its head.
                using (var trail = new SKPath())
                {
                    trail.AddArc(SKRect.Create(cx - r, cy - r, 2 * r, 2 * r), spin - 90 - 200, 200);
                    p.Style = SKPaintStyle.Stroke; p.StrokeWidth = small ? 2.6f : 3.2f; p.Color = SKColors.White.WithAlpha(170); c.DrawPath(trail, p);
                    p.StrokeWidth = small ? 1.2f : 1.6f; p.Color = Quill; c.DrawPath(trail, p);
                    p.Style = SKPaintStyle.Fill;
                }
                if (small) { p.Color = Quill; float a = Rad(spin - 90); c.DrawCircle(cx + r * MathF.Cos(a), cy + r * MathF.Sin(a), 1.6f, p); break; }
                float head = Rad(spin - 90);
                c.Save();
                c.Translate(cx + r * MathF.Cos(head), cy + r * MathF.Sin(head));
                c.RotateDegrees(spin + 135);
                c.Scale(0.5f);
                c.Translate(-2.4f, -2.4f);
                Feather(c);
                c.Restore();
                break;
            }
            default: // plane: a dotted flight path round, the plane at its head
            {
                using (var dash = SKPathEffect.CreateDash(new[] { 1.2f, 2.2f }, 0))
                using (var path = new SKPath())
                {
                    path.AddArc(SKRect.Create(cx - r, cy - r, 2 * r, 2 * r), spin - 90 - 220, 220);
                    p.Style = SKPaintStyle.Stroke; p.StrokeWidth = 2.6f; p.Color = SKColors.White.WithAlpha(170); c.DrawPath(path, p);
                    p.PathEffect = dash; p.StrokeWidth = 1.3f; p.Color = new SKColor(34, 34, 40); c.DrawPath(path, p);
                    p.PathEffect = null; p.Style = SKPaintStyle.Fill;
                }
                float head = Rad(spin - 90);
                c.Save();
                c.Translate(cx + r * MathF.Cos(head), cy + r * MathF.Sin(head));
                // Flying along the circle (clockwise), nose first.
                c.RotateDegrees(spin + 90 + 135 + 180);
                c.Scale(small ? 0.32f : 0.45f);
                c.Translate(-2.4f, -2.4f);
                Plane(c);
                c.Restore();
                break;
            }
        }
    }

    /// <summary>A folded paper plane, its nose at (2.4, 2.4), flying down-right away from the tip.</summary>
    private static void Plane(SKCanvas c)
    {
        using var top = new SKPath();
        top.MoveTo(2.4f, 2.4f); top.LineTo(27.0f, 15.0f); top.LineTo(11.0f, 15.6f); top.Close();
        using var under = new SKPath();
        under.MoveTo(11.0f, 15.6f); under.LineTo(27.0f, 15.0f); under.LineTo(13.2f, 27.0f); under.Close();
        using var keel = new SKPath();
        keel.MoveTo(2.4f, 2.4f); keel.LineTo(11.0f, 15.6f); keel.LineTo(15.4f, 19.4f); keel.Close();
        using var ink = new SKPaint { IsAntialias = true, Color = new SKColor(34, 34, 40), Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, StrokeJoin = SKStrokeJoin.Round };
        using var halo = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(170), Style = SKPaintStyle.Stroke, StrokeWidth = 2.8f, StrokeJoin = SKStrokeJoin.Round };
        foreach (var part in new[] { top, under, keel }) c.DrawPath(part, halo);
        using (var f = new SKPaint { IsAntialias = true, Color = new SKColor(206, 208, 216) }) { c.DrawPath(under, f); c.DrawPath(under, ink); }
        using (var f = new SKPaint { IsAntialias = true, Color = new SKColor(232, 233, 238) }) { c.DrawPath(keel, f); c.DrawPath(keel, ink); }
        using (var f = new SKPaint { IsAntialias = true, Color = SKColors.White }) { c.DrawPath(top, f); c.DrawPath(top, ink); }
    }

    /// <summary>A quill, its inked nib at (2.4, 2.4).</summary>
    private static void Feather(SKCanvas c)
    {
        using var vane = new SKPath();
        vane.MoveTo(5.0f, 5.0f); vane.CubicTo(15.0f, 5.4f, 25.0f, 12.0f, 26.6f, 24.6f);
        vane.CubicTo(18.4f, 23.4f, 6.4f, 16.0f, 5.0f, 5.0f); vane.Close();
        using var halo = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(160), Style = SKPaintStyle.Stroke, StrokeWidth = 2.8f, StrokeJoin = SKStrokeJoin.Round };
        c.DrawPath(vane, halo);
        using (var f = new SKPaint { IsAntialias = true, Color = Cream }) c.DrawPath(vane, f);
        using var ink = new SKPaint { IsAntialias = true, Color = Quill, Style = SKPaintStyle.Stroke, StrokeWidth = 1.0f, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round };
        c.DrawPath(vane, ink);
        // The barbs, angled back from the shaft on both sides.
        ink.StrokeWidth = 0.6f;
        for (int i = 0; i < 6; i++)
        {
            float t = 8.0f + i * 3.0f;
            c.DrawLine(t, t, t - 2.4f, t + 3.2f, ink);
            c.DrawLine(t, t, t + 3.2f, t - 2.4f, ink);
        }
        // The shaft, running past the vane into the hollow end, and the dark nib.
        ink.StrokeWidth = 1.2f;
        c.DrawLine(4.0f, 4.0f, 29.0f, 29.0f, ink);
        using var nib = new SKPath();
        nib.MoveTo(2.4f, 2.4f); nib.LineTo(6.6f, 4.4f); nib.LineTo(4.4f, 6.6f); nib.Close();
        using (var n = new SKPaint { IsAntialias = true, Color = new SKColor(20, 18, 16) }) c.DrawPath(nib, n);
    }

    /// <summary>Blueprint's arrow: a dimension line along its height and a ring round the hotspot.</summary>
    private static void Measure(SKCanvas c)
    {
        using var p = new SKPaint { IsAntialias = true, Color = Blue, Style = SKPaintStyle.Stroke, StrokeWidth = 0.7f };
        c.DrawLine(24.0f, 2.6f, 24.0f, 26.6f, p);
        c.DrawLine(22.4f, 2.6f, 25.6f, 2.6f, p);
        c.DrawLine(22.4f, 26.6f, 25.6f, 26.6f, p);
        c.DrawLine(19.0f, 16.2f, 22.0f, 16.2f, p);
        c.DrawCircle(3.0f, 2.6f, 1.8f, p);
        using var font = new SKFont(SKTypeface.FromFamilyName("Consolas"), 4.6f);
        using var t = new SKPaint { IsAntialias = true, Color = Blue };
        c.Save(); c.RotateDegrees(-90, 27.8f, 15); c.DrawText("24", 27.8f, 15, SKTextAlign.Center, font, t); c.Restore();
    }

    /// <summary>Ink's arrow: a few drops flicked off its tail.</summary>
    private static void Splatter(SKCanvas c)
    {
        using var p = new SKPaint { IsAntialias = true };
        foreach (var (x, y, r) in new[] { (19.6f, 21.4f, 1.3f), (17.4f, 28.6f, 0.9f), (22.6f, 24.6f, 0.7f), (21.0f, 18.4f, 0.55f) })
        {
            p.Color = SKColors.White; c.DrawCircle(x, y, r + 0.7f, p);
            p.Color = new SKColor(12, 12, 14); c.DrawCircle(x, y, r, p);
        }
    }
}
