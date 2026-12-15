using SkiaSharp;

namespace Cacad;

/// <summary>The themed outfits: traditional Chinese (a hanfu, a silk Tang jacket, a lion dance costume), ninjas (a hooded
/// one with twin swords, a wanderer in a straw hat) and Christmas (a reindeer, an elf, a decorated tree). They're drawn
/// in the same layers as the others; CatArt.Outfits.cs and CatArt.BodyOutfits.cs call in here for them.</summary>
public static partial class CatArt
{
    private static readonly SKColor Jade = new(92, 176, 160), Silk = new(250, 240, 222), Gold = new(244, 194, 72),
        Lacquer = new(206, 40, 48), Night = new(50, 52, 84), Dusk = new(146, 96, 214), Straw = new(222, 184, 108),
        Moss = new(84, 104, 84), Deer = new(158, 104, 62), Pine = new(40, 138, 78), Berry = new(222, 48, 56), Snow = new(250, 250, 252);

    /// <summary>The sleeves of an outfit that has them (null: bare arms, or the coat).</summary>
    private static SKColor? OutfitSleeve => _outfit switch
    {
        "hanfu" => Jade, "tang" or "lion" => Lacquer, "shadow" => Night, "wanderer" => Moss,
        "reindeer" => Deer, "elf" or "tree" => Pine, _ => null,
    };

    private static SKColor? ThemeBoots => _outfit switch
    {
        "hanfu" => new SKColor(232, 196, 190), "tang" => new SKColor(44, 38, 46), "lion" => Gold, "shadow" => new SKColor(36, 36, 56),
        "wanderer" => Straw, "reindeer" => new SKColor(84, 54, 38), "elf" => Berry, "tree" => new SKColor(122, 80, 48), _ => null,
    };

    /// <summary>The same drawing on both sides, mirrored about x 8.</summary>
    private static void Both(SKCanvas c, Action<int> draw)
    {
        for (int side = 0; side < 2; side++)
        {
            c.Save();
            if (side == 1) { c.Translate(16, 0); c.Scale(-1, 1); }
            draw(side);
            c.Restore();
        }
    }

    /// <summary>A bead, a bell, a nose. On the pixel sheet an outline would swallow something this small, so it goes without.</summary>
    private static void Ball(SKCanvas c, float x, float y, float r, SKColor col, float a)
    {
        if (!_hard) { PieceOval(c, SKRect.Create(x - r, y - r, r * 2, r * 2), col, a); return; }
        using var f = Fill(col, a);
        c.DrawCircle(x, y, r + 0.12f, f);
    }

    /// <summary>A small shape: outlined, except on the pixel sheet.</summary>
    private static void Small(SKCanvas c, SKPath path, SKColor col, float a, float w = 0.14f)
    {
        if (!_hard) { Piece(c, path, col, a, w); return; }
        using var f = Fill(col, a);
        c.DrawPath(path, f);
    }

    /// <summary>Whole pixels of the pixel sheet as a path: rows of '#', centred on <paramref name="cx"/>, from <paramref name="top"/> down.</summary>
    private static void PixelRows(SKPath p, float cx, float top, params string[] rows)
    {
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
                if (rows[y][x] == '#') p.AddRect(SKRect.Create(cx + (x - rows[y].Length / 2f) / Dots, top + y / Dots, 1 / Dots, 1 / Dots));
    }

    /// <summary>A height above the brim, moved onto the sheet's pixel rows.</summary>
    private static float HatSnap(float y) => MathF.Round((y + HatY) * Dots) / Dots - HatY;

    /// <summary>A light on a string: bright, then dim, each in its turn.</summary>
    private static void Bulb(SKCanvas c, float x, float y, float r, int i, double t, float a)
    {
        var cols = new[] { Palette['r'], Palette['y'], Palette['b'], Palette['p'] };
        var col = cols[i % cols.Length];
        bool on = ((int)(t * 2) + i) % 3 != 0;
        if (on && !_hard) { using var g = Fill(col.WithAlpha(70), a); c.DrawCircle(x, y, r * 2, g); }
        using var f = Fill(on ? Mix(col, SKColors.White, 0.2f) : Mix(col, SKColors.Black, 0.35f), a);
        c.DrawCircle(x, y, r, f);
    }

    // ---------- behind the head ----------

