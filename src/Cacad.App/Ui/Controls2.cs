using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using SkiaSharp;

namespace Cacad;

/// <summary>Shared motion for the settings window: one 60 fps clock that animated controls subscribe to while they
/// move (and leave when they settle), so a window full of controls costs nothing when nothing moves.</summary>
internal static class UiAnim
{
    private static readonly System.Windows.Forms.Timer Timer = new() { Interval = 15 };
    private static readonly HashSet<Func<bool>> Steps = new();
    private static DateTime _last = DateTime.UtcNow;
    public static float Dt { get; private set; } = 1 / 60f;

    static UiAnim()
    {
        Timer.Tick += (_, _) =>
        {
            var now = DateTime.UtcNow;
            Dt = (float)Math.Clamp((now - _last).TotalSeconds, 0.001, 0.05);
            _last = now;
            foreach (var step in Steps.ToList())
            {
                // A step whose control is gone (its window closed mid-animation) throws: drop it, or it would throw
                // on every tick from then on.
                bool more;
                try { more = step(); } catch { more = false; }
                if (!more) Steps.Remove(step);
            }
            if (Steps.Count == 0) Timer.Stop();
        };
    }

    /// <summary>Run <paramref name="step"/> every frame until it returns false.</summary>
    public static void Run(Func<bool> step)
    {
        if (Steps.Add(step) && !Timer.Enabled) { _last = DateTime.UtcNow; Timer.Start(); }
    }

    /// <summary>Exponential ease of <paramref name="v"/> toward <paramref name="to"/>; true while still moving.</summary>
    public static bool Ease(ref float v, float to, float speed = 14)
    {
        v += (to - v) * Math.Min(1, Dt * speed);
        if (Math.Abs(to - v) < 0.002f) { v = to; return false; }
        return true;
    }

    public static float Smooth(float k) => k * k * (3 - 2 * k);
    public static float OutCubic(float k) { k = 1 - Math.Clamp(k, 0, 1); return 1 - k * k * k; }
}

/// <summary>Device-pixel scaling for hand-laid-out controls (the window does its own layout at any display scale).</summary>
internal static class Dpi
{
    public static float Scale { get; } = Measure();

    private static float Measure()
    {
        try { using var g = Graphics.FromHwnd(IntPtr.Zero); return g.DpiX / 96f; } catch { return 1; }
    }

    public static int S(float v) => (int)Math.Round(v * Scale);
    public static float F(float v) => v * Scale;
}

/// <summary>Lucide icons (the island's) as GDI bitmaps for WinForms, cached by name, size and colour.</summary>
internal static class UiIcons
{
    private static readonly Dictionary<(string, int, int), Bitmap> Cache = new();

    public static Bitmap Get(string name, int px, Color color)
    {
        var key = (name, px, color.ToArgb());
        if (Cache.TryGetValue(key, out var b)) return b;
        using var sk = new SKBitmap(px, px, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var c = new SKCanvas(sk))
        {
            c.Clear(SKColors.Transparent);
            Icons.Draw(c, name, px / 2f, px / 2f, px * 0.86f, new SKColor(color.R, color.G, color.B, color.A), Math.Max(1.6f, px / 11f));
        }
        var bmp = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, px, px), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        var bytes = new byte[sk.RowBytes * px];
        System.Runtime.InteropServices.Marshal.Copy(sk.GetPixels(), bytes, 0, bytes.Length);
        for (int row = 0; row < px; row++)
            System.Runtime.InteropServices.Marshal.Copy(bytes, row * sk.RowBytes, data.Scan0 + row * data.Stride, Math.Min(sk.RowBytes, data.Stride));
        bmp.UnlockBits(data);
        Cache[key] = bmp;
        return bmp;
    }
}

/// <summary>A rounded button that lights up on hover. <see cref="Primary"/> fills it with the accent.</summary>
internal sealed class PillButton : Control
{
    private float _hover, _press;
    public bool Primary { get; set; }
    public string? IconName { get; set; }

    public PillButton(string text, int width = 120)
    {
        Text = text;
        Size = new Size(Dpi.S(width), Dpi.S(32));
        Font = Ui.Font(9f);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
    }

