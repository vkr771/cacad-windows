using SkiaSharp;

namespace Cacad;

/// <summary>The ASCII clock, to go with the ASCII surface (it works on any): the time in half-block characters
/// (▀ ▄ █), two pixels a character cell, black and white with a white glow.
///  - Pill: the figures and a blinking ▄ cursor; on the minute, each cell fills up from the bottom, left to right.
///  - Card: big figures with a bright line scanning down them, a strip of swaying ▁..█ bars lit up to the seconds,
///    and the date and seconds under it.</summary>
public sealed partial class ClockFaces
{
    // 5×7 figures.
    private static readonly Dictionary<char, string[]> AsciiDigits = new()
    {
        ['0'] = new[] { ".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###." },
        ['1'] = new[] { "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###." },
        ['2'] = new[] { ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####" },
        ['3'] = new[] { "####.", "....#", "....#", ".###.", "....#", "....#", "####." },
        ['4'] = new[] { "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#." },
        ['5'] = new[] { "#####", "#....", "####.", "....#", "....#", "#...#", ".###." },
        ['6'] = new[] { "..##.", ".#...", "#....", "####.", "#...#", "#...#", ".###." },
        ['7'] = new[] { "#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#..." },
        ['8'] = new[] { ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###." },
        ['9'] = new[] { ".###.", "#...#", "#...#", ".####", "....#", "...#.", ".##.." },
        [':'] = new[] { ".", ".", "#", ".", "#", ".", "." },
    };

    private string _asciiPill = "", _asciiCard = "";
    private double _asciiPillAt = -10, _asciiCardAt = -10;

    private static float Hash01(int n)
    {
        uint x = unchecked((uint)n * 2654435761u);
        x ^= x >> 15; x = unchecked(x * 2246822519u); x ^= x >> 13;
        return (x & 0xFFFFFF) / (float)0x1000000;
    }

    /// <summary>The figures as a pixel grid, 8 rows (the 7 of the figures and a blank one, so they pair into 4
    /// half-block character rows), a blank column between figures.</summary>
    private static bool[,] BlockGrid(string s, out int cols)
    {
        cols = s.Sum(ch => AsciiDigits[ch][0].Length) + s.Length - 1;
        var lit = new bool[8, cols];
        int cx = 0;
        foreach (char d in s)
        {
            var g = AsciiDigits[d];
            for (int r = 0; r < 7; r++)
                for (int i = 0; i < g[r].Length; i++)
                    if (g[r][i] == '#') lit[r, cx + i] = true;
            cx += g[0].Length + 1;
        }
        return lit;
    }

    /// <summary>Draws the figures in half-block characters: each character cell holds two pixels, top and bottom,
    /// so a cell is ▀, ▄ or █. They are drawn as rectangles (crisp at any size, no font needed), with a hairline
    /// gap between cells like a terminal's grid. When the time changes, each cell fills up from the bottom, one
    /// after another from left to right. <paramref name="scan"/> is the row (0..4) of a bright line passing
    /// down through the figures; NaN means none.</summary>
    private void Blocks(SKCanvas c, bool[,] lit, int cols, float left, float top, float cw, float ch, float a, float since, float scan)
    {
        const int crows = 4;
        float gx = cw * 0.1f, gy = ch * 0.05f;
        SKRect Cell(int cr, int col, out bool any, out float fill, out float near)
        {
            bool t = lit[cr * 2, col], b = lit[cr * 2 + 1, col];
            any = t || b;
            float settle = 0.06f + col * 0.035f + Hash01(cr * 13 + col * 7) * 0.18f;
            fill = Math.Clamp((since - settle) / 0.26f, 0, 1);
            near = float.IsNaN(scan) ? 0 : Math.Max(0, 1 - MathF.Abs(cr + 0.5f - scan) / 0.9f);
            float x = left + col * cw + gx / 2, y = top + cr * ch + gy / 2, w = cw - gx, h = ch - gy;
            float y0 = t ? y : y + h / 2, y1 = b ? y + h : y + h / 2;
            // Filling up: the visible part grows from the bottom of the cell.
            y0 = Math.Max(y0, y + h * (1 - fill));
            return new SKRect(x, y0, x + w, y1);
        }

        // A white glow under it all, stronger where the scan line is.
        using (var glow = new SKPaint { IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, cw * 0.75f) })
            for (int cr = 0; cr < crows; cr++)
                for (int col = 0; col < cols; col++)
                {
                    var r = Cell(cr, col, out bool any, out float fill, out float near);
                    if (!any || fill <= 0 || r.Height <= 0) continue;
                    glow.Color = SKColors.White.WithAlpha(G.A(a * (0.38f + 0.45f * near)));
                    c.DrawRect(r, glow);
                }
        using var p = new SKPaint { IsAntialias = true };
        for (int cr = 0; cr < crows; cr++)
            for (int col = 0; col < cols; col++)
            {
                var r = Cell(cr, col, out bool any, out float fill, out float near);
                if (!any || fill <= 0 || r.Height <= 0) continue;
                p.Color = new SKColor(226, 226, 232).Mix2(SKColors.White, near).WithAlpha(G.A(a * (fill < 1 ? 0.6f + 0.4f * fill : 1)));
                c.DrawRect(r, p);
            }
    }

    /// <summary>The pill: the time in half-block figures and a blinking block cursor.</summary>
    private float AsciiPill(SKCanvas? c, DateTime now, float h, float k, float a, Theme theme, bool h24)
    {
        string s = Short(now, h24);
        var lit = BlockGrid(s, out int cols);
        float ch = h * 0.58f / 4, cw = ch / 2 * 1.12f;
        float figW = cols * cw, gap = cw * 1.2f, total = figW + gap + cw;
        if (c == null) return total;

        if (s != _asciiPill)
        {
            if (_asciiPill.Length > 0) _asciiPillAt = _t;
            _asciiPill = s;
        }
        float since = (float)(_t - _asciiPillAt);
        if (since < 1.2f) _busyUntil = _t + 0.05;

        float left = -total / 2, top = (h - ch * 4) / 2;
        Blocks(c, lit, cols, left, top, cw, ch, a, since, float.NaN);
        // The cursor: a ▄ in the last row, on for half of each second.
        if (_t % 1.0 < 0.5)
        {
            using var p = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(G.A(a * 0.85f)) };
            float x = left + figW + gap, y = top + ch * 3 + ch * 0.05f;
            c.DrawRect(x, y + ch * 0.45f, cw * 0.9f, ch * 0.45f, p);
        }
        return total;
    }