    private static void ThemeBack(SKCanvas c, float a, double t)
    {
        switch (_outfit)
        {
            case "shadow":
            {
                // Two swords crossed on the back, their handles over the shoulders, and the hood's long ties.
                Both(c, _ =>
                {
                    c.Save();
                    c.RotateDegrees(-42, 2.0f, 2.0f);
                    PieceRect(c, SKRect.Create(1.35f, -2.8f, 1.3f, 4.0f), 0.3f, Dusk, a);
                    using (var wrap = Line(Mix(Dusk, SKColors.Black, 0.45f), a, 0.2f))
                        for (float y = -2.2f; y < 0.8f; y += 0.9f) c.DrawLine(1.4f, y, 2.6f, y + 0.5f, wrap);
                    PieceRect(c, SKRect.Create(0.6f, 1.0f, 2.8f, 0.8f), 0.3f, Gold, a);
                    PieceRect(c, SKRect.Create(1.4f, 1.8f, 1.2f, 5f), 0.1f, new SKColor(70, 72, 92), a);
                    c.Restore();
                });
                float w = MathF.Sin((float)t * 4);
                using var p = Line(Dusk, a, 0.85f);
                using var path = new SKPath();
                path.MoveTo(13.0f, 9.4f); path.QuadTo(15.6f, 8.8f + w * 0.4f, 17.6f, 9.8f - w * 0.6f);
                path.MoveTo(13.0f, 9.8f); path.QuadTo(15.2f, 10.8f - w * 0.4f, 16.8f, 12.0f + w * 0.5f);
                c.DrawPath(path, p);
                break;
            }
            case "reindeer":
                // Soft ears out to the sides, under the antlers (the animals have their own).
                if (!_sp.Anime) break;
                Both(c, _ =>
                {
                    using var ear = new SKPath();
                    ear.MoveTo(3.4f, 2.4f); ear.QuadTo(0.8f, 0.4f, -1.4f, 2.0f); ear.QuadTo(-0.2f, 4.6f, 3.0f, 4.4f); ear.Close();
                    Piece(c, ear, Deer, a);
                    using var inner = Fill(new SKColor(240, 190, 180), a);
                    c.DrawOval(SKRect.Create(-0.1f, 2.0f, 2.2f, 1.3f), inner);
                });
                break;
            case "lion":
            {
                // The mane: a ring of white fluff round the head.
                using var mane = new SKPath { FillType = SKPathFillType.Winding };
                for (int i = 0; i < 18; i++)
                {
                    float ang = i * MathF.PI * 2 / 18;
                    mane.AddCircle(8 + 7.3f * MathF.Cos(ang), 5.8f + 6.0f * MathF.Sin(ang), 1.5f);
                }
                using var whole = mane.Simplify();
                Piece(c, whole ?? mane, Silk, a);
                break;
            }
        }
    }

    // ---------- hats (brim at y 0) ----------

