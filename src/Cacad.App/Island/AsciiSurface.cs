using SkiaSharp;

namespace Cacad;

/// <summary>The ASCII surface: a live field of characters, drawn crisp in a monospace face.
///
/// It follows how good ASCII renderers work rather than just mapping brightness to a ramp:
///  - a demoscene plasma (a few sine waves crossing, drifting slowly) decides how dense each cell is, read off the
///    ramp " .:-=+*#%@";
///  - where the field crosses its contour lines, the cell takes a character that runs the way the contour runs
///    (- | / \), so the field has edges and shape, not just a brightness noise (the edge pass of Acerola-style
///    ASCII shaders);
///  - the pointer drops ripples into it;
///  - every few seconds a decode wave sweeps across: the cells it passes scramble into random symbols, flash, and
///    settle back into the field.
/// Phosphor green on near-black, kept dim so the island's content reads on top, dimmer still with the card open.
/// The field is laid on fixed places across the full card, so it stays put while the island grows and shrinks.
/// All the cells go out in one DrawAtlas call: each character is a white sprite tinted per cell.</summary>
public static class AsciiSurface
{
    /// <summary>Seconds between frames.</summary>
    public const double Interval = 1 / 12.0;

    private const string Ramp = " .:-=+*#%@";
    private const string Lines = "-/|\\";
    private const string Noise = "!<>[]{}/\\=+*^?#$%&01";
    private const string All = Ramp + Lines + Noise;

    private const float CellW = 6.4f, CellH = 10.6f;

    private static SKImage? _atlas;
    private static float _atlasScale;
    private static readonly Dictionary<char, SKRect> Sprites = new();
    private static float _spriteW, _spriteH;

