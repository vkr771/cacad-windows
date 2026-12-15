using System.Runtime.InteropServices;
using SkiaSharp;

namespace Cacad;

/// <summary>The Pixel style: shaded sprite art. Everything is drawn onto a small sheet of real pixels
/// (<see cref="Dots"/> to a grid unit, so a head is about 24 across), with no smoothing, then blown up. Hair and fur
/// get several tones lit from the top left, with strands, tufts and a shine; clothes and hats are drawn by the same
/// code as the other styles and shaded afterwards; the eyes and mouths are placed pixel by pixel.</summary>
public static partial class CatArt
{
    private const float Dots = 1.5f;
    private const int PW = 64, PH = 60, PX0 = 18, PY0 = 24;   // the sheet, and where the head's top-left is on it
    private static bool _hard;                                // drawing onto the sheet: no smoothing

    /// <summary>A sheet of pixels: a canvas in grid units, and its pixels to work on directly.</summary>
    private sealed class Sheet
    {
        public readonly SKBitmap Bmp = new(new SKImageInfo(PW, PH, SKColorType.Bgra8888, SKAlphaType.Premul));
        public readonly SKCanvas C;
        public Sheet() { C = new SKCanvas(Bmp); }

        public void Clear()
        {
            C.ResetMatrix();
            C.Clear(SKColors.Transparent);
            C.Translate(PX0, PY0);
            C.Scale(Dots);
        }

        public Span<uint> Px => MemoryMarshal.Cast<byte, uint>(Bmp.GetPixelSpan());
        public bool Has(int x, int y) => x >= -PX0 && x < PW - PX0 && y >= -PY0 && y < PH - PY0 && Px[(y + PY0) * PW + x + PX0] >> 24 > 110;
        /// <summary>Colours a pixel; (0, 0) is the top-left of the head's grid.</summary>
        public void Put(int x, int y, SKColor c)
        {
            if (x < -PX0 || x >= PW - PX0 || y < -PY0 || y >= PH - PY0) return;
            Px[(y + PY0) * PW + x + PX0] = 0xFF000000u | (uint)c.Red << 16 | (uint)c.Green << 8 | c.Blue;
        }
    }

    private static Sheet? _sheetA, _sheetB;
    private static Sheet Main => _sheetA ??= new Sheet();   // the picture so far
    private static Sheet Work => _sheetB ??= new Sheet();   // the piece being made

    // ---------- colour ----------

    /// <summary>A colour's tones: shadows mixed toward a dim violet, lights toward warm cream, the way painted
    /// sprites do it. Index 0 is the deepest, 2 the colour itself, 5 the shine.</summary>
    private static SKColor[] Ramp(SKColor c)
    {
        var dim = C(58, 30, 66);
        var glow = C(255, 248, 230);
        bool pale = Light(c);
        return new[]
        {
            Mix(c, dim, pale ? 0.46f : 0.56f), Mix(c, dim, pale ? 0.22f : 0.3f), c,
            Mix(c, glow, 0.16f), Mix(c, glow, pale ? 0.45f : 0.32f), Mix(c, glow, pale ? 0.85f : 0.6f),
        };
    }

    /// <summary>A fixed scatter of numbers 0..1, so tufts and strands stay put from frame to frame.</summary>
    private static float Grain(int x, int y, int seed = 0)
    {
        uint n = (uint)(x * 374761393 + y * 668265263 + seed * 974711);
        n = (n ^ n >> 13) * 1274126177u;
        return ((n ^ n >> 16) & 0xFFFF) / 65535f;
    }

    private static uint Pack(SKColor c, uint alpha) =>
        alpha << 24 | (uint)(c.Red * alpha / 255) << 16 | (uint)(c.Green * alpha / 255) << 8 | (uint)(c.Blue * alpha / 255);

    /// <summary>Shades a piece drawn in flat colours: along the top and left of each patch of one colour a lighter
    /// tone, along its bottom and right a deeper one. Outlines (patches one pixel thin) are left alone.</summary>
    private static void Relief(Sheet s)
    {
        var px = s.Px;
        var was = px.ToArray();
        var tones = new Dictionary<uint, SKColor[]>();
        for (int y = 1; y < PH - 1; y++)
            for (int x = 1; x < PW - 1; x++)
            {
                int i = y * PW + x;
                uint v = was[i], al = v >> 24;
                if (al < 24) { px[i] = 0; continue; }
                bool up = was[i - PW] == v, down = was[i + PW] == v, left = was[i - 1] == v, right = was[i + 1] == v;
                if (!(up || down) || !(left || right)) continue;
                if (!tones.TryGetValue(v, out var r))
                {
                    byte Un(uint ch) => (byte)Math.Min(255, ch * 255 / al);
                    tones[v] = r = Ramp(new SKColor(Un(v >> 16 & 255), Un(v >> 8 & 255), Un(v & 255)));
                }
                int t = 2;
                if (!down) t = 1;
                else if (!right) t = 1;
                else if (!up) t = 4;
                else if (!left) t = 3;
                if (t != 2) px[i] = Pack(r[t], al);
            }
    }

    /// <summary>Puts the working piece onto the picture.</summary>
    private static void Lay() { Main.C.Save(); Main.C.ResetMatrix(); Main.C.DrawBitmap(Work.Bmp, 0, 0); Main.C.Restore(); }