    private static void ThemeHat(SKCanvas c, float a, double t)
    {
        switch (_outfit)
        {
            case "hanfu":
            {
                // A gold hair crown with a red stone, blossoms at one side, and bead drops that swing.
                float sway = MathF.Sin((float)t * 2.2f) * 0.3f;
                Both(c, side =>
                {
                    float s = side == 0 ? sway : -sway;
                    using (var cord = Line(Gold, a, 0.2f)) c.DrawLine(4.8f, -0.8f, 3.4f + s, 2.4f, cord);
                    Ball(c, 4.1f + s * 0.4f, 0.8f, 0.4f, Lacquer, a);
                    Ball(c, 3.4f + s, 2.6f, 0.5f, Jade, a);
                });
                using (var pin = Line(Gold, a, 0.35f)) c.DrawLine(4.4f, -1.0f, 12.0f, -1.0f, pin);
                using var crown = new SKPath();
                crown.MoveTo(5.0f, 0.2f);
                crown.QuadTo(4.2f, -1.8f, 5.4f, -2.4f); crown.QuadTo(6.2f, -1.8f, 6.4f, -2.8f);
                crown.QuadTo(7.0f, -3.4f, 8f, -4.6f); crown.QuadTo(9.0f, -3.4f, 9.6f, -2.8f);
                crown.QuadTo(9.8f, -1.8f, 10.6f, -2.4f); crown.QuadTo(11.8f, -1.8f, 11.0f, 0.2f);
                crown.QuadTo(8f, -0.6f, 5.0f, 0.2f);
                crown.Close();
                Piece(c, crown, Gold, a);
                Ball(c, 8f, -1.9f, 0.75f, Lacquer, a);
                FlowerAt(c, 11.9f, -0.5f, 1.0f, new SKColor(255, 170, 190), a);
                FlowerAt(c, 13.3f, 0.7f, 0.7f, new SKColor(255, 214, 224), a);
                break;
            }
            case "tang":
            {
                // A round black silk cap: a red knot on top, a jade on the band.
                using var dome = new SKPath();
                dome.MoveTo(3.6f, 0.2f); dome.CubicTo(3.6f, -2.6f, 5.6f, -3.8f, 8f, -3.8f); dome.CubicTo(10.4f, -3.8f, 12.4f, -2.6f, 12.4f, 0.2f); dome.Close();
                Piece(c, dome, new SKColor(58, 50, 62), a);
                using (var seam = Line(new SKColor(104, 92, 108), a, 0.16f))
                {
                    c.DrawLine(8f, -3.6f, 8f, -0.8f, seam);
                    using var s = new SKPath();
                    s.MoveTo(7.4f, -3.6f); s.QuadTo(5.6f, -2.6f, 5.4f, -0.8f); s.MoveTo(8.6f, -3.6f); s.QuadTo(10.4f, -2.6f, 10.6f, -0.8f);
                    c.DrawPath(s, seam);
                }
                PieceRect(c, SKRect.Create(3.2f, -0.9f, 9.6f, 1.4f), 0.5f, Lacquer, a);
                using (var g = Line(Gold, a, 0.2f)) c.DrawLine(3.7f, 0.2f, 12.3f, 0.2f, g);
                Ball(c, 8f, -0.25f, 0.7f, Jade, a);
                Ball(c, 8f, -4.1f, 0.85f, Lacquer, a);
                break;
            }
            case "lion":
            {
                // The lion's face worn as a hood: ears that flick, gold brows, big eyes, a horn with a mirror.
                float flick = MathF.Max(0, MathF.Sin((float)t * 2.6f)) * 10;
                Both(c, side =>
                {
                    c.Save();
                    c.RotateDegrees(side == 0 ? flick : 0, 3.6f, -1.6f);
                    using var ear = new SKPath();
                    ear.MoveTo(4.4f, -2.6f); ear.QuadTo(1.8f, -4.4f, 0.6f, -2.6f); ear.QuadTo(1.2f, -0.4f, 3.6f, -0.6f); ear.Close();
                    Piece(c, ear, Lacquer, a);
                    using var inner = Fill(Gold, a); c.DrawOval(SKRect.Create(1.5f, -2.7f, 1.8f, 1.2f), inner);
                    c.Restore();
                });
                using var hood = new SKPath();
                hood.MoveTo(2.2f, 1.0f); hood.CubicTo(2.0f, -2.8f, 4.6f, -4.6f, 8f, -4.6f); hood.CubicTo(11.4f, -4.6f, 14.0f, -2.8f, 13.8f, 1.0f);
                hood.QuadTo(8f, -1.0f, 2.2f, 1.0f); hood.Close();
                Piece(c, hood, Lacquer, a);
                Both(c, _ =>
                {
                    using (var brow = Line(Gold, a, 0.6f)) c.DrawArc(SKRect.Create(3.5f, -3.4f, 3.4f, 3.2f), 195, 130, false, brow);
                    Ball(c, 5.4f, -1.5f, 1.05f, Snow, a);
                    using var pupil = Fill(new SKColor(30, 24, 30), a); c.DrawCircle(5.6f, -1.4f, 0.5f, pupil);
                });
                using (var trim = new SKPath { FillType = SKPathFillType.Winding })
                {
                    for (float x = 2.6f; x <= 13.5f; x += 1.2f) trim.AddCircle(x, 0.9f - 1.15f * (1 - (x - 8) * (x - 8) / 33f), 0.75f);
                    using var whole = trim.Simplify();
                    Small(c, whole ?? trim, Silk, a);
                }
                using (var horn = new SKPath()) { Tri(horn, 7.0f, -4.0f, 8f, -6.2f, 9.0f, -4.0f); Small(c, horn, Gold, a, 0.2f); }
                Ball(c, 8f, -3.2f, 0.7f, new SKColor(190, 232, 255), a);
                break;
            }
            case "wanderer":
            {
                // A wide straw cone, woven, tipped low.
                using var cone = new SKPath();
                cone.MoveTo(-0.8f, 1.5f); cone.QuadTo(4.0f, -0.8f, 8f, -4.4f); cone.QuadTo(12.0f, -0.8f, 16.8f, 1.5f); cone.QuadTo(8f, 3.0f, -0.8f, 1.5f); cone.Close();
                Piece(c, cone, Straw, a);
                c.Save();
                c.ClipPath(cone, SKClipOperation.Intersect, !_hard);
                using (var weave = Line(Mix(Straw, new SKColor(110, 70, 30), 0.45f), a, 0.16f))
                {
                    foreach (float x in new[] { 1.8f, 4.6f, 6.8f, 9.2f, 11.4f, 14.2f }) c.DrawLine(8f, -4.4f, x, 2.6f, weave);
                    if (!_hard)
                        foreach (float k in new[] { 0.36f, 0.68f })
                        {
                            using var ring = new SKPath();
                            ring.MoveTo(8 - 8.8f * k, -4.4f + 5.9f * k); ring.QuadTo(8f, -4.4f + 7.6f * k, 8 + 8.8f * k, -4.4f + 5.9f * k);
                            c.DrawPath(ring, weave);
                        }
                }
                c.Restore();
                Ball(c, 8f, -4.2f, 0.6f, Lacquer, a);
                break;
            }
            case "reindeer":
            {
                // Antlers strung with lights.
                Both(c, side =>
                {
                    using var antler = new SKPath();
                    antler.MoveTo(5.4f, 0.2f); antler.QuadTo(4.8f, -2.2f, 2.6f, -3.6f); antler.QuadTo(2.0f, -4.4f, 2.2f, -5.6f);
                    antler.MoveTo(3.9f, -2.5f); antler.QuadTo(2.4f, -2.2f, 0.9f, -3.0f);
                    antler.MoveTo(4.7f, -1.6f); antler.QuadTo(5.2f, -3.0f, 4.9f, -4.4f);
                    var wood = new SKColor(206, 158, 104);
                    if (!_hard) { using var e = Line(Mix(wood, SKColors.Black, 0.45f), a, 1.3f); c.DrawPath(antler, e); }
                    using (var p = Line(wood, a, 0.9f)) c.DrawPath(antler, p);
                    Bulb(c, 0.9f, -2.9f, 0.5f, side * 3, t, a);
                    Bulb(c, 2.2f, -5.4f, 0.5f, side * 3 + 1, t, a);
                    Bulb(c, 4.9f, -4.4f, 0.5f, side * 3 + 2, t, a);
                });
                break;
            }
            case "elf":
            {
                // A long green cap whose tip flops over, with a bell.
                float flop = MathF.Sin((float)t * 2.4f) * 0.4f;
                using var cap = new SKPath();
                cap.MoveTo(3.2f, 0.1f); cap.CubicTo(3.8f, -3.2f, 5.6f, -5.2f, 8.4f, -5.4f);
                cap.CubicTo(11.4f, -5.4f, 13.4f, -4.2f, 14.6f + flop, -2.0f);
                cap.QuadTo(12.8f, -3.0f, 11.6f, -2.6f); cap.QuadTo(12.6f, -1.4f, 12.8f, 0.1f); cap.Close();
                Piece(c, cap, Pine, a);
                using var band = new SKPath();
                band.MoveTo(2.6f, -0.9f); band.LineTo(13.4f, -0.9f);
                for (int i = 0; i < 5; i++) { float x = 13.4f - i * 2.16f; band.LineTo(x - 1.08f, 1.5f); band.LineTo(x - 2.16f, 0.1f); }
                band.Close();
                Piece(c, band, Berry, a);
                Ball(c, 14.7f + flop, -1.6f, 0.75f, Gold, a);
                break;
            }
            case "tree":
            {
                // Three tiers of fir, lights that blink, and a star.
                foreach (var (y, w, h) in new[] { (0.8f, 5.0f, 2.9f), (-1.1f, 3.9f, 2.6f), (-2.9f, 2.7f, 2.4f) })
                {
                    using var tier = new SKPath();
                    tier.MoveTo(8f, y - h); tier.LineTo(8 + w, y);
                    for (int i = 0; i < 4; i++) { float x = 8 + w - i * w / 2; tier.QuadTo(x - w / 4, y + 0.7f, x - w / 2, y); }
                    tier.Close();
                    Piece(c, tier, Pine, a);
                }
                int n = 0;
                foreach (var (x, y) in new[] { (5.0f, 0.3f), (8.0f, 0.6f), (11.0f, 0.3f), (6.2f, -1.6f), (9.6f, -1.5f), (8.0f, -3.4f) }) Bulb(c, x, y, 0.52f, n++, t, a);
                using var st = new SKPath();
                if (_hard) PixelRows(st, 8f, HatSnap(-7.33f), "...##...", "...##...", "########", ".######.", "..####..", ".##..##.");
                else Star(st, 8f, -5.4f, 1.35f);
                Small(c, st, Palette['y'], a, 0.16f);
                break;
            }
        }
    }

