using SkiaSharp;

namespace Cacad;

/// <summary>A themed outfit the companion can wear on top of its coat, unlocked at <paramref name="Level"/>.
/// <paramref name="Hat"/>: the outfit includes headwear (hidden while a pose wears a hard hat or party hat).</summary>
public sealed record CatOutfit(string Id, string Name, bool Hat, int Level);

/// <summary>Outfits: costumes drawn over any companion in any art style. Each one is pixel art for the Pixel style
/// and smooth shapes for the others, in three layers: behind the head (a cape, wings), on the face under the eyes
/// (a hero's mask), and in front (hats, neckwear, an eyepatch, a helmet's glass).</summary>
public static partial class CatArt
{
    public static readonly CatOutfit[] Outfits =
    {
        // In unlock order: each level up to 9 brings two or three.
        new("none", "None", false, 1),
        new("cowboy", "Cowboy", true, 2),
        new("flower", "Flower", true, 2),
        new("bow", "Big bow", true, 2),
        new("pirate", "Pirate", true, 3),
        new("beanie", "Beanie", true, 3),
        new("summer", "Beach day", true, 3),
        new("ninja", "Ninja", false, 4),
        new("chef", "Chef", true, 4),
        new("bee", "Bumblebee", true, 4),
        new("sailor", "Sailor", true, 5),
        new("detective", "Detective", true, 5),
        new("crown", "Crown", true, 5),
        new("rockstar", "Rockstar", true, 6),
        new("graduate", "Graduate", true, 6),
        new("pumpkin", "Pumpkin", true, 6),
        new("hero", "Superhero", false, 7),
        new("halo", "Halo", true, 7),
        new("bat", "Little bat", false, 7),
        new("viking", "Viking", true, 8),
        new("santa", "Holiday", true, 8),
        new("astronaut", "Astronaut", true, 9),
        new("wizard", "Wizard", true, 9),
    };

    /// <summary>The outfits that were hats before outfits: drawn by the hat art (DrawHat / GirlHat).</summary>
    private static bool HatOnly(string id) => id is "flower" or "beanie" or "bow" or "crown" or "halo" or "wizard";

    private static string? _outfit;

    private static void UseOutfit(string? id) => _outfit = id is null or "none" || Outfits.All(o => o.Id != id) ? null : id;

    private static bool HatAllowed(CatPose pose) => pose.Worn is not ("hardhat" or "partyhat");

    // Extra colours for the costumes.
    private static readonly Dictionary<char, SKColor> OutfitInk = new()
    {
        ['t'] = new SKColor(206, 150, 88),    // tan leather
        ['N'] = new SKColor(112, 70, 40),     // dark brown
        ['B'] = new SKColor(44, 70, 150),     // navy
        ['O'] = new SKColor(206, 98, 30),     // deep orange
        ['C'] = new SKColor(246, 232, 200),   // cream
        ['x'] = new SKColor(232, 196, 120),   // straw
        ['L'] = new SKColor(60, 150, 80),     // leaf
        ['h'] = new SKColor(52, 52, 60),      // hat black (lifted so it shows on the island)
        ['P'] = new SKColor(96, 66, 150),     // bat purple
    };

    private static SKColor Ink2(char ch) => OutfitInk.TryGetValue(ch, out var col) ? col : Palette[ch];

    // ================= pixel =================

    private static void PArt(SKCanvas c, float x, float y, float px, float a, int col, int row, params string[] rows)
    {
        using var p = new SKPaint();
        for (int r = 0; r < rows.Length; r++)
            for (int i = 0; i < rows[r].Length; i++)
            {
                char ch = rows[r][i];
                if (ch == '.') continue;
                p.Color = Ink2(ch).WithAlpha(G.A(a));
                Cell(c, p, x, y, px, col + i, row + r);
            }
    }

    /// <summary>Whether the head has fur at this cell (row 0 = the top of the 11-row face).</summary>
    private static bool HeadAt(int col, int row)
    {
        int r = row + Head.Length - 11;
        return r >= 0 && r < Head.Length && col >= 0 && col < 16 && Head[r][col] != '.';
    }

    /// <summary>Paint the head's own cells across rows <paramref name="from"/>..<paramref name="to"/> (a band or a mask that follows its shape).</summary>
    private static void PBand(SKCanvas c, float x, float y, float px, float a, int from, int to, char ch)
    {
        using var p = new SKPaint { Color = Ink2(ch).WithAlpha(G.A(a)) };
        for (int row = from; row <= to; row++)
            for (int col = 0; col < 16; col++)
                if (HeadAt(col, row)) Cell(c, p, x, y, px, col, row);
    }

    /// <summary>Behind the head.</summary>
    private static void PixelOutfitBack(SKCanvas c, float x, float y, float px, float a, double t)
    {
        switch (_outfit)
        {
            case "hero":
            {
                using var cape = new SKPaint { Color = Palette['r'].WithAlpha(G.A(a)) };
                using var dark = new SKPaint { Color = OutfitInk['O'].WithAlpha(G.A(a)) };
                for (int row = 6; row <= 11; row++)
                {
                    int spread = (row - 6) / 3, flutter = (int)MathF.Round(MathF.Sin((float)t * 3 + row * 0.7f) * 0.8f);
                    for (int col = 0 - spread; col <= 15 + spread + flutter; col++)
                        Cell(c, col == 15 + spread + flutter ? dark : cape, x, y, px, col, row);
                }
                break;
            }
            case "bat":
            {
                int flap = MathF.Sin((float)t * 3) > 0.3f ? 1 : 0;
                string[] wing = { "PP.....", "PPPP...", ".PPPPP.", "P.PPPPP", "...P.PP" };
                PArt(c, x, y, px, a, -6, 1 - flap, wing);
                PArt(c, x, y, px, a, 15, 1 - flap, wing.Select(r => new string(r.Reverse().ToArray())).ToArray());
                break;
            }
            case "bee":
            {
                using var w = new SKPaint { Color = new SKColor(200, 240, 255).WithAlpha(G.A(a * (0.55f + 0.2f * MathF.Sin((float)t * 14)))) };
                string[] wing = { ".ww", "www", "www", "ww." };
                foreach (var (col, rows) in new[] { (-3, wing), (16, wing.Select(r => new string(r.Reverse().ToArray())).ToArray()) })
                    for (int r = 0; r < rows.Length; r++)
                        for (int i = 0; i < rows[r].Length; i++)
                            if (rows[r][i] != '.') Cell(c, w, x, y, px, col + i, 2 + r);
                break;
            }
            case "ninja":
            {
                // The headband's tails, streaming out behind on the right.
                int wave = MathF.Sin((float)t * 5) > 0 ? 0 : 1;
                PArt(c, x, y, px, a, 15, 3, "rr...", ".rrr" + (wave == 0 ? "r" : "."), "..r" + (wave == 1 ? "rr" : ".."));
                break;
            }
        }
    }