    /// <summary>A piece drawn by the shared (smooth) code, as shaded pixels.</summary>
    private static void Piece2(Action<SKCanvas> draw, bool relief = true)
    {
        Work.Clear();
        Work.C.Save();
        draw(Work.C);
        Work.C.Restore();
        if (relief) Relief(Work);
        Lay();
    }

    // Finished pictures, blown up, kept while they're in use: a sprite only changes a few times a second, however
    // often the island redraws.
    private static readonly Dictionary<string, (SKImage img, long used)> Sprites = new();
    private static long _spriteUse;

    /// <summary>Forgets the finished pictures (they're made again as they're needed).</summary>
    internal static void LetGoSprites()
    {
        foreach (var s in Sprites.Values) s.img.Dispose();
        Sprites.Clear();
    }

    private static bool _hatOn;

    /// <summary>Shows the sprite called <paramref name="key"/>, making it with <paramref name="make"/> (onto
    /// <see cref="Main"/>) if it isn't kept. It's blown up in whole steps first so the pixels stay square and sharp,
    /// then fitted to the exact size.</summary>
    private static void Show(SKCanvas c, float x, float y, float px, float a, string key, Action make)
    {
        var m = c.TotalMatrix;
        float dot = Math.Max(MathF.Sqrt(m.ScaleX * m.ScaleX + m.SkewY * m.SkewY), MathF.Sqrt(m.ScaleY * m.ScaleY + m.SkewX * m.SkewX)) * px / Dots;
        int k = Math.Clamp((int)MathF.Ceiling(dot * 0.97f), 2, 8);
        key = k + "|" + key;
        if (!Sprites.TryGetValue(key, out var kept))
        {
            make();
            using var big = SKSurface.Create(new SKImageInfo(PW * k, PH * k, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var copy = new SKPaint { BlendMode = SKBlendMode.Src })
            using (var small = SKImage.FromBitmap(Main.Bmp))
                big.Canvas.DrawImage(small, SKRect.Create(0, 0, PW * k, PH * k), new SKSamplingOptions(SKFilterMode.Nearest), copy);
            kept.img = big.Snapshot();
            long bytes = Sprites.Values.Sum(s => s.img.Info.BytesSize64) + kept.img.Info.BytesSize64;
            foreach (var old in Sprites.OrderBy(s => s.Value.used).ToList())
            {
                if (bytes <= CX2.SpriteBytes) break;
                bytes -= old.Value.img.Info.BytesSize64;
                old.Value.img.Dispose();
                Sprites.Remove(old.Key);
            }
        }
        Sprites[key] = (kept.img, ++_spriteUse);
        using var p = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(G.A(a)) };
        float u = px / Dots;
        c.DrawImage(kept.img, SKRect.Create(x - PX0 * u, y - PY0 * u, PW * u, PH * u), new SKSamplingOptions(SKFilterMode.Linear), p);
    }

    // ---------- the whole head ----------

    private static void DrawPixel(SKCanvas c, CatPose pose, CatFace face, bool ball, float x, float y, float px, float a, double t, bool twitch)
    {
        long beat = (long)Math.Floor(t * 8);   // sprites move in steps, like a game's
        t = beat / 8.0;
        int sing = face == CatFace.Sing ? SingOpen < 0.3f ? 0 : SingOpen < 0.65f ? 1 : 2 : 0;
        Show(c, x, y, px, a, $"head|{_sp.Id}|{_sk.Id}|{_outfit}|{pose.Worn}|{face}|{ball}|{twitch}|{sing}|{beat % 400}", () => MakeHead(pose, face, ball, t, twitch));
    }

    private static void MakeHead(CatPose pose, CatFace face, bool ball, double t, bool twitch)
    {
        var coat = _sk;
        _style = "anime";      // the shared pieces (hats, scarves, headphones) sit where that style puts them
        _hard = true;
        try
        {
            _sk = PixelCoat(_sk);
            _girl = false;
            Layout();
            _handC = _sp.Anime ? Skin : Mix(_sk.Body, SKColors.White, 0.12f);
            Main.Clear();
            if (ball) PixelLoaf(t);
            else
            {
                _hatOn = pose.Worn is "hardhat" or "partyhat";
                if (_outfit != null || pose.Worn is "headphones" or "headset")
                    Piece2(g => { SmoothOutfitBack(g, 1, t); if (pose.Worn is "headphones" or "headset") Band(g, 1); });
                if (_sp.Anime) PixelGirl(pose, face, t);
                else PixelAnimal(face, t, twitch);
                if (pose.Worn == "partyhat")
                {
                    Tones(8, -8, Ramp(Palette['p']), "...44...", "...43...", "..5321..", "..4325..", ".453221.", ".432251.", "45322211", "32221110");
                    Tones(10, -10, Ramp(Palette['y']), ".44.", "4332", ".21.");
                }
                if (_outfit != null || pose.Worn is not (null or "partyhat"))
                    Piece2(g => { if (pose.Worn != "partyhat") Worn(g, pose.Worn, 1, t); SmoothOutfitFront(g, pose, 1, t); });
            }
        }
        finally { _hard = false; _style = "pixel"; _sk = coat; }
    }

    /// <summary>The coat for this style: very dark ones lifted a little so their tones can be told apart on the
    /// island, and the cat's own coat a warm grey tabby.</summary>
    private static CatSkin PixelCoat(CatSkin s)
    {
        if (_sp.Id == "cat" && ReferenceEquals(s, _sp.Natural)) return s with { Body = C(142, 128, 120), Mark = C(238, 228, 218), Ear = C(226, 158, 150) };
        s.Body.ToHsl(out float h, out float sat, out float l);
        return l < 26 ? s with { Body = SKColor.FromHsl(h, Math.Min(100, sat * 1.1f), 26 + l * 0.2f) } : s;
    }

