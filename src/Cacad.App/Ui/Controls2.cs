using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using SkiaSharp;

namespace Cacad;

/// <summary>Shared motion for the settings window: one 60 fps clock that animated controls subscribe to while they
/// move (and leave when they settle), so a window full of controls costs nothing when nothing moves.</summary>
internal static class UiAnim
{
    // The display's own clock, as the island has: a timer's ticks are too coarse and fall between the frames.
    private static readonly Clock Ticker = new();
    private static readonly HashSet<Func<bool>> Steps = new();
    private static DateTime _last = DateTime.UtcNow;
    public static float Dt { get; private set; } = 1 / 60f;

    private sealed class Clock : NativeWindow
    {
        private VsyncPump? _pump;
        public bool On => _pump?.Running == true;

        public void Start()
        {
            if (_pump == null)
            {
                CreateHandle(new CreateParams { Caption = "cacad ui clock", Parent = (IntPtr)(-3) });   // HWND_MESSAGE: never seen
                _pump = new VsyncPump(Handle);
            }
            _pump.Run();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg != VsyncPump.WM_FRAME) { base.WndProc(ref m); return; }
            try { Tick(); if (Steps.Count == 0) _pump!.Pause(); }
            finally { _pump!.Done(); }
        }
    }

    private static void Tick()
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
    }

    /// <summary>Run <paramref name="step"/> every frame until it returns false.</summary>
    public static void Run(Func<bool> step)
    {
        if (Steps.Add(step) && !Ticker.On) { _last = DateTime.UtcNow; Ticker.Start(); }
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
        Color fill = Primary ? Mix(Ui.Blue, Color.White, 0.12f * _hover) : Mix(Ui.Knob, Color.FromArgb(78, 78, 86), _hover);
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

/// <summary>The island's surfaces, each as it really looks; hover one to see it move. The ring glides to the one you pick.</summary>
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
        float gap = Dpi.F(10), min = Dpi.F(104), labelH = Dpi.F(20);
        int per = Math.Max(1, (int)((Width + gap) / (min + gap)));
        float m = Dpi.F(4);   // room for the ring round the outer ones
        float w = (Width - 2 * m - gap * (per - 1)) / per, h = w * 0.58f;
        for (int i = 0; i < _themes.Length; i++)
            _tiles.Add(new RectangleF(m + i % per * (w + gap), m + i / per * (h + labelH + gap), w, h));
        int rows = (_themes.Length + per - 1) / per;
        int need = (int)Math.Ceiling(m + rows * (h + labelH + gap));
        if (Height != need) Height = need;
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutTiles(); _ringSet = false; }

    // ---------- the pictures ----------

    private readonly Dictionary<int, Bitmap> _pics = new();
    private readonly HashSet<int> _stale = new();
    private double _clock = 8, _shown, _cost;   // where the moving ones are, how long the hovered one's picture is up, and what drawing it took

    private Theme Now(int i) => _themes[i].Id is "custom" or "album" ? Themes.Get(_themes[i].Id) : _themes[i];

    /// <summary>Draws the picture of <paramref name="id"/> again (what it shows has changed).</summary>
    public void Redraw(string id)
    {
        int i = Array.FindIndex(_themes, t => t.Id == id);
        if (i >= 0) { _stale.Add(i); Fill(); }
    }

    /// <summary>Moves the ring without anyone having clicked.</summary>
    public void Select(string id) { Value = id; Animate(); }

    private void Draw(int i)
    {
        if (i >= _tiles.Count) return;
        int w = (int)_tiles[i].Width, h = (int)_tiles[i].Height;
        if (w < 8 || h < 8) return;
        if (!_pics.TryGetValue(i, out var bmp) || bmp.Width != w || bmp.Height != h)
        {
            bmp?.Dispose();
            _pics[i] = bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        }
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            using var s = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), data.Scan0, data.Stride);
            SurfacePreview.Draw(s.Canvas, Now(i), w, h, Dpi.Scale, CX2.SurfaceTime(_clock));
            s.Canvas.Flush();
        }
        finally { bmp.UnlockBits(data); }
        _stale.Remove(i);
        InvalidateTile(i);
    }

    private void InvalidateTile(int i) => Invalidate(Rectangle.Inflate(Rectangle.Ceiling(_tiles[i]), Dpi.S(5), Dpi.S(5)));

    /// <summary>The pictures still missing, one a frame, so the page opens at once.</summary>
    private void Fill() => UiAnim.Run(FillStep);

    private bool FillStep()
    {
        if (IsDisposed || !Visible) return false;
        int i = Enumerable.Range(0, _themes.Length).FirstOrDefault(n => _stale.Contains(n) || !_pics.ContainsKey(n), -1);
        if (i < 0) return false;
        Draw(i);
        return true;
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) return;
        for (int i = 0; i < _themes.Length; i++) if (_themes[i].Id is "album") _stale.Add(i);   // (another song, perhaps)
        Fill();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var b in _pics.Values) b.Dispose();
            _pics.Clear();
        }
        base.Dispose(disposing);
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
            if (_pics.TryGetValue(i, out var pic))
            {
                if (hk < 0.01f) g.DrawImage(pic, (int)r.X, (int)r.Y, pic.Width, pic.Height);
                else
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(pic, RectangleF.Inflate(new RectangleF((int)r.X, (int)r.Y, pic.Width, pic.Height), Dpi.F(1.5f) * hk, Dpi.F(1) * hk));
                }
            }
            else
            {
                using var path = Ui.Round(r, Dpi.F(10));
                using var brush = new SolidBrush(Color.FromArgb(255, t.Fill.Red, t.Fill.Green, t.Fill.Blue));
                g.FillPath(brush, path);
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
            using var pen = new Pen(Ui.Blue, Dpi.F(2));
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
        // The one under the pointer moves the way it does on the island.
        if (_over >= 0 && SurfacePreview.Moves(_themes[_over]))
        {
            _clock += UiAnim.Dt;
            _shown += UiAnim.Dt;
            if (_shown >= Math.Max(1 / 30.0, 3 * _cost))   // (the island draws on this thread too: leave it most of the time)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Draw(_over);
                _cost = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalSeconds;
                _shown = 0;
            }
            if (!moving) return true;   // (only its picture changed)
        }
        Invalidate();
        return moving || (_over >= 0 && SurfacePreview.Moves(_themes[_over]));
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
/// while it moves or the pointer is near it (no system scrollbar).
///
/// The controls themselves never move while it scrolls: moving a page of them repaints every one, far slower than
/// the screen, and shows the uncovered edges a moment before they are painted. Pictures of the rows slide instead
/// (<see cref="Film"/>), and the controls are put in place underneath once it comes to rest.</summary>
internal sealed class ScrollPage : Panel
{
    public readonly Panel Inner = new() { BackColor = Ui.Bg, Location = Point.Empty };
    private readonly Strip _bar;
    private float _offset, _target, _barA;
    private DateTime _barUntil;
    private bool _dragBar;
    private int _dragFrom;
    private float _dragOffset;
    private readonly Film _film;
    private DateTime _moved;
    private bool _sliding;