    /// <summary>On the head, under the face.</summary>
    private static void PixelOutfitMid(SKCanvas c, float x, float y, float px, float a)
    {
        if (_outfit == "hero") PArt(c, x, y, px, a, 1, 4, ".BBBBB..BBBBB.", "BBBBBBBBBBBBBB", "BBBBBBBBBBBBBB", ".BBB......BBB.");
    }

    /// <summary>In front: hats, neckwear and the rest.</summary>
    private static void PixelOutfitFront(SKCanvas c, CatPose pose, float x, float y, float px, float a, double t)
    {
        bool hat = HatAllowed(pose);
        if (_outfit != null && HatOnly(_outfit)) { if (hat) DrawHat(c, _outfit, x, y, px, a, t); return; }
        switch (_outfit)
        {
            case "cowboy":
                if (hat) PArt(c, x, y, px, a, 0, -5,
                    "....ttt..ttt....",
                    "....tttttttt....",
                    "....tttttttt....",
                    "tt..NNNyNNNN..tt",
                    ".tttttttttttttt.");
                PArt(c, x, y, px, a, 3, 10, "rrCrrrrrCr", "..rrrCrr..", "....rr....");
                break;
            case "pirate":
                if (hat) PArt(c, x, y, px, a, 0, -5,
                    ".....hhhhhh.....",
                    "h...hhhwwhhh...h",
                    "hh.hhhhwwhhhh.hh",
                    "hhhhhhhhhhhhhhhh",
                    ".yyyyyyyyyyyyyy.");
                PArt(c, x, y, px, a, 2, 3, "...........kk", "..........k..", "........kk...", "kkkkk.kk.....", "kkkkk........", "kkkk.........");
                break;
            case "astronaut":
            {
                if (!hat) break;
                using var glass = new SKPaint { Color = new SKColor(150, 220, 255).WithAlpha(G.A(a * 0.16f)) };
                using var ring = new SKPaint { Color = new SKColor(225, 235, 245).WithAlpha(G.A(a * 0.9f)) };
                using var glare = new SKPaint { Color = SKColors.White.WithAlpha(G.A(a * 0.75f)) };
                for (int row = -3; row <= 11; row++)
                    for (int col = -3; col <= 18; col++)
                    {
                        float dx = (col + 0.5f - 8) / 9.6f, dy = (row + 0.5f - 4.5f) / 7.6f, d = dx * dx + dy * dy;
                        if (d <= 0.82f) Cell(c, glass, x, y, px, col, row);
                        else if (d <= 1.0f) Cell(c, ring, x, y, px, col, row);
                    }
                Cell(c, glare, x, y, px, 1, 0); Cell(c, glare, x, y, px, 2, -1); Cell(c, glare, x, y, px, 0, 1);
                PArt(c, x, y, px, a, 1, 11, "wwwwbwwwwrwwww");
                break;
            }
            case "ninja":
                PBand(c, x, y, px, a, 3, 3, 'r');
                PArt(c, x, y, px, a, 6, 3, "ssss");
                PBand(c, x, y, px, a, 8, 10, 'd');
                break;
            case "viking":
                if (hat) PArt(c, x, y, px, a, 0, -5,
                    "C..............C",
                    "CC...ssssss...CC",
                    ".CC.ssssssss.CC.",
                    "..CCssssssssCC..",
                    "..gggyggggyggg..");
                PArt(c, x, y, px, a, 1, 10, "n.n.n.n.n.n.n.", "nnnnnnnnnnnnnn");
                break;
            case "detective":
                if (hat) PArt(c, x, y, px, a, 0, -4,
                    ".....NNN.NNN....",
                    "....NNNNNNNN....",
                    "....kkkkkkkk....",
                    "..NNNNNNNNNNNN..");
                PArt(c, x, y, px, a, 8, 3, ".yyyy.", "y....y", "y....y", "y....y", "y....y", ".yyyy.", ".....y", "......y");
                break;
            case "chef":
                if (hat) PArt(c, x, y, px, a, 0, -6,
                    "...www.ww.www...",
                    "...wwwwwwwwww...",
                    "...wwwwwwwwww...",
                    "....wwwwwwww....",
                    "....wswswsws....",
                    "....wswswsws....");
                PArt(c, x, y, px, a, 4, 10, "rrrrrrrr", "...rr...");
                break;
            case "rockstar":
                if (hat) PArt(c, x, y, px, a, 0, -6,
                    "......p..p......",
                    "......pppp......",
                    ".......pp.......",
                    "......pppp......",
                    ".......pp.......",
                    "......pppp......");
                PArt(c, x, y, px, a, 3, 10, "dsdsdsdsds", ".s.s.s.s.s");
                break;
            case "sailor":
                if (hat) PArt(c, x, y, px, a, 0, -4,
                    ".....wwwwww.....",
                    "....wwwwwwww....",
                    "...wwwwwwwwww...",
                    "...BBBBBBBBBB...");
                PArt(c, x, y, px, a, 2, 10, "BBBBBrrBBBBB", "..wwwrrwww..", ".....rr.....");
                break;
            case "graduate":
            {
                if (hat)
                {
                    PArt(c, x, y, px, a, 0, -4,
                        "..hhhhhhhhhhhh..",
                        ".hhhhhhhyhhhhhh.",
                        "....hhhhhhhh....",
                        "....hhhhhhhh....");
                    int sway = MathF.Sin((float)t * 2) > 0 ? 1 : 0;
                    PArt(c, x, y, px, a, 9, -3, "yyyy");
                    PArt(c, x, y, px, a, 12 + sway, -2, "y", "y", "y");
                }
                PArt(c, x, y, px, a, 5, 10, "rr..rr", "rrrrrr", "rr..rr");
                break;
            }
            case "summer":
                if (hat) PArt(c, x, y, px, a, 0, -4,
                    ".....xxxxxx.....",
                    ".....xxxxxxrpr..",
                    "....pppppppppr..",
                    "xxxxxxxxxxxxxxxx");
                PArt(c, x, y, px, a, 2, 10, "pyrpGpyrpGpy", "..GpyrpGpy..");
                break;
            case "santa":
                if (hat) PArt(c, x, y, px, a, 0, -5,
                    "..........rrww..",
                    "........rrrrww..",
                    "......rrrrrr....",
                    ".....rrrrrrrr...",
                    "..wwwwwwwwwwww..");
                PArt(c, x, y, px, a, 2, 10, "GrGrGrGrGrGr", "........Gr..", "........rG..");
                break;
            case "bee":
            {
                if (hat)
                {
                    int bob = MathF.Sin((float)t * 4) > 0 ? 0 : 1;
                    PArt(c, x, y, px, a, 2, -4 + bob, "yy.......yy", "yy.......yy");
                    PArt(c, x, y, px, a, 3, -2, ".d.....d.", "..d...d..");
                }
                PArt(c, x, y, px, a, 2, 10, "yykkyykkyykk");
                break;
            }
            case "pumpkin":
                if (hat) PArt(c, x, y, px, a, 0, -6,
                    "........nL......",
                    ".......nLL......",
                    "....oooOooOoo...",
                    "...ooyoOooOyoo..",
                    "...oooOooOoooo..",
                    "....ooOkkkOoo...");
                break;
        }
    }