    /// <summary>Walks the working sheet: every filled pixel gets the colour <paramref name="tone"/> picks.</summary>
    private static void Tint(Func<int, int, SKColor> tone)
    {
        var s = Work;
        var was = new bool[PW * PH];
        for (int i = 0; i < was.Length; i++) was[i] = s.Px[i] >> 24 > 110;
        _mask = was;
        for (int y = 0; y < PH; y++)
            for (int x = 0; x < PW; x++)
                if (was[y * PW + x]) s.Put(x - PX0, y - PY0, tone(x - PX0, y - PY0));
                else s.Px[y * PW + x] = 0;
    }
    private static bool[] _mask = Array.Empty<bool>();
    private static bool In(int x, int y)
    {
        x += PX0; y += PY0;
        return x >= 0 && y >= 0 && x < PW && y < PH && _mask[y * PW + x];
    }

    // ---------- the girls ----------

    private static void PixelGirl(CatPose pose, CatFace face, double t)
    {
        var hair = Ramp(_sk.Body);
        // The hair behind: the deep tones, lighter down the outer left, in long strands.
        Work.Clear();
        using (var back = BackHairPath(t)) using (var p = Fill(SKColors.White, 1)) Work.C.DrawPath(back, p);
        Tint((x, y) =>
        {
            int strand = Grain(x / 2, 0, 7) > 0.55f ? 1 : 0;
            if (!In(x - 1, y) || !In(x, y - 1)) return hair[2 + strand];             // catching the light
            if (!In(x + 1, y)) return hair[0];
            if (y > 2 && x is > 3 and < 20) return hair[0];                          // behind the face
            return hair[(x < 12 ? 1 : 0) + strand];
        });
        Lay();
        using (var inner = InnerEarsPath())
            if (inner != null)
            {
                var ear = Ramp(InnerEarColor);
                Work.Clear();
                using (var p = Fill(SKColors.White, 1)) Work.C.DrawPath(inner, p);
                Tint((x, y) => !In(x, y + 1) || !In(x + 1, y) ? ear[1] : !In(x, y - 1) ? ear[3] : ear[2]);
                Lay();
            }

        // The face, with the fringe's shadow on the brow.
        using var bangs = BangsPath();
        Work.Clear();
        using (var p = Fill(SKColors.White, 1)) Work.C.DrawPath(bangs, p);
        var fringe = new bool[PW * PH];
        for (int i = 0; i < fringe.Length; i++) fringe[i] = Work.Px[i] >> 24 > 110;
        bool Fringe(int x, int y) => y + PY0 >= 0 && fringe[(y + PY0) * PW + x + PX0];
        var skin = new[] { C(214, 138, 124), C(240, 180, 158), C(255, 222, 200), C(255, 236, 218) };
        Work.Clear();
        using (var p = Fill(SKColors.White, 1)) Work.C.DrawOval(SKRect.Create(2.4f, 1.6f, 11.2f, 10.0f), p);
        Tint((x, y) =>
        {
            if (Fringe(x, y - 1)) return skin[1];
            if (!In(x, y + 1)) return skin[1];
            if (!In(x + 1, y) || !In(x, y + 2)) return skin[1];
            return x < 9 && y is > 11 and < 14 ? skin[3] : skin[2];
        });
        Lay();
        if (_outfit == "hero") Piece2(g => SmoothOutfitMid(g, 1));
        Main.Put(12, 12, skin[1]);                                                   // a hint of a nose
        PixelFace(face, t);

        // The fringe: strands that part where it's cut, a deeper tone toward the tips, and a broken band of shine.
        Work.Clear();
        using (var p = Fill(SKColors.White, 1)) Work.C.DrawPath(bangs, p);
        Tint((x, y) =>
        {
            if (!In(x, y - 1)) return hair[3];
            // Where two locks part, a line of shade runs up from the notch.
            for (int k = 1; k <= 4; k++)
                if (!In(x, y + k))
                {
                    bool notch = In(x - 1, y + k) && In(x + 1, y + k) || In(x - 2, y + k) && In(x + 1, y + k);
                    if (notch) return hair[1];
                    break;
                }
            if (!In(x, y + 1) || !In(x + 1, y)) return hair[1];
            // The shine curves over the crown, broken by the strands.
            float band = 2.2f + (x - 11.5f) * (x - 11.5f) / 46f;
            float g = Grain(x, 3, 2);
            if (y >= band - 0.5f && y < band + 1.2f && g > 0.28f) return hair[x < 12 ? 5 : 4];
            if (y >= band + 1 && y < band + 2.4f && g > 0.62f) return hair[4];
            if (x > 16) return hair[Grain(x, 1, 5) > 0.5f ? 1 : 2];
            return hair[Grain(x, 2, 9) > 0.66f ? 3 : 2];
        });
        Lay();
        PixelAccessory(t);
        PixelBrows(face, hair[0]);
    }

