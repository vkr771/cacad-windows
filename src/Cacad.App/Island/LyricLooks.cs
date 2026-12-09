using System.Globalization;
using SkiaSharp;

namespace Cacad;

/// <summary>How the line being sung is drawn (Settings › Music › Lyric style). Classic is the plain white fill in
/// <see cref="LyricsView"/>; the rest are here. Lyrics only say when a line starts, so each word's moment is worked
/// out from how far along the line the singing should be.</summary>
public sealed partial class LyricsView
{
    public static readonly (string Id, string Name)[] Looks =
    {
        ("classic", "Classic"), ("glow", "Glow"), ("sweep", "Sweep"), ("bounce", "Bounce"), ("type", "Typewriter"), ("matrix", "Matrix"),
        ("focus", "Focus"), ("big", "Big word"), ("wave", "Wave"), ("neon", "Neon"), ("roll", "Roll"),
    };

    /// <summary>A look to use instead of the setting's.</summary>
    public string? Look { get; set; }
    private string LookNow => Look ?? IslandWindow.Instance?.Settings.LyricStyle ?? "classic";

    private static readonly SKTypeface TypeFace = Family("Consolas", SKFontStyle.Normal), NeonFace = Family("Segoe Script", SKFontStyle.Bold);

    private static SKTypeface Family(string name, SKFontStyle style)
    {
        var f = SKTypeface.FromFamilyName(name, style);
        return f != null && f.FamilyName.Equals(name, StringComparison.OrdinalIgnoreCase) ? f : Fonts.SemiBold;
    }

    private readonly record struct Word(string Text, float X, float W, float K);   // K: how far it's been sung, 0..1

    /// <summary>A row's words where they stand, and how much of each has been sung.</summary>
    private static List<Word> Words(string row, SKFont font, float x, float fill, int before, int total)
    {
        var list = new List<Word>();
        float sung = fill * 1.02f * total - before;
        int i = 0;
        while (i < row.Length)
        {
            if (row[i] == ' ') { i++; continue; }
            int e = row.IndexOf(' ', i);
            if (e < 0) e = row.Length;
            string w = row[i..e];
            float wx = i == 0 ? 0 : WorldText.Measure(font, row[..i]);
            // A trailing space isn't always measured: take it from the word's far end instead.
            float end = WorldText.Measure(font, row[..e]), ww = WorldText.Measure(font, w);
            if (i > 0) wx = Math.Max(wx, end - ww);
            list.Add(new Word(w, x + wx, ww, Math.Clamp((sung - i) / Math.Max(1, e - i), 0, 1)));
            i = e;
        }
        return list;
    }

    private static float Ease(float v) { v = 1 - Math.Clamp(v, 0, 1); return 1 - v * v * v; }
    private static float Back(float v) { v = Math.Clamp(v, 0, 1) - 1; return 1 + 2.7f * v * v * v + 1.7f * v * v; }

    private static SKColor[] CoverColors()
    {
        var p = IslandWindow.Instance?.Media.Art?.Palette;
        if (p is not { Length: >= 3 }) return new[] { new SKColor(255, 209, 102), new SKColor(255, 95, 143), new SKColor(90, 200, 255) };
        return p.Take(3).Select(k =>
        {
            k.ToHsl(out float h, out float s, out float l);
            // Light enough to read over the dark card, and in colour if the cover has any.
            return SKColor.FromHsl(h, s < 8 ? s : Math.Max(s, 65), Math.Clamp(l, 68, 84));
        }).ToArray();
    }

