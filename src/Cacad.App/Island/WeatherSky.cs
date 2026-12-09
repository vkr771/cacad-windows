using SkiaSharp;

namespace Cacad;

/// <summary>The sky behind the weather card, as it is outside: its colour by the hour and the weather, with a turning
/// sun or a moon and stars, drifting clouds, rain, snow, lightning or fog. Card DIPs, (0, 0) top-left.</summary>
internal static class WeatherSky
{
    public static void Draw(SKCanvas c, float w, float h, float a, double t, WeatherService.Now now)
    {
        int code = now.Code;
        bool rain = WeatherService.Rainy(code), snow = WeatherService.Snowy(code), fog = code is 45 or 48, storm = code >= 95;
        float cloud = code switch { 0 => 0, 1 => 0.2f, 2 => 0.5f, _ => 1 };
        var area = new SKRect(-12, -6, w + 12, h + 6);

        // The gradient.
        var (top, bottom) = Colors(now, rain, snow, fog, storm, cloud);
        using (var sh = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(w * 0.15f, h), new[] { top.WithAlpha(G.A(0.95f * a)), bottom.WithAlpha(G.A(0.95f * a)) }, null, SKShaderTileMode.Clamp))
        using (var p = new SKPaint { Shader = sh })
            c.DrawRect(area, p);

        var at = new SKPoint(w - 42, 13);   // the top right corner, clear of the figures
        if (cloud < 1)
        {
            if (now.Day) Sun(c, at, a * (1 - cloud * 0.5f), t);
            else { Stars(c, w, h, a * (1 - cloud * 0.7f), t); Moon(c, at, a * (1 - cloud * 0.5f)); }
        }
        if (cloud > 0 && !fog) Clouds(c, w, a * (0.35f + 0.45f * cloud), t, (int)(2 + cloud * 4), now.Day ? rain || storm ? new SKColor(150, 162, 182) : SKColors.White : new SKColor(120, 132, 170), now.Wind);
        if (fog) Fog(c, w, h, a, t);
        if (rain) Rain(c, w, h, a, t, code is 65 or 67 or 81 or 82 or >= 95 ? 70 : code is >= 51 and <= 57 ? 24 : 44, now.Wind);
        if (snow) Snow(c, w, h, a, t, code is 75 or 86 ? 60 : 36);
        if (storm) Lightning(c, w, a, t);

