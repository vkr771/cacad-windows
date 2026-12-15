using SkiaSharp;

namespace Cacad;

/// <summary>The outfits, carried down onto the body when the companion is on the taskbar: the cowboy's vest and belt,
/// the pirate's stripes, the hero's cape and emblem, the astronaut's suit and backpack, and so on. Clothes are clipped
/// to the torso (or the girls' dress), so they fit every species and style; capes, wings and the backpack hang behind,
/// and boots recolour the paws or shoes.</summary>
public static partial class CatArt
{
    /// <summary>Behind the body: capes, wings, a backpack, the back of a swim ring, a stinger.
    /// (ox: the torso's sway; ty/by: its top and bottom; dir: which way it walks.)</summary>
    private static void OutfitBehindBody(SKCanvas c, float a, double t, float ox, float ty, float by, float dir)
    {
        ThemeBehindBody(c, a, t, ox, ty, by, dir);
        switch (_outfit)
        {
            case "hero" or "crown" or "bat":
            {
                var col = _outfit switch { "hero" => Palette['r'], "crown" => new SKColor(168, 36, 58), _ => K('P') };
                // It trails away from the way it walks, and flutters.
                float f = MathF.Sin((float)t * 3) * 0.4f - dir * 0.9f;
                using var p = new SKPath();
                p.MoveTo(4.4f + ox, ty + 0.1f);
                p.LineTo(11.6f + ox, ty + 0.1f);
                p.QuadTo(13.6f + f, by - 2.2f, 14.2f + f, by + 0.7f);
                if (_outfit == "bat")
                {
                    // A scalloped hem, like a bat's wing.
                    for (int i = 0; i < 4; i++)
                    {
                        float x0 = 14.2f + f - i * 3.05f, x1 = x0 - 3.05f;
                        p.QuadTo((x0 + x1) / 2, by - 0.6f, x1, by + 0.7f);
                    }
                }
                else p.QuadTo(8 + ox, by + 1.5f, 1.8f + f, by + 0.7f);
                p.QuadTo(2.4f + f, by - 2.2f, 4.4f + ox, ty + 0.1f);
                p.Close();
                Piece(c, p, col, a);
                if (_outfit == "crown")
                {
                    // Ermine along the hem.
                    using var trim = Line(SKColors.White, a, 0.9f);
                    using var hem = new SKPath();
                    hem.MoveTo(14.0f + f, by + 0.5f);
                    hem.QuadTo(8 + ox, by + 1.2f, 2.0f + f, by + 0.5f);
                    c.DrawPath(hem, trim);
                    using var dot = Fill(new SKColor(24, 24, 28), a);
                    for (float x = 3.4f; x < 13.4f; x += 2.2f) c.DrawCircle(x + f * 0.5f, by + 0.75f, 0.17f, dot);
                }
                break;
            }
            case "halo":
            {
                float flap = MathF.Sin((float)t * 2.4f) * 7;
                for (int side = 0; side < 2; side++)
                {
                    c.Save();
                    if (side == 1) { c.Translate(16 + 2 * ox, 0); c.Scale(-1, 1); }
                    c.RotateDegrees(-flap, 4.4f + ox, ty + 1.6f);
                    using var w = new SKPath();
                    w.MoveTo(4.6f + ox, ty + 1.2f);
                    w.CubicTo(1.6f + ox, ty - 1.4f, -1.4f + ox, ty + 0.4f, -0.8f + ox, ty + 2.6f);
                    w.QuadTo(0.4f + ox, ty + 2.4f, 0.2f + ox, ty + 3.8f);
                    w.QuadTo(1.6f + ox, ty + 3.4f, 1.8f + ox, ty + 4.6f);
                    w.QuadTo(3.4f + ox, ty + 3.8f, 4.6f + ox, ty + 3.6f);
                    w.Close();
                    Piece(c, w, new SKColor(248, 248, 252), a);
                    c.Restore();
                }
                break;
            }
            case "astronaut":
                PieceRect(c, SKRect.Create(2.2f + ox, ty + 0.5f, 11.6f, 5.6f), 1.0f, new SKColor(176, 182, 196), a);
                break;
            case "summer":
                SwimRing(c, a, ox, by, back: true);
                break;
            case "bee":
            {
                using var st = new SKPath();
                st.MoveTo(7.2f + ox, by - 0.4f); st.LineTo(8.8f + ox, by - 0.4f); st.LineTo(8f + ox, by + 1.4f); st.Close();
                Piece(c, st, new SKColor(34, 34, 40), a);
                break;
            }
        }
    }

