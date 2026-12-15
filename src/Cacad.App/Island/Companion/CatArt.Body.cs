using SkiaSharp;

namespace Cacad;

/// <summary>A body under the head, for the companion when it's down on the taskbar: a little torso with a belly, two
/// paws that step as it walks and a swishing tail (the girls get a dress, arms that swing, and legs with shoes).
/// Front-on like the head, on the same grid: it hangs below the head's 11 rows, down to <see cref="BodyRows"/>.</summary>
public static partial class CatArt
{
    /// <summary>How many grid rows tall the companion is with its body (head and all).</summary>
    public const float BodyRows = 18.4f;

    /// <summary>Arms up, 0..1 (dancing, dangling when picked up, a high five), and how they wave, -1..1 each.</summary>
    public static float ArmsUp, ArmWaveL, ArmWaveR;

    /// <summary>Draw the body below a head whose top-left is (x, y). <paramref name="walk"/> runs 0..1 through a step
    /// (or is negative when standing); <paramref name="dir"/> is -1 walking left, 1 right, 0 still.
    /// Draw this first: the head goes over its top.</summary>
    public static void DrawBody(SKCanvas c, float x, float y, float px, float a, double t, float walk, float dir,
        string? species, string? skin, string? style, string? outfit = null)
    {
        if (a <= 0.003f) return;
        Use(species, skin);
        UseOutfit(outfit);
        _style = Styles.Any(st => st.Id == style) ? style! : "pixel";
        if (_style == "pixel") { PixelBody(c, x, y, px, a, t, walk, dir); return; }
        c.Save();
        c.Translate(x, y);
        c.Scale(px);
        float step = walk < 0 ? 0 : MathF.Sin(walk * MathF.PI * 2);
        float sway = (float)Math.Sin(t * 2.2) * 0.25f + dir * 0.4f;
        if (_sp.Anime) Girl(c, a, step, sway, t);
        else Animal(c, a, step, sway, t, dir);
        c.Restore();
    }

    private static SKColor BodyEdge => Light(_sk.Body) ? Mix(_sk.Body, SKColors.Black, 0.42f) : _sk.Rim;

    private static void Animal(SKCanvas c, float a, float step, float sway, double t, float dir)
    {
        var coat = _style == "toon" && _sp.Id == "cat" && ReferenceEquals(_sk, _sp.Natural) ? new SKColor(14, 14, 18) : _sk.Body;
        if (_style == "cute") coat = Mix(coat, SKColors.White, Light(coat) ? 0.2f : 0.12f);
        var belly = _sp.Head.Any(r => r.Contains('m')) && Light(_sk.Mark) ? _sk.Mark : Mix(coat, SKColors.White, Light(coat) ? 0.35f : 0.22f);
        const float r = 2.2f;

        // The tail, behind: from the hip it sweeps out and up, swishing (to the side it's not walking toward).
        float side = dir != 0 ? -dir : 1;
        float swish = (float)Math.Sin(t * 3.1) * 1.2f;
        using (var tail = new SKPath())
        {
            tail.MoveTo(8 + side * 3.6f, 16.2f);
            tail.CubicTo(8 + side * 7.2f, 16.4f, 8 + side * (7.6f + swish * 0.3f), 13.2f, 8 + side * (6.2f + swish), 10.8f);
            using var tp = Line(coat, a, 1.5f);
            tp.StrokeCap = SKStrokeCap.Round;
            using (var e = Line(BodyEdge, a * 0.8f, 2.1f)) { e.StrokeCap = tp.StrokeCap; c.DrawPath(tail, e); }
            c.DrawPath(tail, tp);
            if (_sp.Id == "fox")
            {
                using var tip = Fill(_sk.Mark, a);
                c.DrawCircle(8 + side * (6.2f + swish), 10.8f, 0.95f, tip);
            }
        }

        // The torso, belly, the outfit's clothes and the front paws (in its boots, if it has some).
        float ox = sway * 0.3f;
        var torso = new SKRect(3.4f + ox, 9.8f, 12.6f + ox, 16.9f);
        OutfitBehindBody(c, a, t, ox, torso.Top, torso.Bottom, dir);
        using (var edge = Fill(BodyEdge, a * 0.85f)) c.DrawRoundRect(SKRect.Inflate(torso, 0.35f, 0.35f), r + 0.3f, r + 0.3f, edge);
        using (var fill = Fill(coat, a)) c.DrawRoundRect(torso, r, r, fill);
        var bel = new SKRect(5.6f + ox, 11.6f, 10.4f + ox, 16.2f);
        using (var bp = Fill(belly, a)) { c.DrawOval(bel, bp); }
        using (var shape = new SKPath()) { shape.AddRoundRect(torso, r, r); OutfitOnBody(c, shape, a, t, ox, torso.Top, torso.Bottom); }
        var paw = OutfitBoots ?? coat;
        Paw(c, 5.2f, 16.9f - Math.Max(0, step) * 1.1f, paw, a);
        Paw(c, 10.8f, 16.9f - Math.Max(0, -step) * 1.1f, paw, a);
        if (ArmsUp > 0.01f) RaisedPaws(c, coat, a, ox);
    }