    // ---------- round the neck (collar line at y 0) ----------

    private static void ThemeNeck(SKCanvas c, float a, double t)
    {
        switch (_outfit)
        {
            case "wanderer":
            {
                // A heavy scarf, one end over the shoulder.
                float w = MathF.Sin((float)t * 3) * 0.3f;
                using (var end = new SKPath())
                {
                    end.MoveTo(11.2f, 0.2f); end.QuadTo(13.6f, 0.4f + w, 15.2f, 1.6f + w); end.LineTo(14.2f, 2.9f + w); end.QuadTo(12.8f, 1.8f, 11.0f, 1.6f); end.Close();
                    Piece(c, end, Mix(Lacquer, SKColors.Black, 0.12f), a);
                }
                PieceRect(c, SKRect.Create(3.2f, -0.9f, 9.6f, 2.0f), 0.9f, Lacquer, a);
                using var fold = Line(Mix(Lacquer, SKColors.Black, 0.35f), a, 0.18f);
                c.DrawLine(4.6f, 0.4f, 8.4f, -0.1f, fold);
                break;
            }
            case "reindeer":
                PieceRect(c, SKRect.Create(3.6f, -0.6f, 8.8f, 1.2f), 0.5f, Berry, a);
                Bell(c, 8f, 1.1f, 1.0f, a);
                break;
            case "elf":
            {
                using var ruff = new SKPath();
                ruff.MoveTo(3.2f, -0.7f); ruff.LineTo(12.8f, -0.7f);
                for (int i = 0; i < 4; i++) { float x = 12.8f - i * 2.4f; ruff.LineTo(x - 1.2f, 1.9f); ruff.LineTo(x - 2.4f, 0.3f); }
                ruff.Close();
                Piece(c, ruff, Berry, a);
                for (int i = 0; i < 4; i++) Ball(c, 11.6f - i * 2.4f, 1.9f, 0.42f, Gold, a);
                break;
            }
            case "tree":
            {
                // Tinsel.
                using var p = new SKPath { FillType = SKPathFillType.Winding };
                for (float x = 3.5f; x <= 12.6f; x += 0.95f) p.AddCircle(x, 0.2f + 0.3f * MathF.Sin(x * 4), 0.72f);
                using var whole = p.Simplify();
                Small(c, whole ?? p, Gold, a);
                break;
            }
        }
    }

