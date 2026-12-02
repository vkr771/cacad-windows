using SkiaSharp;

namespace Cacad;

/// <summary>Album covers that move. Players only hand Windows a still image (Apple Music's motion covers and Spotify's
/// Canvas videos never leave their apps), so the motion is made here from the still:
///  - Alive: the cover drifts and breathes slowly inside its frame, with a soft light passing over it now and then,
///    like a motion cover.
///  - Beat: the cover bumps with the bass of what the PC is actually playing (the visualizer's loopback).
///  - Vinyl: the cover becomes a record label on a spinning disc, grooves and all.
/// Everything eases to rest while the music is paused. One instance per place a cover is drawn (it keeps the spin).</summary>
public sealed class CoverMotion
{
    public static readonly (string id, string name)[] Styles =
    {
        ("still", "Still"), ("alive", "Alive"), ("beat", "Beat"), ("vinyl", "Vinyl"),
    };

    private double _last, _clock;
    private float _spin, _bump, _vinylK;

    /// <summary>Whether a style moves (so its view keeps asking for frames while music plays).</summary>
    public static bool Moves(string style) => style is "alive" or "beat" or "vinyl";

    /// <param name="playK">0 paused .. 1 playing (eased); motion follows it.</param>
    /// <param name="bass">0..1, the low band of the sound playing (Beat).</param>
    public void Draw(SKCanvas c, SKImage img, SKRect r, float radius, float alpha, string style, double t, float playK, float bass)
    {
        float dt = (float)Math.Clamp(t - _last, 0, 0.1);
        _last = t;
        _clock += dt * playK;                               // the motion's own time stops while paused
        _vinylK = G.Ease(_vinylK, style == "vinyl" ? 1 : 0, 7, dt);
        if (_vinylK > 0.003f) { Vinyl(c, img, r, radius, alpha, dt, playK); return; }

        switch (style)
        {
            case "alive": Alive(c, img, r, radius, alpha, playK); break;
            case "beat": Beat(c, img, r, radius, alpha, dt, playK, bass); break;
            default: G.ImageCover(c, img, r, alpha, radius); break;
        }
    }

    private void Alive(SKCanvas c, SKImage img, SKRect r, float radius, float alpha, float playK)
    {
        float t = (float)_clock;
        c.Save();
        using (var clip = new SKRoundRect(r, radius)) c.ClipRoundRect(clip, antialias: true);
        // Zoomed in a little so the drift never shows an edge; the zoom itself breathes.
        float zoom = 1.10f + 0.05f * MathF.Sin(t * 0.37f) * playK;
        float dx = MathF.Sin(t * 0.23f) * r.Width * 0.035f * playK, dy = MathF.Cos(t * 0.19f) * r.Height * 0.035f * playK;
        float w = r.Width * zoom, h = r.Height * zoom;
        G.ImageCover(c, img, SKRect.Create(r.MidX - w / 2 + dx, r.MidY - h / 2 + dy, w, h), alpha);
        // Every ~7 s a soft band of light crosses it, corner to corner.
        float phase = (t % 7f) / 1.6f;
        if (phase < 1 && playK > 0.05f)
        {
            float x = r.Left - r.Width + phase * r.Width * 3;
            using var sweep = SKShader.CreateLinearGradient(new SKPoint(x - r.Width * 0.4f, r.Top), new SKPoint(x + r.Width * 0.4f, r.Bottom),
                new[] { SKColors.White.WithAlpha(0), SKColors.White.WithAlpha(G.A(0.22f * alpha * playK)), SKColors.White.WithAlpha(0) }, null, SKShaderTileMode.Clamp);
            using var p = new SKPaint { Shader = sweep, BlendMode = SKBlendMode.Plus };
            c.DrawRect(r, p);
        }
        c.Restore();
    }

    private void Beat(SKCanvas c, SKImage img, SKRect r, float radius, float alpha, float dt, float playK, float bass)
    {
        // Quick up, slower down, like a speaker cone.
        float target = Math.Clamp(bass * 1.6f, 0, 1) * playK;
        _bump = target > _bump ? _bump + (target - _bump) * Math.Min(1, dt * 30) : _bump + (target - _bump) * Math.Min(1, dt * 6);
        float s = 1 + 0.07f * _bump;
        c.Save();
        c.Translate(r.MidX, r.MidY);
        c.Scale(s);
        c.Translate(-r.MidX, -r.MidY);
        G.ImageCover(c, img, r, alpha, radius);
        // A flash of light on the hardest hits.
        if (_bump > 0.5f)
        {
            using var p = new SKPaint { Color = SKColors.White.WithAlpha(G.A((_bump - 0.5f) * 0.12f * alpha)), BlendMode = SKBlendMode.Plus, IsAntialias = true };
            c.DrawRoundRect(r, radius, radius, p);
        }
        c.Restore();
    }