    /// <summary>The glyphs, white on transparent, rendered at the screen's pixel density so they land crisp.</summary>
    private static void BuildAtlas(float scale)
    {
        if (_atlas != null && Math.Abs(_atlasScale - scale) < 0.01f) return;
        _atlas?.Dispose();
        Sprites.Clear();
        _atlasScale = scale;
        using var font = new SKFont(Fonts.MonoMedium, 9.6f * scale) { Subpixel = true, Edging = SKFontEdging.Antialias };
        _spriteW = MathF.Ceiling(CellW * scale);
        _spriteH = MathF.Ceiling(CellH * scale);
        var chars = All.Distinct().ToArray();
        int w = (int)(_spriteW * chars.Length), h = (int)_spriteH;
        using var surface = SKSurface.Create(new SKImageInfo(Math.Max(1, w), Math.Max(1, h), SKColorType.Bgra8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        using var p = new SKPaint { IsAntialias = true, Color = SKColors.White };
        font.GetFontMetrics(out var m);
        float baseline = (_spriteH - (m.Descent - m.Ascent)) / 2 - m.Ascent;
        for (int i = 0; i < chars.Length; i++)
        {
            float x = i * _spriteW;
            c.DrawText(chars[i].ToString(), x + _spriteW / 2, baseline, SKTextAlign.Center, font, p);
            Sprites[chars[i]] = SKRect.Create(x, 0, _spriteW, _spriteH);
        }
        _atlas = surface.Snapshot();
    }

    private static float Hash(int n)
    {
        uint x = unchecked((uint)n * 2654435761u);
        x ^= x >> 15; x = unchecked(x * 2246822519u); x ^= x >> 13;
        return (x & 0xFFFFFF) / (float)0x1000000;
    }

    /// <summary>The plasma at (x, y) in island DIPs: about 0..1.</summary>
    private static float Field(float x, float y, float t, float px, float py, float ripple)
    {
        float u = x / 46f, v = y / 30f;
        float f = MathF.Sin(u * 1.25f + t * 0.55f)
                + MathF.Sin(v * 1.6f - t * 0.42f + u * 0.35f)
                + MathF.Sin((u + v) * 0.85f + t * 0.31f)
                + MathF.Sin(MathF.Sqrt((u - 3.2f) * (u - 3.2f) + (v - 1.4f) * (v - 1.4f)) * 1.9f - t * 0.75f);
        f = f / 8f + 0.5f;
        if (ripple > 0)
        {
            float dx = x - px, dy = (y - py) * 1.4f, d = MathF.Sqrt(dx * dx + dy * dy);
            f += ripple * 0.32f * MathF.Sin(d * 0.21f - t * 5.2f) * MathF.Exp(-d / 70f);
        }
        return f;
    }

    /// <summary>Canvas in island DIPs, x = 0 at the centre, y from 0 to <paramref name="h"/>, clipped to the shape.</summary>
    public static void Draw(SKCanvas c, float w, float h, float scale, double time, SKPoint pointer01, float open)
    {
        float t = (float)(time % 100000);
        var area = SKRect.Create(-w / 2 - 2, -2, w + 4, h + 4);

        // The screen: near-black with a green-blue cast, a touch brighter at the middle like an old tube.
        using (var sh = SKShader.CreateRadialGradient(new SKPoint(0, h * 0.45f), Math.Max(w, h) * 0.75f,
                   new[] { new SKColor(16, 16, 18), new SKColor(3, 3, 4) }, null, SKShaderTileMode.Clamp))
        using (var bg = new SKPaint { Shader = sh })
            c.DrawRect(area, bg);

        BuildAtlas(scale);
        if (_atlas == null) return;

        // Pointer ripples: on while the pointer is over the island (pointer01 inside 0..1).
        bool over = pointer01.X is > 0 and < 1 && pointer01.Y is > 0 and < 1;
        float px = (pointer01.X - 0.5f) * w, py = pointer01.Y * h;

        // The decode wave: every 9 s a band sweeps left to right across the whole card's width.
        const float span = 560;
        float cycle = t % 9f;
        float waveX = cycle < 2.2f ? -span / 2 - 40 + (cycle / 2.2f) * (span + 80) : float.NaN;

        float dim = 1 - 0.55f * open;
        int cols = (int)MathF.Ceiling(span / CellW), rows = (int)MathF.Ceiling(240 / CellH);
        var sprites = new List<SKRect>(cols * 24);
        var xforms = new List<SKRotationScaleMatrix>(cols * 24);
        var colors = new List<SKColor>(cols * 24);
        float inv = 1 / scale;
        int tick = (int)(t * 12);

        for (int row = 0; row < rows; row++)
        {
            float y = row * CellH + CellH / 2;
            if (y > h + CellH) break;
            for (int col = 0; col < cols; col++)
            {
                float x = -span / 2 + col * CellW + CellW / 2;
                if (x < -w / 2 - CellW || x > w / 2 + CellW) continue;
                float f = Field(x, y, t, px, py, over ? 1 : 0);
                // The gradient, for the edge pass (which way the contour runs through this cell).
                float fx = Field(x + 2, y, t, px, py, over ? 1 : 0) - f, fy = Field(x, y + 2, t, px, py, over ? 1 : 0) - f;
                float contour = MathF.Abs((f * 7f) % 1f - 0.5f);   // 0.5 on a contour line, 0 between
                char ch;
                SKColor col0;
                float a;
                int id = row * 997 + col;

                float dw = float.IsNaN(waveX) ? 999 : x - waveX;
                if (dw is > -14 and < 10)
                {
                    // Inside the decode wave: a random symbol, changing every frame, bright.
                    ch = Noise[(int)(Hash(id * 31 + tick) * Noise.Length) % Noise.Length];
                    col0 = SKColors.White;
                    a = 0.85f;
                }
                else if (contour > 0.38f && fx * fx + fy * fy > 1e-6f)
                {
                    // On a contour line: a character that runs along it.
                    float ang = MathF.Atan2(fy, fx * (CellH / CellW)) + MathF.PI / 2;   // the contour is across the gradient
                    int k = ((int)MathF.Round(ang / (MathF.PI / 4)) % 4 + 4) % 4;
                    ch = Lines[k];
                    col0 = new SKColor(236, 236, 242);
                    a = 0.34f + 0.4f * f;
                }
                else
                {
                    int level = Math.Clamp((int)(MathF.Pow(Math.Clamp(f, 0, 1), 1.35f) * Ramp.Length), 0, Ramp.Length - 1);
                    ch = Ramp[level];
                    if (ch == ' ') continue;
                    col0 = new SKColor(186, 186, 194);
                    a = 0.10f + 0.26f * f;
                }
                // Just behind the wave, a short afterglow.
                if (dw is >= -60 and <= -14) a = Math.Min(1, a + 0.5f * (1 - (-dw - 14) / 46f));
                // The edges of the island fade a little, like a curved screen.
                float edge = Math.Clamp((w / 2 - MathF.Abs(x)) / 22f, 0.35f, 1f);
                a *= dim * edge;
                if (a < 0.02f || !Sprites.TryGetValue(ch, out var sprite)) continue;
                sprites.Add(sprite);
                xforms.Add(new SKRotationScaleMatrix(inv, 0, x - CellW / 2, y - CellH / 2));
                colors.Add(col0.WithAlpha(G.A(a)));
            }
        }

        if (sprites.Count > 0)
        {
            // A white glow: the brighter cells (contours, the decode wave) once more, blurred, underneath.
            var gi = Enumerable.Range(0, sprites.Count).Where(i => colors[i].Alpha > 90).ToArray();
            if (gi.Length > 0)
            {
                using var blur = SKImageFilter.CreateBlur(2.2f * scale, 2.2f * scale);
                using var gp = new SKPaint { IsAntialias = true, ImageFilter = blur };
                c.DrawAtlas(_atlas, gi.Select(i => sprites[i]).ToArray(), gi.Select(i => xforms[i]).ToArray(),
                    gi.Select(i => SKColors.White.WithAlpha((byte)(colors[i].Alpha * 0.8f))).ToArray(), SKBlendMode.Modulate, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), gp);
            }
            using var p = new SKPaint { IsAntialias = true };
            c.DrawAtlas(_atlas, sprites.ToArray(), xforms.ToArray(), colors.ToArray(), SKBlendMode.Modulate, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), p);
        }

        // Scanlines and a faint top sheen: the tube.
        using (var scan = new SKPaint { Color = new SKColor(0, 0, 0, 46) })
            for (float y = 1; y < h + 2; y += 3) c.DrawRect(-w / 2 - 2, y, w + 4, 1, scan);
        using (var sheen = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, Math.Min(h, 40)),
                   new[] { new SKColor(255, 255, 255, 20), new SKColor(255, 255, 255, 0) }, null, SKShaderTileMode.Clamp))
        using (var p = new SKPaint { Shader = sheen })
            c.DrawRect(area, p);
    }
}