    private static void Bell(SKCanvas c, float x, float y, float r, float a)
    {
        Ball(c, x, y, r, Gold, a);
        using var slot = Line(new SKColor(110, 70, 24), a, 0.22f);
        c.DrawLine(x - r * 0.55f, y + r * 0.25f, x + r * 0.55f, y + r * 0.25f, slot);
        c.DrawLine(x, y + r * 0.25f, x, y + r * 0.75f, slot);
    }

    // ---------- on the face ----------

    private static void ThemeFace(SKCanvas c, CatPose pose, float a, double t)
    {
        switch (_outfit)
        {
            case "shadow" or "wanderer":
            {
                bool hood = _outfit == "shadow";
                var cloth = hood ? Night : new SKColor(62, 70, 66);
                using var face = FacePath();
                c.Save();
                c.ClipPath(face, SKClipOperation.Intersect, !_hard);
                using (var m = Fill(cloth, a)) c.DrawRect(-2, _eyeY + 1.7f, 20, 12, m);
                c.Restore();
                using (var fold = Line(Mix(cloth, SKColors.White, 0.3f), a, 0.17f))
                {
                    c.DrawLine(3.2f, _eyeY + 1.8f, 12.8f, _eyeY + 1.8f, fold);
                    if (!_hard) c.DrawLine(6.2f, _eyeY + 3.2f, 9.2f, _eyeY + 2.9f, fold);
                }
                if (!hood || !HatAllowed(pose)) break;
                // The hood: over the top of the head, down both sides, open across the eyes.
                bool bust = _style == "toon" && !_sp.Anime;
                float top = HatY - (_sp.Anime ? 2.7f : 1.0f), brow = _eyeY - (bust ? 2.0f : 2.3f), side = bust ? 3.6f : 1.1f;
                using var h = new SKPath();
                h.MoveTo(side, brow + 3.6f);
                h.CubicTo(side - 0.4f, top + 1.6f, 4.4f, top, 8f, top);
                h.CubicTo(11.6f, top, 16.4f - side, top + 1.6f, 16 - side, brow + 3.6f);
                h.QuadTo(15.2f - side, brow + 0.6f, 13.6f - side * 0.4f, brow);
                h.QuadTo(8f, brow - 0.7f, 2.4f + side * 0.4f, brow);
                h.QuadTo(side + 0.8f, brow + 0.6f, side, brow + 3.6f);
                h.Close();
                Piece(c, h, Night, a);
                // A steel plate with a crescent moon.
                PieceRect(c, SKRect.Create(5.7f, brow - 1.9f, 4.6f, 1.7f), 0.4f, new SKColor(196, 202, 216), a);
                using var moon = new SKPath(); moon.AddCircle(8f, brow - 1.05f, 0.62f);
                using var bite = new SKPath(); bite.AddCircle(8.35f, brow - 1.2f, 0.5f);
                using var crescent = moon.Op(bite, SKPathOp.Difference);
                using (var mf = Fill(Mix(Dusk, SKColors.Black, 0.25f), a)) c.DrawPath(_hard || crescent == null ? moon : crescent, mf);
                break;
            }
            case "reindeer":
            {
                // The red nose, glowing softly.
                // Kept above the mouth, which some styles put right under the eyes.
                float r = _style is "cute" or "toon" ? 0.62f : 0.68f;
                float ny = Math.Min(_noseY, _mY - 0.35f) - r * (_sp.Anime ? 0.6f : 0.35f), glow = 0.6f + 0.4f * MathF.Sin((float)t * 3);
                if (_hard)
                {
                    using var dots = new SKPath();
                    PixelRows(dots, 8f, 11 / Dots, ".##.", "####", ".##.");
                    using (var red = Fill(Berry, a)) c.DrawPath(dots, red);
                    using var spark = Fill(new SKColor(255, 200, 200), a);
                    c.DrawRect(11 / Dots, 11 / Dots, 1 / Dots, 1 / Dots, spark);
                    break;
                }
                { using var g = Fill(Palette['r'].WithAlpha((byte)(70 * glow)), a); c.DrawCircle(8f, ny, r * 1.9f, g); }
                Ball(c, 8f, ny, r, Berry, a);
                using var shine = Fill(new SKColor(255, 210, 210), a);
                c.DrawCircle(7.8f, ny - 0.22f, 0.2f, shine);
                break;
            }
        }
    }