        // Darker toward the foot, so the figures read on any sky.
        using (var sh = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, h), new[] { G.Black(0.22f * a), G.Black(0.2f * a), G.Black(0.46f * a) }, new[] { 0f, 0.45f, 1f }, SKShaderTileMode.Clamp))
        using (var p = new SKPaint { Shader = sh })
            c.DrawRect(area, p);
    }

    private static (SKColor, SKColor) Colors(WeatherService.Now now, bool rain, bool snow, bool fog, bool storm, float cloud)
    {
        if (!now.Day)
            return storm ? (new(28, 26, 48), new(12, 14, 26)) : rain ? (new(26, 36, 62), new(14, 20, 36)) : cloud >= 1 ? (new(34, 40, 66), new(18, 22, 40)) : (new(16, 24, 66), new(44, 38, 92));
        if (storm) return (new(54, 58, 84), new(34, 40, 60));
        if (rain) return (new(70, 96, 132), new(52, 70, 98));
        if (snow) return (new(150, 172, 206), new(112, 134, 174));
        if (fog) return (new(128, 138, 152), new(96, 106, 122));
        // Near sunrise and sunset the sky warms up.
        var t = DateTime.Now;
        double near = now.Sunrise == default ? 99 : Math.Min(Math.Abs((t - now.Sunrise).TotalMinutes), Math.Abs((t - now.Sunset).TotalMinutes));
        if (near < 50 && cloud < 1) return (new(82, 92, 170), new(240, 136, 88));
        return cloud >= 1 ? (new(110, 130, 160), new(84, 102, 134)) : (new(38, 116, 214), new(112, 184, 240));
    }

    private static void Sun(SKCanvas c, SKPoint at, float a, double t)
    {
        using (var sh = SKShader.CreateRadialGradient(at, 130, new[] { new SKColor(255, 232, 160, G.A(0.75f * a)), new SKColor(255, 210, 110, G.A(0.22f * a)), new SKColor(255, 210, 110, 0) }, new[] { 0f, 0.35f, 1f }, SKShaderTileMode.Clamp))
        using (var p = new SKPaint { Shader = sh }) c.DrawCircle(at, 130, p);
        // Slow rays.
        c.Save();
        c.RotateDegrees((float)(t * 4 % 360), at.X, at.Y);
        for (int i = 0; i < 12; i++)
        {
            float len = 78 + 18 * MathF.Sin((float)t * 0.7f + i * 1.9f);
            using var ray = new SKPath();
            ray.MoveTo(at.X - 4, at.Y - 24);
            ray.LineTo(at.X + 4, at.Y - 24);
            ray.LineTo(at.X + 9, at.Y - len);
            ray.LineTo(at.X - 9, at.Y - len);
            ray.Close();
            using var sh = SKShader.CreateLinearGradient(new SKPoint(0, at.Y - 24), new SKPoint(0, at.Y - len), new[] { new SKColor(255, 240, 190, G.A(0.2f * a)), new SKColor(255, 240, 190, 0) }, null, SKShaderTileMode.Clamp);
            using var p = new SKPaint { IsAntialias = true, Shader = sh };
            c.DrawPath(ray, p);
            c.RotateDegrees(30, at.X, at.Y);
        }
        c.Restore();
        G.Circle(c, at.X, at.Y, 17, new SKColor(255, 244, 205, G.A(0.95f * a)));
    }

    private static void Moon(SKCanvas c, SKPoint at, float a)
    {
        using (var sh = SKShader.CreateRadialGradient(at, 80, new[] { new SKColor(200, 214, 255, G.A(0.35f * a)), new SKColor(200, 214, 255, 0) }, null, SKShaderTileMode.Clamp))
        using (var p = new SKPaint { Shader = sh }) c.DrawCircle(at, 80, p);
        G.Circle(c, at.X, at.Y, 16, new SKColor(240, 240, 226, G.A(0.95f * a)));
        foreach (var (x, y, r) in new[] { (-5f, -4f, 3.4f), (5f, 3f, 2.6f), (-2f, 7f, 1.9f), (6f, -7f, 1.5f) })
            G.Circle(c, at.X + x, at.Y + y, r, new SKColor(206, 208, 206, G.A(0.8f * a)));
    }

    private static void Stars(SKCanvas c, float w, float h, float a, double t)
    {
        for (int i = 0; i < 46; i++)
        {
            float tw = 0.35f + 0.65f * MathF.Abs(MathF.Sin((float)t * (0.5f + Rnd(i, 3)) + i));
            G.Circle(c, Rnd(i, 1) * w, Rnd(i, 2) * h * 0.75f, 0.5f + 0.8f * Rnd(i, 4), G.White(0.8f * tw * a));
        }
        // A shooting star now and then.
        double k = t % 14;
        if (k < 0.7)
        {
            float q = (float)(k / 0.7), x = w * (0.2f + 0.5f * Rnd((int)(t / 14), 9)) + q * 90, y = 24 + q * 38;
            using var sh = SKShader.CreateLinearGradient(new SKPoint(x - 34, y - 14), new SKPoint(x, y), new[] { G.White(0), G.White(0.9f * (1 - q) * a) }, null, SKShaderTileMode.Clamp);
            using var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f, Shader = sh };
            c.DrawLine(x - 34, y - 14, x, y, p);
        }
    }

    private static void Clouds(SKCanvas c, float w, float a, double t, int n, SKColor col, double wind)
    {
        using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 7);
        using var p = new SKPaint { IsAntialias = true, MaskFilter = blur };
        float speed = 3 + (float)Math.Min(40, wind) * 0.25f;
        for (int i = 0; i < n; i++)
        {
            float s = 0.7f + 0.7f * Rnd(i, 5), full = w + 220;
            float x = (float)((Rnd(i, 6) * full + t * speed * (0.6 + 0.6 * Rnd(i, 7))) % full) - 110, y = 14 + Rnd(i, 8) * 74;
            p.Color = col.WithAlpha(G.A(0.34f * a * (0.6f + 0.4f * Rnd(i, 9))));
            foreach (var (dx, dy, r) in new[] { (-34f, 6f, 18f), (-10f, -5f, 25f), (18f, -1f, 21f), (40f, 8f, 15f), (4f, 10f, 22f) })
                c.DrawOval(x + dx * s, y + dy * s, r * 1.25f * s, r * 0.8f * s, p);
        }
    }

    private static void Rain(SKCanvas c, float w, float h, float a, double t, int n, double wind)
    {
        float lean = (float)Math.Min(40, wind) * 0.12f + 1.5f;
        using var p = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round };
        for (int i = 0; i < n; i++)
        {
            float depth = 0.5f + 0.5f * Rnd(i, 11), len = 9 + 9 * depth;
            float y = (float)((Rnd(i, 12) * 260 + t * (240 + 220 * depth)) % (h + 40)) - 20;
            float x = Rnd(i, 13) * (w + 60) - 30 + lean * y * 0.12f;
            p.StrokeWidth = 0.7f + 0.7f * depth;
            p.Color = new SKColor(205, 226, 255, G.A(0.4f * depth * a));
            c.DrawLine(x, y, x + lean * 0.8f, y + len, p);
        }
    }

    private static void Snow(SKCanvas c, float w, float h, float a, double t, int n)
    {
        for (int i = 0; i < n; i++)
        {
            float depth = 0.4f + 0.6f * Rnd(i, 14);
            float y = (float)((Rnd(i, 15) * 260 + t * (14 + 22 * depth)) % (h + 20)) - 10;
            float x = Rnd(i, 16) * w + 12 * MathF.Sin((float)t * (0.4f + 0.6f * Rnd(i, 17)) + i);
            G.Circle(c, x, y, 0.9f + 1.5f * depth, G.White(0.85f * depth * a));
        }
    }

    private static void Fog(SKCanvas c, float w, float h, float a, double t)
    {
        using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 11);
        using var p = new SKPaint { IsAntialias = true, MaskFilter = blur };
        for (int i = 0; i < 6; i++)
        {
            p.Color = G.White(0.17f * a);
            c.DrawOval(w / 2 + MathF.Sin((float)t * 0.18f + i * 1.7f) * w * 0.3f, 20 + i * h / 6, w * 0.5f, 12, p);
        }
    }

    private static void Lightning(SKCanvas c, float w, float a, double t)
    {
        const double every = 6.5;
        double k = t % every;
        if (k > 0.5) return;
        // Two quick flashes, with a bolt on the first.
        float flash = k < 0.12 ? 1 - (float)(k / 0.12) : k is > 0.2 and < 0.34 ? 0.6f * (1 - (float)((k - 0.2) / 0.14)) : 0;
        if (flash > 0) using (var p = new SKPaint { Color = G.White(0.3f * flash * a) }) c.DrawRect(-12, -6, w + 24, 240, p);
        if (k > 0.3) return;
        int seed = (int)(t / every);
        float x = w * (0.25f + 0.5f * Rnd(seed, 21)), y = 24;
        using var bolt = new SKPath();
        bolt.MoveTo(x, y);
        for (int i = 0; i < 6; i++) bolt.LineTo(x += (Rnd(seed * 7 + i, 22) - 0.5f) * 30, y += 14);
        using var glow = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5, Color = new SKColor(190, 205, 255, G.A(0.4f * a)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4) };
        using var core = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, Color = G.White(0.95f * a) };
        c.DrawPath(bolt, glow);
        c.DrawPath(bolt, core);
    }

    /// <summary>The same 0..1 for the same pair every time, so each drop, star and cloud keeps its place.</summary>
    private static float Rnd(int i, int salt)
    {
        uint x = (uint)(i * 374761393 + salt * 668265263);
        x = (x ^ (x >> 13)) * 1274126177;
        return ((x ^ (x >> 16)) & 0xFFFFFF) / (float)0x1000000;
    }
}