    /// <summary>A shape on the working sheet in a ramp's tones, lit from the top left, then onto the picture.</summary>
    private static void Part(Action<SKCanvas, SKPaint> draw, SKColor[] r, int mid = 2, Func<int, int, int, int>? extra = null)
    {
        Work.Clear();
        using (var p = Fill(SKColors.White, 1)) draw(Work.C, p);
        Tint((x, y) =>
        {
            int tone = !In(x, y + 1) || !In(x + 1, y) ? mid - 1 : !In(x, y - 1) ? mid + 2 : !In(x - 1, y) ? mid + 1 : mid;
            return r[Math.Clamp(extra?.Invoke(x, y, tone) ?? tone, 0, 5)];
        });
        Lay();
    }

    /// <summary>Rows of digits, each a tone of <paramref name="r"/>.</summary>
    private static void Tones(int x, int y, SKColor[] r, params string[] rows)
    {
        for (int j = 0; j < rows.Length; j++)
            for (int i = 0; i < rows[j].Length; i++)
                if (rows[j][i] != '.') Main.Put(x + i, y + j, r[rows[j][i] - '0']);
    }

    private static void PixelAccessory(double t)
    {
        var r = Ramp(_sk.Ear);
        // Under a hat there's no room for a bow.
        if (_sp.Id == "hana" && (_hatOn || _outfit is not (null or "flower" or "halo") && Outfits.First(o => o.Id == _outfit).Hat)) return;
        switch (_sp.Id)
        {
            case "hana": Tones(13, -2, r, ".33...33.", "344323432", "322212221", "221101211", ".11...11."); break;
            case "yuki":
                Tones(0, 3, r, "33.32", "32121", "21.11");
                Tones(19, 3, r, "33.32", "32121", "21.11");
                break;
            case "hoshi": Tones(3, 1, r, "..4..", "45443", ".433.", ".3.2."); break;
            case "kuri":
                if (_outfit == null || !Outfits.First(o => o.Id == _outfit).Hat)
                {
                    Tones(6, -4, r, ".....32.....", "...444333...", ".4554333322.", "445433322221", "343322222111", ".0111111100.");
                }
                Tones(17, 5, Ramp(Palette['y']), "343", "2.2");
                break;
        }
    }

    // ---------- the animals ----------

    private static void PixelAnimal(CatFace face, double t, bool twitch)
    {
        var fur = Ramp(_sk.Body);
        var white = Ramp(Mix(_sk.Body, C(250, 242, 232), Light(_sk.Body) ? 0.75f : 0.62f));
        var mark = Ramp(_sk.Mark);

        if (_sp.Id == "panda")
        {
            Work.Clear();
            using (var p = Fill(SKColors.White, 1)) { Work.C.DrawCircle(3.0f, 2.8f, 2.1f, p); Work.C.DrawCircle(13.0f, 2.8f, 2.1f, p); }
            Tint((x, y) => !In(x, y - 1) || !In(x - 1, y) ? mark[4] : mark[2]);
            Lay();
        }
        Work.Clear();
        using (var head = HeadShape(twitch, out var inner))
        {
            using (var p = Fill(SKColors.White, 1)) Work.C.DrawPath(head, p);
            Tint((x, y) => Fur(x, y, fur, white, mark));
            Lay();
            if (inner != null)
            {
                var ear = Ramp(_sk.Ear);
                Work.Clear();
                using (var p = Fill(SKColors.White, 1)) Work.C.DrawPath(inner, p);
                Tint((x, y) => !In(x, y - 1) ? ear[1] : !In(x + 1, y) ? ear[1] : ear[2 + (Grain(x, y) > 0.6f ? 1 : 0)]);
                Lay();
                inner.Dispose();
            }
        }
        if (_sp.Id == "dog") Piece2(g => FloppyEars(g, 1, t));
        if (_outfit == "hero") Piece2(g => SmoothOutfitMid(g, 1));
        PixelFace(face, t);
        if (_sp.Whiskers)
        {
            var w = Mix(_sk.Body, SKColors.White, Light(_sk.Body) ? 0.9f : 0.72f);
            foreach (var (x, y) in new[] { (1, 13), (0, 13), (-1, 12), (-2, 12), (2, 15), (1, 15), (0, 16), (-1, 16) })
            {
                Main.Put(x, y, w);
                Main.Put(23 - x, y, w);
            }
        }
    }

    /// <summary>One pixel of an animal's head: its markings, then the light, then the tufts.</summary>
    private static SKColor Fur(int x, int y, SKColor[] fur, SKColor[] white, SKColor[] mark)
    {
        float cx = x - 11.5f;
        // The muzzle: a pale patch low in the middle, climbing a little between the eyes.
        bool muzzle = cx * cx / 30f + (y - 14.2f) * (y - 14.2f) / 10f < 1;
        var r = fur;
        switch (_sp.Id)
        {
            case "cat" or "mouse": if (muzzle || Math.Abs(cx) < 1.2f && y is > 8 and < 13) r = white; break;
            case "dog": if (muzzle || Math.Abs(cx) < 1.6f && y < 13) r = white; break;
            case "bear": if (muzzle) r = mark; break;
            case "fox": if (y > 10 + Math.Abs(Math.Abs(cx) - 6) * -0.25f + 1.2f && (Math.Abs(cx) > 3 || y > 12)) r = mark; break;
            case "panda":
            {
                float ex = Math.Abs(cx) - 4.4f, ey = y - 10.2f, k = ex * 0.85f + ey * -0.35f, l = ex * 0.35f + ey * 0.85f;
                if (k * k / 8.5f + l * l / 10f < 1) r = mark;
                break;
            }
        }
        int tone = 2;
        bool edgeL = !In(x - 1, y) || !In(x, y - 1), edgeR = !In(x + 1, y) || !In(x, y + 1);
        if (edgeL) tone = 4;
        else if (edgeR) tone = 0;
        else if (!In(x + 2, y) || !In(x, y + 2)) tone = 1;
        else if (x + y > 27) tone = 1;                                   // the side away from the light
        else if (x + y < 12) tone = 3;
        // Tufts: short clumps two wide, a tone up or down.
        float g = Grain((x + (y & 1)) / 2, y, 11);
        if (!edgeL && !edgeR) { if (g > 0.8f) tone++; else if (g < 0.2f) tone--; }
        // Tabby stripes: three on the brow, two on each cheek.
        if (_sp.Id == "cat" && ReferenceEquals(r, fur))
        {
            bool brow = y is >= 3 and <= 6 && (Math.Abs(cx) < 1 || Math.Abs(Math.Abs(cx) - 3) < 0.6f && y <= 5);
            bool cheek = Math.Abs(cx) > 7.4f && y is 9 or 12 && Math.Abs(cx) > 7.4f;
            if (brow || cheek) tone = 0;
        }
        return r[Math.Clamp(tone, 0, 4)];
    }