    // ---------- the body ----------

    private static void ThemeBehindBody(SKCanvas c, float a, double t, float ox, float ty, float by, float dir)
    {
        float f = MathF.Sin((float)t * 2.6f) * 0.4f - dir * 0.8f;
        switch (_outfit)
        {
            case "hanfu":
            {
                // A long silk ribbon floating behind.
                using var p = new SKPath();
                p.MoveTo(4.0f + ox, ty + 2.0f); p.CubicTo(0.4f, ty + 2.2f, -0.4f + f, by - 2.4f, 1.6f + f, by + 0.6f);
                p.MoveTo(12.0f + ox, ty + 2.0f); p.CubicTo(15.6f, ty + 2.2f, 16.4f + f, by - 2.4f, 14.4f + f, by + 0.6f);
                using (var e = Line(new SKColor(206, 120, 140), a, 1.25f)) c.DrawPath(p, e);
                using (var l = Line(new SKColor(255, 190, 204), a, 0.85f)) c.DrawPath(p, l);
                break;
            }
            case "wanderer":
            {
                // A travelling cloak of straw, ragged at the hem.
                using var p = new SKPath();
                p.MoveTo(4.2f + ox, ty); p.LineTo(11.8f + ox, ty); p.LineTo(14.6f + f, by);
                for (int i = 0; i < 7; i++) { float x = 14.6f + f - i * 1.886f; p.LineTo(x - 0.94f, by + 1.2f); p.LineTo(x - 1.886f, by); }
                p.Close();
                Piece(c, p, Mix(Straw, new SKColor(90, 70, 40), 0.35f), a);
                break;
            }
            case "shadow":
                // The scabbards' ends, low on each side.
                Both(c, _ => { using var e = Line(new SKColor(70, 72, 92), a, 1.1f); c.DrawLine(4.4f, by - 2.6f, 1.4f, by + 0.2f, e); });
                break;
            case "lion":
            {
                // The lion's tail, with a gold pompom.
                float s = dir > 0 ? -1 : 1;
                using (var l = Line(Lacquer, a, 1.3f)) c.DrawLine(8 + s * 3.5f, by - 1.4f, 8 + s * 6.2f, by - 3.4f + f, l);
                Ball(c, 8 + s * 6.4f, by - 3.8f + f, 1.3f, Gold, a);
                break;
            }
        }
    }

