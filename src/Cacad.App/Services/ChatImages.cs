using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace Cacad;

/// <summary>Pictures for the chat's cards (Wikipedia photos, coin logos, flags): fetched once, kept small on disk in
/// the data folder (chatimg) so old cards still have them, and in memory with a soft blurred copy for the card's
/// frosted foot. Only public image addresses are fetched.</summary>
internal static class ChatImages
{
    public sealed record Pic(SKImage Sharp, SKImage Soft);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly Dictionary<string, Pic?> Cache = new();
    private static readonly HashSet<string> Loading = new();
    private static readonly Dictionary<string, long> Used = new();   // when each was last asked for (ms)
    static ChatImages() => Http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("cacad", "1"));

    private static string Dir => Path.Combine(SettingsStore.DataDir, "chatimg");

    /// <summary>The picture if it's ready; otherwise starts getting it (the island redraws when it arrives).</summary>
    public static Pic? Get(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(url, out var p)) { Used[url] = Environment.TickCount64; return p; }
            if (!Loading.Add(url)) return null;
        }
        _ = Task.Run(() => Load(url));
        return null;
    }

    private static async Task Load(string url)
    {
        Pic? pic = null;
        try
        {
            if (File.Exists(url))
            {
                // A picture on this PC (one you sent): read as it is.
                using (var local = SKImage.FromEncodedData(await File.ReadAllBytesAsync(url)))
                    if (local != null) pic = new Pic(Fit(local), Soften(local));
            }
            else
            {
                string file = Path.Combine(Dir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url)))[..20] + ".jpg");
                byte[] data;
                data = File.Exists(file) ? await File.ReadAllBytesAsync(file) : Array.Empty<byte>();
                // A tiny preview kept by an earlier version: fetched again, bigger.
                if (data.Length > 0) using (var probe = SKCodec.Create(new MemoryStream(data))) if (probe == null || probe.Info.Width < 120) data = Array.Empty<byte>();
                if (data.Length == 0)
                {
                    // A Wikipedia picture is asked for at 500 pixels; one smaller than that comes at its own size.
                    data = Array.Empty<byte>();
                    var tries = new List<string>();
                    foreach (string u in url.Split('|'))
                    {
                        // Never settle for a 60-pixel preview before trying the usual bigger sizes.
                        if (u.Contains("/60px-")) { tries.Add(u.Replace("/60px-", "/330px-")); tries.Add(u.Replace("/60px-", "/250px-")); }
                        tries.Add(u);
                    }
                    foreach (string u in tries.Distinct())
                    {
                        try { data = await Http.GetByteArrayAsync(u); break; } catch (HttpRequestException) { }
                    }
                    if (data.Length == 0) throw new InvalidOperationException();
                    data = Shrink(data) ?? data;
                    Directory.CreateDirectory(Dir);
                    await File.WriteAllBytesAsync(file, data);
                }
                using var img = SKImage.FromEncodedData(data);
                if (img != null) pic = new Pic(Fit(img), Soften(img));
            }
        }
        catch { }
        lock (Cache)
        {
            Loading.Remove(url);
            Cache[url] = pic;
            Used[url] = Environment.TickCount64;
        }
        var w = IslandWindow.Instance;
        try { if (w is { IsHandleCreated: true }) w.BeginInvoke(() => { Thin(CX2.PictureBytes); w.Invalidate(); }); } catch { }
    }

    /// <summary>Drops the pictures nobody looked at for longest until the rest fits (window thread, so none is being
    /// drawn). One shown in the last few seconds stays, whatever the limit.</summary>
    private static void Thin(long limit)
    {
        lock (Cache)
        {
            long size = Cache.Values.Sum(p => p == null ? 0 : p.Sharp.Info.BytesSize64 + p.Soft.Info.BytesSize64);
            long now = Environment.TickCount64;
            foreach (var (url, at) in Used.OrderBy(u => u.Value).ToList())
            {
                if (size <= limit || now - at < 5000) break;
                Used.Remove(url);
                if (!Cache.Remove(url, out var gone) || gone == null) continue;
                size -= gone.Sharp.Info.BytesSize64 + gone.Soft.Info.BytesSize64;
                gone.Sharp.Dispose();
                gone.Soft.Dispose();
            }
        }
    }

    /// <summary>Forgets every picture not on screen (they're read again from the disk).</summary>
    public static void LetGo() => Thin(0);

    /// <summary>The picture unpacked for drawing, no wider than CX2's mode keeps them.</summary>
    private static SKImage Fit(SKImage img)
    {
        int max = CX2.PictureWidth;
        if (img.Width <= max) return img.ToRasterImage(true);
        var info = new SKImageInfo(max, Math.Max(1, (int)(img.Height * (float)max / img.Width)), SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surf = SKSurface.Create(info);
        surf.Canvas.Clear(SKColors.Transparent);
        surf.Canvas.DrawImage(img, SKRect.Create(info.Width, info.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return surf.Snapshot();
    }

    /// <summary>At most 720 pixels wide, as a JPEG (PNG logos stay PNG for their transparency).</summary>
    private static byte[]? Shrink(byte[] data)
    {
        using var bmp = SKBitmap.Decode(data);
        if (bmp == null) return null;
        bool png = data.Length > 4 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G';
        if (bmp.Width <= 720 && png) return data;
        using var src = bmp.Width > 720 ? bmp.Resize(new SKImageInfo(720, (int)(bmp.Height * 720f / bmp.Width)), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)) : bmp.Copy();
        using var img = SKImage.FromBitmap(src);
        using var enc = img.Encode(png ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 86);
        return enc?.ToArray();
    }

    /// <summary>A small, heavily blurred copy: the frosted glass behind the card's words.</summary>
    private static SKImage Soften(SKImage img)
    {
        int w = 120, h = Math.Max(1, (int)(img.Height * 120f / img.Width));
        var info = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surf = SKSurface.Create(info);
        surf.Canvas.Clear(SKColors.Transparent);
        using (var p = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(5, 5, SKShaderTileMode.Clamp) })
            surf.Canvas.DrawImage(img, SKRect.Create(w, h), new SKSamplingOptions(SKFilterMode.Linear), p);
        return surf.Snapshot();
    }
}
