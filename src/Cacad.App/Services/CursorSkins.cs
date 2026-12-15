using System.Runtime.InteropServices;
using SkiaSharp;

namespace Cacad;

/// <summary>Cursor skins: cacad draws a set of pointers (the arrow, the link hand, busy, working in the background,
/// help and unavailable), saves them as real Windows cursors (.cur, and .ani for the spinning ones) and swaps them in
/// with SetSystemCursor. That only lasts for this sign-in: turning the skin off, quitting cacad or signing out gives
/// the user's own cursors back. The text beam and the resize arrows are left as Windows draws them.</summary>
public static partial class CursorSkins
{
    public static readonly (string Id, string Name)[] All =
    {
        ("", "Windows"), ("soft", "Soft"), ("sharp", "Sharp"), ("neon", "Neon"), ("chrome", "Chrome"), ("puffy", "Puffy"), ("bolt", "Bolt"), ("thorn", "Thorn"), ("sword", "Sword"),
        ("glass", "Glass"), ("pixel", "Pixel"), ("dots", "Dot matrix"), ("plane", "Paper plane"), ("ink", "Ink"), ("blueprint", "Blueprint"), ("feather", "Feather"),
    };

    private enum Role { Arrow, Hand, Wait, Working, Help, No }

    // The system cursors each role replaces (OCR_*).
    private static readonly (Role Role, uint Id)[] Slots =
    {
        (Role.Arrow, 32512), (Role.Hand, 32649), (Role.Wait, 32514), (Role.Working, 32650), (Role.Help, 32651), (Role.No, 32648),
    };

    // Skins are drawn and put on by a worker (the first time, one takes a good part of a second to draw), one at a time:
    // a newer wish stops an older one.
    private static readonly object Gate = new();
    private static string _applied = "", _wanted = "";
    private static int _turn;
    private static bool _started;

    /// <summary>Where the skin that's on keeps its cursors (null: none on). The other folders are cache.</summary>
    public static string? Folder { get; private set; }

    /// <summary>Put the chosen skin on (or give the Windows cursors back). Cheap when nothing changed.</summary>
    /// <summary>Bump when any skin's drawing changes.</summary>
    private const int ArtVersion = 3;

    public static void Apply(string? skin, int sizePct)
    {
        skin ??= "";
        if (All.All(s => s.Id != skin)) skin = "";
        int size = Math.Clamp((int)MathF.Round(32 * Dpi() * Math.Clamp(sizePct, 100, 250) / 100f), 32, 256);
        int frames = CX2.CursorFrames(size);
        string key = skin.Length == 0 ? "" : $"{skin}@{size}x{frames}";
        bool first = !_started;
        _started = true;
        if (key == _wanted && !first) return;
        // The first time round (cacad just started), a skin left behind by a cacad that was killed is cleared too.
        if (skin.Length == 0) { if (first) _applied = "?"; Restore(); return; }
        _wanted = key;
        int turn = Interlocked.Increment(ref _turn);
        Task.Run(() => { lock (Gate) Put(skin, size, frames, key, turn); });
    }

    private static void Put(string skin, int size, int frames, string key, int turn)
    {
        if (turn != Volatile.Read(ref _turn)) return;
        try
        {
            // The art's version is in the folder's name, so a redrawn skin isn't served from an old cache.
            string dir = Path.Combine(SettingsStore.DataDir, "cursors", $"v{ArtVersion}", $"{skin}-{size}");
            Directory.CreateDirectory(dir);
            Folder = dir;
            string FileOf(Role role) => Path.Combine(dir, role.ToString().ToLowerInvariant() + (role is Role.Wait or Role.Working ? $"-{frames}.ani" : ".cur"));
            // Draw what isn't there yet, with the old cursors still on.
            foreach (var (role, _) in Slots)
            {
                if (turn != Volatile.Read(ref _turn)) return;
                string file = FileOf(role);
                if (File.Exists(file)) continue;
                // Whole or not at all: cacad could be closed halfway through.
                File.WriteAllBytes(file + ".part", file.EndsWith(".ani") ? Ani(skin, role, size, frames) : Cur(skin, role, size, 0));
                File.Move(file + ".part", file, true);
            }
            if (turn != Volatile.Read(ref _turn)) return;
            // Back to the user's own set first, so a role this skin skips isn't left wearing the last skin.
            if (_applied.Length > 0) SystemParametersInfo(SPI_SETCURSORS, 0, IntPtr.Zero, 0);
            _applied = key;   // from here on there is something to give back
            foreach (var (role, id) in Slots)
            {
                string file = FileOf(role);
                IntPtr h = LoadImage(IntPtr.Zero, file, IMAGE_CURSOR, size, size, LR_LOADFROMFILE);
                if (h == IntPtr.Zero && file.EndsWith(".ani")) h = LoadCursorFromFile(file);
                if (h != IntPtr.Zero && !SetSystemCursor(h, id)) DestroyCursor(h);
            }
        }
        catch { GiveBack(); }
    }

    /// <summary>The user's own cursors again (from their Mouse settings).</summary>
    public static void Restore()
    {
        _wanted = "";
        Interlocked.Increment(ref _turn);
        lock (Gate) GiveBack();
    }

