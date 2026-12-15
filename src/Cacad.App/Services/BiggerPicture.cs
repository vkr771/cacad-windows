using System.Net;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Cacad;

/// <summary>Web pages mostly show small copies of their pictures. Given one dragged from a page, this works out where
/// the full-size original may be (the sizes the page lists, the link round the picture, the way well-known sites name
/// their sizes), fetches what it can, and keeps the biggest that really is the same picture.</summary>
internal static class BiggerPicture
{
    private const int MaxTries = 10;

    // ---------- where it may be ----------

    /// <summary>Addresses worth trying, likeliest first.</summary>
    public static List<string> Places(string? src, string? html, string? link, string? page)
    {
        var found = new List<string>();
        void Add(string? u)
        {
            if (u == null) return;
            u = WebUtility.HtmlDecode(u).Trim();
            if (u.StartsWith("//")) u = "https:" + u;
            if (!Uri.TryCreate(u, UriKind.Absolute, out var abs))
            {
                string? from = page ?? (src != null && src.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? src : null);
                if (from == null || !Uri.TryCreate(from, UriKind.Absolute, out var root) || !Uri.TryCreate(root, u, out abs)) return;
            }
            if (abs.Scheme is "http" or "https" && !found.Contains(abs.AbsoluteUri)) found.Add(abs.AbsoluteUri);
        }

        // Search results carry the original's address in their link.
        var links = new List<string>();
        if (link != null) links.Add(link);
        if (html != null)
            foreach (Match m in Regex.Matches(html, @"<a\b[^>]*?\shref\s*=\s*(?:""([^""]+)""|'([^']+)')", RegexOptions.IgnoreCase))
                links.Add(WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value));
        foreach (string l in links)
        {
            foreach (string inner in Inside(l)) Add(inner);
            if (DropIn.PictureAddress(l)) Add(l);
        }
        if (src != null) foreach (string inner in Inside(src)) Add(inner);

        if (html != null)
        {
            // The page's own list of sizes, biggest first, and the address lazy pages keep the full picture in.
            foreach (Match m in Regex.Matches(html, @"\s(?:data-)?(?:lazy-)?srcset\s*=\s*(?:""([^""]+)""|'([^']+)')", RegexOptions.IgnoreCase))
            {
                string set = WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
                foreach (string u in Regex.Matches(set, @"(\S+?)\s+([\d.]+)[wx]\s*(?:,|$)").Select(x => (u: x.Groups[1].Value.TrimStart(','), n: double.TryParse(x.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0))
                             .OrderByDescending(x => x.n).Take(2).Select(x => x.u)) Add(u);
            }
            foreach (Match m in Regex.Matches(html, @"\sdata-(?:src|original|full|full-src|large|large-src|zoom|zoom-image|hi-?res|old-hires|iurl)\s*=\s*(?:""([^""]+)""|'([^']+)')", RegexOptions.IgnoreCase))
                Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        }

        var all = new List<string>();
        void Put(string u) { if (!all.Contains(u) && u != src) all.Add(u); }
        // The originals these addresses are made from come first, then the addresses themselves.
        foreach (string u in found.Concat(src != null && !src.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? new[] { src } : Array.Empty<string>()))
        {
            foreach (string big in Originals(u)) Put(big);
            Put(u);
        }
        return all.Take(MaxTries).ToList();
    }

