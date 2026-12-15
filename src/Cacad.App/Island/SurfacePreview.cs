using SkiaSharp;

namespace Cacad;

/// <summary>A surface as a small picture for Settings: the real material, drawn by the code that draws it on the
/// island, with a clock and a visualizer on it the way the pill has them. The glass ones lie over a little landscape, so
/// there is something to see through them.</summary>
public static class SurfacePreview
{
    /// <summary>It moves on the island, so it may move here too.</summary>
    public static bool Moves(Theme t) => t.Surface is not (null or "custom" or "album") && !CX2.Balanced;

    /// <summary>Draws it over the whole canvas (pixels, corners left transparent).</summary>
    public static void Draw(SKCanvas c, Theme t, int w, int h, float scale, double time)
    {
        c.Clear(SKColors.Transparent);
        float rad = 10 * scale;
        var all = SKRect.Create(0, 0, w, h);
        c.Save();
        using (var round = new SKRoundRect(all, rad)) c.ClipRoundRect(round, SKClipOperation.Intersect, true);
        if (t.IsGlass) Glass(c, t, w, h, scale);
        else
        {
            using (var p = new SKPaint { Color = t.Fill }) c.DrawRect(all, p);
            if (t.Surface != null)
            {
                // The island from further off, so its whole pattern fits; the characters of ASCII need to stay legible.
                float zoom = t.Surface is "ascii" ? 0.8f : 0.55f;
                Surfaces.Still(c, t, w, h, scale, zoom, time);
            }
            using var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2 * scale, Color = t.Surface == null ? G.White(0.16f) : t.Edge };
            c.DrawRoundRect(all, rad, rad, edge);
        }
        c.Restore();
        Content(c, t, w, h, scale, time);
    }

    /// <summary>The time, and the visualizer's bars in the surface's accent.</summary>
    private static void Content(SKCanvas c, Theme t, int w, int h, float scale, double time)
    {
        float mid = h / 2f, inset = (t.IsGlass ? 21 : 13) * scale;
        using var font = Fonts.Title(12.5f * scale);
        font.Subpixel = true;
        using var p = new SKPaint { IsAntialias = true, Color = SKColors.White };
        c.DrawText("9:41", inset, mid + font.Metrics.CapHeight / 2, SKTextAlign.Left, font, p);
        p.Color = t.Accent;
        float bw = 2.4f * scale, step = 4.4f * scale, x = w - inset - 3 * step - bw;
        ReadOnlySpan<float> tall = stackalloc[] { 6f, 12f, 8.5f, 4.5f };
        for (int i = 0; i < 4; i++)
        {
            float b = (tall[i] + (Moves(t) ? 2.5f * MathF.Sin((float)time * (3.1f + i * 0.7f) + i * 1.9f) : 0)) * scale;
            c.DrawRoundRect(SKRect.Create(x + i * step, mid - b / 2, bw, b), bw / 2, bw / 2, p);
        }
    }

    private static void Glass(SKCanvas c, Theme t, int w, int h, float scale)
    {
        var all = SKRect.Create(0, 0, w, h);
        var smooth = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
        using var behind = Scenery(w, h);
        c.DrawImage(behind, all, smooth);

        SKImage Blurred(float sigma, float saturation)
        {
            using var s = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var p = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp), ColorFilter = G.Saturation(saturation) };
            s.Canvas.DrawImage(behind, all, smooth, p);
            return s.Snapshot().ToRasterImage(true);
        }
        var pane = SKRect.Inflate(all, -9 * scale, -12 * scale);
        float r = Math.Min(pane.Height / 2, 14 * scale);
        using var heavy = Blurred(5 * scale, 1.35f);
        using var shape = new SKPath();
        shape.AddRoundRect(SKRect.Create(-pane.Width / 2, 0, pane.Width, pane.Height), r, r);   // the island's way: x = 0 in the middle

        SKImage? lens = null;
        var area = SKRect.Empty;
        if (t.Refract && CX2.Refract)
        {
            using var soft = Blurred(0.4f * scale, 1.45f);
            lens = PrismGlass.Lens(PrismGlass.For(t), heavy, soft, -1, pane, r, scale * 0.6f, w, h, out area);
        }
        c.Save();
        using (var round = new SKRoundRect(pane, r)) c.ClipRoundRect(round, SKClipOperation.Intersect, true);
        if (lens != null) { c.DrawImage(lens, area, smooth); lens.Dispose(); }
        else
        {
            c.DrawImage(heavy, all, smooth);
            using (var tint = new SKPaint { Color = new SKColor(14, 16, 22, 70) }) c.DrawRect(pane, tint);
            using var sheen = SKShader.CreateLinearGradient(new SKPoint(0, pane.Top), new SKPoint(0, pane.Bottom),
                new[] { G.White(0.18f), G.White(0.05f), G.White(0), G.White(0.07f) }, new[] { 0f, 0.35f, 0.72f, 1f }, SKShaderTileMode.Clamp);
            using var sp = new SKPaint { Shader = sheen };
            c.DrawRect(pane, sp);
        }
        c.Translate(pane.MidX, pane.Top);
        if (t.Refract && CX2.Refract) PrismGlass.DrawRim(c, PrismGlass.For(t), shape, pane.Width, pane.Height, false);
        else
        {
            using var sh = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, pane.Height),
                new[] { G.White(0.55f), G.White(0.16f), G.White(0.32f) }, new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp);
            using var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2, Shader = sh };
            c.DrawPath(shape, edge);
        }
        c.Restore();
    }

    /// <summary>Dusk over hills: colour for the frost, and edges for the lenses to bend.</summary>
    private static SKImage Scenery(int w, int h)
    {
        using var s = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        var c = s.Canvas;
        using var p = new SKPaint { IsAntialias = true };
        using (var sky = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, h), new[] { new SKColor(46, 92, 190), new SKColor(150, 110, 196), new SKColor(255, 160, 122) }, new[] { 0f, 0.5f, 0.85f }, SKShaderTileMode.Clamp))
        {
            p.Shader = sky;
            c.DrawRect(0, 0, w, h, p);
            p.Shader = null;
        }
        p.Color = new SKColor(255, 226, 168);
        c.DrawCircle(w * 0.66f, h * 0.4f, h * 0.2f, p);
        void Hill(float left, float top, float right, SKColor col)
        {
            using var hill = new SKPath();
            hill.MoveTo(0, h);
            hill.LineTo(0, h * left);
            hill.CubicTo(w * 0.3f, h * (top - 0.2f), w * 0.55f, h * (top + 0.35f), w, h * right);
            hill.LineTo(w, h);
            hill.Close();
            p.Color = col;
            c.DrawPath(hill, p);
        }
        Hill(0.62f, 0.5f, 0.52f, new SKColor(120, 74, 150));
        Hill(0.86f, 0.74f, 0.7f, new SKColor(52, 38, 92));
        return s.Snapshot().ToRasterImage(true);
    }
}
