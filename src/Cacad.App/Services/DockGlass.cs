using System.Runtime.InteropServices;
using SkiaSharp;

namespace Cacad;

/// <summary>The island's glass on cacad's taskbar: Frosted (blurred and tinted), Liquid (clear, bending only at the
/// rim) and Prism (a thick, colour-splitting lens). The screen behind the bar is captured off the UI thread, like
/// the island's; under the bar's own pixels, which can't be captured, the wallpaper fills in (the bar is an app
/// bar, so the desktop is what's behind it).</summary>
internal sealed partial class DockWindow
{
    private string? GlassStyle => _d.Settings.TaskbarStyle is "frosted" or "liquid" or "prism" ? CX2.Refract ? _d.Settings.TaskbarStyle : "frosted" : null;

    private GlassBackdrop? _glass;
    private double _glassAt = -9;
    private byte[] _alpha = Array.Empty<byte>();
    private int _shapeGen, _glassVersion = -1;
    private long _shapeHash;
    private readonly Dictionary<(string, int, int, int, int, int, int), (SKImage Img, SKRect Area)> _lenses = new();

    /// <summary>Each frame: take a finished backdrop, and ask for a new one now and then while the bar is still.</summary>
    private void GlassFrame(double now, bool moving)
    {
        if (GlassStyle == null)
        {
            if (_glass != null) { _glass.Dispose(); _glass = null; ClearLenses(); }
            return;
        }
        if (_glass == null)
        {
            _glass = new GlassBackdrop(() => { try { BeginInvoke(() => _dirty = true); } catch { } }) { Behind = Wallpaper.Under };
            _glassAt = -9;
        }
        _glass.Swap();
        if (_glass.Version != _glassVersion) { _glassVersion = _glass.Version; ClearLenses(); _dirty = true; }
        double every = CX2.Balanced ? _glass.Unchanged > 2 ? 6 : 2 : _glass.Unchanged > 4 ? 2.0 : 0.6;
        if (moving || _glass.Busy || _bits == IntPtr.Zero || now - _glassAt < every) return;
        _glassAt = now;
        int n = _bw * _bh;
        // The worker is done with it whenever we get here, so one buffer does for every look.
        if (_alpha.Length != n) _alpha = new byte[n];
        var alpha = _alpha;
        unsafe
        {
            byte* px = (byte*)_bits;
            for (int i = 0; i < n; i++) alpha[i] = px[i * 4 + 3];
        }
        // A row covers only the middle of its window: look there (and a little past it, for the blur), not at all of it.
        Rectangle? focus = FreeType ? null : Rectangle.FromLTRB(Math.Max(0, (int)_leftB.Left - 120), 0, Math.Min(_bw, (int)_rightB.Right + 120), _bh);
        _glass.Request(new Rectangle(Left, Top, _bw, _bh), _screen, alpha, _bw, _bh, _shapeGen, () => Volatile.Read(ref _shapeGen), focus);
    }

    /// <summary>Called by Paint with a fingerprint of the bar's shape: a capture taken across a change is dropped.</summary>
    private void NoteShape(long hash)
    {
        if (hash != _shapeHash) { _shapeHash = hash; Interlocked.Increment(ref _shapeGen); }
    }

    private void ClearLenses()
    {
        foreach (var l in _lenses.Values) l.Img.Dispose();
        _lenses.Clear();
    }

    /// <summary>A bubble: the island's glass if a glass style is picked (and its backdrop is ready), else cacad's dark glass.</summary>
    private void Bubble(SKCanvas c, SKRect r, byte a, float s, float rad = -1)
    {
        if (rad < 0) rad = r.Height / 2;
        if (!GlassShape(c, r, rad, s)) Plain(c, r, a, s, rad);
    }

    /// <summary>Any other shape (the liquid blob, the arc's band, the orb's fan) in the picked glass. False if none.</summary>
    private bool GlassPath(SKCanvas c, SKPath path, float s)
    {
        string? style = GlassStyle;
        var heavy = _glass?.Current;
        var soft = _glass?.Soft;
        if (style == null || heavy == null || soft == null) return false;
        c.Save();
        c.ClipPath(path, SKClipOperation.Intersect, true);
        Backdrop(c, style == "liquid" ? soft : heavy, style == "liquid" ? 1.0f : 0.94f);
        using (var tint = new SKPaint { Color = new SKColor(14, 16, 22, (byte)(style == "liquid" ? 40 : style == "prism" ? 70 : 110)) })
            c.DrawPaint(tint);
        c.Restore();
        Rim(c, path, path.Bounds, style, s);
        return true;
    }