    /// <summary>Addresses carried inside another one (…?imgurl=https%3A…).</summary>
    private static IEnumerable<string> Inside(string url)
    {
        foreach (Match m in Regex.Matches(url, @"[?&](imgurl|mediaurl|img_url|image_url|image|img|url|src|u)=([^&#]+)", RegexOptions.IgnoreCase))
        {
            string v = Uri.UnescapeDataString(m.Groups[2].Value);
            if (!v.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !v.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
            // "url" and "u" may be any page: only when it's plainly a picture.
            if (m.Groups[1].Value.ToLowerInvariant() is "url" or "u" or "src" && !DropIn.PictureAddress(v)) continue;
            yield return v;
        }
    }

    /// <summary>The bigger copies a small copy's address points to, by how the site writes its sizes.</summary>
    internal static IEnumerable<string> Originals(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) yield break;
        string host = u.Host.ToLowerInvariant();
        bool On(string h) => host == h || host.EndsWith("." + h);
        string Sub(string pattern, string with) => Regex.Replace(url, pattern, with, RegexOptions.IgnoreCase);
        string? to = null, also = null;

        if (On("twimg.com")) to = url.Contains("name=") ? Sub(@"name=\w+", "name=orig") : Sub(@":(small|medium|large|thumb)$", "") + (url.Contains('?') ? "&name=orig" : ":orig");
        else if (On("googleusercontent.com") || On("ggpht.com") || On("blogspot.com")) to = Regex.IsMatch(url, @"=[swh]\d+[^/]*$") ? Sub(@"=[swh]\d+[^/]*$", "=s0") : Sub(@"/[swh]\d{2,4}(-[\w-]+)?/", "/s0/");
        else if (On("wikimedia.org"))
        {
            // The original, and a 1920-wide copy in case the original is refused.
            also = url.Contains("/thumb/") ? Sub(@"/\d+px-", "/1920px-")
                : Regex.Replace(u.GetLeftPart(UriPartial.Path), @"/(commons|\w{2,3})/(\w/\w\w)/([^/]+\.(?:jpe?g|png))$", "/$1/thumb/$2/$3/1920px-$3", RegexOptions.IgnoreCase);
            to = Sub(@"/thumb(/.+)/[^/]+$", "$1");
            if (to.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) to = null;
        }
        else if (On("pinimg.com"))
        {
            // The original may be a PNG behind a JPG copy; when it's refused, the 1200-wide copy is next.
            string full = Sub(@"/\d+x\d*(_\w+)?/", "/originals/");
            if (full != url)
            {
                yield return full;
                if (full.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)) yield return full[..^4] + ".png";
                if (!url.Contains("/1200x/")) yield return Sub(@"/\d+x\d*(_\w+)?/", "/1200x/");
                yield return Sub(@"/\d+x\d*(_\w+)?/", "/736x/");
            }
            yield break;
        }
        else if (On("ytimg.com") || host == "img.youtube.com") to = Regex.Replace(u.GetLeftPart(UriPartial.Path), @"/[^/]+\.(jpg|webp)$", "/maxresdefault.$1");
        else if (host == "preview.redd.it") to = "https://i.redd.it/" + Regex.Match(u.AbsolutePath, @"(\w+\.\w+)$").Value;
        else if (On("media-amazon.com") || On("ssl-images-amazon.com")) to = Sub(@"\._[^/]*_(?=\.\w+$)", "");
        else if (On("ebayimg.com")) to = Sub(@"/s-l\d+", "/s-l1600");
        else if (host.StartsWith("rukmin")) to = Regex.Replace(u.GetLeftPart(UriPartial.Path), @"/image/\d+/\d+/", "/image/3000/3000/");
        else if (On("mzstatic.com")) to = Sub(@"/\d+x\d+[\w-]*(?=\.\w+$)", "/3000x3000bb");
        else if (On("scdn.co")) to = Sub(@"ab67616d0000(1e02|4851)", "ab67616d0000b273");
        else if (host == "miro.medium.com") to = Sub(@"/resize:[^/]+/", "/");
        else if (On("alicdn.com")) to = Sub(@"(\.(?:jpg|jpeg|png|webp))_.*$", "$1");
        else if (url.Contains("/cdn-cgi/image/")) to = Regex.Match(url, @"/cdn-cgi/image/[^/]+/(https?://.+)$") is { Success: true } m ? m.Groups[1].Value : Sub(@"/cdn-cgi/image/[^/]+/", "/");
        else if (On("cloudinary.com")) to = Sub(@"/upload/(?:[a-z]{1,3}_[^/]+/)+", "/upload/");
        if (!string.IsNullOrEmpty(to) && to != url) yield return to;
        if (also != null && also != url) yield return also;
        if (to != null && to != url) yield break;

        // WordPress, Shopify and many others: photo-300x200.jpg, photo_480x480.jpg, photo_small.jpg.
        string path = u.GetLeftPart(UriPartial.Path);
        string plain = Regex.Replace(path, @"([-_]\d{2,4}x\d{2,4}|_\d{2,4}x|_x\d{2,4}|(?<=cdn\.shopify\.com.*)_(small|medium|compact|grande|large))(_crop_\w+)?(@\dx)?(?=\.\w{3,4}$)", "", RegexOptions.IgnoreCase);
        if (plain != path) yield return plain + u.Query;