    public ScrollPage()
    {
        BackColor = Ui.Bg;
        DoubleBuffered = true;
        _bar = new Strip(this);
        _film = new Film(this) { Visible = false };
        Controls.Add(_bar);
        Controls.Add(_film);
        Controls.Add(Inner);
        _bar.BringToFront();
    }

    /// <summary>The page in motion: a picture of each row, taken as it comes into view.</summary>
    private sealed class Film : Control
    {
        private readonly ScrollPage _page;
        private readonly Dictionary<Control, Bitmap> _shots = new();
        public int Offset;

        public Film(ScrollPage page)
        {
            _page = page;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Opaque, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Ui.Bg;
        }

        /// <summary>Everything drawn as one picture, with where it is on the page; a card's rows one by one.</summary>
        private IEnumerable<(Control C, int X, int Y)> Parts()
        {
            foreach (Control c in _page.Inner.Controls)
            {
                if (c is GroupCard) foreach (Control row in c.Controls) yield return (row, c.Left + row.Left, c.Top + row.Top);
                else yield return (c, c.Left, c.Top);
            }
        }

        /// <summary>Has the pictures for what shows now, and one more for what comes next.</summary>
        public void Ready()
        {
            bool ahead = false;
            foreach (var (c, _, y) in Parts())
            {
                if (_shots.ContainsKey(c) || c.Width < 1 || c.Height < 1) continue;
                int top = y - Offset;
                if (top >= Height || top + c.Height <= 0)
                {
                    if (ahead || !_page._sliding || top > Height + Dpi.S(400) || top + c.Height < -Dpi.S(400)) continue;
                    ahead = true;
                }
                var b = new Bitmap(c.Width, c.Height, PixelFormat.Format32bppPArgb);
                PreviewPicker.Still = true;
                try { c.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); } finally { PreviewPicker.Still = false; }
                _shots[c] = b;
            }
        }

