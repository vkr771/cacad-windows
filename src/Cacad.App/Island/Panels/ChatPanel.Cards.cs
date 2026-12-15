using System.Runtime.CompilerServices;
using SkiaSharp;

namespace Cacad;

/// <summary>The cards under its answers, drawn like little posters: the picture full bleed (a Wikipedia photo, the
/// live sky for weather, a coin's logo or a flag on a wash of its colours), frosted toward the foot where the big
/// title sits, the source top left, a date top right, and "Learn more". Lists are a row of such cards to flip
/// through; steps are a picture with numbered rows under it; live numbers have their details under the picture.</summary>
public sealed partial class ChatPanel
{
    private sealed class Slide { public int Page; public float Shown; }
    private static readonly ConditionalWeakTable<ChatCard, Slide> Slides = new();

    private static readonly SKColor Rise = new(110, 225, 150), Fall = new(255, 130, 130);
    private const float HeroH = 124, PosterH = 196, StepsHeroH = 92, RowH = 34;

    private static float CardHeight(ChatCard k, float w) => k.Type switch
    {
        "stat" => HeroH + (k.Rows is { Count: > 0 } rows ? 6 + rows.Count * 19 : 0) + 24,
        "info" or "countdown" or "video" => PosterH,
        "search" => 150,
        "tasks" => 46 + (k.Items?.Count ?? 0) * 50 + 6,
        "word" => WordLayout(k, w).h,
        "translate" => TranslateLayout(k, w).h,
        "clocks" => 150,
        "recipe" => RecipeLayout(k, w).h,
        "done" => 58,
        _ when k.Numbered => StepsHeroH + 4 + (k.Items?.Count ?? 0) * RowH + 6,
        _ => PosterH,
    };

    private void DrawCard(Frame f, ChatCard k, SKRect r, SKRect view, int index)
    {
        var c = f.C;
        c.Save();
        c.ClipRoundRect(new SKRoundRect(r, 16), SKClipOperation.Intersect, true);
        G.Fill(c, r, 16, G.White(0.07f * f.A));
        switch (k.Type)
        {
            case "stat": Stat(f, k, r, view); break;
            case "info": Info(f, k, r, view, index); break;
            case "word": Word(f, k, r, view, index); break;
            case "translate": Translate(f, k, r); break;
            case "clocks": Clocks(f, k, r); break;
            case "countdown": Countdown(f, k, r, index); break;
            case "recipe": Recipe(f, k, r, view, index); break;
            case "done": DoneCard(f, k, r); break;
            case "video": Video(f, k, r, view, index); break;
            case "search": Search(f, k, r, view, index); break;
            case "tasks": Tasks(f, k, r, view, index); break;
            default:
                if (k.Numbered) Steps(f, k, r, view, index);
                else Carousel(f, k, r, view, index);
                break;
        }
        c.Restore();
    }

    // ---------- pieces ----------

    private bool PointerIn(Frame f, SKRect r, SKRect view) => f.Pointer is { } p && r.Contains(p) && view.Contains(p);

    private void Hit(SKRect r, SKRect view, Action act)
    {
        var v = SKRect.Intersect(r, view);
        if (!v.IsEmpty) _hits.Add((v, act));
    }

