using SkiaSharp;

namespace Cacad;

/// <summary>The Album surface: the island is painted from the cover of the song playing, blurred into soft colour
/// that drifts slowly, dimmed so text stays readable, and crossfading when the song changes. The accent (progress
/// bar, clock details) is the cover's strongest colour. With nothing playing it rests as a quiet graphite.</summary>
public static class AlbumSurface
{
    public static MediaService? Media;

    private static readonly SKColor Rest = new(0xFF16161A);
    private static AlbumArt? _art;           // the art the current image was made from (not owned)
    private static SKImage? _now, _before;   // blurred covers (owned)
    private static double _fadeFrom = -9;
    private static SKColor _accent = SKColors.White;

    public const double Crossfade = 0.9;

    public static Theme Theme()
    {
        var accent = Media?.Art?.Strong ?? SKColors.White;
        return new Theme("album", "Album", Rest, new SKColor(255, 255, 255, 0x30), accent, "wave", Surface: "album");
    }

    /// <summary>The accent changed since the theme was made (a new song): the island remakes its theme.</summary>
    public static bool AccentChanged(Theme t) => t.Surface == "album" && t.Accent != (Media?.Art?.Strong ?? SKColors.White);

    /// <summary>Frames while crossfading; otherwise slow, just enough for the drift.</summary>
    public static double Interval(double time) => time - _fadeFrom < Crossfade + 0.15 ? CX2.Pace(1 / 30.0, 1 / 20.0) : CX2.Material(1 / 12.0);

    private static void Follow(double time)
    {
        var art = Media?.HasSession == true ? Media.Art : null;
        if (ReferenceEquals(art, _art)) return;
        _art = art;
        _before?.Dispose();
        _before = _now;
        _now = art == null ? null : Blur(art.Image);
        _fadeFrom = time;
    }

    /// <summary>The cover shrunk, blurred and saturated into a small image; stretched over the island it is soft colour.</summary>
    private static SKImage? Blur(SKImage src)
    {
        try
        {
            const int size = 48;
            using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var p = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(4, 4, SKShaderTileMode.Clamp), ColorFilter = G.Saturation(1.5f) };
            surface.Canvas.Clear(Rest);
            surface.Canvas.DrawImage(src, SKRect.Create(-6, -6, size + 12, size + 12), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
            return surface.Snapshot().ToRasterImage(true);
        }
        catch { return null; }
    }

    /// <summary>Paints the surface into the island (DIPs: x = 0 at the centre, y from 0 down), already clipped.</summary>
    public static void Draw(SKCanvas c, float w, float h, double time, float open)
    {
        Follow(time);
        var r = SKRect.Create(-w / 2, 0, w, h);
        using (var p = new SKPaint { Color = Rest }) c.DrawRect(r, p);
        float k = (float)Math.Clamp((time - _fadeFrom) / Crossfade, 0, 1);
        k = k * k * (3 - 2 * k);
        if (k < 1 && _before != null) Layer(c, _before, r, time, 1 - k);
        if (_now != null) Layer(c, _now, r, time, k);
        else if (_before == null || k >= 1) return;

        Dim(c, r, h, open);
    }

    /// <summary>How it looks with the song that's on; with none, with a made-up cover.</summary>
    public static void Preview(SKCanvas c, float w, float h)
    {
        var r = SKRect.Create(-w / 2, 0, w, h);
        var art = Media?.HasSession == true ? Media.Art : null;
        using var img = art != null ? Blur(art.Image) : MadeUp();
        if (img != null) Layer(c, img, r, 8, 1);
        Dim(c, r, h, 0);
    }

    private static SKImage? MadeUp()
    {
        using var s = SKSurface.Create(new SKImageInfo(48, 48, SKColorType.Bgra8888, SKAlphaType.Premul));
        s.Canvas.Clear(new SKColor(52, 60, 150));
        using var p = new SKPaint { IsAntialias = true, Color = new SKColor(236, 84, 128) };
        s.Canvas.DrawCircle(10, 18, 13, p);
        p.Color = new SKColor(255, 166, 92);
        s.Canvas.DrawCircle(24, 30, 8, p);
        p.Color = new SKColor(60, 180, 210);
        s.Canvas.DrawCircle(42, 20, 10, p);
        using var cover = s.Snapshot();
        return Blur(cover);
    }

    /// <summary>More on the card (more text on it), and a little more towards the bottom.</summary>
    private static void Dim(SKCanvas c, SKRect r, float h, float open)
    {
        using (var shade = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, Math.Max(h, 1)),
                   new[] { G.Black(0.36f + 0.14f * open), G.Black(0.5f + 0.18f * open) }, null, SKShaderTileMode.Clamp))
        using (var p = new SKPaint { Shader = shade })
            c.DrawRect(r, p);
    }

    private static void Layer(SKCanvas c, SKImage img, SKRect r, double time, float alpha)
    {
        if (alpha <= 0.003f) return;
        time = CX2.SurfaceTime(time);
        // Cover the island with room to drift: a slow wander and a gentle breathing scale.
        float side = Math.Max(r.Width, r.Height) * 1.35f * (1 + 0.04f * MathF.Sin((float)time * 0.13f));
        float dx = MathF.Sin((float)time * 0.071f) * r.Width * 0.12f, dy = MathF.Cos((float)time * 0.053f) * side * 0.06f;
        var dest = SKRect.Create(r.MidX - side / 2 + dx, r.MidY - side / 2 + dy, side, side);
        using var p = new SKPaint { Color = SKColors.White.WithAlpha(G.A(alpha)) };
        c.DrawImage(img, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), p);
    }
}