    // ================= smooth =================

    /// <summary>Where a hat's brim sits and where the neck is, per style, in grid units.</summary>
    private static float HatY => _sp.Anime ? 1.5f : _style switch { "toon" => 2.0f, "cute" => 3.0f, _ => 2.6f };
    private static float NeckY => _sp.Anime ? 11.2f : _style switch { "toon" => 9.8f, "cute" => 11.0f, _ => 10.8f };
    private static float NeckK => !_sp.Anime && _style == "toon" ? 0.62f : 1f;

    /// <summary>The face's outline, to clip a mask to.</summary>
    private static SKPath FacePath()
    {
        var p = new SKPath();
        if (_sp.Anime) p.AddOval(_style == "cute" ? SKRect.Create(2.0f, 1.8f, 12.0f, 10.0f) : SKRect.Create(2.4f, 1.6f, 11.2f, 10.0f));
        else if (_style == "toon") ToonBust(p);
        else if (_style == "cute") p.AddRoundRect(SKRect.Create(1.0f, 2.3f, 14.0f, 9.1f), 6.0f, 4.5f);
        else p.AddOval(SKRect.Create(1.5f, 1.9f, 13.0f, 9.4f));
        return p;
    }

    /// <summary>Fill a costume piece and outline it in a deeper shade (or chalk it, in the sketch style).</summary>
    private static void Piece(SKCanvas c, SKPath path, SKColor col, float a, float? w = null)
    {
        if (_style == "sketch")
        {
            using (var f = Fill(col.WithAlpha(120), a)) c.DrawPath(path, f);
            SketchLine(c, path, _girl ? new SKColor(44, 38, 48) : Mix(col, SKColors.White, 0.5f), a, 0.22f);
            return;
        }
        using (var f = Fill(col, a)) c.DrawPath(path, f);
        using (var o = Line(Mix(col, SKColors.Black, 0.4f), a, w ?? (_style == "cute" ? 0.34f : 0.2f))) c.DrawPath(path, o);
    }

    private static void PieceRect(SKCanvas c, SKRect r, float rad, SKColor col, float a)
    {
        using var p = new SKPath();
        p.AddRoundRect(r, rad, rad);
        Piece(c, p, col, a);
    }

    private static void PieceOval(SKCanvas c, SKRect r, SKColor col, float a)
    {
        using var p = new SKPath();
        p.AddOval(r);
        Piece(c, p, col, a);
    }

    private static void Star(SKPath p, float cx, float cy, float r)
    {
        for (int i = 0; i < 10; i++)
        {
            float ang = -MathF.PI / 2 + i * MathF.PI / 5, rr = i % 2 == 0 ? r : r * 0.45f;
            float px = cx + rr * MathF.Cos(ang), py = cy + rr * MathF.Sin(ang);
            if (i == 0) p.MoveTo(px, py); else p.LineTo(px, py);
        }
        p.Close();
    }

    private static SKColor K(char ch) => Ink2(ch);