    private bool GlassShape(SKCanvas c, SKRect r, float rad, float s)
    {
        string? style = GlassStyle;
        var heavy = _glass?.Current;
        var soft = _glass?.Soft;
        if (style == null || heavy == null || soft == null) return false;
        using var path = new SKPath();
        path.AddRoundRect(r, rad, rad);
        using (var shadow = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(45), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 5 * s) })
            c.DrawRoundRect(SKRect.Create(r.Left, r.Top + 1.5f * s, r.Width, r.Height), rad, rad, shadow);
        c.Save();
        c.ClipPath(path, SKClipOperation.Intersect, true);
        if (style == "frosted")
        {
            Backdrop(c, heavy, 0.9f);
            using (var tint = new SKPaint { Color = new SKColor(14, 16, 22, 110) }) c.DrawRect(r, tint);
            using var sheen = SKShader.CreateLinearGradient(new SKPoint(0, r.Top), new SKPoint(0, r.Bottom),
                new[] { G.White(0.16f), G.White(0.04f), G.White(0), G.White(0.06f) }, new[] { 0f, 0.35f, 0.72f, 1f }, SKShaderTileMode.Clamp);
            using var sp = new SKPaint { Shader = sheen };
            c.DrawRect(r, sp);
        }
        else
        {
            // The lens is built in device pixels for this exact shape, and kept until the backdrop or the shape changes.
            var key = (style, (int)r.Left, (int)r.Top, (int)r.Width, (int)r.Height, (int)rad, _glassVersion);
            if (!_lenses.TryGetValue(key, out var lens))
            {
                if (_lenses.Count > 24) ClearLenses();
                var look = style == "liquid" ? PrismGlass.Liquid : PrismGlass.Prism;
                var img = PrismGlass.Lens(look, heavy, soft, _glassVersion, r, rad, s, _bw, _bh, out var area);
                if (img == null) { c.Restore(); return false; }
                _lenses[key] = lens = (img, area);
            }
            c.DrawImage(lens.Img, lens.Area, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        c.Restore();
        Rim(c, path, r, style, s);
        return true;
    }

    /// <summary>The captured backdrop over the whole window (it is a half-size picture of exactly the window).</summary>
    private void Backdrop(SKCanvas c, SKImage img, float zoom)
    {
        float iw = img.Width, ih = img.Height, mx = iw * (1 - zoom) / 2, my = ih * (1 - zoom) / 2;
        c.DrawImage(img, SKRect.Create(mx, my, iw - 2 * mx, ih - 2 * my), SKRect.Create(0, 0, _bw, _bh), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
    }

    private static void Rim(SKCanvas c, SKPath path, SKRect r, string style, float s)
    {
        if (style == "frosted")
        {
            using var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = G.White(0.3f) };
            c.DrawPath(path, rim);
            return;
        }
        // The island's rim light, in the bubble's own frame (its middle at x 0, its top at y 0).
        c.Save();
        c.ClipPath(path, SKClipOperation.Intersect, true);
        c.Translate(r.MidX, r.Top);
        using var local = new SKPath(path);
        local.Transform(SKMatrix.CreateTranslation(-r.MidX, -r.Top));
        PrismGlass.DrawRim(c, style == "liquid" ? PrismGlass.Liquid : PrismGlass.Prism, local, r.Width, r.Height, false);
        c.Restore();
    }

    private void DisposeGlass()
    {
        _glass?.Dispose();
        _glass = null;
        ClearLenses();
        _alpha = Array.Empty<byte>();
    }
}

/// <summary>The desktop's wallpaper as it shows on the main screen, to stand in for what's behind cacad's taskbar.</summary>
internal static class Wallpaper
{
    private static readonly object Lock = new();
    private static SKBitmap? _strip;   // just the part behind the bar: the whole screen of it would be 8 MB and more
    private static (string, DateTime, Rectangle, Rectangle, string) _key;

    /// <summary>The wallpaper under <paramref name="r"/> (screen pixels), a new bitmap the caller disposes.</summary>
    public static SKBitmap? Under(Rectangle r)
    {
        try
        {
            var mon = Screen.PrimaryScreen!.Bounds;
            lock (Lock)
            {
                return Current(mon, r)?.Copy();
            }
        }
        catch { return null; }
    }

    /// <summary>Lets go of it (the bar is off).</summary>
    public static void LetGo() { lock (Lock) { _strip?.Dispose(); _strip = null; } }

    private static SKBitmap? Current(Rectangle mon, Rectangle r)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        if (!File.Exists(path)) path = Configured() ?? "";
        if (!File.Exists(path)) return null;
        string style = "10";
        try { style = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallpaperStyle", "10") as string ?? "10"; } catch { }
        var key = (path, File.GetLastWriteTimeUtc(path), mon, r, style);
        if (_strip != null && key == _key) return _strip;
        using var img = SKBitmap.Decode(path);
        if (img == null) return null;
        _strip?.Dispose();
        _strip = new SKBitmap(r.Width, r.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var c = new SKCanvas(_strip))
        {
            c.Clear(SKColors.Black);
            c.Translate(mon.Left - r.Left, mon.Top - r.Top);
            float sw = mon.Width, sh = mon.Height, iw = img.Width, ih = img.Height;
            SKRect dst = style switch
            {
                "2" => SKRect.Create(0, 0, sw, sh),                                              // stretch
                "6" => Fit(iw, ih, sw, sh, Math.Min(sw / iw, sh / ih)),                          // fit
                "0" => SKRect.Create((sw - iw) / 2, (sh - ih) / 2, iw, ih),                      // centre
                _ => Fit(iw, ih, sw, sh, Math.Max(sw / iw, sh / ih)),                            // fill (and span)
            };
            using var si = SKImage.FromBitmap(img);
            c.DrawImage(si, dst, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        _key = key;
        return _strip;
    }

    private static SKRect Fit(float iw, float ih, float sw, float sh, float k) => SKRect.Create((sw - iw * k) / 2, (sh - ih * k) / 2, iw * k, ih * k);

    private static string? Configured()
    {
        var sb = new System.Text.StringBuilder(520);
        return SystemParametersInfo(0x73, sb.Capacity, sb, 0) ? sb.ToString() : null;   // SPI_GETDESKWALLPAPER
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(uint action, int param, System.Text.StringBuilder value, uint winIni);
}