        public void Clear()
        {
            foreach (var b in _shots.Values) b.Dispose();
            _shots.Clear();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ui.Bg);
            Ready();
            foreach (Control c in _page.Inner.Controls)
                if (c is GroupCard card && card.Top - Offset < Height && card.Bottom - Offset > 0)
                {
                    g.TranslateTransform(card.Left, card.Top - Offset);
                    card.PaintCard(g);
                    g.ResetTransform();
                }
            g.CompositingMode = CompositingMode.SourceOver;
            foreach (var (c, x, y) in Parts())
                if (y - Offset < Height && y - Offset + c.Height > 0 && _shots.TryGetValue(c, out var b))
                    g.DrawImage(b, x, y - Offset, b.Width, b.Height);
        }

        // A click while it still moves: stop there, and let what's under the pointer have it.
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _page.Rest();
            var at = Cursor.Position;
            IntPtr h = WindowFromPoint(at);
            if (h == IntPtr.Zero || h == Handle || FromHandle(h) is not { } c) return;
            var p = c.PointToClient(at);
            PostMessage(h, 0x0201, (IntPtr)1, (IntPtr)((p.Y << 16) | (p.X & 0xFFFF)));   // WM_LBUTTONDOWN
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        protected override void WndProc(ref Message m) { if (m.Msg == 0x020A) { _page.Wheel(m); return; } base.WndProc(ref m); }
        protected override void Dispose(bool disposing) { if (disposing) Clear(); base.Dispose(disposing); }
    }

    /// <summary>Shows the page at the current offset, sliding its pictures.</summary>
    private void Slide()
    {
        int top = (int)Math.Round(_offset);
        if (top == (_sliding ? _film.Offset : -Inner.Top)) return;
        _moved = DateTime.UtcNow;
        if (!IsHandleCreated || !Visible) { Inner.Top = -top; return; }
        if (!_sliding)
        {
            _film.Bounds = new Rectangle(0, 0, Width - _bar.Width, Height);
            _film.Offset = -Inner.Top;
            _film.Ready();   // (taken while the controls still show)
            _film.Offset = top;
            _film.BringToFront();
            _film.Visible = _sliding = true;
        }
        _film.Offset = top;
        _film.Invalidate();
        _film.Update();
    }

    /// <summary>The controls take over from the pictures, where those stopped.</summary>
    private void Rest()
    {
        if (!_sliding) return;
        _sliding = false;
        _offset = _target = _film.Offset;
        Inner.Top = -_film.Offset;
        _film.Visible = false;
        _film.Clear();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) Rest();   // (another page, or the window closed)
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
        if (!animate) { float to = _target; Rest(); _offset = _target = to; Inner.Top = -(int)_offset; }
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
        if (m && Math.Abs(_target - _offset) < 0.5f) { _offset = _target; m = false; }
        Slide();
        if (!m && !_dragBar && (DateTime.UtcNow - _moved).TotalSeconds > 0.12) Rest();
        bool near = Visible && new Rectangle(Width - Dpi.S(16), 0, Dpi.S(16), Height).Contains(PointToClient(Cursor.Position));
        bool show = Max > 0 && (DateTime.UtcNow < _barUntil || near || _dragBar);
        bool b = UiAnim.Ease(ref _barA, show ? 1 : 0, show ? 16 : 6);
        if (b || m || _dragBar) _bar.Invalidate();
        return m || b || show || _sliding;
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
        Slide();
        _bar.Invalidate();
    }

    /// <summary>Scrolls on by this many pixels.</summary>
    public void By(float pixels) => ScrollTo(_target + pixels);

    internal void Wheel(Message m)
    {
        int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
        _target = Math.Clamp(_target - delta / 120f * Dpi.F(90), 0, Max);
        Kick();
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        if (_film == null) return;
        Rest();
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