    /// <summary>Front legs up from the shoulders, beside the head (waving to the beat, or reaching out).</summary>
    private static void RaisedPaws(SKCanvas c, SKColor coat, float a, float ox)
    {
        foreach (var (sx, wave) in new[] { (-1f, ArmWaveL), (1f, ArmWaveR) })
        {
            // Out past the sides of the head, so they show beside it.
            float bx = 8 + ox + sx * 4.4f, by = 12.2f;
            float ex = 8 + ox + sx * (4.4f + ArmsUp * (5.0f + 1.0f * wave)), ey = by - ArmsUp * (4.6f + 1.4f * wave);
            using (var e = Line(BodyEdge, a * 0.85f, 2.3f)) { e.StrokeCap = SKStrokeCap.Round; c.DrawLine(bx, by, ex, ey, e); }
            using (var l = Line(OutfitSleeve ?? coat, a, 1.6f)) { l.StrokeCap = SKStrokeCap.Round; c.DrawLine(bx, by, ex, ey, l); }
            var r = new SKRect(ex - 1.15f, ey - 1.15f, ex + 1.15f, ey + 1.15f);
            using (var e = Fill(BodyEdge, a * 0.85f)) { c.DrawOval(SKRect.Inflate(r, 0.3f, 0.3f), e); }
            using var f = Fill(OutfitBoots ?? coat, a);
            c.DrawOval(r, f);
        }
    }

    private static void Paw(SKCanvas c, float cx, float bottom, SKColor coat, float a)
    {
        var r = new SKRect(cx - 1.55f, bottom - 2.1f, cx + 1.55f, bottom + 1.3f);
        using (var e = Fill(BodyEdge, a * 0.85f)) { c.DrawOval(SKRect.Inflate(r, 0.3f, 0.3f), e); }
        using var f = Fill(coat, a);
        c.DrawOval(r, f);
        // Toe lines.
        using var toe = Line(Mix(coat, BodyEdge, 0.6f), a, 0.18f);
        c.DrawLine(cx - 0.5f, r.Bottom - 0.2f, cx - 0.5f, r.Bottom - 0.9f, toe);
        c.DrawLine(cx + 0.5f, r.Bottom - 0.2f, cx + 0.5f, r.Bottom - 0.9f, toe);
    }