    private static void PixelLoaf(double t)
    {
        var fur = Ramp(_sk.Body);
        var white = Ramp(Mix(_sk.Body, C(250, 242, 232), 0.6f));
        var mark = Ramp(_sk.Mark);
        Work.Clear();
        using (var p = Fill(SKColors.White, 1))
        {
            Work.C.DrawRoundRect(SKRect.Create(1, 4, 14, 7), 3.6f, 3.6f, p);
            using var ears = new SKPath();
            Tri(ears, 2.0f, 5.4f, 2.4f, 2.0f, 5.0f, 4.6f);
            Tri(ears, 6.0f, 4.6f, 8.4f, 2.0f, 8.8f, 5.0f);
            Work.C.DrawPath(ears, p);
        }
        Tint((x, y) =>
        {
            bool tail = y > 12 && x > 8 && !(y == 13 && x < 11);
            int tone = !In(x, y - 1) || !In(x - 1, y) ? 4 : !In(x, y + 1) || !In(x + 1, y) ? 0 : y > 12 ? 1 : 2;
            if (y == 12 && x is > 9 and < 21) tone = 0;                  // the tail, wrapped round
            float g = Grain(x / 2, y, 11);
            if (tone is 1 or 2) { if (g > 0.8f) tone++; else if (g < 0.2f) tone--; }
            return (tail && x < 11 ? (_sp.Id is "fox" or "panda" ? mark : white) : fur)[Math.Clamp(tone, 0, 4)];
        });
        Lay();
        var ink = Ink;
        foreach (int ex in new[] { 5, 10 }) { Main.Put(ex, 10, ink); Main.Put(ex + 1, 11, ink); Main.Put(ex + 2, 10, ink); }
        Main.Put(8, 12, C(232, 130, 136)); Main.Put(9, 12, C(232, 130, 136));
    }

    // ---------- faces, pixel by pixel ----------

    /// <summary>Draws rows of letters at (x, y), each letter a colour from <paramref name="ink"/>; '.' is nothing. The
    /// mirrored copy is for the right eye.</summary>
    private static void Dot(int x, int y, Func<char, SKColor> ink, bool both, params string[] rows)
    {
        for (int r = 0; r < rows.Length; r++)
            for (int i = 0; i < rows[r].Length; i++)
            {
                char ch = rows[r][i];
                if (ch == '.') continue;
                Main.Put(x + i, y + r, ink(ch));
                if (both) Main.Put(23 - x - i, y + r, ink(ch == 'w' ? 'W' : ch));
            }
    }