        // Size settings after the "?": without them, the picture comes as it was uploaded.
        if (u.Query.Length > 1)
        {
            var kept = u.Query[1..].Split('&').Where(p => !Regex.IsMatch(p, @"^(w|h|width|height|maxwidth|maxheight|max-w|max-h|size|resize|fit|crop|c|q|quality|dpr|sz|imwidth|imheight|rs|rect|auto|format|fm)=", RegexOptions.IgnoreCase)).ToArray();
            string bare = plain + (kept.Length > 0 ? "?" + string.Join('&', kept) : "");
            if (bare != url && bare != plain + u.Query) yield return bare;
        }
    }

    // ---------- getting it ----------

    /// <summary>The biggest version found that's the same picture as <paramref name="small"/> (null: nothing better).</summary>
    public static async Task<byte[]?> Find(byte[]? small, IEnumerable<string> places)
    {
        using var late = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var mark = small != null ? Print(small) : null;
        int frames = small != null ? Frames(small) : 1;
        long best = small != null ? Area(small) : 0;
        if (small != null && mark == null) return null;   // a drawing, or something that can't be compared

        async Task<byte[]?> Get(string u) { try { return await DropIn.Fetch(u, late.Token); } catch { return null; } }
        // Two at a time at most, and one at a time from the same site.
        var list = places.ToList();
        var pairs = new List<string[]>();
        for (int i = 0; i < list.Count;)
        {
            bool two = i + 1 < list.Count && new Uri(list[i]).Host != new Uri(list[i + 1]).Host;
            pairs.Add(two ? new[] { list[i], list[i + 1] } : new[] { list[i] });
            i += two ? 2 : 1;
        }
        byte[]? won = null;
        foreach (var pair in pairs)
        {
            foreach (byte[]? data in await Task.WhenAll(pair.Select(Get)))
            {
                if (data == null || Area(data) is var area && area <= best * 1.1) continue;
                if (frames > 1 && Frames(data) < 2) continue;   // an animation stays one
                if (mark != null && !Same(mark, data)) continue;
                won = data;
                best = area;
                mark ??= Print(data);
            }
            if (best >= 3840L * 2160 || late.IsCancellationRequested) break;   // plenty
        }
        return won;
    }

    public static (int w, int h) Size(byte[] data)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data));
        if (codec == null) return (0, 0);
        bool turned = (int)codec.EncodedOrigin >= 5;
        return turned ? (codec.Info.Height, codec.Info.Width) : (codec.Info.Width, codec.Info.Height);
    }

    private static long Area(byte[] d) { var (w, h) = Size(d); return (long)w * h; }
    private static int Frames(byte[] d) { using var codec = SKCodec.Create(new SKMemoryStream(d)); return codec?.FrameCount ?? 1; }

    private sealed record Mark(float Shape, SKBitmap Pic);

    /// <summary>A small copy to compare with (decoded small where the format allows, so huge photos are cheap).</summary>
    private static Mark? Print(byte[] data)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data));
        if (codec == null || codec.Info.Width < 8 || codec.Info.Height < 8) return null;
        var dim = codec.GetScaledDimensions(Math.Min(1f, 256f / Math.Max(codec.Info.Width, codec.Info.Height)));
        if ((long)dim.Width * dim.Height > 60_000_000) return null;
        using var bmp = new SKBitmap(new SKImageInfo(dim.Width, dim.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (codec.GetPixels(bmp.Info, bmp.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return null;
        float k = Math.Min(1f, 128f / Math.Max(dim.Width, dim.Height));
        var small = new SKBitmap(new SKImageInfo(Math.Max(1, (int)(dim.Width * k)), Math.Max(1, (int)(dim.Height * k)), SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(small))
        using (var img = SKImage.FromBitmap(bmp))
        {
            c.Clear(SKColors.White);
            c.DrawImage(img, SKRect.Create(small.Width, small.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        // Photos turned by their camera are compared the way they're seen.
        int turn = codec.EncodedOrigin switch { SKEncodedOrigin.RightTop => 90, SKEncodedOrigin.BottomRight => 180, SKEncodedOrigin.LeftBottom => 270, _ => 0 };
        if (turn != 0)
        {
            var t = turn == 180 ? new SKBitmap(small.Width, small.Height) : new SKBitmap(small.Height, small.Width);
            using (var c = new SKCanvas(t))
            {
                c.Translate(t.Width / 2f, t.Height / 2f); c.RotateDegrees(turn); c.Translate(-small.Width / 2f, -small.Height / 2f);
                c.DrawBitmap(small, 0, 0);
            }
            small.Dispose();
            small = t;
        }
        return new Mark((float)small.Width / small.Height, small);
    }

    /// <summary>Whether the candidate shows the same thing. The small copy is often cut to fit a grid, so the big one
    /// is also tried cut to the same shape (from the middle, and from the top).</summary>
    private static bool Same(Mark small, byte[] data)
    {
        if (Print(data) is not { } big) return false;
        using var pic = big.Pic;
        // A thin slice of something isn't a match worth trusting.
        if (Math.Max(small.Shape / big.Shape, big.Shape / small.Shape) > 2.4f) return false;
        var a = Grid(small.Pic, SKRect.Create(small.Pic.Width, small.Pic.Height));
        float w = pic.Width, h = pic.Height;
        var cuts = new List<SKRect> { SKRect.Create(w, h) };
        if (big.Shape > small.Shape * 1.02f) { float cw = h * small.Shape; cuts.Add(SKRect.Create((w - cw) / 2, 0, cw, h)); }
        else if (big.Shape < small.Shape * 0.98f) { float ch = w / small.Shape; cuts.Add(SKRect.Create(0, (h - ch) / 2, w, ch)); cuts.Add(SKRect.Create(0, 0, w, ch)); }
        // The whole picture squeezed into another shape only counts when the shapes nearly agree.
        if (Math.Abs(big.Shape / small.Shape - 1) > 0.06f) cuts.RemoveAt(0);
        if (cuts.Any(cut => Alike(a, Grid(pic, cut)))) return true;
        // A wide picture in a squarer frame with black bars above and below (YouTube's small copies): without the bars.
        if (big.Shape < small.Shape * 1.02f) return false;
        float sw = small.Pic.Width, sh = small.Pic.Height, inner = sw / big.Shape, bar = (sh - inner) / 2;
        for (int x = 0; x < sw; x += 4)
            foreach (float y in new[] { bar * 0.4f, sh - 1 - bar * 0.4f })
                if (small.Pic.GetPixel(x, (int)y) is var p && p.Red + p.Green + p.Blue > 60) return false;
        return Alike(Grid(small.Pic, SKRect.Create(0, bar, sw, inner)), Grid(pic, SKRect.Create(w, h)));
    }

    private const int N = 12;

    private static float[] Grid(SKBitmap b, SKRect cut)
    {
        using var g = new SKBitmap(new SKImageInfo(N, N, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var mid = new SKBitmap(new SKImageInfo(N * 4, N * 4, SKColorType.Bgra8888, SKAlphaType.Premul)))
        {
            using (var c = new SKCanvas(mid))
            using (var img = SKImage.FromBitmap(b))
                c.DrawImage(img, cut, SKRect.Create(N * 4, N * 4), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            using var c2 = new SKCanvas(g);
            using var i2 = SKImage.FromBitmap(mid);
            c2.DrawImage(i2, SKRect.Create(N, N), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        var v = new float[N * N * 3];
        for (int y = 0, i = 0; y < N; y++)
            for (int x = 0; x < N; x++) { var p = g.GetPixel(x, y); v[i++] = p.Red; v[i++] = p.Green; v[i++] = p.Blue; }
        return v;
    }

    /// <summary>Close in colour, and with light and dark in the same places.</summary>
    private static bool Alike(float[] a, float[] b)
    {
        float diff = a.Zip(b, (x, y) => Math.Abs(x - y)).Average();
        if (diff > 26) return false;
        float ma = a.Average(), mb = b.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++) { float x = a[i] - ma, y = b[i] - mb; ab += x * y; aa += x * x; bb += y * y; }
        if (aa < 400 * 3 || bb < 400 * 3) return diff < 6;   // nearly one flat colour: only its closeness can tell
        return ab / MathF.Sqrt(aa * bb) > 0.9f;
    }
}
