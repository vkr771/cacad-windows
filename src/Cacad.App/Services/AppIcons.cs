using System.Runtime.InteropServices;
using SkiaSharp;

namespace Cacad;

/// <summary>An app's real icon for cacad's taskbar: always square, filling its frame, in the app's own shape (a Store
/// app's picture without the coloured tile behind it, as the Windows taskbar shows it).</summary>
public static class AppIcons
{
    private static readonly Dictionary<string, SKImage> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The icon of a shortcut, a program or shell:AppsFolder\&lt;id&gt;. Null when there is none (yet): that is
    /// not remembered, so a shortcut still being written is found the next time.</summary>
    public static SKImage? Get(string path, int size)
    {
        string key = path + "|" + size;
        if (Cache.TryGetValue(key, out var hit)) return hit;
        SKImage? img = null;
        try
        {
            using var raw = Package(path, size) ?? Program(path) ?? Shell(path);
            if (raw != null) img = Fit(raw, size);
        }
        catch { }
        if (img != null) Cache[key] = img;
        return img;
    }

    /// <summary>Lets go of every icon but <paramref name="inUse"/> (window thread). What's dropped is freed with the next
    /// collection, so anything still holding one isn't left with a dead picture.</summary>
    public static void LetGo(HashSet<SKImage> inUse)
    {
        foreach (var k in Cache.Where(e => !inUse.Contains(e.Value)).Select(e => e.Key).ToList()) Cache.Remove(k);
    }

    public static void Forget(string path)
    {
        foreach (var k in Cache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList()) Cache.Remove(k);
    }

    /// <summary>Crops the empty frame Windows puts round small icons, and centres the rest in a square without
    /// stretching it.</summary>
    public static SKImage? Fit(SKBitmap b, int size)
    {
        int x0 = b.Width, y0 = b.Height, x1 = -1, y1 = -1;
        for (int y = 0; y < b.Height; y++)
            for (int x = 0; x < b.Width; x++)
                if (b.GetPixel(x, y).Alpha > 8)
                {
                    if (x < x0) x0 = x;
                    if (x > x1) x1 = x;
                    if (y < y0) y0 = y;
                    if (y > y1) y1 = y;
                }
        if (x1 < 0) return null;
        float w = x1 - x0 + 1, h = y1 - y0 + 1, side = Math.Max(w, h) * 1.04f;
        float scale = size / side;
        var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        using var img = SKImage.FromBitmap(b);
        using var p = new SKPaint { IsAntialias = true };
        var dst = SKRect.Create((size - w * scale) / 2, (size - h * scale) / 2, w * scale, h * scale);
        c.DrawImage(img, SKRect.Create(x0, y0, w, h), dst, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
        return surface.Snapshot();
    }

    /// <summary>A Store app's own picture, the plain one made for taskbars.</summary>
    private static SKBitmap? Package(string path, int size)
    {
        if (!path.StartsWith(ShellApps.Prefix, StringComparison.OrdinalIgnoreCase) || !path.Contains('!')) return null;
        string? root = ShellApps.InstallPath(path), logo = ShellApps.SmallLogo(path);
        if (root == null || logo == null) return null;
        string full = Path.Combine(root, logo), stem = Path.GetFileNameWithoutExtension(full);
        string? dir = Path.GetDirectoryName(full);
        if (dir == null || !Directory.Exists(dir)) return null;
        string? best = null;
        int bestN = 0;
        foreach (var f in Directory.EnumerateFiles(dir, stem + ".*altform-unplated*.png"))
        {
            string n = Path.GetFileName(f);
            if (n.Contains("contrast", StringComparison.OrdinalIgnoreCase)) continue;
            // Named by its size in pixels, or by the scale of a 44-pixel one.
            var m = System.Text.RegularExpressions.Regex.Match(n, @"(targetsize|scale)-(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            int px = int.Parse(m.Groups[2].Value);
            if (m.Groups[1].Value.StartsWith("s", StringComparison.OrdinalIgnoreCase)) px = px * 44 / 100;
            // The smallest one that is big enough, or else the biggest.
            if (best == null || (bestN < size ? px > bestN : px >= size && px < bestN)) { best = f; bestN = px; }
        }
        return best != null && bestN >= 24 ? SKBitmap.Decode(best) : null;
    }

    /// <summary>A program's icon, read from its file: Windows' own copy can be out of date after an update.</summary>
    private static SKBitmap? Program(string path)
    {
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.StartsWith(ShellApps.Prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var icons = new IntPtr[1];
        uint got = PrivateExtractIcons(path, 0, 256, 256, icons, IntPtr.Zero, 1, 0);
        if (got is 0 or uint.MaxValue || icons[0] == IntPtr.Zero) return null;
        try
        {
            using var icon = System.Drawing.Icon.FromHandle(icons[0]);
            using var bmp = icon.ToBitmap();
            using var ms = new MemoryStream();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            return SKBitmap.Decode(ms.ToArray());
        }
        finally { Native.DestroyIcon(icons[0]); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int w, int h, IntPtr[] icons, IntPtr ids, uint count, uint flags);

    private static SKBitmap? Shell(string path)
    {
        IntPtr hbmp = IntPtr.Zero;
        Native.IShellItemImageFactory? factory = null;
        try
        {
            var iid = typeof(Native.IShellItemImageFactory).GUID;
            if (Native.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory) != 0 || factory == null) return null;
            const int IconOnly = 4;   // the app's icon, never a thumbnail
            if (factory.GetImage(new Native.SIZE { Cx = 256, Cy = 256 }, IconOnly, out hbmp) != 0 || hbmp == IntPtr.Zero) return null;
            return ShellImages.ToBitmap(hbmp);
        }
        finally
        {
            if (hbmp != IntPtr.Zero) Native.DeleteObject(hbmp);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }
}