    private static void PixelFace(CatFace face, double t)
    {
        bool girl = _sp.Anime;
        var iris = girl ? _sp.Iris : AnimalIris;
        bool darkFace = !girl && !Light(_sk.Body) && _sp.Id is not "panda";
        var ink = girl ? Ink : C(34, 26, 32);
        // Lines straight on dark fur (a closed eye) are drawn pale instead.
        var line = _sp.Id == "panda" || darkFace && _sk.Body.Red * 0.3f + _sk.Body.Green * 0.59f + _sk.Body.Blue * 0.11f < 100 ? C(250, 244, 236) : ink;
        SKColor Col(char ch) => ch switch
        {
            'K' => ink, 'A' => line,
            'W' or 'w' => SKColors.White,
            'D' => Mix(iris, C(30, 12, 30), 0.68f), 'I' => Mix(iris, C(60, 10, 30), 0.14f), 'L' => Mix(iris, C(255, 240, 200), 0.5f),
            'B' => girl ? C(255, 158, 160) : Mix(_sk.Body, C(255, 120, 130), 0.5f),
            'R' => C(255, 74, 120), 'r' => C(255, 168, 190),
            'M' => C(126, 34, 54), 'T' => C(246, 122, 138), 'N' => C(232, 128, 136), 'n' => C(190, 84, 100),
            'l' => girl ? C(196, 84, 98) : C(84, 48, 54),
            'S' => C(26, 26, 34), 's' => C(84, 90, 116), 'c' => C(150, 214, 255),
            _ => ink,
        };
        void Eyes(params string[] rows) => Dot(5, 8, Col, true, rows);
        void One(bool left, params string[] rows)
        {
            for (int r = 0; r < rows.Length; r++)
                for (int i = 0; i < rows[r].Length; i++)
                    if (rows[r][i] != '.') Main.Put(left ? 5 + i : 18 - i, 8 + r, Col(rows[r][i]));
        }
        // The open eye (its outer corner first). The girls': a heavy lash, a deep iris that glows at the bottom. The
        // animals': round and black with a big spark, a pale lower lid.
        string[] open = girl
            ? new[] { ".KKKK", "KKDDK", ".WDWI", ".WIIL", "..LL." }
            : new[] { ".KKK.", "KWWKK", "KWKKK", "KKDIK", ".KIK." };
        string[] half = girl
            ? new[] { ".....", "KKKKK", ".WDDI", ".WIIL", "..LL." }
            : new[] { ".....", "KKKKK", "KWKKK", "KKDIK", ".KIK." };
        string[] wide = girl
            ? new[] { ".KKKK", "KWWWK", ".WDWW", ".WDWW", "..WW." }
            : new[] { ".KKK.", "KWWWK", "KWKWK", "KWWWK", ".KKK." };
        string[] happy = girl ? new[] { ".....", ".AAA.", "A...A" } : new[] { ".....", ".AAA.", "AA.AA" };
        string[] shut = girl ? new[] { ".....", ".....", "A...A", ".AAA." } : new[] { ".....", ".....", "AA.AA", ".AAA." };
        void Blush(bool strong = false)
        {
            if (!girl && _sp.Id == "panda") return;
            int y = 13;
            foreach (int x in strong ? new[] { 4, 5, 6 } : new[] { 5, 6 }) { Main.Put(x, y, Col('B')); Main.Put(23 - x, y, Col('B')); }
        }
        // Mouths. The animals have a nose and the line under it.
        int my = girl ? 14 : 14;
        if (!girl) Dot(10, 12, Col, false, _sp.Id is "bear" or "dog" or "panda" ? new[] { "KKKK", ".KK." } : new[] { ".NN.", ".nn." });
        void Mouth(string k)
        {
            switch (k)
            {
                case "smile": if (girl) Dot(10, my, Col, false, "l..l", ".ll."); else Dot(9, my, Col, false, "l....l", ".llll."); break;
                case "small": Dot(11, my + (girl ? 0 : 1), Col, false, "ll"); break;
                case "open": if (girl) Dot(10, my, Col, false, "MMMM", "MTTM", ".TT."); else Dot(9, my, Col, false, "lMMMMl", ".MTTM.", "..TT.."); break;
                case "o": Dot(11, my, Col, false, "MM", "MM"); break;
                case "big": Dot(10, my - (girl ? 1 : 0), Col, false, ".MM.", "MMMM", "MTTM", ".TT."); break;
                case "flat": Dot(10, my + (girl ? 0 : 1), Col, false, "llll"); break;
                case "frown": Dot(10, my, Col, false, ".ll.", "l..l"); break;
                case "wavy": Dot(9, my, Col, false, ".l..l.", "l.ll.l"); break;
            }
        }
        switch (face)
        {
            case CatFace.Open: Blush(); Eyes(open); Mouth("smile"); break;
            case CatFace.Happy: Blush(true); Eyes(happy); Mouth("open"); break;
            case CatFace.Closed: Blush(); Eyes(shut); Mouth("small"); break;
            case CatFace.Determined: Eyes(half); Mouth("flat"); break;
            case CatFace.XEyes: Blush(); Eyes("A....", ".AA..", "...A.", ".AA..", "A...."); Mouth("wavy"); break;
            case CatFace.Spiral:
            {
                // A square curl, turning a quarter at a time.
                string[] curl = { "AAAAA", "A....", "A.AAA", "A...A", "AAAAA" };
                for (int q = (int)(t * 6) & 3; q > 0; q--)
                    curl = Enumerable.Range(0, 5).Select(r => new string(Enumerable.Range(0, 5).Select(i => curl[4 - i][r]).ToArray())).ToArray();
                Eyes(curl); Mouth("wavy");
                break;
            }
            case CatFace.Surprised: Eyes(wide); Mouth("o"); break;
            case CatFace.Grumpy: Blush(true); Eyes(half); Mouth("frown"); break;
            case CatFace.Love: Blush(true); Eyes(".R.R.", "RrRRR", "RRRRR", ".RRR.", "..R.."); Mouth("smile"); break;
            case CatFace.Droopy: Blush(); Eyes(half); Mouth("small"); break;
            case CatFace.Wink: Blush(true); One(true, open); One(false, happy); Mouth("open"); break;
            case CatFace.Sing: Blush(true); Eyes(happy); Mouth(SingOpen < 0.3f ? "small" : SingOpen < 0.65f ? "o" : "big"); break;
            case CatFace.Yawn: Eyes(shut); Mouth("big"); Main.Put(19, 11, Col('c')); Main.Put(19, 12, Col('c')); break;
            case CatFace.Shades:
                Blush();
                Dot(4, 8, Col, true, "SSSSSSSS", "SSsSSSS.", "SsSSSSS.", ".SSSSS..");
                Mouth("smile");
                break;
        }
    }

    private static void PixelBrows(CatFace face, SKColor col)
    {
        if (face == CatFace.Determined || face == CatFace.Grumpy)
            foreach (var (x, y) in new[] { (5, 6), (6, 7), (7, 7), (8, 8) }) { Main.Put(x, y, col); Main.Put(23 - x, y, col); }
    }

    // ---------- the body ----------