    /// <summary>Behind the head (grid units, canvas already scaled).</summary>
    private static void SmoothOutfitBack(SKCanvas c, float a, double t)
    {
        switch (_outfit)
        {
            case "hero":
            {
                float f = MathF.Sin((float)t * 3) * 0.6f;
                using var p = new SKPath();
                p.MoveTo(2.6f, 4.8f); p.LineTo(13.4f, 4.8f);
                p.QuadTo(15.0f + f, 9.0f, 16.2f + f, 12.8f);
                p.QuadTo(12f, 12.2f + f * 0.3f, 8f, 12.8f);
                p.QuadTo(4f, 12.2f, -0.2f, 12.8f);
                p.QuadTo(1.0f, 9.0f, 2.6f, 4.8f);
                p.Close();
                Piece(c, p, K('r'), a);
                break;
            }
            case "bat":
            {
                float flap = MathF.Sin((float)t * 3) * 10;
                for (int side = 0; side < 2; side++)
                {
                    c.Save();
                    if (side == 1) { c.Translate(16, 0); c.Scale(-1, 1); }
                    c.RotateDegrees(flap, 2.6f, 3.2f);
                    using var p = new SKPath();
                    p.MoveTo(2.8f, 2.8f);
                    p.QuadTo(0.0f, 0.2f, -3.0f, 0.8f);
                    p.QuadTo(-2.2f, 2.4f, -2.4f, 3.8f);
                    p.QuadTo(-1.3f, 3.1f, -0.7f, 4.6f);
                    p.QuadTo(0.3f, 3.9f, 1.1f, 5.6f);
                    p.QuadTo(1.8f, 4.7f, 3.0f, 5.2f);
                    p.Close();
                    Piece(c, p, K('P'), a);
                    using (var bone = Line(Mix(K('P'), SKColors.White, 0.35f), a, 0.14f))
                    {
                        c.DrawLine(2.6f, 3.0f, -2.4f, 3.8f, bone);
                        c.DrawLine(2.6f, 3.0f, -0.7f, 4.6f, bone);
                    }
                    c.Restore();
                }
                break;
            }
            case "bee":
            {
                float flap = MathF.Sin((float)t * 14) * 6;
                for (int side = 0; side < 2; side++)
                {
                    c.Save();
                    if (side == 1) { c.Translate(16, 0); c.Scale(-1, 1); }
                    c.RotateDegrees(-28 + flap, 2.4f, 4.6f);
                    var r = SKRect.Create(-1.4f, 0.4f, 3.2f, 4.6f);
                    using (var f = Fill(new SKColor(210, 240, 255, 150), a)) c.DrawOval(r, f);
                    using (var o = Line(new SKColor(240, 250, 255, 220), a, 0.18f)) c.DrawOval(r, o);
                    c.Restore();
                }
                break;
            }
            case "ninja":
            {
                float w = MathF.Sin((float)t * 5);
                float y0 = HeadbandY + 0.6f;
                using var p = Line(K('r'), a, 0.75f);
                using var path = new SKPath();
                path.MoveTo(13.4f, y0); path.QuadTo(15.6f, y0 - 0.4f + w * 0.4f, 17.4f, y0 + 0.4f - w * 0.6f);
                path.MoveTo(13.4f, y0 + 0.3f); path.QuadTo(15.2f, y0 + 1.2f - w * 0.4f, 16.6f, y0 + 2.2f + w * 0.5f);
                c.DrawPath(path, p);
                break;
            }
        }
    }

    private static float HeadbandY => _sp.Anime ? 2.9f : _eyeY - (_style == "toon" ? 2.6f : 2.9f);

    /// <summary>On the face, under the eyes.</summary>
    private static void SmoothOutfitMid(SKCanvas c, float a)
    {
        if (_outfit != "hero") return;
        float l = _eyeL - 2.3f, r = _eyeR + 2.3f, y0 = _eyeY - 1.7f, y1 = _eyeY + 1.5f;
        using var p = new SKPath();
        p.MoveTo(l, y0 + 0.6f);
        p.QuadTo(8, y0 - 0.4f, r, y0 + 0.6f);
        p.LineTo(r + 0.6f, y0 - 0.2f);
        p.QuadTo(r + 0.4f, y1 - 0.4f, r - 0.6f, y1);
        p.QuadTo(8.9f, y1 + 0.1f, 8f, y1 - 0.8f);
        p.QuadTo(7.1f, y1 + 0.1f, l + 0.6f, y1);
        p.QuadTo(l - 0.4f, y1 - 0.4f, l - 0.6f, y0 - 0.2f);
        p.Close();
        Piece(c, p, K('B'), a);
    }

    /// <summary>In front: hats (brim at <see cref="HatY"/>), neckwear (at <see cref="NeckY"/>) and the rest.</summary>
    private static void SmoothOutfitFront(SKCanvas c, CatPose pose, float a, double t)
    {
        if (_outfit == null) return;
        bool hat = HatAllowed(pose);
        if (HatOnly(_outfit)) { if (hat) GirlHat(c, _outfit, a, t); return; }
        if (hat)
        {
            c.Save();
            c.Translate(0, HatY);
            SmoothHat(c, a, t);
            c.Restore();
        }
        c.Save();
        c.Translate(8, NeckY);
        c.Scale(NeckK, 1);
        c.Translate(-8, 0);
        SmoothNeck(c, a, t);
        c.Restore();
        SmoothFaceGear(c, pose, a, t);
    }