    private void Vinyl(SKCanvas c, SKImage img, SKRect r, float radius, float alpha, float dt, float playK)
    {
        // A record at a lazy 20 rpm, spinning up and down with play and pause.
        _spin = (_spin + dt * 120f * playK) % 360f;
        float k = _vinylK, cx = r.MidX, cy = r.MidY, rad = Math.Min(r.Width, r.Height) / 2;
        // Morph from the square cover into the disc: the corners round off as it becomes vinyl.
        float corner = radius + (rad - radius) * k;
        c.Save();
        using (var clip = new SKRoundRect(r, corner)) c.ClipRoundRect(clip, antialias: true);
        // The disc.
        using (var disc = new SKPaint { IsAntialias = true, Color = new SKColor(16, 16, 18, G.A(alpha * k)) })
            c.DrawCircle(cx, cy, rad, disc);
        // Grooves: faint rings.
        using (var groove = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(0.5f, rad * 0.012f) })
            for (float g = rad * 0.6f; g < rad * 0.97f; g += rad * 0.055f)
            {
                groove.Color = SKColors.White.WithAlpha(G.A(0.06f * alpha * k));
                c.DrawCircle(cx, cy, g, groove);
            }
        // The label: the cover, turning.
        float label = rad * (1 - 0.45f * k);
        c.Save();
        c.RotateDegrees(_spin * k, cx, cy);
        using (var lc = new SKPath()) { lc.AddCircle(cx, cy, label); c.ClipPath(lc, antialias: true); }
        G.ImageCover(c, img, SKRect.Create(cx - label, cy - label, label * 2, label * 2), alpha);
        c.Restore();
        // The spindle hole and a sheen that stays put while the disc turns.
        using (var hole = new SKPaint { IsAntialias = true, Color = new SKColor(10, 10, 12, G.A(alpha * k)) })
            c.DrawCircle(cx, cy, Math.Max(1.2f, rad * 0.06f), hole);
        using (var sheen = SKShader.CreateSweepGradient(new SKPoint(cx, cy),
                   new[] { SKColors.White.WithAlpha(0), SKColors.White.WithAlpha(G.A(0.10f * alpha * k)), SKColors.White.WithAlpha(0),
                           SKColors.White.WithAlpha(0), SKColors.White.WithAlpha(G.A(0.10f * alpha * k)), SKColors.White.WithAlpha(0) },
                   new[] { 0f, 0.1f, 0.22f, 0.5f, 0.6f, 0.72f }))
        using (var p = new SKPaint { Shader = sheen, IsAntialias = true, BlendMode = SKBlendMode.Plus })
            c.DrawCircle(cx, cy, rad, p);
        // While still morphing, the plain cover fades out over the top.
        if (k < 1) G.ImageCover(c, img, r, alpha * (1 - k), radius);
        c.Restore();
    }

    /// <summary>Dev hook (CACAD_COVER_TEST=image): each style at a few moments, written next to the image.</summary>
    public static void Sheet(string path)
    {
        using var src = SKBitmap.Decode(path);
        using var img = SKImage.FromBitmap(src);
        const float scale = 3, size = 74, gap = 20;
        int cols = 5, rows = Styles.Length;
        using var surface = SKSurface.Create(new SKImageInfo((int)((size + gap) * cols * scale + gap * scale), (int)((size + gap) * rows * scale + gap * scale)));
        var c = surface.Canvas;
        c.Clear(new SKColor(24, 24, 28));
        c.Scale(scale);
        for (int row = 0; row < rows; row++)
        {
            var m = new CoverMotion();
            string style = Styles[row].id;
            double t = 0;
            for (int col = 0; col < cols; col++)
            {
                // Run it forward a while (so vinyl has morphed and turned) and feed a fake beat.
                double until = 1.2 + col * 1.1;
                while (t < until)
                {
                    t += 1 / 30.0;
                    using var scratch = SKSurface.Create(new SKImageInfo(8, 8));
                    m.Draw(scratch.Canvas, img, SKRect.Create(0, 0, 8, 8), 2, 1, style, t, 1, (float)(0.5 + 0.5 * Math.Sin(t * 9)));
                }
                m.Draw(c, img, SKRect.Create(gap + col * (size + gap), gap + row * (size + gap), size, size), 14, 1, style, t, 1, col % 2 == 0 ? 1 : 0.1f);
            }
        }
        using var data = surface.Snapshot().Encode(SKEncodedImageFormat.Png, 95);
        File.WriteAllBytes(path + ".covers.png", data.ToArray());
    }
}