    private static void PixelBody(SKCanvas c, float x, float y, float px, float a, double t, float walk, float dir)
    {
        long beat = (long)Math.Floor(t * 8);
        t = beat / 8.0;
        walk = walk < 0 ? -1 : MathF.Floor(walk * 8) / 8;
        static float Q(float v) => MathF.Round(v * 6) / 6;
        float arms = Q(ArmsUp), wl = arms > 0 ? Q(ArmWaveL) : 0, wr = arms > 0 ? Q(ArmWaveR) : 0;
        Show(c, x, y, px, a, $"body|{_sp.Id}|{_sk.Id}|{_outfit}|{walk}|{dir}|{arms}|{wl}|{wr}|{beat % 400}", () =>
        {
            var was = (ArmsUp, ArmWaveL, ArmWaveR);
            (ArmsUp, ArmWaveL, ArmWaveR) = (arms, wl, wr);
            MakeBody(t, walk, dir);
            (ArmsUp, ArmWaveL, ArmWaveR) = was;
        });
    }

    private static void MakeBody(double t, float walk, float dir)
    {
        var coat = _sk;
        _style = "anime";
        _hard = true;
        try
        {
            _sk = PixelCoat(_sk);
            float step = walk < 0 ? 0 : MathF.Sin(walk * MathF.PI * 2), sway = (float)Math.Sin(t * 2.2) * 0.25f + dir * 0.4f;
            Main.Clear();
            if (_sp.Anime) PixelGirlBody(step, sway, t); else PixelAnimalBody(step, sway, t, dir);
        }
        finally { _hard = false; _style = "pixel"; _sk = coat; }
    }

    /// <summary>A girl's body: a jacket-dress with a white collar and a ribbon in her accent colour, sleeves, legs in
    /// socks, shoes.</summary>
    private static void PixelGirlBody(float step, float sway, double t)
    {
        var dress = Ramp(Mix(_sp.Iris, C(38, 34, 58), 0.42f));
        var sleeve = OutfitSleeve is { } sl ? Ramp(sl) : dress;
        var cuff = Ramp(C(240, 234, 232));
        var skin = Ramp(C(255, 218, 196));
        var ribbon = Ramp(_sk.Ear);
        var shoe = Ramp(OutfitBoots ?? C(92, 52, 60));
        float ox = sway * 0.2f;
        if (_outfit != null) Piece2(g => OutfitBehindBody(g, 1, t, ox, 10.4f, 16.0f, 0));
        // Legs, socks and shoes, stepping (whole pixels).
        foreach (var (lx, lift) in new[] { (8, Math.Max(0, step)), (13, Math.Max(0, -step)) })
        {
            int up = (int)MathF.Round(lift * 1.6f), foot = 27 - up;
            for (int y = 22; y < foot - 1; y++)
            {
                var r = y >= foot - 3 ? cuff : skin;
                Main.Put(lx, y, r[3]); Main.Put(lx + 1, y, r[2]); Main.Put(lx + 2, y, r[1]);
            }
            Tones(lx < 12 ? lx - 1 : lx, foot - 1, shoe, lx < 12 ? "4322" : "3322", "2111");
        }
        // Sleeves swinging opposite the legs, with a hand at the end; raised when she dances.
        foreach (var (ax, k, wave) in new[] { (4.6f, step, ArmWaveL), (11.4f, -step, ArmWaveR) })
        {
            float side = ax < 8 ? -1 : 1, sx = ax - side * 0.5f;
            float ex = ax + side * 0.7f + k * 0.7f + side * ArmsUp * (4.9f + wave), ey = 14.2f - ArmsUp * (6.2f + 1.2f * wave);
            Part((g, p) => { p.Style = SKPaintStyle.Stroke; p.StrokeWidth = 1.9f; p.StrokeCap = SKStrokeCap.Square; g.DrawLine(sx, 11.8f, sx + (ex - sx) * 0.75f, 11.8f + (ey - 11.8f) * 0.75f, p); }, sleeve, side < 0 ? 2 : 1);
            Part((g, p) => g.DrawRect(ex - 0.67f, ey - 0.3f, 1.34f, 1.34f, p), skin);
        }
        // The dress.
        float flare = 0.4f * MathF.Abs(step), lean = sway * 0.4f;
        using var d = new SKPath();
        d.MoveTo(5.4f + ox, 10.2f); d.LineTo(10.6f + ox, 10.2f); d.LineTo(12.0f + flare + lean, 15.4f); d.LineTo(4.0f - flare + lean, 15.4f); d.Close();
        Part((g, p) => g.DrawPath(d, p), dress, 2, (x, y, tone) =>
            y == 21 ? 4 : x > 14 && tone == 2 ? 1 : (x == 9 || x == 14) && y > 18 ? 1 : tone);
        Tones(8, 16, cuff, "45445443", ".344443.");
        Tones(10, 17, ribbon, "4223", "3..2");
        if (_outfit != null) Piece2(g => OutfitOnBody(g, d, 1, t, ox, 10.4f, 16.0f));
    }