    private static void SmoothHat(SKCanvas c, float a, double t)
    {
        switch (_outfit)
        {
            case "cowboy":
            {
                using var crown = new SKPath();
                crown.MoveTo(4.6f, 0.2f);
                crown.CubicTo(4.3f, -2.2f, 4.8f, -3.8f, 5.7f, -3.9f);
                crown.QuadTo(6.9f, -3.2f, 8f, -3.6f);
                crown.QuadTo(9.1f, -3.2f, 10.3f, -3.9f);
                crown.CubicTo(11.2f, -3.8f, 11.7f, -2.2f, 11.4f, 0.2f);
                crown.Close();
                Piece(c, crown, K('t'), a);
                PieceRect(c, SKRect.Create(4.6f, -1.2f, 6.8f, 0.9f), 0.2f, K('N'), a);
                using (var st = new SKPath()) { Star(st, 8f, -0.75f, 0.65f); Piece(c, st, Palette['y'], a, 0.12f); }
                using var brim = new SKPath();
                brim.MoveTo(0.6f, -1.3f);
                brim.QuadTo(1.4f, 0.2f, 4.2f, 0.2f);
                brim.LineTo(11.8f, 0.2f);
                brim.QuadTo(14.6f, 0.2f, 15.4f, -1.3f);
                brim.QuadTo(15.8f, 1.2f, 12f, 1.3f);
                brim.LineTo(4f, 1.3f);
                brim.QuadTo(0.2f, 1.2f, 0.6f, -1.3f);
                brim.Close();
                Piece(c, brim, Mix(K('t'), SKColors.Black, 0.08f), a);
                break;
            }
            case "pirate":
            {
                using var p = new SKPath();
                p.MoveTo(1.4f, 0.9f);
                p.QuadTo(1.8f, -2.4f, 4.6f, -2.0f);
                p.QuadTo(8f, -5.0f, 11.4f, -2.0f);
                p.QuadTo(14.2f, -2.4f, 14.6f, 0.9f);
                p.QuadTo(8f, -0.6f, 1.4f, 0.9f);
                p.Close();
                Piece(c, p, K('h'), a);
                using (var trim = Line(Palette['y'], a, 0.32f))
                using (var edge = new SKPath()) { edge.MoveTo(1.6f, 0.7f); edge.QuadTo(8f, -0.8f, 14.4f, 0.7f); c.DrawPath(edge, trim); }
                using (var bone = Line(SKColors.White, a, 0.22f)) { c.DrawLine(7.0f, -0.9f, 9.0f, -2.5f, bone); c.DrawLine(7.0f, -2.5f, 9.0f, -0.9f, bone); }
                using (var skull = Fill(SKColors.White, a)) c.DrawCircle(8f, -2.0f, 0.62f, skull);
                using (var eye = Fill(K('h'), a)) { c.DrawCircle(7.75f, -2.0f, 0.15f, eye); c.DrawCircle(8.25f, -2.0f, 0.15f, eye); }
                break;
            }
            case "astronaut":
                break;   // the helmet is drawn with the face gear, round the whole head
            case "viking":
            {
                for (int side = 0; side < 2; side++)
                {
                    c.Save();
                    if (side == 1) { c.Translate(16, 0); c.Scale(-1, 1); }
                    using var horn = new SKPath();
                    horn.MoveTo(3.8f, -1.0f);
                    horn.CubicTo(1.6f, -1.2f, 0.4f, -3.4f, 0.8f, -5.4f);
                    horn.CubicTo(1.6f, -3.9f, 2.6f, -3.1f, 4.2f, -2.6f);
                    horn.Close();
                    Piece(c, horn, K('C'), a);
                    c.Restore();
                }
                using var dome = new SKPath();
                dome.AddArc(SKRect.Create(3.0f, -4.0f, 10f, 8f), 180, 180);
                dome.Close();
                Piece(c, dome, new SKColor(176, 180, 192), a);
                using (var ridge = Line(new SKColor(220, 224, 232), a, 0.3f)) c.DrawLine(8f, -3.8f, 8f, -0.2f, ridge);
                PieceRect(c, SKRect.Create(2.6f, -0.6f, 10.8f, 1.3f), 0.4f, new SKColor(120, 124, 138), a);
                using (var riv = Fill(Palette['y'], a))
                    for (float rx = 4f; rx <= 12.1f; rx += 2f) c.DrawCircle(rx, 0.05f, 0.22f, riv);
                break;
            }
            case "detective":
            {
                PieceOval(c, SKRect.Create(1.4f, -0.8f, 13.2f, 1.9f), K('N'), a);
                using var crown = new SKPath();
                crown.MoveTo(4.4f, 0.1f);
                crown.CubicTo(4.3f, -2.6f, 5.0f, -3.5f, 6.0f, -3.5f);
                crown.QuadTo(8f, -2.5f, 10f, -3.5f);
                crown.CubicTo(11.0f, -3.5f, 11.7f, -2.6f, 11.6f, 0.1f);
                crown.Close();
                Piece(c, crown, Mix(K('N'), SKColors.White, 0.1f), a);
                PieceRect(c, SKRect.Create(4.4f, -1.1f, 7.2f, 0.9f), 0.2f, new SKColor(40, 32, 30), a);
                break;
            }
            case "chef":
            {
                using var puff = new SKPath();
                puff.AddCircle(5.4f, -3.0f, 1.9f);
                using var mid = new SKPath(); mid.AddCircle(8f, -3.9f, 2.3f);
                using var right = new SKPath(); right.AddCircle(10.6f, -3.0f, 1.9f);
                using var body = new SKPath(); body.AddRect(SKRect.Create(4.6f, -3.2f, 6.8f, 2.4f));
                using var all = puff.Op(mid, SKPathOp.Union)?.Op(right, SKPathOp.Union)?.Op(body, SKPathOp.Union);
                if (all != null) Piece(c, all, new SKColor(248, 248, 246), a);
                PieceRect(c, SKRect.Create(4.4f, -1.3f, 7.2f, 1.9f), 0.3f, new SKColor(236, 236, 232), a);
                using (var pleat = Line(new SKColor(190, 190, 196), a, 0.15f))
                    for (float px = 5.8f; px < 11; px += 1.4f) c.DrawLine(px, -1.1f, px, 0.4f, pleat);
                break;
            }
            case "rockstar":
            {
                var pink = K('p');
                foreach (var (cx, h, w) in new[] { (6.6f, 2.4f, 1.6f), (9.4f, 2.4f, 1.6f), (8f, 3.8f, 1.8f) })
                {
                    using var p = new SKPath();
                    p.MoveTo(cx - w / 2, 0.6f); p.QuadTo(cx - 0.2f, -h * 0.4f, cx + 0.3f, -h); p.QuadTo(cx + 0.2f, -h * 0.3f, cx + w / 2, 0.6f); p.Close();
                    Piece(c, p, pink, a);
                }
                break;
            }
            case "sailor":
            {
                c.Save();
                c.RotateDegrees(-8, 8, 0);
                using var crown = new SKPath();
                crown.MoveTo(4.8f, 0.2f); crown.LineTo(5.2f, -2.8f); crown.QuadTo(8f, -3.5f, 10.8f, -2.8f); crown.LineTo(11.2f, 0.2f); crown.Close();
                Piece(c, crown, new SKColor(248, 248, 250), a);
                PieceRect(c, SKRect.Create(3.8f, -0.7f, 8.4f, 1.3f), 0.6f, new SKColor(240, 242, 246), a);
                using (var stripe = Line(K('B'), a, 0.25f)) c.DrawLine(4.4f, -0.05f, 11.6f, -0.05f, stripe);
                c.Restore();
                break;
            }
            case "graduate":
            {
                PieceRect(c, SKRect.Create(4.6f, -2.0f, 6.8f, 2.4f), 0.5f, K('h'), a);
                using var board = new SKPath();
                board.MoveTo(1.6f, -2.3f); board.LineTo(8f, -3.8f); board.LineTo(14.4f, -2.3f); board.LineTo(8f, -0.8f); board.Close();
                Piece(c, board, Mix(K('h'), SKColors.White, 0.08f), a);
                float sway = MathF.Sin((float)t * 2) * 0.35f;
                using (var cord = Line(Palette['y'], a, 0.22f))
                using (var path = new SKPath())
                {
                    path.MoveTo(8f, -2.3f); path.LineTo(12.6f, -1.6f); path.QuadTo(12.8f + sway * 0.5f, -0.4f, 12.8f + sway, 0.8f);
                    c.DrawPath(path, cord);
                }
                PieceRect(c, SKRect.Create(12.3f + sway, 0.6f, 1.0f, 1.4f), 0.3f, Palette['y'], a);
                using (var btn = Fill(Palette['y'], a)) c.DrawCircle(8f, -2.3f, 0.32f, btn);
                break;
            }
            case "summer":
            {
                PieceOval(c, SKRect.Create(0.4f, -0.9f, 15.2f, 2.0f), K('x'), a);
                using var crown = new SKPath();
                crown.AddArc(SKRect.Create(4.4f, -3.6f, 7.2f, 6.4f), 180, 180);
                crown.Close();
                Piece(c, crown, Mix(K('x'), SKColors.White, 0.08f), a);
                PieceRect(c, SKRect.Create(4.5f, -1.1f, 7.0f, 0.9f), 0.2f, K('p'), a);
                FlowerAt(c, 11.2f, -1.0f, 0.75f, Palette['r'], a);
                break;
            }
            case "santa":
            {
                using var p = new SKPath();
                p.MoveTo(3.2f, 0.1f);
                p.CubicTo(3.6f, -3.2f, 6.6f, -4.8f, 9.8f, -4.2f);
                p.CubicTo(12.2f, -3.8f, 13.6f, -2.6f, 14.0f, -0.6f);
                p.QuadTo(13.0f, -1.8f, 12.6f, 0.1f);
                p.Close();
                Piece(c, p, Palette['r'], a);
                PieceRect(c, SKRect.Create(2.6f, -0.8f, 10.8f, 1.7f), 0.85f, new SKColor(250, 250, 250), a);
                PieceOval(c, SKRect.Create(13.1f, -1.3f, 2.0f, 2.0f), new SKColor(250, 250, 250), a);
                break;
            }
            case "bee":
            {
                float bob = MathF.Sin((float)t * 4) * 0.3f;
                using (var stalk = Line(new SKColor(40, 40, 46), a, 0.32f))
                using (var path = new SKPath())
                {
                    path.MoveTo(6.0f, 0.6f); path.QuadTo(5.6f, -1.6f, 4.6f, -2.8f + bob);
                    path.MoveTo(10.0f, 0.6f); path.QuadTo(10.4f, -1.6f, 11.4f, -2.8f - bob);
                    c.DrawPath(path, stalk);
                }
                PieceOval(c, SKRect.Create(3.8f, -3.6f + bob, 1.6f, 1.6f), Palette['y'], a);
                PieceOval(c, SKRect.Create(10.6f, -3.6f - bob, 1.6f, 1.6f), Palette['y'], a);
                break;
            }
            case "pumpkin":
            {
                var orange = Palette['o'];
                PieceOval(c, SKRect.Create(3.6f, -3.8f, 4.6f, 4.2f), Mix(orange, SKColors.Black, 0.08f), a);
                PieceOval(c, SKRect.Create(7.8f, -3.8f, 4.6f, 4.2f), Mix(orange, SKColors.Black, 0.08f), a);
                PieceOval(c, SKRect.Create(5.3f, -4.1f, 5.4f, 4.6f), orange, a);
                using (var stem = new SKPath())
                {
                    stem.MoveTo(7.6f, -3.9f); stem.LineTo(7.9f, -5.2f); stem.LineTo(8.7f, -5.0f); stem.LineTo(8.4f, -3.9f); stem.Close();
                    Piece(c, stem, K('N'), a);
                }
                using (var leaf = new SKPath())
                {
                    leaf.MoveTo(8.5f, -4.6f); leaf.QuadTo(9.6f, -5.6f, 10.6f, -4.9f); leaf.QuadTo(9.6f, -4.1f, 8.5f, -4.6f); leaf.Close();
                    Piece(c, leaf, K('L'), a);
                }
                using var face = Fill(new SKColor(70, 36, 20), a);
                using (var eyes = new SKPath())
                {
                    Tri(eyes, 6.6f, -1.9f, 7.4f, -1.9f, 7.0f, -2.6f);
                    Tri(eyes, 8.6f, -1.9f, 9.4f, -1.9f, 9.0f, -2.6f);
                    eyes.MoveTo(6.6f, -1.3f); eyes.LineTo(7.2f, -0.8f); eyes.LineTo(8f, -1.2f); eyes.LineTo(8.8f, -0.8f); eyes.LineTo(9.4f, -1.3f);
                    eyes.QuadTo(8f, -0.2f, 6.6f, -1.3f); eyes.Close();
                    c.DrawPath(eyes, face);
                }
                break;
            }
        }
    }