    private static void GiveBack()
    {
        Folder = null;
        if (_applied.Length == 0) return;
        _applied = "";
        try { SystemParametersInfo(SPI_SETCURSORS, 0, IntPtr.Zero, 0); } catch { }
    }

    private static float Dpi()
    {
        try { using var g = Graphics.FromHwnd(IntPtr.Zero); return g.DpiX / 96f; } catch { return 1; }
    }

    // ================= drawing (a 32-unit grid) =================


    /// <summary>One cursor image, and its hotspot in grid units.</summary>
    private static SKBitmap Draw(string skin, Role role, int size, float spin, out SKPoint hot)
    {
        var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.Transparent);
        c.Scale(size / 32f);
        if (skin == "sword") hot = Sword(c, role, spin);
        else if (MoreSkins.Contains(skin)) hot = More(c, skin, role, spin);
        else hot = Vector(c, skin, role, spin);
        c.Flush();
        return bmp;
    }

    // ---------- Soft, Sharp, Neon ----------

    private static SKPath Arrow(string skin)
    {
        var p = new SKPath();
        if (skin == "soft")
        {
            // Upright, its corners rounded off (drawn with a round join).
            p.MoveTo(4.2f, 3.4f); p.LineTo(20.6f, 15.0f); p.LineTo(12.4f, 17.0f); p.LineTo(5.8f, 24.6f); p.Close();
        }
        else if (skin == "chrome")
        {
            // The classic pointer with its tail.
            p.MoveTo(3.0f, 2.6f); p.LineTo(3.2f, 22.4f); p.LineTo(8.2f, 17.8f); p.LineTo(12.0f, 26.6f);
            p.LineTo(15.6f, 25.0f); p.LineTo(11.8f, 16.6f); p.LineTo(18.6f, 16.2f); p.Close();
        }
        else if (skin == "puffy")
        {
            // A plump dart with a little tail, its corners rounded right off.
            p.MoveTo(5.4f, 5.0f); p.LineTo(26.0f, 13.6f); p.LineTo(20.4f, 16.8f); p.LineTo(22.6f, 22.0f);
            p.LineTo(18.4f, 22.4f); p.LineTo(15.8f, 18.8f); p.LineTo(13.8f, 25.6f); p.Close();
        }
        else if (skin == "bolt")
        {
            // A lightning spear: long and thin, with a jagged back.
            p.MoveTo(2.0f, 2.0f); p.LineTo(21.6f, 12.4f); p.LineTo(17.0f, 13.0f); p.LineTo(19.4f, 16.6f);
            p.LineTo(14.2f, 14.6f); p.LineTo(13.0f, 19.8f); p.Close();
        }
        else if (skin == "thorn")
        {
            // A hand-inked arrow with thorny spikes off its back, and a hollow in the middle.
            p.MoveTo(3.0f, 3.0f); p.LineTo(24.6f, 10.6f); p.QuadTo(27.4f, 9.6f, 27.0f, 7.4f); p.QuadTo(28.4f, 11.6f, 24.0f, 13.6f);
            p.LineTo(17.6f, 15.0f); p.LineTo(21.2f, 20.4f); p.QuadTo(19.2f, 20.6f, 18.4f, 19.2f); p.LineTo(16.0f, 17.6f);
            p.LineTo(12.6f, 25.6f); p.QuadTo(11.6f, 27.6f, 9.6f, 27.4f); p.QuadTo(11.0f, 26.0f, 10.4f, 24.0f); p.Close();
            using var hole = new SKPath();
            hole.MoveTo(7.4f, 8.6f); hole.LineTo(16.6f, 12.2f); hole.LineTo(12.8f, 13.8f); hole.LineTo(10.6f, 18.4f); hole.Close();
            var cut = p.Op(hole, SKPathOp.Difference);
            if (cut != null) { p.Dispose(); p = cut; }
        }
        else
        {
            // A dart: tip at the top-left, the notch cut in toward it.
            p.MoveTo(2.4f, 2.4f); p.LineTo(23.6f, 10.0f); p.LineTo(13.0f, 13.0f); p.LineTo(10.0f, 23.6f); p.Close();
        }
        return p;
    }

    private static SKPoint Vector(SKCanvas c, string skin, Role role, float spin)
    {
        bool neon = skin == "neon";
        var ink = neon ? new SKColor(18, 10, 22) : new SKColor(14, 14, 16);
        var glow = new SKColor(255, 40, 220);
        float Join = skin switch { "soft" => 3.2f, "puffy" => 4.2f, "bolt" => 0.5f, "thorn" => 0.4f, _ => 0.9f };

        void Shape(SKPath path, float? round = null)
        {
            float join = round ?? Join;
            if (skin is "chrome" or "puffy" or "bolt" or "thorn") { Styled(c, skin, path, join); return; }
            if (neon)
            {
                using var g = new SKPaint { IsAntialias = true, Color = glow.WithAlpha(230), Style = SKPaintStyle.StrokeAndFill, StrokeWidth = 2.6f, StrokeJoin = SKStrokeJoin.Round, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.6f) };
                c.DrawPath(path, g);
            }
            else
            {
                // A thin white rim, so a black pointer still shows on dark windows.
                using var rim = new SKPaint { IsAntialias = true, Color = SKColors.White, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = join + 1.8f, StrokeJoin = SKStrokeJoin.Round };
                c.DrawPath(path, rim);
            }
            using var f = new SKPaint { IsAntialias = true, Color = ink, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = join, StrokeJoin = SKStrokeJoin.Round };
            c.DrawPath(path, f);
        }

        void Ring(float cx, float cy, float r, float w)
        {
            using var arc = new SKPath();
            arc.AddArc(SKRect.Create(cx - r, cy - r, 2 * r, 2 * r), spin - 90, 290);
            if (skin == "bolt")
            {
                // Three striped swooshes chasing round, with a spark.
                for (int k = 0; k < 3; k++)
                {
                    using var sw = new SKPath();
                    sw.AddArc(SKRect.Create(cx - r, cy - r, 2 * r, 2 * r), spin - 90 + k * 120, 78);
                    using var o = new SKPaint { IsAntialias = true, Color = new SKColor(20, 10, 24), Style = SKPaintStyle.Stroke, StrokeWidth = w + 1.4f, StrokeCap = SKStrokeCap.Round };
                    using var m = new SKPaint { IsAntialias = true, Color = new SKColor(255, 40, 210), Style = SKPaintStyle.Stroke, StrokeWidth = w, StrokeCap = SKStrokeCap.Round };
                    using var hi = new SKPaint { IsAntialias = true, Color = new SKColor(255, 200, 250), Style = SKPaintStyle.Stroke, StrokeWidth = w * 0.3f, StrokeCap = SKStrokeCap.Round };
                    c.DrawPath(sw, o); c.DrawPath(sw, m); c.DrawPath(sw, hi);
                }
                return;
            }
            if (skin is "chrome" or "puffy" or "thorn")
            {
                using var stroke = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = w, StrokeCap = SKStrokeCap.Round };
                using var band = new SKPath();
                stroke.GetFillPath(arc, band);
                Styled(c, skin, band, skin == "puffy" ? 0.6f : 0.2f);
                return;
            }
            var col = neon ? glow : new SKColor(14, 14, 16);
            if (neon)
            {
                using var g = new SKPaint { IsAntialias = true, Color = glow, Style = SKPaintStyle.Stroke, StrokeWidth = w + 2.4f, StrokeCap = SKStrokeCap.Round, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.8f) };
                c.DrawPath(arc, g);
                using var core = new SKPaint { IsAntialias = true, Color = new SKColor(255, 200, 250), Style = SKPaintStyle.Stroke, StrokeWidth = w * 0.45f, StrokeCap = SKStrokeCap.Round };
                c.DrawPath(arc, core);
                return;
            }
            using var rim = new SKPaint { IsAntialias = true, Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = w + 1.8f, StrokeCap = SKStrokeCap.Round };
            c.DrawPath(arc, rim);
            using var p = new SKPaint { IsAntialias = true, Color = col, Style = SKPaintStyle.Stroke, StrokeWidth = w, StrokeCap = skin == "soft" ? SKStrokeCap.Round : SKStrokeCap.Butt };
            c.DrawPath(arc, p);
        }

        var tip = skin switch
        {
            "soft" => new SKPoint(4.2f, 3.4f), "chrome" => new SKPoint(3.0f, 2.6f), "puffy" => new SKPoint(4.6f, 4.4f),
            "bolt" => new SKPoint(2.0f, 2.0f), "thorn" => new SKPoint(3.0f, 3.0f), _ => new SKPoint(2.4f, 2.4f),
        };
        switch (role)
        {
            case Role.Arrow:
                if (skin == "bolt") Sparks(c);
                using (var a = Arrow(skin)) Shape(a);
                return tip;
            case Role.Working:
            {
                c.Save(); c.Scale(0.82f, 0.82f, tip.X, tip.Y);
                using (var a = Arrow(skin)) Shape(a);
                c.Restore();
                Ring(23.5f, 23.5f, 5.0f, 2.2f);
                return tip;
            }
            case Role.Wait:
                Ring(16, 16, 10, 3.4f);
                return new SKPoint(16, 16);
            case Role.Help:
            {
                c.Save(); c.Scale(0.82f, 0.82f, tip.X, tip.Y);
                using (var a = Arrow(skin)) Shape(a);
                c.Restore();
                using var font = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold), 13);
                using var text = font.GetTextPath("?", new SKPoint(21.0f, 30.0f));
                Shape(text, 0.6f);
                return tip;
            }
            case Role.Hand:
            {
                // Each skin has its own link pointer; the fingertip (or the bolt's tip) is the hotspot.
                using var hand = Hand(skin, out var at, out var creases);
                if (neon)
                {
                    // Line art, like a neon sign: a dark fill, a glowing tube and a bright core.
                    using (var f = new SKPaint { IsAntialias = true, Color = ink.WithAlpha(235) }) c.DrawPath(hand, f);
                    using (var g = new SKPaint { IsAntialias = true, Color = glow, Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f, StrokeJoin = SKStrokeJoin.Round, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.4f) }) c.DrawPath(hand, g);
                    using (var core = new SKPaint { IsAntialias = true, Color = new SKColor(255, 200, 250), Style = SKPaintStyle.Stroke, StrokeWidth = 0.8f, StrokeJoin = SKStrokeJoin.Round }) c.DrawPath(hand, core);
                }
                else Shape(hand, skin switch { "soft" => 1.6f, "puffy" => 2.4f, _ => null });
                if (creases.Length > 0)
                {
                    var col = skin switch { "chrome" => new SKColor(70, 74, 86), "puffy" => new SKColor(30, 30, 34), "thorn" => new SKColor(22, 30, 44), _ => new SKColor(90, 90, 96) };
                    using var crease = new SKPaint { IsAntialias = true, Color = col, Style = SKPaintStyle.Stroke, StrokeWidth = skin == "thorn" ? 0.9f : 0.7f, StrokeCap = SKStrokeCap.Round };
                    for (int k = 0; k + 3 < creases.Length; k += 4) c.DrawLine(creases[k], creases[k + 1], creases[k + 2], creases[k + 3], crease);
                }
                return at;
            }
            default: // No
            {
                using var outer = new SKPath(); outer.AddCircle(16, 16, 10);
                using var inner = new SKPath(); inner.AddCircle(16, 16, 6.8f);
                using var o = outer.Op(inner, SKPathOp.Difference) ?? new SKPath();
                using var bar = new SKPath();
                bar.MoveTo(9.0f, 11.2f); bar.LineTo(11.2f, 9.0f); bar.LineTo(23.0f, 20.8f); bar.LineTo(20.8f, 23.0f); bar.Close();
                using var all = o.Op(bar, SKPathOp.Union);
                if (all != null) Shape(all, Math.Min(Join, 1.2f));
                return new SKPoint(16, 16);
            }
        }
    }

    private static SKPath RR(float x, float y, float w, float h, float r) { var p = new SKPath(); p.AddRoundRect(SKRect.Create(x, y, w, h), r, r); return p; }

    private static SKPath Union(params SKPath[] parts)
    {
        var acc = new SKPath(parts[0]);
        foreach (var p in parts.Skip(1)) { var u = acc.Op(p, SKPathOp.Union); if (u != null) { acc.Dispose(); acc = u; } }
        foreach (var p in parts) p.Dispose();
        return acc;
    }

    /// <summary>Each skin's link pointer, its hotspot, and crease lines (x0, y0, x1, y1, ...).</summary>
    private static SKPath Hand(string skin, out SKPoint hot, out float[] creases)
    {
        creases = Array.Empty<float>();
        switch (skin)
        {
            case "soft":
                // A smooth mitten: one finger up, no knuckles, everything rounded off.
                hot = new SKPoint(12.7f, 2.6f);
                return Union(RR(10.4f, 2.6f, 4.6f, 14f, 2.3f), RR(7.4f, 11.6f, 15.2f, 14.6f, 6.0f), RR(3.8f, 14.4f, 7.0f, 4.4f, 2.2f));
            case "sharp":
            {
                // Cut from straight lines, like the dart.
                hot = new SKPoint(12.0f, 2.0f);
                var p = new SKPath();
                p.MoveTo(10.0f, 4.0f); p.LineTo(12.0f, 2.0f); p.LineTo(14.0f, 4.0f); p.LineTo(14.0f, 11.0f); p.LineTo(22.0f, 12.4f);
                p.LineTo(23.4f, 22.6f); p.LineTo(19.0f, 28.0f); p.LineTo(11.0f, 28.0f); p.LineTo(4.0f, 19.0f); p.LineTo(6.2f, 16.2f); p.LineTo(10.0f, 18.4f); p.Close();
                creases = new[] { 14.0f, 11.0f, 15.0f, 17.0f, 18.0f, 11.8f, 18.6f, 17.0f };
                return p;
            }
            case "chrome":
            {
                // The classic pointing hand, with a cuff.
                hot = new SKPoint(12.0f, 2.2f);
                creases = new[] { 14.4f, 15.6f, 14.4f, 18.4f, 18.0f, 15.8f, 18.0f, 18.4f };
                return Union(RR(9.7f, 2.2f, 4.6f, 14f, 2.3f), RR(14.2f, 9.6f, 4.0f, 7f, 2f), RR(17.8f, 10.6f, 4.0f, 6f, 2f),
                    RR(8.0f, 12.0f, 15.0f, 12.4f, 3.4f), RR(4.4f, 14.2f, 6.2f, 3.8f, 1.9f), RR(9.4f, 23.4f, 12.6f, 5.0f, 1.0f));
            }
            case "puffy":
            {
                // A fat cartoon glove with a rolled cuff.
                hot = new SKPoint(12.6f, 1.8f);
                creases = new[] { 15.4f, 15.0f, 15.4f, 17.4f, 19.4f, 15.0f, 19.4f, 17.4f, 10.0f, 25.0f, 21.0f, 25.0f };
                return Union(RR(9.4f, 1.8f, 6.4f, 15f, 3.2f), RR(15.0f, 9.0f, 4.8f, 8f, 2.4f), RR(19.0f, 10.0f, 4.8f, 7f, 2.4f),
                    RR(6.6f, 11.2f, 18.6f, 14.4f, 6f), RR(2.6f, 13.4f, 8.0f, 5.4f, 2.7f), RR(8.6f, 23.0f, 14.0f, 6.0f, 3f));
            }
            case "bolt":
            {
                // A lightning bolt striking up-left.
                hot = new SKPoint(4.0f, 2.0f);
                var p = new SKPath();
                p.MoveTo(4.0f, 2.0f); p.LineTo(19.0f, 9.4f); p.LineTo(14.0f, 11.6f); p.LineTo(25.0f, 19.0f); p.LineTo(19.6f, 20.4f);
                p.LineTo(28.0f, 29.0f); p.LineTo(11.0f, 19.4f); p.LineTo(16.4f, 17.6f); p.LineTo(6.4f, 11.2f); p.LineTo(11.0f, 9.8f); p.Close();
                return p;
            }
            case "thorn":
            {
                // A thorny claw: a tapered finger, spiked knuckles and a thorn for a thumb.
                hot = new SKPoint(12.2f, 2.0f);
                var finger = new SKPath();
                finger.MoveTo(12.2f, 2.0f); finger.QuadTo(15.4f, 6.0f, 15.2f, 13.4f); finger.LineTo(9.4f, 13.4f); finger.QuadTo(9.2f, 6.0f, 12.2f, 2.0f); finger.Close();
                var claws = new SKPath();
                claws.MoveTo(15.0f, 12.8f); claws.QuadTo(17.0f, 9.6f, 19.4f, 8.2f); claws.QuadTo(18.8f, 11.0f, 19.0f, 12.8f); claws.Close();
                claws.MoveTo(18.6f, 13.2f); claws.QuadTo(20.6f, 10.4f, 23.4f, 9.6f); claws.QuadTo(22.4f, 12.0f, 22.4f, 14.0f); claws.Close();
                var thumb = new SKPath();
                thumb.MoveTo(8.6f, 18.6f); thumb.QuadTo(4.6f, 17.4f, 2.4f, 13.4f); thumb.QuadTo(6.0f, 14.6f, 8.8f, 14.4f); thumb.Close();
                var palm = new SKPath();
                palm.MoveTo(7.8f, 12.6f); palm.LineTo(22.6f, 13.2f); palm.QuadTo(24.0f, 20.0f, 20.6f, 26.4f); palm.LineTo(23.2f, 29.0f);
                palm.LineTo(16.0f, 27.6f); palm.LineTo(11.6f, 27.8f); palm.QuadTo(7.2f, 21.0f, 7.8f, 12.6f); palm.Close();
                creases = new[] { 15.2f, 14.6f, 14.8f, 18.4f, 19.0f, 15.0f, 18.8f, 18.4f };
                return Union(finger, claws, thumb, palm);
            }
            default:
                // Sharp-cornered fingers with knuckles (the plain hand).
                hot = new SKPoint(11.9f, 2.4f);
                creases = new[] { 14.0f, 16.6f, 14.0f, 19.0f, 17.6f, 16.6f, 17.6f, 19.0f };
                return Union(RR(9.6f, 2.0f, 4.6f, 15.0f, 2.3f), RR(7.6f, 11.4f, 15.6f, 15.6f, 4.6f), RR(4.0f, 14.6f, 6.4f, 4.0f, 2.0f),
                    RR(13.6f, 9.0f, 4.0f, 7.0f, 2.0f), RR(17.4f, 10.0f, 4.0f, 6.0f, 2.0f));
        }
    }

    /// <summary>The material skins: Chrome (polished metal), Puffy (soft grey with a dark inner glow), Bolt (a pink
    /// lightning gradient inked in black) and Thorn (cream, inked in deep navy).</summary>
    private static void Styled(SKCanvas c, string skin, SKPath path, float join)
    {
        using var shape = new SKPath();
        using (var grow = new SKPaint { Style = SKPaintStyle.StrokeAndFill, StrokeWidth = join, StrokeJoin = SKStrokeJoin.Round })
            grow.GetFillPath(path, shape);
        var b = shape.Bounds;
        switch (skin)
        {
            case "chrome":
            {
                // Its depth below, then a mirror gradient with bands of sky and floor, a dark edge and a bright bevel.
                c.Save(); c.Translate(0.8f, 1.0f);
                using (var depth = new SKPaint { IsAntialias = true, Color = new SKColor(58, 60, 68) }) c.DrawPath(shape, depth);
                c.Restore();
                using (var f = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(b.Left, b.Top), new SKPoint(b.Right, b.Bottom),
                           new[] { new SKColor(250, 252, 255), new SKColor(196, 204, 218), new SKColor(96, 100, 112), new SKColor(226, 230, 238), new SKColor(132, 138, 152) },
                           new[] { 0f, 0.32f, 0.5f, 0.68f, 1f }, SKShaderTileMode.Clamp) })
                    c.DrawPath(shape, f);
                c.Save();
                c.ClipPath(shape, antialias: true);
                c.Translate(0.55f, 0.55f);
                using (var bevel = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(210), Style = SKPaintStyle.Stroke, StrokeWidth = 0.9f }) c.DrawPath(shape, bevel);
                c.Restore();
                using (var edge = new SKPaint { IsAntialias = true, Color = new SKColor(64, 66, 76), Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f, StrokeJoin = SKStrokeJoin.Round }) c.DrawPath(shape, edge);
                break;
            }
            case "puffy":
            {
                // A faint light rim outside, so it still shows on dark windows.
                using (var rim = new SKPaint { IsAntialias = true, Color = new SKColor(230, 230, 236, 150), Style = SKPaintStyle.Stroke, StrokeWidth = 2.2f }) c.DrawPath(shape, rim);
                using (var f = new SKPaint { IsAntialias = true, Color = new SKColor(96, 96, 100) }) c.DrawPath(shape, f);
                c.Save();
                c.ClipPath(shape, antialias: true);
                using (var glow = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(230), Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 0.8f) }) c.DrawPath(shape, glow);
                c.Restore();
                using (var edge = new SKPaint { IsAntialias = true, Color = new SKColor(8, 8, 10), Style = SKPaintStyle.Stroke, StrokeWidth = 0.9f }) c.DrawPath(shape, edge);
                break;
            }
            case "bolt":
            {
                using (var ink = new SKPaint { IsAntialias = true, Color = new SKColor(20, 10, 24), Style = SKPaintStyle.StrokeAndFill, StrokeWidth = 1.6f, StrokeJoin = SKStrokeJoin.Miter }) c.DrawPath(shape, ink);
                using (var f = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(b.Left, b.Top), new SKPoint(b.Right, b.Bottom),
                           new[] { new SKColor(255, 236, 252), new SKColor(255, 60, 214), new SKColor(196, 20, 168) }, new[] { 0f, 0.45f, 1f }, SKShaderTileMode.Clamp) })
                    c.DrawPath(shape, f);
                break;
            }
            default: // thorn
            {
                using (var ink = new SKPaint { IsAntialias = true, Color = new SKColor(22, 30, 44), Style = SKPaintStyle.StrokeAndFill, StrokeWidth = 2.0f, StrokeJoin = SKStrokeJoin.Round }) c.DrawPath(shape, ink);
                using (var f = new SKPaint { IsAntialias = true, Color = new SKColor(244, 240, 226) }) c.DrawPath(shape, f);
                // A touch of shade along the lower edges, like the sheet's.
                c.Save();
                c.ClipPath(shape, antialias: true);
                c.Translate(-0.8f, -0.8f);
                using (var shade = new SKPaint { IsAntialias = true, Color = new SKColor(196, 204, 216), Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f }) c.DrawPath(shape, shade);
                c.Restore();
                break;
            }
        }
    }

    /// <summary>Bolt's arrow: crackling lightning off its back and a swoosh behind it.</summary>
    private static void Sparks(SKCanvas c)
    {
        using var ink = new SKPaint { IsAntialias = true, Color = new SKColor(20, 10, 24), Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, StrokeJoin = SKStrokeJoin.Miter, StrokeCap = SKStrokeCap.Square };
        using var pink = new SKPaint { IsAntialias = true, Color = new SKColor(255, 60, 214), Style = SKPaintStyle.Stroke, StrokeWidth = 0.6f, StrokeJoin = SKStrokeJoin.Miter };
        using var z = new SKPath();
        z.MoveTo(15.0f, 12.0f); z.LineTo(19.0f, 8.6f); z.LineTo(18.0f, 7.2f); z.LineTo(22.4f, 5.4f);
        z.MoveTo(16.6f, 15.4f); z.LineTo(21.6f, 17.0f); z.LineTo(21.0f, 15.0f); z.LineTo(25.4f, 15.8f);
        z.MoveTo(10.0f, 15.8f); z.LineTo(7.6f, 21.0f); z.LineTo(9.4f, 20.4f); z.LineTo(7.0f, 25.0f);
        c.DrawPath(z, ink); c.DrawPath(z, pink);
        foreach (var (rad, from) in new[] { (11.0f, 10f), (13.6f, 18f) })
        {
            using var arc = new SKPath();
            arc.AddArc(SKRect.Create(18 - rad, 18 - rad, 2 * rad, 2 * rad), from, 70);
            using var o = new SKPaint { IsAntialias = true, Color = new SKColor(20, 10, 24), Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f, StrokeCap = SKStrokeCap.Round };
            using var m = new SKPaint { IsAntialias = true, Color = new SKColor(255, 60, 214), Style = SKPaintStyle.Stroke, StrokeWidth = 1.1f, StrokeCap = SKStrokeCap.Round };
            c.DrawPath(arc, o); c.DrawPath(arc, m);
        }
    }

    // ---------- Sword (pixel art, cacad's own) ----------

    private static readonly SKColor SwOut = new(34, 30, 44), SwEdge = new(246, 248, 252), SwSteel = new(176, 188, 206),
        SwShade = new(118, 130, 152), SwGold = new(240, 190, 70), SwGoldDk = new(176, 120, 40), SwGrip = new(120, 64, 132),
        SwGem = new(236, 64, 96);

    /// <summary>A silver longsword with a gold guard, a violet grip and a ruby pommel, pointing up-left (16×16 cells,
    /// two units each).</summary>
    private static Dictionary<(int, int), SKColor> SwordCells()
    {
        var m = new Dictionary<(int, int), SKColor>();
        // The blade, edge to spine, from the tip down the diagonal.
        for (int t = 1; t <= 8; t++)
        {
            m[(t, t)] = SwEdge;
            m[(t + 1, t)] = SwSteel;
            m[(t, t + 1)] = SwShade;
        }
        m[(1, 1)] = SwEdge;
        // The guard, across the blade.
        for (int k = -3; k <= 3; k++) m[(10 + k, 10 - k)] = Math.Abs(k) == 3 ? SwGoldDk : SwGold;
        m[(9, 9)] = SwGold; m[(11, 11)] = SwGoldDk;
        // The grip and the pommel.
        m[(12, 12)] = SwGrip; m[(13, 12)] = SwGrip; m[(12, 13)] = SwGrip; m[(13, 13)] = SwGrip;
        m[(14, 14)] = SwGem; m[(15, 14)] = SwGem; m[(14, 15)] = SwGem;
        // An outline round it all.
        foreach (var (x, y) in m.Keys.ToArray())
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (!m.ContainsKey((x + dx, y + dy)) && x + dx >= 0 && y + dy >= 0 && x + dx < 16 && y + dy < 16)
                    m[(x + dx, y + dy)] = SwOut;
        return m;
    }

    private static SKPoint Sword(SKCanvas c, Role role, float spin)
    {
        void Cells(IEnumerable<KeyValuePair<(int, int), SKColor>> cells, float ox, float oy, float cell)
        {
            using var p = new SKPaint { IsAntialias = false };
            foreach (var ((x, y), col) in cells)
            {
                p.Color = col;
                c.DrawRect(ox + x * cell, oy + y * cell, cell, cell, p);
            }
        }
        var sword = SwordCells();
        switch (role)
        {
            case Role.Wait:
            case Role.Working:
            {
                // A ring of gold pixels with a bright one running round it.
                bool small = role == Role.Working;
                if (small) Cells(sword, 0, 0, 1.6f);
                float cx = small ? 24 : 16, cy = small ? 24 : 16, r = small ? 5.5f : 10f, cell = small ? 2.2f : 3.2f;
                int n = 10, lead = (int)(spin / 360 * n) % n;
                using var p = new SKPaint { IsAntialias = false };
                for (int i = 0; i < n; i++)
                {
                    float ang = (i * 360f / n - 90) * MathF.PI / 180;
                    float x = MathF.Round(cx + r * MathF.Cos(ang) - cell / 2), y = MathF.Round(cy + r * MathF.Sin(ang) - cell / 2);
                    int age = (lead - i + n) % n;
                    p.Color = SwOut; c.DrawRect(x - 0.6f, y - 0.6f, cell + 1.2f, cell + 1.2f, p);
                    p.Color = age == 0 ? SwEdge : age < 3 ? SwGold : SwGoldDk;
                    c.DrawRect(x, y, cell, cell, p);
                }
                return small ? new SKPoint(1.6f, 1.6f) : new SKPoint(16, 16);
            }
            case Role.Help:
            {
                Cells(sword, 0, 0, 1.6f);
                string[] q = { ".OOOO.", "OYYYYO", "OYOOYO", "OOOYYO", "..OYO.", "..OYO.", "..OOO.", "..OYO.", "..OOO." };
                using var p = new SKPaint { IsAntialias = false };
                for (int y = 0; y < q.Length; y++)
                    for (int x = 0; x < q[y].Length; x++)
                        if (q[y][x] != '.') { p.Color = q[y][x] == 'Y' ? SwGold : SwOut; c.DrawRect(19 + x * 2, 12 + y * 2, 2, 2, p); }
                return new SKPoint(1.6f, 1.6f);
            }
            case Role.No:
            {
                Cells(sword, 0, 0, 1.6f);
                using var o = new SKPaint { IsAntialias = true, Color = SwOut, Style = SKPaintStyle.Stroke, StrokeWidth = 4.2f };
                using var r = new SKPaint { IsAntialias = true, Color = SwGem, Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f };
                c.DrawCircle(23, 23, 6, o); c.DrawLine(19, 19, 27, 27, o);
                c.DrawCircle(23, 23, 6, r); c.DrawLine(19, 19, 27, 27, r);
                return new SKPoint(1.6f, 1.6f);
            }
            case Role.Hand:
            {
                // The link pointer: the sword with a little gold spark at its tip.
                Cells(sword, 0, 0, 2);
                using var p = new SKPaint { IsAntialias = false, Color = SwGold };
                c.DrawRect(0, 6, 2, 2, p); c.DrawRect(6, 0, 2, 2, p); c.DrawRect(5, 5, 2, 2, p);
                return new SKPoint(2, 2);
            }
            default:
                Cells(sword, 0, 0, 2);
                return new SKPoint(2, 2);
        }
    }

    // ================= Windows cursor files =================

    /// <summary>A .cur file: one 32-bit image with its hotspot.</summary>
    private static byte[] Cur(string skin, Role role, int size, float spin)
    {
        using var bmp = Draw(skin, role, size, spin, out var hot);
        int hx = Math.Clamp((int)MathF.Round(hot.X * size / 32f), 0, size - 1), hy = Math.Clamp((int)MathF.Round(hot.Y * size / 32f), 0, size - 1);
        // Straight (not premultiplied) BGRA, bottom row first, then an empty AND mask.
        var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var px = new byte[size * size * 4];
        var gc = GCHandle.Alloc(px, GCHandleType.Pinned);
        try { bmp.PeekPixels().ReadPixels(info, gc.AddrOfPinnedObject(), size * 4); }
        finally { gc.Free(); }
        int maskRow = (size + 31) / 32 * 4;
        int imageBytes = 40 + px.Length + maskRow * size;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0); w.Write((ushort)2); w.Write((ushort)1);
        w.Write((byte)(size >= 256 ? 0 : size)); w.Write((byte)(size >= 256 ? 0 : size)); w.Write((byte)0); w.Write((byte)0);
        w.Write((ushort)hx); w.Write((ushort)hy); w.Write(imageBytes); w.Write(22);
        w.Write(40); w.Write(size); w.Write(size * 2); w.Write((ushort)1); w.Write((ushort)32);
        w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        for (int y = size - 1; y >= 0; y--) w.Write(px, y * size * 4, size * 4);
        w.Write(new byte[maskRow * size]);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>An animated .ani: a RIFF 'ACON' with a header and one .cur per frame. A turn takes 0.8 s, in however
    /// many frames.</summary>
    private static byte[] Ani(string skin, Role role, int size, int count)
    {
        var frames = Enumerable.Range(0, count).Select(f => Cur(skin, role, size, f * 360f / count)).ToArray();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void Tag(string s) => w.Write(System.Text.Encoding.ASCII.GetBytes(s));
        Tag("RIFF"); w.Write(0); Tag("ACON");
        Tag("anih"); w.Write(36);
        w.Write(36); w.Write(count); w.Write(count); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        w.Write(48 / count);   // jiffies (1/60 s) per frame
        w.Write(1);          // AF_ICON: the frames are icons/cursors
        long listAt = ms.Position;
        Tag("LIST"); w.Write(0); Tag("fram");
        foreach (var f in frames)
        {
            Tag("icon"); w.Write(f.Length); w.Write(f);
            if (f.Length % 2 == 1) w.Write((byte)0);
        }
        long end = ms.Position;
        ms.Position = listAt + 4; w.Write((int)(end - listAt - 8));
        ms.Position = 4; w.Write((int)(end - 8));
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>The skin's arrow, link hand and busy ring (at <paramref name="frame"/> of its spin), for the settings
    /// picker, as PNG-encoded images.</summary>
    public static byte[][] Preview(string skin, int size, int frame)
    {
        return new[] { Role.Arrow, Role.Hand, Role.Wait }.Select(r =>
        {
            using var b = Draw(skin, r, size, frame * 360f / SpinFrames, out _);
            using var img = SKImage.FromBitmap(b);
            using var data = img.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }).ToArray();
    }

    /// <summary>Frames in a turn of the preview's ring.</summary>
    public const int SpinFrames = 12;

    /// <summary>A sheet of every skin's cursors, for checking the art.</summary>
    public static void Sheet(string path)
    {
        var skins = All.Where(s => s.Id.Length > 0).Select(s => s.Id).ToArray();
        var roles = Enum.GetValues<Role>();
        int size = 64, pad = 12, cw = size + pad;
        using var surface = SKSurface.Create(new SKImageInfo(cw * roles.Length * 2, cw * skins.Length));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        using (var light = new SKPaint { Color = new SKColor(236, 238, 242) }) c.DrawRect(0, 0, cw * roles.Length, cw * skins.Length, light);
        using (var dark = new SKPaint { Color = new SKColor(30, 34, 44) }) c.DrawRect(cw * roles.Length, 0, cw * roles.Length, cw * skins.Length, dark);
        for (int s = 0; s < skins.Length; s++)
            for (int r = 0; r < roles.Length; r++)
            {
                using var b = Draw(skins[s], roles[r], size, 90, out var hot);
                for (int side = 0; side < 2; side++)
                {
                    float x = side * cw * roles.Length + r * cw + pad / 2, y = s * cw + pad / 2;
                    c.DrawBitmap(b, x, y);
                    using var dot = new SKPaint { Color = SKColors.LimeGreen.WithAlpha(150), IsAntialias = true };
                    c.DrawCircle(x + hot.X * size / 32f, y + hot.Y * size / 32f, 1.6f, dot);
                }
            }
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    // ================= native =================

    private const uint SPI_SETCURSORS = 0x57, IMAGE_CURSOR = 2, LR_LOADFROMFILE = 0x10;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetSystemCursor(IntPtr hcur, uint id);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool DestroyCursor(IntPtr hcur);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr LoadCursorFromFile(string name);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr LoadImage(IntPtr hinst, string name, uint type, int cx, int cy, uint load);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint winIni);
}
