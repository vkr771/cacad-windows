using SkiaSharp;

namespace Cacad;

/// <summary>A background made of the cover's colours, flowing like liquid (the way Apple Music's player does it):
/// four soft blobs, one per palette colour, drift on slow looping paths over the darkest of them, painted on a tiny
/// image and stretched across the card so they melt into each other. It is the cover's own colours, so it works for
/// every song with nothing downloaded. It slows almost to a stop while paused and eases between songs' colours.</summary>
public sealed class FlowBackground
{
    private const int PW = 48, PH = 20;   // the tiny canvas; stretched, it's all soft gradient anyway
    private readonly SKSurface? _small = SKSurface.Create(new SKImageInfo(PW, PH, SKColorType.Bgra8888, SKAlphaType.Premul));
    private SKColor[] _from = new SKColor[4], _to = new SKColor[4];
    private double _mixAt = -9, _last, _clock;
    private bool _started;

    public void Draw(SKCanvas c, SKRect r, SKColor[] palette, float alpha, double t, float playK)
    {
        if (_small == null || alpha <= 0.003f) return;
        float dt = (float)Math.Clamp(t - _last, 0, 0.1);
        _last = t;
        // Flowing while it plays, a slow drift while paused.
        _clock += dt * (0.12f + 0.88f * playK);
        if (!_started) { _from = palette; _to = palette; _started = true; }
        else if (!ReferenceEquals(palette, _to)) { _from = Now(t); _to = palette; _mixAt = t; }
        var cols = Now(t);

        var sc = _small.Canvas;
        sc.Clear(cols[3]);
        float u = (float)_clock;
        using var p = new SKPaint { IsAntialias = true };
        for (int i = 0; i < 4; i++)
        {
            // Each blob loops on its own slow Lissajous path; the periods don't share a beat, so it never repeats visibly.
            float a = 0.11f + i * 0.037f, b = 0.083f + i * 0.029f, ph = i * 1.7f;
            float x = PW * (0.5f + 0.42f * MathF.Sin(u * a + ph)), y = PH * (0.5f + 0.5f * MathF.Cos(u * b + ph * 1.3f));
            float rad = PW * (0.42f + 0.12f * MathF.Sin(u * 0.07f + i));
            using var sh = SKShader.CreateRadialGradient(new SKPoint(x, y), rad,
                new[] { cols[i].WithAlpha(230), cols[i].WithAlpha(110), cols[i].WithAlpha(0) }, new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp);
            p.Shader = sh;
            sc.DrawRect(0, 0, PW, PH, p);
        }
        p.Shader = null;
        using var img = _small.Snapshot();
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha(G.A(alpha)) };
        c.DrawImage(img, SKRect.Create(1, 1, PW - 2, PH - 2), r, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
    }

    /// <summary>The colours now: easing from the last song's to this one's over a second.</summary>
    private SKColor[] Now(double t)
    {
        float k = (float)Math.Clamp((t - _mixAt) / 1.2, 0, 1);
        if (k >= 1) return _to;
        k = k * k * (3 - 2 * k);
        var o = new SKColor[4];
        for (int i = 0; i < 4; i++)
            o[i] = new SKColor((byte)(_from[i].Red + (_to[i].Red - _from[i].Red) * k), (byte)(_from[i].Green + (_to[i].Green - _from[i].Green) * k),
                (byte)(_from[i].Blue + (_to[i].Blue - _from[i].Blue) * k));
        return o;
    }

    /// <summary>Dev hook (with CACAD_COVER_TEST): the background at four moments, card-sized, with the card's shading.</summary>
    public static void Sheet(string path)
    {
        using var src = SKBitmap.Decode(path);
        using var art = AlbumArt.From(src);
        if (art == null) return;
        const float W = 400, H = 150, gap = 14;
        using var surface = SKSurface.Create(new SKImageInfo((int)(W * 2 + gap * 3), (int)(H * 2 + gap * 3)));
        var c = surface.Canvas;
        c.Clear(new SKColor(20, 20, 24));
        var flow = new FlowBackground();
        double t = 0;
        for (int i = 0; i < 4; i++)
        {
            double until = i * 9.0;
            using var scratch = SKSurface.Create(new SKImageInfo(8, 8));
            while (t < until) { t += 1 / 15.0; flow.Draw(scratch.Canvas, SKRect.Create(8, 8), art.Palette, 1, t, 1); }
            var r = SKRect.Create(gap + i % 2 * (W + gap), gap + i / 2 * (H + gap), W, H);
            c.Save();
            c.ClipRoundRect(new SKRoundRect(r, 22), antialias: true);
            flow.Draw(c, r, art.Palette, 1, t, 1);
            using (var across = SKShader.CreateLinearGradient(new SKPoint(r.Left, 0), new SKPoint(r.Right, 0),
                       new[] { G.Black(0.69f), G.Black(0.38f), G.Black(0.52f) }, new[] { 0f, 0.45f, 1f }, SKShaderTileMode.Clamp))
            using (var pp = new SKPaint { Shader = across }) c.DrawRect(r, pp);
            G.ImageCover(c, art.Image, SKRect.Create(r.Left + 22, r.Top + 32, 74, 74), 1, 14);
            using (var font = Fonts.Title(16)) G.Text(c, "Song title", r.Left + 112, r.Top + 60, font, G.Paper(1));
            using (var sub = Fonts.Sub(13)) G.Text(c, "Artist name", r.Left + 112, r.Top + 80, sub, G.Paper(0.6f));
            c.Restore();
        }
        using var data = surface.Snapshot().Encode(SKEncodedImageFormat.Png, 95);
        File.WriteAllBytes(path + ".flow.png", data.ToArray());
    }
}