    private static void FlowerAt(SKCanvas c, float cx, float cy, float r, SKColor col, float a)
    {
        using var petal = Fill(col, a);
        for (int i = 0; i < 5; i++)
        {
            float ang = i * MathF.PI * 2 / 5 - MathF.PI / 2;
            c.DrawCircle(cx + r * MathF.Cos(ang), cy + r * MathF.Sin(ang), r * 0.72f, petal);
        }
        using var mid = Fill(Palette['y'], a);
        c.DrawCircle(cx, cy, r * 0.5f, mid);
    }

    /// <summary>Neckwear, centred on x 8 with the collar line at y 0.</summary>
    private static void SmoothNeck(SKCanvas c, float a, double t)
    {
        switch (_outfit)
        {
            case "cowboy":
            {
                using var p = new SKPath();
                p.MoveTo(3.4f, -0.8f); p.QuadTo(8f, 0.2f, 12.6f, -0.8f); p.LineTo(8.6f, 2.6f); p.QuadTo(8f, 3.0f, 7.4f, 2.6f); p.Close();
                Piece(c, p, Palette['r'], a);
                using var dot = Fill(K('C'), a);
                foreach (var (dx, dy) in new[] { (6.2f, 0.4f), (8f, 1.2f), (9.8f, 0.4f), (8f, -0.1f) }) c.DrawCircle(dx, dy, 0.22f, dot);
                break;
            }
            case "chef":
            {
                PieceRect(c, SKRect.Create(4.0f, -0.6f, 8.0f, 1.0f), 0.5f, Palette['r'], a);
                using var knot = new SKPath();
                Tri(knot, 7.2f, 0.2f, 8.8f, 0.2f, 8f, 2.0f);
                Piece(c, knot, Palette['r'], a);
                break;
            }
            case "viking":
            {
                var fur = new SKColor(150, 104, 62);
                using var p = new SKPath();
                for (float fx = 3.4f; fx <= 12.7f; fx += 1.15f) p.AddCircle(fx, 0.3f + 0.25f * MathF.Sin(fx * 3), 0.95f);
                Piece(c, p, fur, a, 0.15f);
                break;
            }
            case "rockstar":
            {
                PieceRect(c, SKRect.Create(3.4f, -0.6f, 9.2f, 1.2f), 0.4f, new SKColor(38, 38, 44), a);
                using var stud = new SKPath();
                for (float sx = 4.2f; sx <= 12f; sx += 1.3f) Tri(stud, sx - 0.35f, 0.5f, sx + 0.35f, 0.5f, sx, 1.4f);
                Piece(c, stud, new SKColor(214, 218, 226), a, 0.1f);
                break;
            }
            case "sailor":
            {
                using var p = new SKPath();
                p.MoveTo(3.0f, -0.6f); p.LineTo(13.0f, -0.6f); p.LineTo(11.2f, 1.8f); p.LineTo(8f, 0.4f); p.LineTo(4.8f, 1.8f); p.Close();
                Piece(c, p, K('B'), a);
                using (var s = Line(SKColors.White, a, 0.18f)) { c.DrawLine(3.8f, -0.2f, 5.0f, 1.2f, s); c.DrawLine(12.2f, -0.2f, 11.0f, 1.2f, s); }
                using var tie = new SKPath();
                Tri(tie, 7.1f, 0.2f, 8.9f, 0.2f, 8f, 2.2f);
                Piece(c, tie, Palette['r'], a);
                break;
            }
            case "graduate":
            {
                using var p = Fill(Palette['r'], a);
                using var o = Line(Mix(Palette['r'], SKColors.Black, 0.35f), a, 0.15f);
                Bow(c, 8f, 0.6f, 0.7f, p, o);
                break;
            }
            case "summer":
            {
                var cols = new[] { Palette['p'], Palette['y'], Palette['r'], new SKColor(255, 255, 255) };
                int i = 0;
                for (float fx = 3.6f; fx <= 12.5f; fx += 1.1f, i++)
                {
                    float k = (fx - 8) / 4.6f;
                    FlowerAt(c, fx, 0.9f * (1 - k * k), 0.42f, cols[i % cols.Length], a);
                }
                break;
            }
            case "santa":
            {
                var green = K('L');
                using var band = new SKPath();
                band.AddRoundRect(SKRect.Create(3.4f, -0.7f, 9.2f, 1.4f), 0.6f, 0.6f);
                float sway = MathF.Sin((float)t * 2.2f) * 0.25f;
                band.AddRoundRect(SKRect.Create(10.0f + sway, 0.0f, 1.6f, 3.0f), 0.5f, 0.5f);
                Piece(c, band, green, a);
                c.Save();
                c.ClipPath(band, SKClipOperation.Intersect, true);
                using (var st = Fill(Palette['r'], a))
                    for (float sx = 2f; sx < 14; sx += 1.6f) c.DrawRect(sx, -1, 0.7f, 5, st);
                c.Restore();
                break;
            }
            case "bee":
            {
                using var band = new SKPath();
                band.AddRoundRect(SKRect.Create(3.4f, -0.7f, 9.2f, 1.4f), 0.6f, 0.6f);
                Piece(c, band, Palette['y'], a);
                c.Save();
                c.ClipPath(band, SKClipOperation.Intersect, true);
                using (var st = Fill(new SKColor(34, 34, 40), a))
                    for (float sx = 4.2f; sx < 13; sx += 1.8f) c.DrawRect(sx, -1, 0.8f, 3, st);
                c.Restore();
                break;
            }
            case "astronaut":
            {
                PieceRect(c, SKRect.Create(2.8f, -0.4f, 10.4f, 1.6f), 0.7f, new SKColor(236, 238, 244), a);
                using var b = Fill(K('B'), a); c.DrawCircle(6.4f, 0.4f, 0.35f, b);
                using var r = Fill(Palette['r'], a); c.DrawCircle(9.6f, 0.4f, 0.35f, r);
                break;
            }
        }
    }