    /// <summary>An animal's body: a soft pear shape with a pale chest, two front paws and a tail.</summary>
    private static void PixelAnimalBody(float step, float sway, double t, float dir)
    {
        var fur = Ramp(_sk.Body);
        var pale = Ramp(_sp.Id is "fox" or "bear" ? _sk.Mark : Mix(_sk.Body, C(250, 242, 232), Light(_sk.Body) ? 0.75f : 0.62f));
        var dark = Ramp(_sk.Mark);
        bool panda = _sp.Id == "panda";
        int Tuft(int x, int y, int tone)
        {
            float g = Grain((x + (y & 1)) / 2, y, 31);
            return tone == 2 ? g > 0.8f ? 3 : g < 0.2f ? 1 : 2 : tone;
        }

        float side = dir != 0 ? -dir : 1, swish = (float)Math.Sin(t * 3.1) * 1.2f, ox = sway * 0.3f;
        using (var tail = new SKPath())
        {
            if (_sp.Id == "bunny") tail.AddCircle(8 + side * 4.9f, 15.4f, 1.5f);
            else if (_sp.Id is "bear" or "panda") tail.AddCircle(8 + side * 4.7f, 15.0f, 1.2f);
            else
            {
                tail.MoveTo(8 + side * 3.6f, 16.0f);
                tail.CubicTo(8 + side * 7.4f, 16.4f, 8 + side * (7.8f + swish * 0.3f), 13.2f, 8 + side * (6.4f + swish), 10.6f);
            }
            float w = _sp.Id switch { "fox" => 3.0f, "mouse" => 0.9f, _ => 1.9f };
            bool puff = _sp.Id is "bunny" or "bear" or "panda";
            var tr = _sp.Id == "mouse" ? Ramp(_sk.Ear) : _sp.Id == "bunny" ? pale : fur;
            Part((g, p) => { if (!puff) { p.Style = SKPaintStyle.Stroke; p.StrokeWidth = w; p.StrokeCap = SKStrokeCap.Round; } g.DrawPath(tail, p); }, tr, 2,
                (x, y, tone) => _sp.Id == "cat" && y % 4 == 0 ? 0 : Tuft(x, y, tone));
            if (_sp.Id is "fox" or "cat")
            {
                float tx = 8 + side * (6.4f + swish);
                Part((g, p) => g.DrawCircle(tx, 10.7f, _sp.Id == "fox" ? 1.5f : 0.95f, p), _sp.Id == "fox" ? dark : pale);
            }
        }

        if (_outfit != null) Piece2(g => OutfitBehindBody(g, 1, t, ox, 9.8f, 16.9f, dir));
        using var body = new SKPath();
        body.MoveTo(5.0f + ox, 9.6f); body.LineTo(11.0f + ox, 9.6f);
        body.CubicTo(12.4f + ox, 11.4f, 13.0f, 13.6f, 12.7f, 16.6f);
        body.QuadTo(12.4f, 17.9f, 11.0f, 18.0f); body.LineTo(5.0f, 18.0f); body.QuadTo(3.6f, 17.9f, 3.3f, 16.6f);
        body.CubicTo(3.0f, 13.6f, 3.6f + ox, 11.4f, 5.0f + ox, 9.6f);
        body.Close();
        Part((g, p) => g.DrawPath(body, p), fur, 2, (x, y, tone) =>
            y < 18 ? Math.Min(tone, 1) : _sp.Id == "cat" && (x < 7 || x > 16) && y is 19 or 22 && tone >= 1 ? 0 : x > 15 && tone == 2 ? 1 : Tuft(x, y, tone));
        // The chest: shaded under the chin, ragged at the bottom.
        Part((g, p) => g.DrawOval(SKRect.Create(5.4f + ox, 9.4f, 5.2f, 6.6f), p), pale, 3, (x, y, tone) => y < 17 ? 1 : y < 18 ? 2 : Math.Max(2, tone));
        if (_outfit != null) Piece2(g => OutfitOnBody(g, body, 1, t, ox, 9.8f, 16.9f));

        // The front paws, stepping.
        var paw = OutfitBoots is { } boots ? Ramp(boots) : panda || _sp.Id == "fox" ? Ramp(panda ? _sk.Mark : _sk.Ear) : _sp.Id is "cat" or "dog" ? pale : fur;
        var arm = OutfitSleeve is { } sl ? Ramp(sl) : panda ? dark : fur;
        foreach (var (pxl, lift) in new[] { (7, Math.Max(0, step)), (13, Math.Max(0, -step)) })
        {
            if (ArmsUp > 0.5f) break;
            int y0 = 21 - (int)MathF.Round(lift * 1.6f);
            for (int y = y0; y < y0 + 4; y++) { Main.Put(pxl - 1, y, arm[0]); Main.Put(pxl, y, arm[3]); Main.Put(pxl + 1, y, arm[2]); Main.Put(pxl + 2, y, arm[2]); Main.Put(pxl + 3, y, arm[1]); Main.Put(pxl + 4, y, arm[0]); }
            Tones(pxl - 1, y0 + 4, paw, "043320", "433322", "212120");
        }
        if (ArmsUp > 0.01f)
            foreach (var (s, wave) in new[] { (-1f, ArmWaveL), (1f, ArmWaveR) })
            {
                // Out past the sides of the head, so they show beside it.
                float bx = 8 + ox + s * 4.0f, ex = 8 + ox + s * (4.4f + ArmsUp * (5.0f + wave)), ey = 12.2f - ArmsUp * (4.6f + 1.4f * wave);
                Part((g, p) => { p.Style = SKPaintStyle.Stroke; p.StrokeWidth = 2.1f; p.StrokeCap = SKStrokeCap.Round; g.DrawLine(bx, 12.2f, ex, ey, p); }, arm);
                Part((g, p) => g.DrawRect(ex - 1.33f, ey - 1.33f, 2.67f, 2.67f, p), paw);
            }
    }
}