    /// <summary>On the body, over the coat or dress (<paramref name="torso"/> is its outline, to clip clothes to).</summary>
    private static void OutfitOnBody(SKCanvas c, SKPath torso, float a, double t, float ox, float ty, float by)
    {
        if (_outfit == null) return;
        float cx = 8 + ox;

        c.Save();
        c.ClipPath(torso, antialias: !_hard);
        ThemeCloth(c, a, cx, ty, by);
        switch (_outfit)
        {
            case "cowboy":
                Panels(c, a, K('t'), cx, ty, by - 1.6f, 0.8f);
                Band(c, a, K('N'), by - 2.5f, 1.0f);
                break;
            case "pirate":
                for (float y = ty; y < by + 1; y += 2.2f) Band(c, a, SKColors.White, y, 1.1f, edge: false);
                for (float y = ty + 1.1f; y < by + 1; y += 2.2f) Band(c, a, Palette['r'], y, 1.1f, edge: false);
                Band(c, a, K('N'), by - 2.7f, 1.0f);
                break;
            case "beanie":
                Band(c, a, Palette['r'], ty - 0.4f, 1.7f);
                break;
            case "ninja":
                Cloth(c, a, new SKColor(46, 46, 54));
                using (var lap = Line(new SKColor(96, 96, 108), a, 0.3f))
                {
                    c.DrawLine(cx - 2.6f, ty, cx, ty + 3.4f, lap);
                    c.DrawLine(cx + 2.6f, ty, cx, ty + 3.4f, lap);
                }
                Band(c, a, Palette['r'], by - 3.4f, 1.0f);
                break;
            case "chef":
                PieceRect(c, SKRect.Create(cx - 3.2f, ty + 1.4f, 6.4f, by - ty), 0.6f, new SKColor(248, 248, 250), a);
                PieceRect(c, SKRect.Create(cx - 1.2f, ty + 3.6f, 2.4f, 1.6f), 0.3f, new SKColor(232, 232, 238), a);
                break;
            case "bee":
                Cloth(c, a, Palette['y']);
                for (float y = ty + 1.8f; y < by + 1; y += 2.4f) Band(c, a, new SKColor(34, 34, 40), y, 1.1f, edge: false);
                break;
            case "sailor":
                Cloth(c, a, new SKColor(242, 242, 248));
                Band(c, a, K('B'), by - 2.2f, 0.6f, edge: false);
                Band(c, a, K('B'), by - 1.1f, 1.4f, edge: false);
                break;
            case "detective":
            {
                var coat = new SKColor(196, 164, 112);
                Cloth(c, a, coat);
                var deep = Mix(coat, SKColors.Black, 0.25f);
                using (var lap = new SKPath())
                {
                    lap.MoveTo(cx - 3.0f, ty); lap.LineTo(cx - 0.4f, ty + 3.6f); lap.LineTo(cx - 2.2f, ty + 2.4f); lap.Close();
                    lap.MoveTo(cx + 3.0f, ty); lap.LineTo(cx + 0.4f, ty + 3.6f); lap.LineTo(cx + 2.2f, ty + 2.4f); lap.Close();
                    Piece(c, lap, deep, a);
                }
                Band(c, a, deep, by - 3.3f, 0.9f);
                using var btn = Fill(new SKColor(70, 52, 34), a);
                for (float y = ty + 4.4f; y < by - 3.6f; y += 1.4f) { c.DrawCircle(cx - 1.2f, y, 0.28f, btn); c.DrawCircle(cx + 1.2f, y, 0.28f, btn); }
                break;
            }
            case "crown":
            {
                // A royal sash, shoulder to hip, with a medal.
                using var sash = new SKPath();
                sash.MoveTo(cx - 4.6f, ty - 0.2f); sash.LineTo(cx - 2.8f, ty - 0.2f);
                sash.LineTo(cx + 4.8f, by - 1.6f); sash.LineTo(cx + 3.0f, by - 0.2f); sash.Close();
                Piece(c, sash, K('B'), a);
                break;
            }
            case "rockstar":
                Panels(c, a, new SKColor(38, 38, 44), cx, ty, by + 1, 1.0f);
                using (var zip = Line(new SKColor(200, 204, 214), a, 0.18f)) c.DrawLine(cx - 1.0f, ty + 1, cx - 1.0f, by, zip);
                break;
            case "graduate":
                Cloth(c, a, new SKColor(36, 36, 48));
                PieceRect(c, SKRect.Create(cx - 2.4f, ty - 0.4f, 1.1f, by - ty - 0.6f), 0.2f, Palette['r'], a);
                PieceRect(c, SKRect.Create(cx + 1.3f, ty - 0.4f, 1.1f, by - ty - 0.6f), 0.2f, Palette['r'], a);
                break;
            case "pumpkin":
            {
                var o = Mix(Palette['o'], SKColors.Black, 0.06f);
                Cloth(c, a, o);
                using var rib = Line(Mix(o, SKColors.Black, 0.3f), a, 0.22f);
                foreach (float k in new[] { -2.6f, 0f, 2.6f })
                {
                    using var r = new SKPath();
                    r.MoveTo(cx + k * 0.7f, ty); r.QuadTo(cx + k * 1.25f, (ty + by) / 2, cx + k * 0.7f, by + 1);
                    c.DrawPath(r, rib);
                }
                break;
            }
            case "hero":
                Band(c, a, Palette['y'], by - 2.7f, 0.8f);
                break;
            case "halo":
                Band(c, a, Palette['y'], by - 2.9f, 0.45f);
                break;
            case "viking":
            {
                var mail = new SKColor(150, 154, 166);
                Cloth(c, a, mail);
                using (var ring = Line(Mix(mail, SKColors.Black, 0.25f), a, 0.12f))
                    for (float y = ty + 0.6f; y < by + 1; y += 0.9f)
                        for (float x = 2.6f + (y * 1.1f % 1.2f); x < 14; x += 1.2f) c.DrawCircle(x, y, 0.32f, ring);
                var fur = new SKColor(150, 104, 62);
                Panels(c, a, fur, cx, ty, by + 1, 1.6f);
                using (var tuft = Fill(Mix(fur, SKColors.White, 0.25f), a))
                    for (float y = ty + 0.4f; y < by; y += 1.1f) { c.DrawCircle(cx - 1.7f, y, 0.42f, tuft); c.DrawCircle(cx + 1.7f, y + 0.5f, 0.42f, tuft); }
                Band(c, a, K('N'), by - 2.6f, 1.0f);
                break;
            }
            case "santa":
                Cloth(c, a, Mix(Palette['r'], SKColors.Black, 0.08f));
                PieceRect(c, SKRect.Create(cx - 0.75f, ty - 0.5f, 1.5f, by - ty + 1), 0.3f, SKColors.White, a);
                Band(c, a, SKColors.White, by - 1.3f, 1.6f);
                Band(c, a, new SKColor(28, 26, 30), by - 3.6f, 1.0f);
                break;
            case "astronaut":
                Cloth(c, a, new SKColor(236, 238, 244));
                Band(c, a, new SKColor(196, 200, 212), by - 1.6f, 0.5f, edge: false);
                break;
            case "wizard":
            {
                var robe = Mix(Palette['v'], new SKColor(30, 30, 70), 0.45f);
                Cloth(c, a, robe);
                using var star = new SKPath();
                Star(star, cx - 2.2f, ty + 2.2f, 0.7f);
                Star(star, cx + 2.4f, ty + 4.2f, 0.55f);
                Star(star, cx - 1.0f, by - 1.4f, 0.6f);
                using (var sf = Fill(Palette['y'], a)) c.DrawPath(star, sf);
                using var rope = Line(Palette['y'], a, 0.35f);
                c.DrawLine(0, by - 3.0f, 16, by - 3.0f, rope);
                break;
            }
        }
        c.Restore();

        ThemeOver(c, a, t, cx, ty, by);
        // Over the clothes, not clipped: buckles, badges, bows, a garland, the swim ring.
        switch (_outfit)
        {
            case "cowboy":
                Buckle(c, a, cx, by - 2.0f, Palette['y']);
                using (var st = new SKPath()) { Star(st, cx - 2.6f, ty + 2.4f, 0.75f); Piece(c, st, Palette['y'], a, 0.12f); }
                break;
            case "pirate":
                Buckle(c, a, cx, by - 2.2f, Palette['y']);
                break;
            case "beanie":
            {
                // The scarf's end hanging down, striped and fringed.
                var r = SKRect.Create(cx + 1.0f, ty + 0.4f, 1.5f, 4.4f);
                PieceRect(c, r, 0.2f, Palette['r'], a);
                using (var s = Line(SKColors.White, a, 0.35f)) { c.DrawLine(r.Left + 0.2f, r.Top + 1.6f, r.Right - 0.2f, r.Top + 1.6f, s); c.DrawLine(r.Left + 0.2f, r.Top + 2.8f, r.Right - 0.2f, r.Top + 2.8f, s); }
                using var fr = Line(Palette['r'], a, 0.18f);
                for (float x = r.Left + 0.25f; x < r.Right; x += 0.5f) c.DrawLine(x, r.Bottom, x, r.Bottom + 0.6f, fr);
                break;
            }
            case "flower":
            {
                // A little garland across the chest.
                var cols = new[] { Palette['p'], Palette['y'], SKColors.White };
                for (int i = 0; i < 3; i++)
                {
                    float fx = cx - 2.6f + i * 2.6f, fy = ty + 1.6f + (i == 1 ? 0.6f : 0);
                    using var pet = Fill(cols[i], a);
                    for (int k = 0; k < 5; k++)
                    {
                        float ang = k * MathF.PI * 2 / 5;
                        c.DrawCircle(fx + MathF.Cos(ang) * 0.55f, fy + MathF.Sin(ang) * 0.55f, 0.45f, pet);
                    }
                    using var mid = Fill(i == 1 ? Palette['o'] : Palette['y'], a);
                    c.DrawCircle(fx, fy, 0.32f, mid);
                }
                break;
            }
            case "bow":
            {
                using (var sash = Line(Palette['p'], a, 0.8f)) c.DrawLine(cx - 4.4f, by - 3.2f, cx + 4.4f, by - 3.2f, sash);
                float bx = cx + 2.0f, byy = by - 3.2f;
                using var bow = new SKPath();
                bow.MoveTo(bx, byy); bow.LineTo(bx - 1.6f, byy - 1.0f); bow.LineTo(bx - 1.6f, byy + 1.0f); bow.Close();
                bow.MoveTo(bx, byy); bow.LineTo(bx + 1.6f, byy - 1.0f); bow.LineTo(bx + 1.6f, byy + 1.0f); bow.Close();
                Piece(c, bow, Palette['p'], a);
                using var knot = Fill(Mix(Palette['p'], SKColors.Black, 0.2f), a);
                c.DrawCircle(bx, byy, 0.42f, knot);
                break;
            }
            case "ninja":
            {
                using var tail = Line(Palette['r'], a, 0.5f);
                c.DrawLine(cx + 1.2f, by - 2.9f, cx + 1.8f, by - 1.2f, tail);
                c.DrawLine(cx + 1.6f, by - 2.9f, cx + 2.6f, by - 1.5f, tail);
                break;
            }
            case "chef":
            {
                using var strap = Line(new SKColor(230, 230, 236), a, 0.3f);
                c.DrawLine(cx - 2.8f, ty + 1.5f, cx - 2.0f, ty - 0.2f, strap);
                c.DrawLine(cx + 2.8f, ty + 1.5f, cx + 2.0f, ty - 0.2f, strap);
                break;
            }
            case "crown":
            {
                using var medal = Fill(Palette['y'], a);
                c.DrawCircle(cx - 1.6f, ty + 2.4f, 0.8f, medal);
                using var ring = Line(Mix(Palette['y'], SKColors.Black, 0.35f), a, 0.15f);
                c.DrawCircle(cx - 1.6f, ty + 2.4f, 0.8f, ring);
                break;
            }
            case "rockstar":
            {
                using var stud = Fill(new SKColor(214, 218, 226), a);
                for (int i = 0; i < 3; i++) { c.DrawCircle(cx - 3.6f + i * 0.8f, ty + 0.8f, 0.22f, stud); c.DrawCircle(cx + 3.6f - i * 0.8f, ty + 0.8f, 0.22f, stud); }
                break;
            }
            case "hero":
            {
                // The emblem: a shield with a star.
                using var sh = new SKPath();
                float ey = ty + 1.4f;
                sh.MoveTo(cx - 1.5f, ey); sh.LineTo(cx + 1.5f, ey); sh.LineTo(cx + 1.5f, ey + 1.4f);
                sh.QuadTo(cx + 1.2f, ey + 2.4f, cx, ey + 3.0f); sh.QuadTo(cx - 1.2f, ey + 2.4f, cx - 1.5f, ey + 1.4f); sh.Close();
                Piece(c, sh, Palette['y'], a);
                using var st = new SKPath(); Star(st, cx, ey + 1.3f, 0.85f);
                using var sf = Fill(Palette['r'], a); c.DrawPath(st, sf);
                Buckle(c, a, cx, by - 2.3f, Palette['y']);
                break;
            }
            case "viking":
                Buckle(c, a, cx, by - 2.1f, Palette['y']);
                break;
            case "santa":
                Buckle(c, a, cx, by - 3.1f, Palette['y']);
                break;
            case "summer":
                SwimRing(c, a, ox, by, back: false);
                break;
            case "astronaut":
            {
                PieceRect(c, SKRect.Create(cx - 2.0f, ty + 1.4f, 4.0f, 2.4f), 0.4f, new SKColor(120, 132, 156), a);
                var lights = new[] { Palette['b'], Palette['r'], Palette['y'] };
                for (int i = 0; i < 3; i++)
                {
                    bool on = ((int)(t * 2) + i) % 3 != 0;
                    using var l = Fill(on ? lights[i] : Mix(lights[i], SKColors.Black, 0.5f), a);
                    c.DrawCircle(cx - 1.2f + i * 1.2f, ty + 2.6f, 0.36f, l);
                }
                break;
            }
        }
    }