    /// <summary>Things on the face: an eyepatch, a monocle, a ninja's mask and headband, a helmet's glass.</summary>
    private static void SmoothFaceGear(SKCanvas c, CatPose pose, float a, double t)
    {
        switch (_outfit)
        {
            case "pirate":
            {
                using (var strap = Line(new SKColor(30, 28, 32), a, 0.3f)) c.DrawLine(_eyeL - 2.6f, _eyeY - 2.0f, _eyeR + 3.0f, _eyeY - 4.6f, strap);
                PieceOval(c, SKRect.Create(_eyeL - 1.4f, _eyeY - 1.2f, 2.8f, 2.5f), new SKColor(30, 28, 32), a);
                break;
            }
            case "detective":
            {
                using var ring = Line(Palette['y'], a, 0.38f);
                c.DrawCircle(_eyeR, _eyeY, 1.75f, ring);
                using var glint = Line(new SKColor(255, 255, 255, 140), a, 0.18f);
                c.DrawArc(SKRect.Create(_eyeR - 1.3f, _eyeY - 1.3f, 2.6f, 2.6f), 200, 50, false, glint);
                using var chain = Line(Palette['y'], a, 0.12f);
                using var path = new SKPath();
                path.MoveTo(_eyeR + 1.2f, _eyeY + 1.3f); path.QuadTo(_eyeR + 2.2f, _eyeY + 3.4f, _eyeR + 3.4f, _eyeY + 3.0f);
                c.DrawPath(path, chain);
                break;
            }
            case "ninja":
            {
                using var face = FacePath();
                c.Save();
                c.ClipPath(face, SKClipOperation.Intersect, true);
                // The mask over the muzzle, and the headband across the forehead.
                using (var m = Fill(new SKColor(46, 46, 54), a)) c.DrawRect(-2, _eyeY + 1.5f, 20, 12, m);
                using (var b = Fill(K('r'), a)) c.DrawRect(-2, HeadbandY, 20, 1.3f, b);
                c.Restore();
                using (var o = Line(new SKColor(90, 90, 100), a, 0.15f)) c.DrawLine(2f, _eyeY + 1.5f, 14f, _eyeY + 1.5f, o);
                PieceRect(c, SKRect.Create(6.4f, HeadbandY + 0.1f, 3.2f, 1.1f), 0.2f, new SKColor(190, 194, 204), a);
                using (var mark = Line(new SKColor(110, 114, 124), a, 0.12f)) c.DrawLine(7.2f, HeadbandY + 0.65f, 8.8f, HeadbandY + 0.65f, mark);
                break;
            }
            case "astronaut":
            {
                if (!HatAllowed(pose)) break;
                var r = SKRect.Create(-1.6f, -2.4f, 19.2f, 15.4f);
                using (var glass = Fill(new SKColor(150, 220, 255, 34), a)) c.DrawOval(r, glass);
                using (var rim = Line(new SKColor(230, 238, 246, 220), a, 0.45f)) c.DrawOval(r, rim);
                using (var glare = Line(new SKColor(255, 255, 255, 170), a, 0.55f))
                    c.DrawArc(SKRect.Create(r.Left + 1.2f, r.Top + 1.0f, r.Width - 2.4f, r.Height - 2.0f), 200, 45, false, glare);
                // An antenna with a blinking light.
                using (var ant = Line(new SKColor(200, 204, 214), a, 0.25f)) c.DrawLine(12.4f, -1.9f, 13.4f, -3.6f, ant);
                bool on = (t % 1.4) < 0.7;
                using (var led = Fill(on ? Palette['r'] : Mix(Palette['r'], SKColors.Black, 0.5f), a)) c.DrawCircle(13.5f, -3.8f, 0.45f, led);
                break;
            }
        }
    }