    /// <summary>The picture: a photo full bleed, frosted and darkened toward the foot (and a little at the top, for the
    /// labels); a logo small on a wash of its own colours; or, until it comes (or with none), a soft gradient.</summary>
    private static void Backdrop(Frame f, SKRect r, string? image, bool logo, int hue)
    {
        var c = f.C;
        float a = f.A;
        var pic = ChatImages.Get(image);
        if (pic == null)
        {
            var acc = f.Theme.Accent;
            acc.ToHsv(out float h, out float s, out float v);
            var c1 = SKColor.FromHsv((h + hue * 37) % 360, Math.Clamp(s, 35, 70), 46);
            var c2 = SKColor.FromHsv((h + hue * 37 + 40) % 360, Math.Clamp(s, 35, 70), 18);
            using var sh = SKShader.CreateLinearGradient(new SKPoint(r.Left, r.Top), new SKPoint(r.Right, r.Bottom), new[] { c1.WithAlpha(G.A(a)), c2.WithAlpha(G.A(a)) }, null, SKShaderTileMode.Clamp);
            using var p = new SKPaint { Shader = sh };
            c.DrawRect(r, p);
        }
        else if (logo)
        {
            G.ImageCover(c, pic.Soft, r, a);
            G.Fill(c, r, 0, G.Black(0.38f * a));
            float s = Math.Min(58, r.Height * 0.46f);
            var lr = SKRect.Create(r.Right - 18 - s, r.MidY - s / 2 - 6, s, s * pic.Sharp.Height / Math.Max(1f, pic.Sharp.Width));
            if (lr.Height < s) lr.Offset(0, (s - lr.Height) / 2);
            using (var glow = new SKPaint { IsAntialias = true, Color = G.Black(0.3f * a), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 8) })
                c.DrawRoundRect(lr, 10, 10, glow);
            G.Image(c, pic.Sharp, lr, a, lr.Width == lr.Height ? s / 2 : 7);
        }
        else
        {
            Cover(c, pic.Sharp, r, a);
            // The frosted foot: the blurred copy, fading in from the middle down.
            c.SaveLayer(r, null);
            Cover(c, pic.Soft, r, a);
            using (var mask = SKShader.CreateLinearGradient(new SKPoint(0, r.Top + r.Height * 0.42f), new SKPoint(0, r.Top + r.Height * 0.8f),
                       new[] { SKColors.Transparent, SKColors.Black }, null, SKShaderTileMode.Clamp))
            using (var mp = new SKPaint { Shader = mask, BlendMode = SKBlendMode.DstIn })
                c.DrawRect(r, mp);
            c.Restore();
        }
        // Shade for the words: the foot darker, the top a touch.
        using (var sh = SKShader.CreateLinearGradient(new SKPoint(0, r.Top), new SKPoint(0, r.Bottom),
                   new[] { G.Black(0.32f * a), G.Black(0f), G.Black(0.12f * a), G.Black(0.62f * a) }, new[] { 0f, 0.3f, 0.5f, 1f }, SKShaderTileMode.Clamp))
        using (var p = new SKPaint { Shader = sh })
            c.DrawRect(r, p);
    }

    /// <summary>Fills the rect, cropping a tall picture nearer its top than its middle (faces and peaks are up there).</summary>
    private static void Cover(SKCanvas c, SKImage img, SKRect dst, float a)
    {
        float sw = img.Width, sh = img.Height, scale = Math.Max(dst.Width / sw, dst.Height / sh);
        float cw = dst.Width / scale, ch = dst.Height / scale;
        var src = SKRect.Create((sw - cw) / 2, (sh - ch) * 0.15f, cw, ch);
        using var p = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(G.A(a)) };
        c.DrawImage(img, src, dst, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
    }

    /// <summary>A frosted "Learn more" pill at the foot, right. Returns its rect.</summary>
    private SKRect LearnMore(Frame f, SKRect r, SKRect view, string key, string url, string text = "Learn more")
    {
        using var font = Fonts.Med(11.5f);
        float w = G.Measure(font, text) + 26;
        var b = SKRect.Create(r.Right - 14 - w, r.Bottom - 14 - 26, w, 26);
        float k = Hov(f, key, PointerIn(f, b, view));
        G.Fill(f.C, b, 13, new SKColor(70, 70, 76).WithAlpha(G.A((0.72f + 0.2f * k) * f.A)));
        G.Text(f.C, text, b.MidX, b.MidY + 4, font, SKColors.White.WithAlpha(G.A(f.A)), SKTextAlign.Center);
        Hit(b, view, () => Open(url));
        return b;
    }

    private static SKColor W(float a) => SKColors.White.WithAlpha(G.A(a));

    /// <summary>Top left: the source as a small wordmark; top right: the date.</summary>
    private static void Labels(Frame f, SKRect r, string? left, string? right, string? icon = null)
    {
        float a = f.A, x = r.Left + 14;
        using var mark = Fonts.Title(12);
        using var date = Fonts.Sub(11);
        float rw = right != null ? Math.Min(G.Measure(date, right), r.Width * 0.45f) : 0;
        if (right != null) G.Text(f.C, G.Ellipsize(right, date, rw + 1), r.Right - 14, r.Top + 24, date, W(0.9f * a), SKTextAlign.Right);
        if (icon != null) { Icons.Draw(f.C, icon, x + 6, r.Top + 20, 13, W(0.95f * a)); x += 19; }
        if (left != null) G.Text(f.C, G.Ellipsize(left, mark, r.Right - 14 - rw - 12 - x), x, r.Top + 24, mark, W(a));
    }

    /// <summary>The big title and up to two lines under it, at the foot, clear of the pill.</summary>
    private static void Foot(Frame f, SKRect r, string title, string? sub, float rightRoom)
    {
        float a = f.A, x = r.Left + 16, w = r.Width - 32;
        using var big = Fonts.Title(22);
        using var small = Fonts.Med(12.5f);
        var lines = string.IsNullOrWhiteSpace(sub) ? new List<string>() : Wrap(sub, small, w - rightRoom).Take(2).ToList();
        if (lines.Count == 2 && Wrap(sub!, small, w - rightRoom).Count > 2) lines[1] = G.Ellipsize(lines[1] + "…", small, w - rightRoom);
        float y = r.Bottom - 17 - (lines.Count - 1) * 16;
        for (int i = 0; i < lines.Count; i++) G.Text(f.C, lines[i], x, y + i * 16, small, W(0.92f * a));
        float ty = lines.Count > 0 ? y - 22 : r.Bottom - 18;
        G.Text(f.C, G.Ellipsize(title, big, lines.Count > 0 ? w : w - rightRoom), x, ty, big, W(a));
    }

    // ---------- a fact (Wikipedia) ----------

    private void Info(Frame f, ChatCard k, SKRect r, SKRect view, int index)
    {
        Backdrop(f, r, k.Image, false, index);
        Labels(f, r, k.Source, k.Date);
        string? sub = k.Unit;
        // "English mathematician (1815–1852)": the years are on the date already.
        if (sub != null && k.Date != null) sub = sub.Replace($"({k.Date})", "").Trim();
        if (string.IsNullOrWhiteSpace(sub)) sub = FirstSentence(k.Text);
        else sub = char.ToUpperInvariant(sub[0]) + sub[1..];
        float room = 0;
        if (k.Link != null) room = LearnMore(f, r, view, $"more{index}", k.Link).Width + 12;
        Foot(f, r, k.Title, sub, room);
        if (k.Link != null) Hit(r, view, () => Open(k.Link));
    }

    private static string? FirstSentence(string? t)
    {
        if (string.IsNullOrEmpty(t)) return null;
        int i = t.IndexOf(". ", StringComparison.Ordinal);
        return i > 20 ? t[..(i + 1)] : t;
    }

    // ---------- a live number ----------

    private void Stat(Frame f, ChatCard k, SKRect r, SKRect view)
    {
        var c = f.C;
        float a = f.A;
        var hero = SKRect.Create(r.Left, r.Top, r.Width, HeroH);
        c.Save();
        c.ClipRect(hero);
        if (k.Sky is int code)
        {
            // The weather there, as the sky behind it.
            var now = new WeatherService.Now(k.Title, 0, 0, code, k.SkyDay, 0, 0, 0, new(), DateTime.Now);
            c.Translate(hero.Left, hero.Top);
            WeatherSky.Draw(c, hero.Width, hero.Height, a, f.T, now);
            c.Translate(-hero.Left, -hero.Top);
        }
        else Backdrop(f, hero, k.Image, k.Logo, k.Title.Length);
        c.Restore();
        Labels(f, hero, k.Title, k.Date, k.Sky != null || k.Image == null ? k.Icon : null);

        float x = hero.Left + 16, right = hero.Right - 16;
        float chipW = 0;
        if (k.Change != null)
        {
            using var cf = Fonts.Med(11);
            chipW = G.Measure(cf, k.Change) + 16;
            var chip = SKRect.Create(right - chipW, hero.Bottom - 38, chipW, 22);
            var col = k.Up ? Rise : Fall;
            G.Fill(c, chip, 11, G.Black(0.35f * a));
            G.Text(c, k.Change, chip.MidX, chip.MidY + 4, cf, col.WithAlpha(G.A(a)), SKTextAlign.Center);
        }
        float logoRoom = k.Logo && k.Image != null ? 76 : 0;
        float room = r.Width - 32 - Math.Max(chipW + 8, logoRoom);
        using var big = Fonts.Title(30);
        using var unit = Fonts.Med(12);
        string value = G.Ellipsize(k.Value ?? "", big, room);
        float vw = G.Measure(big, value);
        bool unitBeside = !string.IsNullOrEmpty(k.Unit) && G.Measure(unit, k.Unit) < room - vw - 8;
        float vy = hero.Bottom - (unitBeside || string.IsNullOrEmpty(k.Unit) ? 16 : 30);
        G.Text(c, value, x, vy, big, W(a));
        if (!string.IsNullOrEmpty(k.Unit))
        {
            if (unitBeside) G.Text(c, k.Unit, x + vw + 8, vy, unit, W(0.85f * a));
            else G.Text(c, G.Ellipsize(k.Unit, unit, room), x, hero.Bottom - 12, unit, W(0.85f * a));
        }

        // The details under the picture.
        using var sub = Fonts.Sub(11.5f);
        using var med = Fonts.Med(11.5f);
        using var small = Fonts.Sub(10);
        float ry = hero.Bottom + 6, lx = r.Left + 14, rx = r.Right - 14;
        foreach (var row in k.Rows ?? new())
        {
            float valW = Math.Min(G.Measure(med, row.Value), r.Width * 0.62f);
            G.Text(c, G.Ellipsize(row.Label, sub, rx - lx - valW - 10), lx, ry + 13, sub, G.Paper(0.55f * a));
            G.Text(c, G.Ellipsize(row.Value, med, valW + 1), rx, ry + 13, med, G.Paper(0.92f * a), SKTextAlign.Right);
            ry += 19;
        }
        float sw = k.Source != null ? G.Measure(small, k.Source) + 10 : 0;
        if (k.Source != null) G.Text(c, k.Source, rx, r.Bottom - 9, small, G.Paper(0.35f * a), SKTextAlign.Right);
        if (k.Note != null) G.Text(c, G.Ellipsize(k.Note, small, rx - lx - sw), lx, r.Bottom - 9, small, G.Paper(0.42f * a));
    }

    // ---------- options: a row of posters to flip through ----------

    private void Carousel(Frame f, ChatCard k, SKRect r, SKRect view, int index)
    {
        var c = f.C;
        float a = f.A;
        var items = k.Items ?? new();
        if (items.Count == 0) return;
        var s = Slides.GetOrCreateValue(k);
        s.Page = Math.Clamp(s.Page, 0, items.Count - 1);
        s.Shown = G.Ease(s.Shown, s.Page, 12, f.Dt);
        if (Math.Abs(s.Shown - s.Page) < 0.002f) s.Shown = s.Page; else Host.Invalidate();

        // The posters either side of where it is, sliding.
        for (int i = (int)MathF.Floor(s.Shown); i <= (int)MathF.Ceiling(s.Shown) && i < items.Count; i++)
        {
            var it = items[i];
            var tr = r;
            tr.Offset((i - s.Shown) * r.Width, 0);
            c.Save();
            c.ClipRect(tr);
            Backdrop(f, tr, it.Image, false, i + index);
            Labels(f, tr, k.Title.Length > 0 ? k.Title : null, null);
            float room = 0;
            if (it.Link != null && i == s.Page) room = LearnMore(f, tr, view, $"more{index}", it.Link).Width + 12;
            Foot(f, tr, it.Name, it.Text, room);
            c.Restore();
        }

        // Tag and "2 / 5" top right.
        using var small = Fonts.Med(10.5f);
        var cur = items[s.Page];
        string count = $"{s.Page + 1} / {items.Count}";
        float cw = G.Measure(small, count) + 16;
        var cr = SKRect.Create(r.Right - 12 - cw, r.Top + 11, cw, 20);
        G.Fill(c, cr, 10, G.Black(0.35f * a));
        G.Text(c, count, cr.MidX, cr.MidY + 3.8f, small, W(0.95f * a), SKTextAlign.Center);
        if (!string.IsNullOrEmpty(cur.Tag))
        {
            string tag = G.Ellipsize(cur.Tag, small, 90);
            float tw = G.Measure(small, tag) + 16;
            var tg = SKRect.Create(cr.Left - 6 - tw, r.Top + 11, tw, 20);
            G.Fill(c, tg, 10, W(0.22f * a));
            G.Text(c, tag, tg.MidX, tg.MidY + 3.8f, small, W(a), SKTextAlign.Center);
        }

        // Arrows on the sides; brighter under the pointer.
        bool over = PointerIn(f, r, view);
        float show = Hov(f, $"car{index}", over);
        void Arrow(bool next)
        {
            bool can = next ? s.Page < items.Count - 1 : s.Page > 0;
            if (!can) return;
            var b = SKRect.Create(next ? r.Right - 10 - 28 : r.Left + 10, r.Top + r.Height * 0.42f - 14, 28, 28);
            float h = Hov(f, $"car{index}{(next ? "n" : "p")}", PointerIn(f, b, view));
            float vis = (0.45f + 0.55f * show) * a;
            using (var p = new SKPaint { IsAntialias = true, Color = G.Black((0.3f + 0.25f * h) * vis) })
                c.DrawCircle(b.MidX, b.MidY, 14, p);
            Icons.Draw(c, next ? "chevron-right" : "chevron-left", b.MidX, b.MidY, 15, W(vis));
            Hit(b, view, () => { s.Page += next ? 1 : -1; Host.Invalidate(); });
        }
        Arrow(false);
        Arrow(true);
        if (cur.Link != null) Hit(r, view, () => Open(cur.Link));
        else Hit(r, view, () => Open("https://www.google.com/search?q=" + Uri.EscapeDataString(k.Title.Length > 0 ? $"{cur.Name} {k.Title}" : cur.Name)));
    }

    // ---------- steps: a picture, then numbered rows ----------

    private void Steps(Frame f, ChatCard k, SKRect r, SKRect view, int index)
    {
        var c = f.C;
        float a = f.A;
        var hero = SKRect.Create(r.Left, r.Top, r.Width, StepsHeroH);
        c.Save();
        c.ClipRect(hero);
        Backdrop(f, hero, k.Image, false, index);
        c.Restore();
        var items = k.Items ?? new();
        Labels(f, hero, null, $"{items.Count} steps");
        using (var big = Fonts.Title(19))
            G.Text(c, G.Ellipsize(k.Title, big, hero.Width - 32), hero.Left + 16, hero.Bottom - 15, big, W(a));
        if (k.Link != null) Hit(hero, view, () => Open(k.Link));

        var accent = f.Theme.Accent;
        using var name = Fonts.Med(12);
        using var text = Fonts.Sub(11);
        using var num = Fonts.Med(10.5f);
        float x = r.Left + 12, right = r.Right - 12;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            var row = SKRect.Create(r.Left + 4, hero.Bottom + 4 + i * RowH, r.Width - 8, RowH - 2);
            float bx = x + 9, by = row.MidY;
            using (var badge = new SKPaint { IsAntialias = true, Color = accent.WithAlpha(G.A(0.22f * a)) })
                c.DrawCircle(bx, by, 9.5f, badge);
            G.Text(c, (i + 1).ToString(), bx, by + 3.8f, num, accent.WithAlpha(G.A(a)), SKTextAlign.Center);
            float tx = x + 26;
            G.Text(c, G.Ellipsize(it.Name, name, right - tx), tx, row.Top + 14, name, G.Paper(0.95f * a));
            if (!string.IsNullOrEmpty(it.Text))
                G.Text(c, G.Ellipsize(it.Text, text, right - tx), tx, row.Top + 28, text, G.Paper(0.5f * a));
        }
    }

    // ---------- a word ----------

    private static (float h, List<(string pos, List<string> lines)> meanings, List<string> example) WordLayout(ChatCard k, float w)
    {
        using var def = Fonts.Sub(12);
        var meanings = (k.Items ?? new()).Select(i => (i.Name, Wrap(i.Text ?? "", def, w - 28).Take(3).ToList())).ToList();
        var example = string.IsNullOrEmpty(k.Text) ? new List<string>() : Wrap($"“{k.Text}”", def, w - 40).Take(2).ToList();
        float h = 58 + meanings.Sum(m => 22 + m.Item2.Count * 16 + 6) + (example.Count > 0 ? example.Count * 16 + 12 : 0) + 24;
        return (h, meanings, example);
    }

    private void Word(Frame f, ChatCard k, SKRect r, SKRect view, int index)
    {
        var c = f.C;
        float a = f.A, x = r.Left + 14;
        var (_, meanings, example) = WordLayout(k, r.Width);
        using var big = Fonts.Title(24);
        using var ph = Fonts.Sub(13);
        using var chip = Fonts.Med(10.5f);
        using var def = Fonts.Sub(12);
        using var small = Fonts.Sub(10);
        G.Text(c, G.Ellipsize(k.Title, big, r.Width - 28), x, r.Top + 36, big, G.Paper(a));
        float tw = G.Measure(big, k.Title);
        if (!string.IsNullOrEmpty(k.Unit) && x + tw + 10 + G.Measure(ph, k.Unit) < r.Right - 14)
            Rich(c, k.Unit, x + tw + 10, r.Top + 36, ph, G.Paper(0.5f * a));
        float y = r.Top + 54;
        var accent = f.Theme.Accent;
        foreach (var (pos, lines) in meanings)
        {
            float cw = G.Measure(chip, pos) + 14;
            var cr = SKRect.Create(x, y, cw, 18);
            G.Fill(c, cr, 9, accent.WithAlpha(G.A(0.2f * a)));
            G.Text(c, pos, cr.MidX, cr.MidY + 3.6f, chip, accent.WithAlpha(G.A(a)), SKTextAlign.Center);
            y += 22;
            foreach (var l in lines) { G.Text(c, l, x, y + 12, def, G.Paper(0.88f * a)); y += 16; }
            y += 6;
        }
        if (example.Count > 0)
        {
            using (var bar = new SKPaint { Color = G.White(0.18f * a), StrokeWidth = 2 })
                c.DrawLine(x + 1, y + 2, x + 1, y + example.Count * 16 + 2, bar);
            foreach (var l in example) { G.Text(c, l, x + 10, y + 13, def, G.Paper(0.55f * a)); y += 16; }
        }
        if (k.Source != null) G.Text(c, k.Link != null ? $"From {k.Source} · tap to read more" : k.Source, x, r.Bottom - 10, small, G.Paper(0.38f * a));
        if (k.Link != null) Hit(r, view, () => Open(k.Link));
    }

    // ---------- a translation ----------

    private static (float h, List<string> src, List<string> res) TranslateLayout(ChatCard k, float w)
    {
        using var s = Fonts.Sub(12);
        using var big = Fonts.Title(20);
        var src = Wrap(k.Text ?? "", s, w - 28).Take(3).ToList();
        var res = Wrap(k.Value ?? "", big, w - 28).Take(4).ToList();
        float h = 34 + (src.Count > 0 ? src.Count * 16 + 12 : 0) + res.Count * 26 + (string.IsNullOrEmpty(k.Unit) ? 0 : 20) + 16;
        return (h, src, res);
    }

    private static void Translate(Frame f, ChatCard k, SKRect r)
    {
        var c = f.C;
        float a = f.A, x = r.Left + 14;
        var (_, src, res) = TranslateLayout(k, r.Width);
        using var label = Fonts.Med(11.5f);
        using var s = Fonts.Sub(12);
        using var big = Fonts.Title(20);
        using var say = Fonts.Sub(12.5f);
        Icons.Draw(c, "globe", x + 6, r.Top + 18, 13, G.Paper(0.6f * a));
        G.Text(c, G.Ellipsize(k.Title, label, r.Width - 48), x + 19, r.Top + 22, label, G.Paper(0.6f * a));
        float y = r.Top + 34;
        if (src.Count > 0)
        {
            foreach (var l in src) { Rich(c, l, x, y + 12, s, G.Paper(0.55f * a)); y += 16; }
            using (var line = new SKPaint { Color = G.White(0.08f * a), StrokeWidth = 1 })
                c.DrawLine(x, y + 5, r.Right - 14, y + 5, line);
            y += 12;
        }
        foreach (var l in res) { Rich(c, l, x, y + 20, big, G.Paper(a)); y += 26; }
        if (!string.IsNullOrEmpty(k.Unit)) G.Text(c, G.Ellipsize(k.Unit, say, r.Width - 28), x, y + 14, say, f.Theme.Accent.WithAlpha(G.A(a)));
    }

    // ---------- world clocks ----------

    private static void Clocks(Frame f, ChatCard k, SKRect r)
    {
        var c = f.C;
        float a = f.A;
        var items = (k.Items ?? new()).Take(4).ToList();
        using var title = Fonts.Med(11.5f);
        Icons.Draw(c, "clock", r.Left + 20, r.Top + 18, 13, G.Paper(0.6f * a));
        G.Text(c, G.Ellipsize(k.Title, title, r.Width - 48), r.Left + 33, r.Top + 22, title, G.Paper(0.6f * a));
        if (items.Count == 0) return;
        float cw = (r.Width - 16) / items.Count;
        using var time = Fonts.Title(items.Count > 3 ? 13 : 15);
        using var place = Fonts.Med(11.5f);
        using var tag = Fonts.Sub(10);
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            float cx = r.Left + 8 + cw * (i + 0.5f), cy = r.Top + 62;
            int hh = 0, mm = 0;
            if (it.Value is { Length: >= 4 } v && TimeSpan.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out var ts)) { hh = ts.Hours; mm = ts.Minutes; }
            bool day = hh is >= 6 and < 18;
            float rad = 25;
            using (var face = new SKPaint { IsAntialias = true, Color = day ? new SKColor(245, 245, 247).WithAlpha(G.A(a)) : new SKColor(44, 44, 52).WithAlpha(G.A(a)) })
                c.DrawCircle(cx, cy, rad, face);
            var ink = day ? new SKColor(28, 28, 32) : new SKColor(235, 235, 240);
            using (var tick = new SKPaint { IsAntialias = true, Color = ink.WithAlpha(G.A(0.35f * a)), StrokeWidth = 1.4f, StrokeCap = SKStrokeCap.Round })
                for (int t = 0; t < 12; t++)
                {
                    float ang = t * MathF.PI / 6;
                    c.DrawLine(cx + MathF.Sin(ang) * (rad - 3), cy - MathF.Cos(ang) * (rad - 3), cx + MathF.Sin(ang) * (rad - (t % 3 == 0 ? 7 : 5)), cy - MathF.Cos(ang) * (rad - (t % 3 == 0 ? 7 : 5)), tick);
                }
            float ha = (hh % 12 + mm / 60f) * MathF.PI / 6, ma = mm * MathF.PI / 30;
            using (var hand = new SKPaint { IsAntialias = true, Color = ink.WithAlpha(G.A(a)), StrokeWidth = 2.6f, StrokeCap = SKStrokeCap.Round })
            {
                c.DrawLine(cx, cy, cx + MathF.Sin(ha) * rad * 0.5f, cy - MathF.Cos(ha) * rad * 0.5f, hand);
                hand.StrokeWidth = 1.8f;
                c.DrawLine(cx, cy, cx + MathF.Sin(ma) * rad * 0.75f, cy - MathF.Cos(ma) * rad * 0.75f, hand);
            }
            using (var dot = new SKPaint { IsAntialias = true, Color = f.Theme.Accent.WithAlpha(G.A(a)) }) c.DrawCircle(cx, cy, 2.4f, dot);
            G.Text(c, it.Text ?? "", cx, cy + rad + 22, time, G.Paper(a), SKTextAlign.Center);
            G.Text(c, G.Ellipsize(it.Name, place, cw - 8), cx, cy + rad + 38, place, G.Paper(0.8f * a), SKTextAlign.Center);
            if (it.Tag != null) G.Text(c, G.Ellipsize(it.Tag, tag, cw - 6), cx, cy + rad + 52, tag, G.Paper(0.45f * a), SKTextAlign.Center);
        }
    }

    // ---------- a countdown ----------

    private static void Countdown(Frame f, ChatCard k, SKRect r, int index)
    {
        var c = f.C;
        float a = f.A;
        Backdrop(f, r, k.Image, false, index);
        Labels(f, r, "Countdown", k.Date, null);
        float x = r.Left + 16;
        using var big = Fonts.Title(k.Unit == "Today!" ? 40 : 56);
        using var unit = Fonts.Med(15);
        using var title = Fonts.Title(15);
        string v = k.Unit == "Today!" ? "Today!" : k.Value ?? "";
        G.Text(c, v, x, r.Bottom - 44, big, W(a));
        if (k.Unit != "Today!") G.Text(c, k.Unit ?? "", x + G.Measure(big, v) + 8, r.Bottom - 46, unit, W(0.9f * a));
        G.Text(c, G.Ellipsize(k.Title, title, r.Width - 32), x, r.Bottom - 18, title, W(0.95f * a));
    }

    // ---------- a video playing (YouTube) ----------

    private void Video(Frame f, ChatCard k, SKRect r, SKRect view, int index)
    {
        var c = f.C;
        float a = f.A;
        Backdrop(f, r, k.Image, false, index);
        Labels(f, r, k.Source, k.Note is { } b && b != "your browser" ? $"Playing in {b}" : "Playing", "play");

        // A frosted play button in the middle (it opens the video again), and the length beside the title.
        float cx = r.MidX, cy = r.Top + (r.Height - 58) / 2 + 8;
        var btn = SKRect.Create(cx - 24, cy - 24, 48, 48);
        float hov = Hov(f, $"vplay{index}", PointerIn(f, btn, view));
        using (var p = new SKPaint { IsAntialias = true, Color = new SKColor(20, 20, 24).WithAlpha(G.A((0.55f + 0.2f * hov) * a)) })
            c.DrawCircle(cx, cy, 24 + 2 * hov, p);
        using (var tri = new SKPath())
        {
            tri.MoveTo(cx - 6, cy - 10);
            tri.LineTo(cx + 11, cy);
            tri.LineTo(cx - 6, cy + 10);
            tri.Close();
            using var p = new SKPaint { IsAntialias = true, Color = W(a) };
            c.DrawPath(tri, p);
        }
        if (k.Link != null) Hit(btn, view, () => Open(k.Link));

        if (k.Value is { Length: > 0 } len)
        {
            using var lf = Fonts.Med(10.5f);
            float lw = G.Measure(lf, len) + 12;
            var lr = SKRect.Create(r.Right - 14 - lw, r.Top + 34, lw, 18);
            G.Fill(c, lr, 6, new SKColor(0, 0, 0).WithAlpha(G.A(0.55f * a)));
            G.Text(c, len, lr.MidX, lr.MidY + 3.5f, lf, W(a), SKTextAlign.Center);
        }
        float room = k.Link != null ? LearnMore(f, r, view, $"more{index}", k.Link, "Watch").Width + 12 : 0;
        string sub = string.Join(" · ", new[] { k.Unit, k.Text }.Where(s => !string.IsNullOrEmpty(s)));
        Foot(f, r, k.Title, sub.Length > 0 ? sub : null, room);
    }

    // ---------- a search or a website, opened ----------

    private void Search(Frame f, ChatCard k, SKRect r, SKRect view, int index)
    {
        bool site = k.Source == "Website";
        Backdrop(f, r, k.Image, true, index);
        Labels(f, r, site ? "Website" : k.Source, k.Note is { } b && b != "your browser" ? $"Opened in {b}" : "Opened", k.Icon);
        float room = k.Link != null ? LearnMore(f, r, view, $"more{index}", k.Link, "Open").Width + 12 : 0;
        // Clear of the logo on the right.
        Foot(f, r, site ? k.Title : $"“{k.Title}”", site ? "Opened for you" : $"Search on {k.Source}", room + 70);
    }

    // ---------- several things done at once ----------

    private void Tasks(Frame f, ChatCard k, SKRect r, SKRect view, int index)
    {
        var c = f.C;
        float a = f.A;
        var items = k.Items ?? new();
        using var head = Fonts.Title(13);
        using var count = Fonts.Sub(11);
        using var title = Fonts.Med(12.5f);
        using var sub = Fonts.Sub(11);
        Icons.Draw(c, "circle-check", r.Left + 22, r.Top + 22, 15, Rise.WithAlpha(G.A(a)));
        G.Text(c, k.Title, r.Left + 36, r.Top + 27, head, G.Paper(a));
        G.Text(c, items.Count == 1 ? "1 thing" : $"{items.Count} things", r.Right - 14, r.Top + 27, count, G.Paper(0.5f * a), SKTextAlign.Right);
        float y = r.Top + 46;
        var accent = f.Theme.Accent;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            var row = SKRect.Create(r.Left + 6, y, r.Width - 12, 46);
            bool can = it.Link != null;
            float hov = can ? Hov(f, $"task{index}.{i}", PointerIn(f, row, view)) : 0;
            if (hov > 0.01f) G.Fill(c, row, 10, G.White(0.05f * hov * a));
            if (i > 0) G.Fill(c, SKRect.Create(r.Left + 60, y - 2, r.Width - 74, 1), 0, G.White(0.06f * a));
            // Its picture (the video's thumbnail, the site's icon), or its icon in a soft circle.
            var thumb = SKRect.Create(r.Left + 14, y + 5, 36, 36);
            var pic = ChatImages.Get(it.Image);
            if (pic != null && it.Tag == "play")
            {
                var wide = SKRect.Create(r.Left + 12, y + 8, 40, 30);
                c.Save();
                c.ClipRoundRect(new SKRoundRect(wide, 7), SKClipOperation.Intersect, true);
                Cover(c, pic.Sharp, wide, a);
                c.Restore();
            }
            else if (pic != null)
            {
                G.Fill(c, thumb, 10, G.White(0.08f * a));
                G.Image(c, pic.Sharp, SKRect.Create(thumb.Left + 8, thumb.Top + 8, 20, 20), a, 4);
            }
            else
            {
                using var p = new SKPaint { IsAntialias = true, Color = accent.WithAlpha(G.A(0.22f * a)) };
                c.DrawCircle(thumb.MidX, thumb.MidY, 17, p);
                Icons.Draw(c, it.Tag ?? "check", thumb.MidX, thumb.MidY, 15, accent.WithAlpha(G.A(a)));
            }
            float tw = r.Width - 64 - 36;
            G.Text(c, G.Ellipsize(it.Name, title, tw), r.Left + 62, y + 20, title, G.Paper(a));
            G.Text(c, G.Ellipsize(it.Text ?? "", sub, tw), r.Left + 62, y + 36, sub, G.Paper(0.5f * a));
            Icons.Draw(c, can && hov > 0.5f ? "external-link" : "check", r.Right - 24, y + 23, 14,
                (can && hov > 0.5f ? G.Paper(0.8f * a) : Rise.WithAlpha(G.A(a))));
            if (can) Hit(row, view, () => Open(it.Link!));
            y += 50;
        }
    }

    // ---------- a recipe ----------

    private const float RecipeHero = 150;

    private static (float h, int ingRows, List<List<string>> steps) RecipeLayout(ChatCard k, float w)
    {
        using var s = Fonts.Sub(11.5f);
        int ing = Math.Min(14, k.Rows?.Count ?? 0);
        int rows = (ing + 1) / 2;
        var steps = (k.Items ?? new()).Select(i =>
        {
            var all = Wrap(i.Name, s, w - 54);
            var some = all.Take(4).ToList();
            if (all.Count > 4) some[3] = G.Ellipsize(some[3] + " …", s, w - 54);
            return some;
        }).ToList();
        float h = RecipeHero + 12 + (ing > 0 ? 22 + rows * 18 + 10 : 0) + (steps.Count > 0 ? 22 + steps.Sum(x => x.Count * 15.5f + 8) : 0) + 8;
        return (h, rows, steps);
    }

    private void Recipe(Frame f, ChatCard k, SKRect r, SKRect view, int index)
    {
        var c = f.C;
        float a = f.A;
        var hero = SKRect.Create(r.Left, r.Top, r.Width, RecipeHero);
        c.Save();
        c.ClipRect(hero);
        Backdrop(f, hero, k.Image, false, index);
        Labels(f, hero, "Recipe", k.Source);
        float room = k.Link != null ? LearnMore(f, hero, view, $"more{index}", k.Link).Width + 12 : 0;
        Foot(f, hero, k.Title, k.Unit, room);
        c.Restore();

        var (_, ingRows, steps) = RecipeLayout(k, r.Width);
        using var head = Fonts.Title(12.5f);
        using var s = Fonts.Sub(11.5f);
        using var num = Fonts.Med(10.5f);
        float x = r.Left + 14, y = hero.Bottom + 12, colW = (r.Width - 28) / 2;
        var rows = (k.Rows ?? new()).Take(14).ToList();
        if (rows.Count > 0)
        {
            G.Text(c, "Ingredients", x, y + 12, head, G.Paper(a));
            y += 22;
            for (int i = 0; i < rows.Count; i++)
            {
                float cx = x + (i % 2) * colW, cy = y + (i / 2) * 18;
                using (var dot = new SKPaint { IsAntialias = true, Color = f.Theme.Accent.WithAlpha(G.A(a)) }) c.DrawCircle(cx + 3, cy + 8, 2.2f, dot);
                string name = rows[i].Label, qty = rows[i].Value;
                float qw = Math.Min(G.Measure(s, qty), colW * 0.45f);
                G.Text(c, G.Ellipsize(name, s, colW - 18 - qw - 6), cx + 10, cy + 12, s, G.Paper(0.88f * a));
                if (qty.Length > 0) G.Text(c, G.Ellipsize(qty, s, qw + 1), cx + colW - 8, cy + 12, s, G.Paper(0.45f * a), SKTextAlign.Right);
            }
            y += ingRows * 18 + 10;
        }
        if (steps.Count > 0)
        {
            G.Text(c, "Steps", x, y + 12, head, G.Paper(a));
            y += 22;
            var accent = f.Theme.Accent;
            for (int i = 0; i < steps.Count; i++)
            {
                using (var badge = new SKPaint { IsAntialias = true, Color = accent.WithAlpha(G.A(0.22f * a)) })
                    c.DrawCircle(x + 9, y + 8, 9, badge);
                G.Text(c, (i + 1).ToString(), x + 9, y + 11.8f, num, accent.WithAlpha(G.A(a)), SKTextAlign.Center);
                foreach (var l in steps[i]) { G.Text(c, l, x + 26, y + 12, s, G.Paper(0.85f * a)); y += 15.5f; }
                y += 8;
            }
        }
    }

    // ---------- something it did ----------

    private static void DoneCard(Frame f, ChatCard k, SKRect r)
    {
        var c = f.C;
        float a = f.A;
        var accent = f.Theme.Accent;
        float cx = r.Left + 29, cy = r.MidY;
        using (var p = new SKPaint { IsAntialias = true, Color = accent.WithAlpha(G.A(0.22f * a)) }) c.DrawCircle(cx, cy, 16, p);
        Icons.Draw(c, k.Icon.Length > 0 ? k.Icon : "check", cx, cy, 15, accent.WithAlpha(G.A(a)));
        using var title = Fonts.Med(13);
        using var sub = Fonts.Sub(11.5f);
        G.Text(c, G.Ellipsize(k.Title, title, r.Width - 90), r.Left + 54, cy - 2, title, G.Paper(a));
        G.Text(c, G.Ellipsize(k.Text ?? "", sub, r.Width - 90), r.Left + 54, cy + 15, sub, G.Paper(0.5f * a));
        Icons.Draw(c, "circle-check", r.Right - 24, cy, 16, new SKColor(110, 225, 150).WithAlpha(G.A(a)));
    }

    private static void Open(string url)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
