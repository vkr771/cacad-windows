using System.Runtime.InteropServices;
using SkiaSharp;

namespace Cacad;

/// <summary>A small layered, always-on-top window that never takes focus, drawn with Skia.</summary>
internal abstract class Overlay : Form
{
    private readonly bool _clickThrough;
    private IntPtr _memDC, _dib, _bits, _old;
    private SKSurface? _surface;
    private int _bw, _bh;

    /// <summary>What it sits right behind (above everything, unless told otherwise) and how solid it is.</summary>
    protected IntPtr After = new(-1);
    protected float Alpha = 1;
    private readonly bool _topMost;

    protected Overlay(string title, bool clickThrough, bool topMost = true)
    {
        _topMost = topMost;
        _clickThrough = clickThrough;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = topMost;
        Text = title;
        Bounds = new Rectangle(-4000, -4000, 8, 8);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | (_topMost ? Native.WS_EX_TOPMOST : 0) | (_clickThrough ? Native.WS_EX_TRANSPARENT : 0);
            return cp;
        }
    }

    /// <summary>Draws the window (device pixels) and puts it at <paramref name="r"/> on the screen.</summary>
    protected void Present(Rectangle r, Action<SKCanvas> draw)
    {
        if (IsDisposed || r.Width < 1 || r.Height < 1) return;
        if (!Visible) Show();
        if (_surface == null || _bw != r.Width || _bh != r.Height)
        {
            Free();
            _bw = r.Width; _bh = r.Height;
            var bmi = new Native.BITMAPINFO { BmiHeader = new Native.BITMAPINFOHEADER { BiSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(), BiWidth = _bw, BiHeight = -_bh, BiPlanes = 1, BiBitCount = 32 } };
            _memDC = Native.CreateCompatibleDC(IntPtr.Zero);
            _dib = Native.CreateDIBSection(_memDC, ref bmi, Native.DIB_RGB_COLORS, out _bits, IntPtr.Zero, 0);
            _old = Native.SelectObject(_memDC, _dib);
            _surface = SKSurface.Create(new SKImageInfo(_bw, _bh, SKColorType.Bgra8888, SKAlphaType.Premul), _bits, _bw * 4);
        }
        if (_surface == null) return;
        _surface.Canvas.Clear(SKColors.Transparent);
        _surface.Canvas.Save();
        draw(_surface.Canvas);
        _surface.Canvas.Restore();
        _surface.Canvas.Flush();
        Shift(r, Alpha);
    }

    /// <summary>Moves what was last drawn, and (unless null) shows it at <paramref name="alpha"/>.</summary>
    protected void Shift(Rectangle r, float? alpha)
    {
        CacadDock.SetWindowPos(Handle, After, r.X, r.Y, r.Width, r.Height, 0x10);
        if (alpha is not { } a || _surface == null) return;
        Alpha = a;
        var dst = new Native.POINT { X = r.X, Y = r.Y };
        var size = new Native.SIZE { Cx = _bw, Cy = _bh };
        var src = new Native.POINT();
        var blend = new Native.BLENDFUNCTION { BlendOp = Native.AC_SRC_OVER, SourceConstantAlpha = (byte)Math.Clamp(a * 255, 0, 255), AlphaFormat = Native.AC_SRC_ALPHA };
        Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, _memDC, ref src, 0, ref blend, Native.ULW_ALPHA);
    }

    private void Free()
    {
        _surface?.Dispose();
        _surface = null;
        if (_memDC != IntPtr.Zero) { if (_old != IntPtr.Zero) Native.SelectObject(_memDC, _old); Native.DeleteDC(_memDC); _memDC = IntPtr.Zero; }
        if (_dib != IntPtr.Zero) { Native.DeleteObject(_dib); _dib = IntPtr.Zero; }
    }

    protected override void Dispose(bool disposing)
    {
        Free();
        base.Dispose(disposing);
    }
}