    /// <summary>Dev hook: every companion (rows) in every outfit (columns), in one style (CACAD_CATSHEET=outfits-toon.png…).</summary>
    public static void RenderOutfits(string path)
    {
        string style = Styles.Select(s => s.Id).FirstOrDefault(id => Path.GetFileName(path).Contains("-" + id)) ?? "pixel";
        const float px = 5, cellW = 150, cellH = 130;
        var species = Species.Where((s, i) => !s.Anime || Species.Where(q => q.Anime).Take(2).Contains(s)).ToArray();
        int cols = Outfits.Length, rows = species.Length;
        using var surface = SKSurface.Create(new SKImageInfo((int)(cols * cellW), (int)(rows * cellH)));
        var c = surface.Canvas;
        c.Clear(new SKColor(8, 8, 10));
        using var font = Fonts.Med(12);
        for (int k = 0; k < cols; k++) G.Text(c, Outfits[k].Name, k * cellW + 8, 16, font, G.Paper(0.6f));
        for (int r = 0; r < rows; r++)
            for (int k = 0; k < cols; k++)
                Draw(c, new CatPose(CatFace.Open), k * cellW + 35, r * cellH + 50, px, 1, 1.0 + k * 0.3, 0.5f, 0, false, false, species[r].Id, "natural", style, Outfits[k].Id);
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }
}