    private void Animate() => UiAnim.Run(() =>
    {
        bool inside = ClientRectangle.Contains(PointToClient(Cursor.Position)) && Visible;
        bool a = UiAnim.Ease(ref _hover, inside ? 1 : 0, 16), b = UiAnim.Ease(ref _press, 0, 10);
        Invalidate();
        return a || b;
    });

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Animate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Animate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _press = 1; Animate(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float shrink = _press * Dpi.F(1.2f);
        var r = new RectangleF(0.5f + shrink, 0.5f + shrink, Width - 1 - shrink * 2, Height - 1 - shrink * 2);
        Color fill = Primary ? Mix(Ui.Violet, Color.White, 0.12f * _hover) : Mix(Ui.Knob, Color.FromArgb(78, 78, 86), _hover);
        using (var path = Ui.Round(r, r.Height / 2)) using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        var fg = Primary ? Color.White : Ui.Text;
        int x = 0;
        if (IconName != null)
        {
            int ip = Dpi.S(15);
            var tw = TextRenderer.MeasureText(Text, Font).Width;
            x = (Width - (ip + Dpi.S(6) + tw)) / 2;
            g.DrawImage(UiIcons.Get(IconName, ip, fg), x, (Height - ip) / 2);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x + ip + Dpi.S(6), 0, tw + 4, Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return;
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    public static Color Mix(Color a, Color b, float k)
    {
        k = Math.Clamp(k, 0, 1);
        return Color.FromArgb((int)(a.A + (b.A - a.A) * k), (int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
    }
}

/// <summary>The island's surfaces as a grid of colour swatches; the ring glides to the one you pick.</summary>
internal sealed class SurfaceGrid : Control
{
    private readonly Theme[] _themes;
    private readonly List<RectangleF> _tiles = new();
    private readonly Dictionary<int, float> _hover = new();
    private RectangleF _ring;
    private bool _ringSet;
    private int _over = -1;
    public string Value { get; private set; }
    public event Action<string>? Changed;

    public SurfaceGrid(Theme[] themes, string value)
    {
        _themes = themes;
        Value = value;
        Font = Ui.Font(8.25f);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
    }

    private void LayoutTiles()
    {
        _tiles.Clear();
        float gap = Dpi.F(10), min = Dpi.F(82), labelH = Dpi.F(20);
        int per = Math.Max(1, (int)((Width + gap) / (min + gap)));
        float w = (Width - gap * (per - 1)) / per, h = w * 0.58f;
        for (int i = 0; i < _themes.Length; i++)
            _tiles.Add(new RectangleF(i % per * (w + gap), i / per * (h + labelH + gap), w, h));
        int rows = (_themes.Length + per - 1) / per;
        int need = (int)Math.Ceiling(rows * (h + labelH + gap));
        if (Height != need) Height = need;
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutTiles(); _ringSet = false; }

    private static (Color a, Color b) Colours(Theme t)
    {
        Color C(SKColor s) => Color.FromArgb(255, s.Red, s.Green, s.Blue);
        return t.Id switch
        {
            "glass" => (Color.FromArgb(70, 74, 84), Color.FromArgb(38, 40, 46)),
            "liquid" => (Color.FromArgb(96, 110, 140), Color.FromArgb(30, 34, 44)),
            "prism" => (Color.FromArgb(120, 90, 160), Color.FromArgb(40, 90, 120)),
            "album" => (Color.FromArgb(200, 80, 120), Color.FromArgb(60, 70, 180)),
            "custom" => (C(CustomSurface.Color1), C(CustomSurface.Color2)),
            "black" or "graphite" => (C(t.Fill), PillButton.Mix(C(t.Fill), Color.White, 0.08f)),
            _ => (PillButton.Mix(C(t.Fill), C(t.Accent), 0.55f), C(t.Fill)),
        };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_tiles.Count != _themes.Length) LayoutTiles();
        for (int i = 0; i < _themes.Length; i++)
        {
            var t = _themes[i];
            var r = _tiles[i];
            _hover.TryGetValue(i, out float hk);
            var rr = RectangleF.Inflate(r, -Dpi.F(2) * (1 - hk) + Dpi.F(0.5f) * hk, -Dpi.F(2) * (1 - hk) + Dpi.F(0.5f) * hk);
            var (a, b) = Colours(t);
            using (var path = Ui.Round(rr, Dpi.F(10)))
            using (var brush = new LinearGradientBrush(rr, a, b, 35f))
            {
                g.FillPath(brush, path);
                if (t.Accent != SKColors.White && !t.IsGlass)
                    using (var dot = new SolidBrush(Color.FromArgb(t.Accent.Red, t.Accent.Green, t.Accent.Blue)))
                        g.FillEllipse(dot, rr.Right - Dpi.F(16), rr.Top + Dpi.F(8), Dpi.F(7), Dpi.F(7));
                if (t.IsGlass)
                    using (var sheen = new LinearGradientBrush(rr, Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                        g.FillPath(sheen, path);
                using var pen = new Pen(Color.FromArgb(40, 255, 255, 255));
                g.DrawPath(pen, path);
            }
            bool on = t.Id == Value;
            TextRenderer.DrawText(g, t.Name, Font, new Rectangle((int)r.X - 4, (int)(r.Bottom + Dpi.F(3)), (int)r.Width + 8, Dpi.S(16)),
                on ? Ui.Text : Ui.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
        // The selection ring, gliding to its tile.
        int sel = Array.FindIndex(_themes, t => t.Id == Value);
        if (sel >= 0)
        {
            var target = RectangleF.Inflate(_tiles[sel], Dpi.F(3), Dpi.F(3));
            if (!_ringSet) { _ring = target; _ringSet = true; }
            using var path = Ui.Round(_ring, Dpi.F(12));
            using var pen = new Pen(Ui.Violet, Dpi.F(2));
            g.DrawPath(pen, path);
        }
    }

    private void Animate() => UiAnim.Run(() =>
    {
        bool moving = false;
        for (int i = 0; i < _themes.Length; i++)
        {
            _hover.TryGetValue(i, out float v);
            moving |= UiAnim.Ease(ref v, i == _over ? 1 : 0, 16);
            _hover[i] = v;
        }
        int sel = Array.FindIndex(_themes, t => t.Id == Value);
        if (sel >= 0 && _tiles.Count > sel)
        {
            var target = RectangleF.Inflate(_tiles[sel], Dpi.F(3), Dpi.F(3));
            float x = _ring.X, y = _ring.Y, w = _ring.Width, h = _ring.Height;
            moving |= UiAnim.Ease(ref x, target.X, 13) | UiAnim.Ease(ref y, target.Y, 13) | UiAnim.Ease(ref w, target.Width, 13) | UiAnim.Ease(ref h, target.Height, 13);
            _ring = new RectangleF(x, y, w, h);
        }
        Invalidate();
        return moving;
    });

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int o = _tiles.FindIndex(r => r.Contains(e.Location));
        if (o != _over) { _over = o; Animate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { _over = -1; Animate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        int i = _tiles.FindIndex(r => r.Contains(e.Location));
        if (i < 0 || _themes[i].Id == Value) return;
        Value = _themes[i].Id;
        Animate();
        Changed?.Invoke(Value);
    }
}

/// <summary>The settings sidebar's list: an icon and a name per page, and a highlight that glides to the one chosen.</summary>
internal sealed class NavList : Control
{
    private readonly (string id, string name, string icon)[] _items;
    private int _sel, _over = -1;
    private float _y, _hoverY, _hoverA;
    public event Action<int>? Picked;

    public NavList((string, string, string)[] items)
    {
        _items = items;
        Font = Ui.Font(9.5f);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
        Height = ItemH * items.Length;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
    }

    // Up and down walk the list (it holds the focus when the window opens, so the search box shows its hint).
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int to = e.KeyCode == Keys.Down ? Math.Min(_items.Length - 1, _sel + 1) : e.KeyCode == Keys.Up ? Math.Max(0, _sel - 1) : _sel;
        if (to == _sel) return;
        Selected = to;
        Picked?.Invoke(to);
    }

    private int ItemH => Dpi.S(40);

    public int Selected
    {
        get => _sel;
        set { _sel = value; Animate(); }
    }

    private void Animate() => UiAnim.Run(() =>
    {
        bool a = UiAnim.Ease(ref _y, _sel * ItemH, 15);
        bool b = _over >= 0 && UiAnim.Ease(ref _hoverY, _over * ItemH, 22);
        bool c = UiAnim.Ease(ref _hoverA, _over >= 0 && _over != _sel ? 1 : 0, 14);
        Invalidate();
        return a || b || c;
    });

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float pad = Dpi.F(4);
        if (_hoverA > 0.01f)
            using (var path = Ui.Round(new RectangleF(pad, _hoverY + pad, Width - pad * 2, ItemH - pad * 2), Dpi.F(10)))
            using (var b = new SolidBrush(Color.FromArgb((int)(22 * _hoverA), 255, 255, 255)))
                g.FillPath(b, path);
        using (var path = Ui.Round(new RectangleF(pad, _y + pad, Width - pad * 2, ItemH - pad * 2), Dpi.F(10)))
        using (var b = new SolidBrush(Color.FromArgb(40, 255, 255, 255)))
            g.FillPath(b, path);
        // A small accent bar on the left of the chosen one.
        using (var bar = new SolidBrush(Ui.Violet))
        using (var path = Ui.Round(new RectangleF(pad + Dpi.F(4), _y + ItemH / 2f - Dpi.F(8), Dpi.F(3), Dpi.F(16)), Dpi.F(1.5f)))
            g.FillPath(bar, path);
        int ip = Dpi.S(17);
        for (int i = 0; i < _items.Length; i++)
        {
            float k = 1 - Math.Clamp(Math.Abs(_y - i * ItemH) / ItemH, 0, 1);
            var col = PillButton.Mix(Ui.Dim, Ui.Text, k);
            int y = i * ItemH;
            g.DrawImage(UiIcons.Get(_items[i].icon, ip, col), Dpi.S(20), y + (ItemH - ip) / 2);
            TextRenderer.DrawText(g, _items[i].name, Font, new Rectangle(Dpi.S(48), y, Width - Dpi.S(52), ItemH), col, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int o = Math.Clamp(e.Y / ItemH, 0, _items.Length - 1);
        if (o != _over) { if (_over < 0) _hoverY = o * ItemH; _over = o; Animate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { _over = -1; Animate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        int i = Math.Clamp(e.Y / ItemH, 0, _items.Length - 1);
        if (i == _sel) return;
        Selected = i;
        Picked?.Invoke(i);
    }
}

/// <summary>The window's own minimise and close buttons (the window has no system frame).</summary>
internal sealed class WinButton : Control
{
    private readonly bool _close;
    private float _hover;

    public WinButton(bool close)
    {
        _close = close;
        Size = new Size(Dpi.S(40), Dpi.S(32));
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    private void Animate() => UiAnim.Run(() =>
    {
        bool inside = Visible && ClientRectangle.Contains(PointToClient(Cursor.Position));
        bool m = UiAnim.Ease(ref _hover, inside ? 1 : 0, 18);
        Invalidate();
        return m;
    });

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Animate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Animate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_hover > 0.01f)
        {
            var bg = _close ? Color.FromArgb((int)(220 * _hover), 232, 64, 70) : Color.FromArgb((int)(30 * _hover), 255, 255, 255);
            using var path = Ui.Round(new RectangleF(Dpi.F(4), Dpi.F(4), Width - Dpi.F(8), Height - Dpi.F(8)), Dpi.F(8));
            using var b = new SolidBrush(bg);
            g.FillPath(b, path);
        }
        using var pen = new Pen(PillButton.Mix(Ui.Dim, Color.White, _hover), Dpi.F(1.4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float cx = Width / 2f, cy = Height / 2f, s = Dpi.F(5);
        if (_close) { g.DrawLine(pen, cx - s, cy - s, cx + s, cy + s); g.DrawLine(pen, cx + s, cy - s, cx - s, cy + s); }
        else g.DrawLine(pen, cx - s, cy, cx + s, cy);
    }
}

/// <summary>Draws a page change: the old page lifting away and fading, the new one rising in.</summary>
internal sealed class PageFade : Control
{
    private Bitmap? _from, _to;
    private float _k;
    public event Action? Done;

    public PageFade()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        BackColor = Ui.Bg;
        Visible = false;
    }

    public void Play(Bitmap from, Bitmap to)
    {
        _from?.Dispose(); _to?.Dispose();
        _from = from; _to = to; _k = 0;
        Visible = true;
        BringToFront();
        var start = DateTime.UtcNow;
        UiAnim.Run(() =>
        {
            _k = (float)Math.Min(1, (DateTime.UtcNow - start).TotalSeconds / 0.28);
            Invalidate();
            if (_k < 1) return true;
            Visible = false;
            _from?.Dispose(); _to?.Dispose(); _from = _to = null;
            Done?.Invoke();
            return false;
        });
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        float k = UiAnim.OutCubic(_k);
        if (_from != null) Draw(g, _from, 1 - Math.Min(1, k * 1.6f), -Dpi.F(10) * k);
        if (_to != null) Draw(g, _to, k, Dpi.F(18) * (1 - k));
    }

    private static void Draw(Graphics g, Bitmap b, float alpha, float dy)
    {
        if (alpha <= 0.01f) return;
        using var ia = new ImageAttributes();
        ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
        g.DrawImage(b, new Rectangle(0, (int)dy, b.Width, b.Height), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, ia);
    }
}

/// <summary>A page: a viewport that scrolls its content smoothly with the wheel, and a thin scrollbar that shows
/// while it moves or the pointer is near it (no system scrollbar).</summary>
internal sealed class ScrollPage : Panel
{
    public readonly Panel Inner = new() { BackColor = Ui.Bg, Location = Point.Empty };
    private readonly Strip _bar;
    private float _offset, _target, _barA;
    private DateTime _barUntil;
    private bool _dragBar;
    private int _dragFrom;
    private float _dragOffset;

    public ScrollPage()
    {
        BackColor = Ui.Bg;
        DoubleBuffered = true;
        _bar = new Strip(this);
        Controls.Add(_bar);
        Controls.Add(Inner);
        _bar.BringToFront();
    }

    /// <summary>The scrollbar: a thin strip over the page's right margin (always empty there).</summary>
    private sealed class Strip : Control
    {
        private readonly ScrollPage _page;
        public Strip(ScrollPage page)
        {
            _page = page;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Ui.Bg;
            Cursor = Cursors.Default;
        }
        protected override void OnPaint(PaintEventArgs e) => _page.PaintBar(e.Graphics, this);
        protected override void OnMouseDown(MouseEventArgs e) => _page.BarDown(e.Y);
        protected override void OnMouseMove(MouseEventArgs e) { _page.BarMove(e.Y); _page.Kick(); }
        protected override void OnMouseUp(MouseEventArgs e) => _page.BarUp();
        protected override void WndProc(ref Message m) { if (m.Msg == 0x020A) { _page.Wheel(m); return; } base.WndProc(ref m); }
    }

    private int Max => Math.Max(0, Inner.Height - Height);

    public void ScrollTo(float y, bool animate = true)
    {
        _target = Math.Clamp(y, 0, Max);
        if (!animate) { _offset = _target; Inner.Top = -(int)_offset; }
        Kick();
    }

    public void Kick()
    {
        _barUntil = DateTime.UtcNow.AddSeconds(1.1);
        UiAnim.Run(Step);
    }

    private bool Step()
    {
        _target = Math.Clamp(_target, 0, Max);
        bool m = UiAnim.Ease(ref _offset, _target, 13);
        int top = -(int)Math.Round(_offset);
        if (Inner.Top != top) Inner.Top = top;
        bool near = Visible && new Rectangle(Width - Dpi.S(16), 0, Dpi.S(16), Height).Contains(PointToClient(Cursor.Position));
        bool show = Max > 0 && (DateTime.UtcNow < _barUntil || near || _dragBar);
        bool b = UiAnim.Ease(ref _barA, show ? 1 : 0, show ? 16 : 6);
        _bar.Invalidate();
        return m || b || show;
    }

    private RectangleF Thumb
    {
        get
        {
            float h = Math.Max(Dpi.F(36), Height * (Height / (float)Math.Max(1, Inner.Height)));
            float y = Max == 0 ? 0 : (Height - h) * (_offset / Max);
            return new RectangleF(_bar.Width - Dpi.F(8), y + Dpi.F(4), Dpi.F(4), h - Dpi.F(8));
        }
    }

    private void PaintBar(Graphics g, Control strip)
    {
        g.Clear(Ui.Bg);
        if (_barA <= 0.01f || Max == 0) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Ui.Round(Thumb, Dpi.F(2));
        using var b = new SolidBrush(Color.FromArgb((int)(110 * _barA), 255, 255, 255));
        g.FillPath(b, path);
    }

    private void BarDown(int y) { if (Max > 0) { _dragBar = true; _dragFrom = y; _dragOffset = _offset; Kick(); } }
    private void BarUp() => _dragBar = false;
    private void BarMove(int y)
    {
        if (!_dragBar || Max <= 0) return;
        _target = Math.Clamp(_dragOffset + (y - _dragFrom) * Max / Math.Max(1, Height - Thumb.Height), 0, Max);
        _offset = _target;
        Inner.Top = -(int)_offset;
    }

    private void Wheel(Message m)
    {
        int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
        _target = Math.Clamp(_target - delta / 120f * Dpi.F(90), 0, Max);
        Kick();
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        Inner.Width = Width;
        _bar.SetBounds(Width - Dpi.S(14), 0, Dpi.S(14), Height);
        _target = Math.Clamp(_target, 0, Max);
        _offset = Math.Clamp(_offset, 0, Max);
        Inner.Top = -(int)_offset;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x020A) { Wheel(m); m.Result = IntPtr.Zero; return; }   // WM_MOUSEWHEEL, here or bubbled up from the page
        base.WndProc(ref m);
    }

}