    private static void Girl(SKCanvas c, float a, float step, float sway, double t)
    {
        var skinC = Skin;
        var dress = Mix(_sp.Iris == default ? new SKColor(150, 120, 230) : _sp.Iris, new SKColor(30, 26, 40), 0.25f);
        var edge = Mix(dress, SKColors.Black, 0.45f);
        float ox = sway * 0.2f;
        OutfitBehindBody(c, a, t, ox, 10.4f, 16.0f, 0);
        // Legs and shoes, stepping.
        foreach (var (lx, lift) in new[] { (6.4f, Math.Max(0, step)), (9.6f, Math.Max(0, -step)) })
        {
            float bottom = 18.2f - lift * 0.9f;
            using (var leg = Fill(skinC, a)) c.DrawRect(lx - 0.6f, 15.6f, 1.2f, bottom - 15.6f - 0.8f, leg);
            using var shoe = Fill(OutfitBoots ?? new SKColor(60, 40, 52), a);
            c.DrawRoundRect(SKRect.Create(lx - 0.95f, bottom - 1.2f, 1.9f, 1.2f), 0.5f, 0.5f, shoe);
        }
        // Arms swinging opposite the legs.
        foreach (var (ax, k, wave) in new[] { (4.4f, step, ArmWaveL), (11.6f, -step, ArmWaveR) })
        {
            using var arm = Line(skinC, a, 0.95f);
            arm.StrokeCap = SKStrokeCap.Round;
            float sx = ax + (ax < 8 ? 0.6f : -0.6f), dn = ax + k * 0.7f + (ax < 8 ? -0.3f : 0.3f);
            // Raised (dancing, reaching up): the hand goes up beside the head.
            float ex = dn + (ax < 8 ? -1 : 1) * ArmsUp * (5.4f + 1.0f * wave), ey = 14.4f - ArmsUp * (6.4f + 1.2f * wave);
            c.DrawLine(sx, 11.4f, ex, ey, arm);
            if (OutfitSleeve is { } sleeve)
            {
                // A sleeve, to just short of the hand.
                float hx = sx + (ex - sx) * 0.72f, hy = 11.4f + (ey - 11.4f) * 0.72f, w = _outfit == "hanfu" ? 2.0f : 1.5f;
                using (var e = Line(Mix(sleeve, SKColors.Black, 0.4f), a, w + 0.4f)) c.DrawLine(sx, 11.4f, hx, hy, e);
                using var l = Line(sleeve, a, w);
                c.DrawLine(sx, 11.4f, hx, hy, l);
            }
            if (ArmsUp > 0.01f) { using var hand = Fill(skinC, a); c.DrawCircle(ex, ey, 0.75f, hand); }
        }
        // The dress: a little A-line, flaring as she walks.
        float flare = 0.4f * MathF.Abs(step);
        using var d = new SKPath();
        d.MoveTo(5.6f + sway * 0.2f, 10.4f);
        d.LineTo(10.4f + sway * 0.2f, 10.4f);
        d.LineTo(12.4f + flare + sway * 0.4f, 16.0f);
        d.LineTo(3.6f - flare + sway * 0.4f, 16.0f);
        d.Close();
        using (var e = Line(edge, a, 0.5f)) { e.StrokeJoin = SKStrokeJoin.Round; c.DrawPath(d, e); }
        using (var f = Fill(dress, a)) c.DrawPath(d, f);
        using var hem = Line(Mix(dress, SKColors.White, 0.45f), a, 0.3f);
        c.DrawLine(3.9f - flare + sway * 0.4f, 15.5f, 12.1f + flare + sway * 0.4f, 15.5f, hem);
        OutfitOnBody(c, d, a, t, ox, 10.4f, 16.0f);
    }

    /// <summary>A test sheet: every outfit (across) on a few companions and styles (down), with their bodies.</summary>
    public static void RenderBodies(string path)
    {
        var who = new[] { ("cat", "pixel"), ("dog", "cute"), ("fox", "real"), ("cat", "toon") }
            .Concat(Species.Where(s => s.Anime).Take(1).Select(s => (s.Id, "anime"))).ToArray();
        float px = 6;
        int cw = (int)(24 * px), ch = (int)(26 * px);
        using var surface = SKSurface.Create(new SKImageInfo(cw * Outfits.Length, ch * who.Length));
        var c = surface.Canvas;
        c.Clear(new SKColor(24, 30, 44));
        for (int k = 0; k < Outfits.Length; k++)
            for (int i = 0; i < who.Length; i++)
            {
                float x = k * cw + 4 * px, y = i * ch + 6 * px;
                DrawBody(c, x, y, px, 1, 1.0, i % 2 == 0 ? -1 : 0.25f, i % 2 == 0 ? 0 : 1, who[i].Item1, "natural", who[i].Item2, Outfits[k].Id);
                Draw(c, new CatPose(CatFace.Happy), x, y, px, 1, 1.0, 0.5f, 0, false, false, who[i].Item1, "natural", who[i].Item2, Outfits[k].Id);
            }
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }
}