    /// <summary>The card: big half-block figures with a bright line scanning down them now and then; under them a
    /// strip of ▁▂▃▄▅▆▇█ bars that sway, lit up to the seconds; and the date and the seconds.</summary>
    private void AsciiCard(SKCanvas c, DateTime now, bool h24, SKRect box, float a, Theme theme)
    {
        string s = Hours(now, h24) + ":" + now.ToString("mm");
        if (s != _asciiCard)
        {
            if (_asciiCard.Length > 0) _asciiCardAt = _t;
            _asciiCard = s;
        }
        float since = (float)(_t - _asciiCardAt);
        var lit = BlockGrid(s, out int cols);

        float lineH = Math.Clamp(box.Height * 0.11f, 12, 16);
        float footH = lineH * 2.7f;
        const float tall = 2.15f;   // a character cell's height over its width
        float cw = Math.Min(box.Width * 0.86f / cols, (box.Height - footH) * 0.9f / (4 * tall));
        float ch = cw * tall;
        float figW = cols * cw, figH = ch * 4, blockH = figH + footH;
        float left = box.MidX - figW / 2, top = box.MidY - blockH / 2;

        // A soft shade so the figures stand off the busy surface.
        using (var shade = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, G.A(a * 0.5f)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, cw * 1.4f) })
            c.DrawRoundRect(SKRect.Create(left - cw, top - ch * 0.2f, figW + 2 * cw, figH + ch * 0.4f), cw, cw, shade);

        // The scan: passes down over 1.8 s, then rests for 2 s.
        float cyc = (float)(_t % 3.8);
        float scan = cyc < 1.8f ? cyc / 1.8f * 6 - 1 : float.NaN;
        Blocks(c, lit, cols, left, top, cw, ch, a, since, scan);
        _busyUntil = _t + 0.05;

        // The bars: one per pixel column across the figures, swaying; the first ones lit up to the seconds.
        float barTop = top + figH + lineH * 0.45f, barH = lineH * 0.85f;
        int n = cols, sec = now.Second;
        float bw = figW / n;
        using var p = new SKPaint { IsAntialias = true };
        for (int i = 0; i < n; i++)
        {
            float v = MathF.Sin((float)_t * 2.1f + i * 0.5f) * 0.5f + 0.5f;
            v = v * 0.7f + 0.3f * (MathF.Sin((float)_t * 3.3f - i * 0.9f) * 0.5f + 0.5f);
            int level = Math.Clamp((int)(v * 8), 0, 7);
            float hh = barH * (level + 1) / 8f;
            bool on = i < (sec + 1) * n / 60f;
            p.Color = SKColors.White.WithAlpha(G.A(a * (on ? 0.62f : 0.2f)));
            c.DrawRect(left + i * bw + bw * 0.08f, barTop + barH - hh, bw * 0.84f, hh, p);
        }

        // The date on the left, the seconds on the right.
        using var small = Fonts.Mono(lineH * 0.78f);
        float ty = barTop + barH + lineH * 1.15f;
        string date = now.ToString("ddd dd MMM", System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant();
        p.Color = SKColors.White.WithAlpha(G.A(a * 0.6f));
        c.DrawText(date, left, ty, SKTextAlign.Left, small, p);
        p.Color = SKColors.White.WithAlpha(G.A(a * 0.85f));
        c.DrawText(sec.ToString("00") + "s", left + figW, ty, SKTextAlign.Right, small, p);
    }
}

internal static class AsciiColor
{
    public static SKColor Mix2(this SKColor a, SKColor b, float k) => new(
        (byte)(a.Red + (b.Red - a.Red) * k), (byte)(a.Green + (b.Green - a.Green) * k), (byte)(a.Blue + (b.Blue - a.Blue) * k), a.Alpha);
}