    /// <summary>Boots and shoes that go with the outfit (null: the paws keep the coat, the girls their shoes).</summary>
    private static SKColor? OutfitBoots => _outfit switch
    {
        "cowboy" => new SKColor(112, 70, 40),
        "pirate" or "santa" or "ninja" or "rockstar" or "detective" => new SKColor(32, 30, 36),
        "viking" => new SKColor(120, 84, 50),
        "astronaut" => new SKColor(220, 222, 230),
        "wizard" => new SKColor(76, 56, 120),
        "summer" => Palette['c'],
        _ => ThemeBoots,
    };

    /// <summary>Fill the whole clip (the torso) with a colour.</summary>
    private static void Cloth(SKCanvas c, float a, SKColor col)
    {
        using var f = Fill(col, a);
        c.DrawRect(-4, -4, 24, 28, f);
    }

    /// <summary>A band across the torso at <paramref name="y"/>, <paramref name="h"/> tall.</summary>
    private static void Band(SKCanvas c, float a, SKColor col, float y, float h, bool edge = true)
    {
        if (edge) PieceRect(c, SKRect.Create(-4, y, 24, h), 0, col, a);
        else { using var f = Fill(col, a); c.DrawRect(-4, y, 24, h, f); }
    }

    /// <summary>An open vest or jacket: two front panels with a gap down the middle.</summary>
    private static void Panels(SKCanvas c, float a, SKColor col, float cx, float ty, float bottom, float gap)
    {
        PieceRect(c, new SKRect(-4, ty - 1, cx - gap, bottom), 0.3f, col, a);
        PieceRect(c, new SKRect(cx + gap, ty - 1, 20, bottom), 0.3f, col, a);
    }

    private static void Buckle(SKCanvas c, float a, float cx, float cy, SKColor col)
    {
        PieceRect(c, SKRect.Create(cx - 0.75f, cy - 0.6f, 1.5f, 1.2f), 0.2f, col, a);
        using var hole = Fill(Mix(col, SKColors.Black, 0.45f), a);
        c.DrawRect(cx - 0.3f, cy - 0.2f, 0.6f, 0.4f, hole);
    }

    /// <summary>A striped swim ring round the waist: its back half behind the body, its front half over it.</summary>
    private static void SwimRing(SKCanvas c, float a, float ox, float by, bool back)
    {
        var r = SKRect.Create(1.6f + ox, by - 4.4f, 12.8f, 3.4f);
        for (int i = 0; i < 8; i++)
        {
            float start = i * 45;
            bool front = start < 180;
            if (front == back) continue;
            using var p = Line(i % 2 == 0 ? Palette['r'] : SKColors.White, a, 1.3f);
            if (back) p.Color = p.Color.WithAlpha((byte)(p.Color.Alpha * 0.85f));
            using var arc = new SKPath();
            arc.AddArc(r, start, 45.5f);
            c.DrawPath(arc, p);
        }
    }
}