    /// <summary>Draws a line in the picked look: <paramref name="on"/> for the one being sung, the rest resting in
    /// the same look (the list dims them). False: draw it the classic way.</summary>
    private bool DrawLook(SKCanvas c, string look, Row r, float px, float top, float fill, double now, float width, bool on)
    {
        if (look is "classic" or "roll" or "big") return false;
        var paper = G.PaperBase;
        float lh = r.Size * 1.22f, dim = on ? _s.Unsung : 1, t = (float)(now % 3600);
        int total = r.Text.Sum(x => x.Length), before = 0;

        for (int k = 0; k < r.Text.Length; k++)
        {
            string s = r.Text[k];
            float y = top + k * lh + r.Size * 0.95f;

            // Typewriter and Neon have letters of their own (if they can spell the line), made to fit the same width.
            var face = look == "type" ? TypeFace : look == "neon" ? NeonFace : r.Face;
            if (face != r.Face) using (var test = new SKFont(face, r.Size)) if (!test.ContainsGlyphs(s)) face = r.Face;
            using var font = new SKFont(face, r.Size);
            float tw = WorldText.Measure(font, s);
            // (Every row of a wrapped line the same size.)
            float widest = face != r.Face ? r.Text.Max(q => WorldText.Measure(font, q)) : 0;
            if (widest > width)
            {
                font.Size = r.Size * width / widest;
                tw = WorldText.Measure(font, s);
            }
            float x = _s.Center ? px - tw / 2 : px;

            if (look == "matrix")
            {
                Matrix(c, s, r.Face, px, top + k * lh, r.Size, Math.Clamp((fill * total - before) / Math.Max(1, s.Length), 0, 1), width, on);
                before += s.Length;
                continue;
            }
            // Colours need a dark halo to read over bright glass, like the plain text.
            if (_s.Shadow && look is not ("type" or "focus")) WorldText.Shadow(c, s, x, y, font);

            var words = Words(s, font, x, fill, before, total);
            using var p = new SKPaint { IsAntialias = true };
            switch (look)
            {
                case "glow":
                    foreach (var w in words)
                    {
                        float halo = !on || w.K <= 0 ? 0 : w.K < 1 ? MathF.Sin(Math.Min(1, w.K * 1.4f) * MathF.PI / 2) : 0.4f;
                        if (halo > 0)
                        {
                            p.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, font.Size * (0.16f + 0.2f * halo));
                            p.Color = new SKColor(190, 170, 255, (byte)(255 * halo));
                            WorldText.Draw(c, w.Text, w.X, y, font, p);
                            if (w.K < 1) WorldText.Draw(c, w.Text, w.X, y, font, p);
                            p.MaskFilter.Dispose();
                            p.MaskFilter = null;
                        }
                        WorldText.Draw(c, w.Text, w.X, y, font, paper.WithAlpha(G.A(dim * 0.8f + (1 - dim * 0.8f) * Ease(w.K * 1.5f))));
                    }
                    break;

                case "sweep":
                {
                    if (fill < 1) WorldText.Draw(c, s, x, y, font, paper.WithAlpha(G.A(on ? dim * 0.75f : 1)));
                    float done = Math.Clamp((fill * total - before) / Math.Max(1, s.Length), 0, 1);
                    if (done <= 0) break;
                    var cols = CoverColors();
                    c.Save();
                    c.ClipRect(new SKRect(x - 3, y - font.Size * 1.2f, x - 3 + (tw + 6) * done, y + font.Size * 0.5f), SKClipOperation.Intersect, true);
                    p.Shader = SKShader.CreateLinearGradient(new SKPoint(x, 0), new SKPoint(x + Math.Max(1, tw), 0), cols, null, SKShaderTileMode.Clamp);
                    WorldText.Draw(c, s, x, y, font, p);
                    p.Shader.Dispose();
                    p.Shader = null;
                    c.Restore();
                    break;
                }

                case "bounce":
                    if (!on) { WorldText.Draw(c, s, x, y, font, paper); break; }
                    foreach (var w in words)
                    {
                        bool singing = w.K > 0 && w.K < 1;
                        float z = w.K <= 0 ? 0.88f : 0.6f + 0.4f * Back(w.K * 2.2f) + (singing ? 0.07f * MathF.Sin(w.K * MathF.PI) : 0);
                        float up = singing ? font.Size * 0.26f * MathF.Sin(w.K * MathF.PI) : 0;
                        c.Save();
                        c.Translate(w.X + w.W / 2, y - font.Size * 0.35f - up);
                        c.Scale(z);
                        WorldText.Draw(c, w.Text, -w.W / 2, font.Size * 0.35f, font, w.K <= 0 ? paper.WithAlpha(G.A(dim * 0.75f)) : singing ? new SKColor(255, 209, 102) : paper);
                        c.Restore();
                    }
                    break;

                case "type":
                {
                    int n = on ? (int)Math.Clamp(fill * 1.25f * total - before, 0, s.Length) : s.Length;
                    float shown = n == 0 ? 0 : WorldText.Measure(font, s[..n]);
                    c.Save();
                    c.ClipRect(new SKRect(x - 2, y - font.Size * 1.2f, x + shown + 0.5f, y + font.Size * 0.5f));
                    if (_s.Shadow) WorldText.Shadow(c, s, x, y, font);
                    WorldText.Draw(c, s, x, y, font, new SKColor(141, 255, 176));
                    c.Restore();
                    bool here = n > 0 && (n < s.Length || k == r.Text.Length - 1) || n == 0 && k == 0;
                    if (on && here && t % 0.8f < 0.5f)
                    {
                        p.Color = new SKColor(141, 255, 176);
                        c.DrawRect(SKRect.Create(x + shown + 2, y - font.Size * 0.76f, font.Size * 0.46f, font.Size * 0.9f), p);
                    }
                    break;
                }

                case "focus":
                    if (!on) { WorldText.Draw(c, s, x, y, font, paper); break; }
                    foreach (var w in words)
                    {
                        float q = Ease(w.K * 1.8f), soft = (1 - q) * font.Size * 0.2f;
                        if (soft > 0.3f) p.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, soft);
                        p.Color = paper.WithAlpha(G.A(0.4f + 0.6f * q));
                        WorldText.Draw(c, w.Text, w.X, y + (1 - q) * font.Size * 0.22f, font, p);
                        p.MaskFilter?.Dispose();
                        p.MaskFilter = null;
                    }
                    break;

                case "wave":
                {
                    // Joined-up scripts can't be taken apart into letters: whole words ride instead.
                    bool letters = face == Fonts.SemiBold;
                    foreach (var w in words)
                    {
                        var bits = new List<(string S, float X)>();
                        if (letters)
                        {
                            float lx = w.X;
                            var en = StringInfo.GetTextElementEnumerator(w.Text);
                            while (en.MoveNext()) { string g = en.GetTextElement(); bits.Add((g, lx)); lx += font.MeasureText(g); }
                        }
                        else bits.Add((w.Text, w.X));
                        for (int j = 0; j < bits.Count; j++)
                        {
                            float q = Math.Clamp(w.K * bits.Count - j, 0, 1), bx = bits[j].X;
                            float lift = !on ? 0 : MathF.Sin(t * 5 - bx / (font.Size * 0.95f)) * font.Size * (0.05f + 0.18f * q);
                            var col = q > 0 ? SKColor.FromHsl((190 + bx / Math.Max(1, width) * 150 + (on ? t * 14 : 0)) % 360, 90, 74) : paper.WithAlpha(G.A(dim * 0.8f));
                            WorldText.Draw(c, bits[j].S, bx, y + lift, font, col);
                        }
                    }
                    break;
                }

                case "neon":
                    foreach (var w in words)
                    {
                        p.Style = SKPaintStyle.Stroke;
                        p.StrokeWidth = 0.8f;
                        p.Color = SKColors.White.WithAlpha((byte)(on ? 90 : 150));
                        WorldText.Draw(c, w.Text, w.X, y, font, p);
                        p.Style = SKPaintStyle.Fill;
                        if (w.K <= 0) continue;
                        // A tube flickers as it strikes.
                        float lit = on && w.K < 0.4f && MathF.Sin(t * 64 + w.X) > 0.1f ? 0.35f : 1;
                        p.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, font.Size * 0.3f);
                        p.Color = new SKColor(255, 46, 151, (byte)(255 * lit));
                        WorldText.Draw(c, w.Text, w.X, y, font, p);
                        WorldText.Draw(c, w.Text, w.X, y, font, p);
                        p.MaskFilter.Dispose();
                        p.MaskFilter = null;
                        p.Color = new SKColor(255, 214, 236, (byte)(255 * lit));
                        WorldText.Draw(c, w.Text, w.X, y, font, p);
                    }
                    break;
            }
            before += s.Length;
        }
        return true;
    }

    private sealed record Raster(int Cols, int Rows, byte[] Cover);
    private static readonly Dictionary<(string, SKTypeface, int), Raster> Rasters = new();

    /// <summary>Text drawn onto a grid of dots: how much of each dot the letters cover. Any script works, since the
    /// real font is drawn small and sampled (four samples a side per dot).</summary>
    private static Raster Rasterise(string s, SKTypeface face, int em)
    {
        var key = (s, face, em);
        if (Rasters.TryGetValue(key, out var hit)) return hit;
        if (Rasters.Count > 120) Rasters.Clear();
        const int q = 4;
        using var font = WorldText.Font(s, em * q, face);
        font.Edging = SKFontEdging.Antialias;
        int rows = (int)Math.Ceiling(em * 1.3f), cols = (int)Math.Ceiling(WorldText.Measure(font, s) / q) + 2;
        using var bmp = new SKBitmap(new SKImageInfo(cols * q, rows * q, SKColorType.Alpha8, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Transparent);
            using var p = new SKPaint { IsAntialias = true, Color = SKColors.White };
            WorldText.Draw(c, s, q, em * q * 1.0f, font, p);
        }
        var cover = new byte[cols * rows];
        var px = bmp.GetPixelSpan();
        int stride = bmp.RowBytes;
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                int sum = 0;
                for (int j = 0; j < q; j++)
                    for (int i = 0; i < q; i++) sum += px[(y * q + j) * stride + x * q + i];
                cover[y * cols + x] = (byte)(sum / (q * q));
            }
        return Rasters[key] = new Raster(cols, rows, cover);
    }

    /// <summary>Matrix: a row as an LED sign. A dot lights as much as the letter covers it, so the letters stay
    /// smooth; unlit dots show faintly, like the panel's. Sung dots are white, a red band runs along where the singing
    /// is, and the rest wait in grey. Too long for the pill, the sign runs along as it's sung.</summary>
    private void Matrix(SKCanvas c, string s, SKTypeface face, float px, float top, float size, float done, float width, bool on)
    {
        // The pill's line is a little bigger than its text (one row of dots is too few to read).
        // Capitals, like a real sign (and they read far better at a few dots high).
        s = s.ToUpperInvariant();
        float pitch = _s.Center ? Math.Max(2.6f, size * 0.2f) : Math.Max(2.7f, size * 0.145f);
        int em = Math.Max(8, (int)Math.Round((_s.Center ? size * 1.45f : size * 1.05f) / pitch));
        var ras = Rasterise(s, face, em);
        // The card's lines were wrapped for plain letters: a wider one is set a little tighter instead.
        if (!_s.Center && ras.Cols * pitch > width) pitch = Math.Max(2.1f, width / ras.Cols);
        float w = ras.Cols * pitch, left = _s.Center ? px - width / 2 : px, x0;
        if (w <= width) x0 = _s.Center ? px - w / 2 : px;
        else x0 = left - Math.Clamp(done * w - width * 0.45f, 0, w - width);
        // Line the dots' baseline up with where the text's would be.
        float y0 = _s.Center ? top + (size * 1.22f - ras.Rows * pitch) / 2 + pitch * 0.5f : top + size * 0.95f - em * pitch + pitch * 0.5f;
        float edge = done * ras.Cols;
        using var p = new SKPaint { IsAntialias = true };
        if (_s.Shadow)
        {
            // A dark backing, so the dots read over bright glass.
            p.Color = SKColors.Black.WithAlpha(120);
            p.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, pitch * 1.6f);
            c.DrawRoundRect(new SKRect(Math.Max(left, x0) - pitch, y0, Math.Min(left + width, x0 + w) + pitch, y0 + ras.Rows * pitch - pitch), pitch * 3, pitch * 3, p);
            p.MaskFilter.Dispose();
            p.MaskFilter = null;
        }
        for (int i = 0; i < ras.Cols; i++)
        {
            float x = x0 + (i + 0.5f) * pitch;
            if (x < left - pitch || x > left + width + pitch) continue;
            // Lit (sung), the red band at the edge of the singing, or waiting.
            float band = on && done > 0 && done < 1 ? Math.Clamp(1 - Math.Abs(i - edge) / 3.5f, 0, 1) : 0;
            bool sung = !on ? done >= 1 : i < edge;
            var col = band > 0 ? Lerp(sung ? new SKColor(255, 255, 255) : new SKColor(150, 150, 156), new SKColor(255, 58, 62), band)
                    : sung ? new SKColor(250, 250, 248) : new SKColor(150, 150, 156);
            for (int j = 0; j < ras.Rows; j++)
            {
                float v = ras.Cover[j * ras.Cols + i] / 255f, y = y0 + j * pitch;
                if (v < 0.12f)
                {
                    if (on) { p.Color = SKColors.White.WithAlpha(20); c.DrawCircle(x, y, pitch * 0.17f, p); }
                    continue;
                }
                p.Color = col.WithAlpha((byte)(255 * Math.Min(1, 0.35f + v)));
                c.DrawCircle(x, y, pitch * (0.16f + 0.27f * MathF.Sqrt(v)), p);
            }
        }
    }

    private static SKColor Lerp(SKColor a, SKColor b, float k) =>
        new((byte)(a.Red + (b.Red - a.Red) * k), (byte)(a.Green + (b.Green - a.Green) * k), (byte)(a.Blue + (b.Blue - a.Blue) * k), (byte)(a.Alpha + (b.Alpha - a.Alpha) * k));

    /// <summary>Big word: only the word being sung, as large as the box takes, punching in.</summary>
    private void DrawBig(SKCanvas c, LyricsService.Song song, int active, LyricsService.Line? line, SKRect box, double pos, double now, float a)
    {
        foreach (var row in _rows) row.Hit = SKRect.Empty;
        string text = song.Lines[active].Text;
        using var layer = new SKPaint { Color = SKColors.White.WithAlpha(G.A(a)) };
        c.SaveLayer(box, layer);
        if (text.Length == 0) Interlude(c, song, active, box.MidX, box.MidY, pos, now, 1, true, _s.Size);
        else
        {
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            float fill = line == null ? 0 : Sung(song, active, pos), at = fill * text.Length;
            int i = 0, start = 0;
            while (i < words.Length - 1 && at >= start + words[i].Length + 1) { start += words[i].Length + 1; i++; }
            float k = Math.Clamp((at - start) / Math.Max(1, words[i].Length), 0, 1);
            float max = _s.Center ? box.Height * 0.6f : 58;
            using var font = WorldText.Font(words[i], max, Fonts.SemiBold);
            float w = WorldText.Measure(font, words[i]);
            if (w > box.Width * 0.94f) { font.Size = max * box.Width * 0.94f / w; w = WorldText.Measure(font, words[i]); }
            float z = fill >= 1 ? 1 : 1.35f - 0.35f * Ease(k * 2.6f), mid = box.MidY - (_s.Center ? 0 : 8);
            c.Save();
            c.Translate(box.MidX, mid);
            c.Scale(z);
            float y = font.Size * 0.35f;
            if (_s.Shadow) WorldText.Shadow(c, words[i], -w / 2, y, font);
            WorldText.Draw(c, words[i], -w / 2, y, font, G.Paper(fill >= 1 ? 1 : 0.25f + 0.75f * Ease(k * 4)));
            c.Restore();
            if (!_s.Center)
            {
                // How far through the line.
                using var bar = new SKPaint { IsAntialias = true, Color = G.Paper(0.2f) };
                var r = SKRect.Create(box.MidX - 60, box.Bottom - 26, 120, 3);
                c.DrawRoundRect(r, 1.5f, 1.5f, bar);
                bar.Color = CoverColors()[1];
                c.DrawRoundRect(SKRect.Create(r.Left, r.Top, r.Width * fill, 3), 1.5f, 1.5f, bar);
            }
        }
        c.Restore();
    }
}