    /// <summary>The clothes themselves, clipped to the torso.</summary>
    private static void ThemeCloth(SKCanvas c, float a, float cx, float ty, float by)
    {
        switch (_outfit)
        {
            case "hanfu":
            {
                Cloth(c, a, Jade);
                // The collar crosses left over right, as it's worn: the wearer's left side lies on top.
                using (var under = Line(Silk, a, 1.1f)) c.DrawLine(cx - 2.6f, ty - 0.4f, cx + 0.2f, ty + 2.6f, under);
                if (!_hard) { using var e = Line(Mix(Gold, SKColors.Black, 0.2f), a, 1.5f); c.DrawLine(cx + 2.8f, ty - 0.4f, cx - 2.2f, ty + 4.0f, e); }
                using (var over = Line(Silk, a, 1.1f)) c.DrawLine(cx + 2.8f, ty - 0.4f, cx - 2.2f, ty + 4.0f, over);
                Band(c, a, new SKColor(232, 120, 146), ty + 3.0f, 1.5f);
                Band(c, a, Silk, by - 0.7f, 1.6f, edge: false);
                break;
            }
            case "tang":
            {
                Cloth(c, a, Lacquer);
                Band(c, a, Gold, by - 0.7f, 1.6f, edge: false);
                using (var open = Line(Mix(Lacquer, SKColors.Black, 0.45f), a, 0.18f)) c.DrawLine(cx, ty, cx, by, open);
                // Round good-luck medallions woven in the silk.
                using var ring = Line(Mix(Gold, Lacquer, 0.25f), a, 0.24f);
                foreach (float s in new[] { -1f, 1f }) { c.DrawCircle(cx + s * 2.9f, ty + 3.4f, 0.85f, ring); if (!_hard) c.DrawCircle(cx + s * 2.9f, ty + 3.4f, 0.3f, ring); }
                break;
            }
            case "lion":
            {
                Cloth(c, a, Lacquer);
                // Rows of gold scales, and a white fringe.
                using (var scale = Line(Gold, a, 0.32f))
                    for (int row = 0; row < 3; row++)
                        for (float x = cx - 6 + (row & 1) * 1.1f; x < cx + 6; x += 2.2f)
                            c.DrawArc(SKRect.Create(x, ty + 0.8f + row * 1.5f, 2.2f, 1.6f), 0, 180, false, scale);
                using var fringe = Fill(Silk, a);
                for (float x = cx - 5; x <= cx + 5; x += 1.2f) c.DrawCircle(x, by - 0.3f, 0.95f, fringe);
                break;
            }
            case "shadow":
            {
                Cloth(c, a, Night);
                using (var lap = Line(Mix(Night, SKColors.White, 0.35f), a, 0.32f))
                {
                    c.DrawLine(cx - 2.6f, ty, cx + 0.2f, ty + 3.0f, lap);
                    c.DrawLine(cx + 2.6f, ty, cx - 1.0f, ty + 3.8f, lap);
                }
                Band(c, a, Dusk, by - 3.2f, 1.2f);
                break;
            }
            case "wanderer":
            {
                Cloth(c, a, Moss);
                using (var lap = Line(Mix(Moss, SKColors.White, 0.45f), a, 0.45f))
                {
                    c.DrawLine(cx - 2.6f, ty, cx + 0.2f, ty + 3.0f, lap);
                    c.DrawLine(cx + 2.6f, ty, cx - 1.2f, ty + 4.0f, lap);
                }
                Band(c, a, new SKColor(52, 46, 44), by - 2.9f, 1.1f);
                break;
            }
            case "reindeer":
            {
                Cloth(c, a, Deer);
                using (var belly = Fill(new SKColor(240, 218, 184), a)) c.DrawOval(SKRect.Create(cx - 2.3f, ty + 1.4f, 4.6f, 5.6f), belly);
                using var spot = Fill(new SKColor(240, 218, 184), a);
                foreach (var (x, y) in new[] { (-3.6f, 2.0f), (3.6f, 2.0f), (-3.8f, 4.0f), (3.8f, 4.0f) }) c.DrawCircle(cx + x, ty + y, 0.36f, spot);
                break;
            }
            case "elf":
                Cloth(c, a, Pine);
                for (int i = 0; i < 10; i++)
                {
                    using var s = Fill(i % 2 == 0 ? Berry : Snow, a);
                    c.DrawRect(cx - 6 + i * 1.2f, by - 1.1f, 1.2f, 2.4f, s);
                }
                Band(c, a, new SKColor(84, 52, 36), by - 3.0f, 1.0f);
                break;
            case "tree":
                Cloth(c, a, Pine);
                for (int row = 0; row < 3; row++)
                {
                    // Boughs, each with a snowy edge.
                    float y = ty + 1.9f + row * 2.1f;
                    using var bough = new SKPath();
                    bough.MoveTo(cx - 6, y);
                    for (int i = 0; i < 6; i++) bough.QuadTo(cx - 5 + i * 2, y + 1.1f, cx - 4 + i * 2, y);
                    using var snow = Line(Mix(Pine, SKColors.White, 0.6f), a, 0.3f);
                    c.DrawPath(bough, snow);
                }
                break;
        }
    }

    /// <summary>Over the clothes, not clipped.</summary>
    private static void ThemeOver(SKCanvas c, float a, double t, float cx, float ty, float by)
    {
        switch (_outfit)
        {
            case "hanfu":
            {
                // A jade ring on a red tassel, from the sash.
                float w = MathF.Sin((float)t * 2) * 0.2f, x = cx + 1.7f;
                using (var cord = Line(Lacquer, a, 0.3f)) c.DrawLine(x, ty + 4.2f, x + w, by - 0.1f, cord);
                using var ring = Line(Mix(Jade, SKColors.White, 0.55f), a, 0.4f);
                c.DrawCircle(x + w * 0.4f, ty + 4.9f, 0.5f, ring);
                break;
            }
            case "tang":
            {
                // Knotted buttons down the front, and a standing collar.
                using (var frog = Line(Gold, a, 0.34f))
                    for (float y = ty + 1.5f; y < by - 1.2f; y += 1.7f) c.DrawLine(cx - 1.2f, y, cx + 1.2f, y, frog);
                PieceRect(c, SKRect.Create(cx - 2.6f, ty - 0.5f, 5.2f, 1.1f), 0.5f, Mix(Lacquer, SKColors.Black, 0.12f), a);
                using var edge = Line(Gold, a, 0.22f);
                c.DrawLine(cx - 2.2f, ty + 0.5f, cx + 2.2f, ty + 0.5f, edge);
                break;
            }
            case "lion":
                Bell(c, cx, ty + 1.8f, 1.0f, a);
                break;
            case "shadow":
            {
                // A throwing star tucked in the sash.
                using var star = new SKPath();
                for (int i = 0; i < 8; i++)
                {
                    float ang = i * MathF.PI / 4 - MathF.PI / 2, r = i % 2 == 0 ? 1.15f : 0.42f, px = cx + 1.6f + r * MathF.Cos(ang), py = by - 2.6f + r * MathF.Sin(ang);
                    if (i == 0) star.MoveTo(px, py); else star.LineTo(px, py);
                }
                star.Close();
                Small(c, star, new SKColor(206, 212, 226), a, 0.12f);
                break;
            }
            case "wanderer":
                // A gourd of water at the belt.
                Ball(c, cx - 2.4f, by - 1.0f, 0.95f, new SKColor(206, 128, 62), a);
                Ball(c, cx - 2.4f, by - 2.3f, 0.6f, new SKColor(206, 128, 62), a);
                break;
            case "elf":
                Buckle(c, a, cx, by - 2.5f, Gold);
                Ball(c, cx, ty + 2.6f, 0.36f, Gold, a);
                break;
            case "tree":
            {
                int n = 0;
                foreach (var (x, y) in new[] { (-2.9f, 2.0f), (-0.4f, 2.7f), (2.4f, 2.0f), (-1.7f, 4.4f), (1.3f, 4.6f), (3.4f, 4.2f) }) Bulb(c, cx + x, ty + y, 0.5f, n++, t, a);
                break;
            }
        }
    }
}
