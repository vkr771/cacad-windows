using System.Drawing.Drawing2D;
using SkiaSharp;

namespace Cacad;

/// <summary>What the settings window is made of: a panel of blue glass in a clear frame, and on it a black sheet
/// that the pages sit on. Everything here is in 96-dpi units; <see cref="Dpi"/> scales it.</summary>
internal static class SettingsShell
{
    public const int SheetX = 220;        // where the black sheet starts; the sidebar is left of it
    public const int Narrow = 64;         // how much of the sidebar shows when it is folded to icons
    public const int Rim = 8;             // glass showing round the sheet
    public const int Radius = 28, SheetRadius = 22;

    // The glass, top to bottom.
    private static readonly (float At, Color C)[] Glass =
    {
        (0f, Color.FromArgb(38, 134, 208)), (0.16f, Color.FromArgb(27, 106, 170)), (0.42f, Color.FromArgb(15, 62, 101)),
        (0.72f, Color.FromArgb(12, 34, 54)), (1f, Color.FromArgb(14, 20, 27)),
    };

    /// <summary>The glass's colour at <paramref name="k"/> (0 top, 1 bottom).</summary>
    public static Color At(float k)
    {
        for (int i = 1; i < Glass.Length; i++)
            if (k <= Glass[i].At) return PillButton.Mix(Glass[i - 1].C, Glass[i].C, (k - Glass[i - 1].At) / (Glass[i].At - Glass[i - 1].At));
        return Glass[^1].C;
    }

    public static SKShader Shader(float top, float bottom) => SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, bottom),
        Glass.Select(s => new SKColor(s.C.R, s.C.G, s.C.B)).ToArray(), Glass.Select(s => s.At).ToArray(), SKShaderTileMode.Clamp);

    /// <summary>The glass and the sheet, for a window of <paramref name="size"/> with its corner at (0, 0).</summary>
    public static void Paint(Graphics g, Size size)
    {
        using (var b = new LinearGradientBrush(new Rectangle(0, -1, 16, size.Height + 2), Color.Black, Color.Black, 90f))
        {
            b.InterpolationColors = new ColorBlend { Colors = Glass.Select(s => s.C).ToArray(), Positions = Glass.Select(s => s.At).ToArray() };
            g.FillRectangle(b, 0, 0, size.Width, size.Height);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var sheet = Ui.Round(RectangleF.FromLTRB(Dpi.S(SheetX), Dpi.S(Rim), size.Width - Dpi.S(Rim), size.Height - Dpi.S(Rim)), Dpi.F(SheetRadius));
        using var black = new SolidBrush(Ui.Bg);
        g.FillPath(black, sheet);
    }
}

/// <summary>The sidebar: cacad's name, search and the pages, each a pill of lighter glass. The chosen one is black and
/// runs into the sheet, with a hollow curve above and below where they meet; it glides from page to page. The round
/// arrow folds the sidebar to just its icons.</summary>
internal sealed class SideBar : Control
{
    private readonly (string Id, string Name, string Icon)[] _items;
    private readonly float[] _hover;
    private readonly ToolTip _tips = new() { InitialDelay = 250, ReshowDelay = 80 };
    private readonly Font _bold = Ui.Font(9.75f, FontStyle.Bold), _name = Ui.Font(13f, FontStyle.Bold), _small = Ui.Font(8f);
    private int _sel, _over = -1;
    private Hit _hit;
    private float _y, _k, _btn, _find;
    private bool _narrow;

    private enum Hit { None, Item, Fold, Search }

    public readonly SearchBox Search = new();
    public event Action<int>? Picked;
    /// <summary>The sidebar is folding: this many pixels of its left are gone now.</summary>
    public event Action<int>? Cut;
    public event Action<bool>? Folded;
    public event Action? Grabbed;

    public SideBar((string, string, string)[] items, bool narrow)
    {
        _items = items;
        _hover = new float[items.Length];
        _narrow = narrow;
        _k = narrow ? 1 : 0;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true;
        _y = 0;
        Search.Visible = !narrow;
        Controls.Add(Search);
    }

    public bool IsNarrow => _narrow;
    public int CutNow => (int)Math.Round(Dpi.F(SettingsShell.SheetX - SettingsShell.Narrow) * Ease(_k));
    private static float Ease(float k) => k * k * (3 - 2 * k);

    // ---------- where things are ----------

    private static float PillH => Dpi.F(34);
    private static float Step => Dpi.F(42);
    private static float First => Dpi.F(118);
    private float X0 => CutNow + Dpi.F(15);
    private float PillW => Math.Max(PillH, (Dpi.F(SettingsShell.SheetX - 8) - X0) * (1 - Ease(_k)) + PillH * Ease(_k));   // a circle, once folded
    private RectangleF Item(int i) => new(X0, First + i * Step, PillW, PillH);
    private RectangleF SearchR => new(X0, Dpi.F(68), PillW, PillH);
    /// <summary>The arrow: by the name, or at the foot once there's no room there.</summary>
    private RectangleF FoldR => _narrow ? new(X0 + Dpi.F(4), Height - Dpi.F(46), Dpi.F(26), Dpi.F(26)) : new(Dpi.F(SettingsShell.SheetX - 8 - 28), Dpi.F(20), Dpi.F(26), Dpi.F(26));

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        var r = new RectangleF(Dpi.F(15), Dpi.F(68), Dpi.F(SettingsShell.SheetX - 8 - 15), PillH);
        var fill = PillButton.Mix(SettingsShell.At(r.Top / Math.Max(1, Height) + 0.026f), Color.Black, 0.26f);
        Search.Bounds = Rectangle.Round(r);
        Search.SetFill(fill);
    }

    // ---------- choosing ----------

    public int Selected
    {
        get => _sel;
        set { _sel = value; Animate(); }
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int to = e.KeyCode == Keys.Down ? Math.Min(_items.Length - 1, _sel + 1) : e.KeyCode == Keys.Up ? Math.Max(0, _sel - 1) : _sel;
        if (to == _sel) return;
        Selected = to;
        Picked?.Invoke(to);
    }

    private void Animate() => UiAnim.Run(Move);

    private new bool Move()
    {
        bool m = UiAnim.Ease(ref _y, _sel, 14);
        for (int i = 0; i < _items.Length; i++) m |= UiAnim.Ease(ref _hover[i], _hit == Hit.Item && i == _over ? 1 : 0, 16);
        m |= UiAnim.Ease(ref _btn, _hit == Hit.Fold ? 1 : 0, 16);
        m |= UiAnim.Ease(ref _find, _hit == Hit.Search ? 1 : 0, 16);
        Invalidate();
        return m;
    }

    // ---------- folding ----------

    public void Fold(bool narrow, Action? then = null)
    {
        if (narrow == _narrow) { then?.Invoke(); return; }
        _narrow = narrow;
        _hit = Hit.None;
        _tips.SetToolTip(this, null);
        Search.Visible = false;   // (a text box can't fade: the pill is drawn in its place until it's back)
        Folded?.Invoke(narrow);
        float from = _k;
        var start = DateTime.UtcNow;
        UiAnim.Run(() =>
        {
            float t = (float)Math.Min(1, (DateTime.UtcNow - start).TotalSeconds / 0.26);
            _k = from + ((_narrow ? 1 : 0) - from) * t;
            if (_narrow != narrow) return false;   // turned round halfway
            Invalidate();
            Cut?.Invoke(CutNow);
            if (t < 1) return true;
            Search.Visible = !narrow;
            then?.Invoke();
            return false;
        });
    }

    // ---------- the mouse ----------

    private (Hit, int) At(Point p)
    {
        if (RectangleF.Inflate(FoldR, Dpi.F(4), Dpi.F(4)).Contains(p)) return (Hit.Fold, -1);
        if (_narrow && SearchR.Contains(p)) return (Hit.Search, -1);
        for (int i = 0; i < _items.Length; i++)
            if (RectangleF.Inflate(Item(i), Dpi.F(4), Dpi.F(4)).Contains(p)) return (Hit.Item, i);
        return (Hit.None, -1);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var (hit, i) = At(e.Location);
        if (hit == _hit && i == _over) return;
        (_hit, _over) = (hit, i);
        Cursor = hit == Hit.None ? Cursors.Default : Cursors.Hand;
        _tips.SetToolTip(this, hit switch
        {
            Hit.Fold => _narrow ? "Show names" : "Just icons",
            Hit.Search => "Search settings",
            Hit.Item when _narrow => _items[i].Name,
            _ => null,
        });
        Animate();
    }

    protected override void OnMouseLeave(EventArgs e) { _hit = Hit.None; _over = -1; Animate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left && At(e.Location).Item1 == Hit.None) Grabbed?.Invoke();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var (hit, i) = At(e.Location);
        if (hit == Hit.Fold) Fold(!_narrow);
        else if (hit == Hit.Search) Fold(false, () => Search.Box.Focus());
        else if (hit == Hit.Item) { Selected = i; Picked?.Invoke(i); }
    }

    // ---------- painting ----------

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        SettingsShell.Paint(g, Parent?.ClientSize ?? Size);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        float k = Ease(_k), text = Math.Clamp(1 - k * 1.7f, 0, 1), x = X0;
        static Color White(float a) => Color.FromArgb((int)(255 * Math.Clamp(a, 0, 1)), 255, 255, 255);
        void Fill(RectangleF r, float a)
        {
            using var p = Ui.Round(r, r.Height / 2);
            using var b = new SolidBrush(White(a));
            g.FillPath(b, p);
        }
        void Icon(string name, float cx, float cy, int size, float a)
        {
            int px = Dpi.S(size);
            g.DrawImage(UiIcons.Get(name, px, White((int)(a * 10) / 10f)), (int)Math.Round(cx - px / 2f), (int)Math.Round(cy - px / 2f), px, px);
        }
        void Words(string s, Font f, float tx, float cy, float a, float w)
        {
            if (a <= 0.01f || w < 8) return;
            using var b = new SolidBrush(White(a));
            using var sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.None };
            g.DrawString(s, f, b, new RectangleF(tx, cy - f.Height, w, f.Height * 2), sf);
        }

        // cacad.
        var logo = new RectangleF(x, Dpi.F(16), PillH, PillH);
        if (Logo((int)Math.Round(PillH)) is { } mark) g.DrawImage(mark, (int)Math.Round(logo.X), (int)Math.Round(logo.Y), mark.Width, mark.Height);
        Words("cacad", _name, logo.Right + Dpi.F(10), logo.Y + Dpi.F(11), text, Dpi.F(90));
        Words(Updater.CurrentText, _small, logo.Right + Dpi.F(10.5f), logo.Y + Dpi.F(27), text * 0.7f, Dpi.F(90));

        // The arrow.
        var fold = FoldR;
        float fa = _narrow ? Math.Clamp(k * 2 - 1, 0, 1) : Math.Clamp(1 - k * 2, 0, 1);
        if (fa > 0.01f)
        {
            Fill(fold, (0.2f + 0.16f * _btn) * fa);
            Icon(_narrow ? "chevron-right" : "chevron-left", fold.X + fold.Width / 2 + (_narrow ? 1 : -1) * Dpi.F(0.5f), fold.Y + fold.Height / 2, 15, fa);
        }

        // Search, while its box is away.
        if (!Search.Visible)
        {
            var s = SearchR;
            using (var p = Ui.Round(s, s.Height / 2)) using (var b = new SolidBrush(PillButton.Mix(Search.Fill, Color.White, 0.14f * _find))) g.FillPath(b, p);
            Icon("search", s.X + PillH / 2, s.Y + PillH / 2, 16, 0.9f);
            Words("Search settings", _small, s.X + Dpi.F(38), s.Y + s.Height / 2, text * 0.6f, s.Right - s.X - Dpi.F(44));
        }

        // The pages: light pills first, then the black one over them.
        for (int i = 0; i < _items.Length; i++)
        {
            var r = Item(i);
            Fill(r, 0.07f + 0.09f * _hover[i]);
            Fill(new RectangleF(r.X, r.Y, PillH, PillH), 0.05f + 0.05f * _hover[i]);
        }
        using (var tab = Tab(First + _y * Step))
        using (var black = new SolidBrush(Ui.Bg)) g.FillPath(black, tab);
        for (int i = 0; i < _items.Length; i++)
        {
            var r = Item(i);
            float on = Math.Clamp(1 - Math.Abs(_y - i), 0, 1), a = 0.82f + 0.18f * Math.Max(on, _hover[i]);
            if (on > 0.01f) Fill(RectangleF.Inflate(new RectangleF(r.X, r.Y, PillH, PillH), -Dpi.F(3), -Dpi.F(3)), 0.14f * on);
            Icon(_items[i].Icon, r.X + PillH / 2, r.Y + PillH / 2, 17, a);
            Words(_items[i].Name, _bold, r.X + Dpi.F(43), r.Y + r.Height / 2, a * text, r.Right - r.X - Dpi.F(47));
        }
        Words("Changes apply right away", _small, x + Dpi.F(3), Height - Dpi.F(28), text * 0.42f, Dpi.F(190));
    }

    private static readonly Dictionary<int, Bitmap> Logos = new();

    /// <summary>cacad's own icon, at exactly this many pixels.</summary>
    internal static Bitmap? Logo(int px)
    {
        if (Logos.TryGetValue(px, out var made)) return made;
        try
        {
            using var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("cacad.ico")!;
            var ico = new byte[s.Length];
            s.ReadExactly(ico);
            // The last picture in it is the biggest (256 px, a PNG).
            int at = 6 + 16 * (BitConverter.ToUInt16(ico, 4) - 1);
            using var big = SKImage.FromEncodedData(ico.AsSpan(BitConverter.ToInt32(ico, at + 12), BitConverter.ToInt32(ico, at + 8)));
            using var small = new SKBitmap(px, px, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var c = new SKCanvas(small))
            {
                c.Clear(SKColors.Transparent);
                c.DrawImage(big, SKRect.Create(0, 0, px, px), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }
            using var view = new Bitmap(px, px, small.RowBytes, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, small.GetPixels());
            return Logos[px] = new Bitmap(view);
        }
        catch { return null; }
    }

    /// <summary>The chosen page's pill, open to the sheet on its right.</summary>
    private GraphicsPath Tab(float y)
    {
        float h = PillH, sheet = Dpi.S(SettingsShell.SheetX), f = Dpi.F(13), x = X0, end = Width + 2;
        var p = new GraphicsPath();
        p.AddArc(sheet - 2 * f, y - 2 * f, 2 * f, 2 * f, 0, 90);       // out of the sheet, down and to the left
        p.AddArc(x, y, h, h, 270, -180);                               // round the pill's end
        p.AddArc(sheet - 2 * f, y + h, 2 * f, 2 * f, 270, 90);         // and back into it
        p.AddLine(end, y + h + f, end, y - f);
        p.CloseFigure();
        return p;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _tips.Dispose(); _bold.Dispose(); _name.Dispose(); _small.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>What surrounds the settings window: the clear frame, the shadow, and the panel's own edge drawn smooth (a
/// window's edge can only be cut in whole pixels, so the window sits a pixel inside this).</summary>
internal sealed class SettingsFrame : Overlay
{
    private const int Shade = 44;
    private Rectangle _at;
    private float _alpha = -1;

    public SettingsFrame() : base("cacad settings frame", clickThrough: true, topMost: false) { }

    /// <summary>Puts it round <paramref name="panel"/> (screen pixels), right behind <paramref name="owner"/>.</summary>
    public void Follow(Rectangle panel, IntPtr owner, float alpha)
    {
        After = owner;
        int m = Dpi.S(Shade);
        var r = Rectangle.Inflate(panel, m, m);
        if (Visible && r.Size == _at.Size) { if (r != _at || alpha != _alpha) Shift(r, alpha); else Shift(r, null); }
        else { Alpha = alpha; Present(r, c => Stretch(c, r.Width, r.Height)); }
        _at = r;
        _alpha = alpha;
    }

    private SKImage? _wide;

    /// <summary>The frame at any width, from one picture of it: its left half and its right half (between them it's the
    /// same all along), so it keeps up while the sidebar folds.</summary>
    private void Stretch(SKCanvas c, int w, int h)
    {
        if (_wide == null || _wide.Height != h || _wide.Width < w)
        {
            _wide?.Dispose();
            using var s = SKSurface.Create(new SKImageInfo(w + Dpi.S(200), h, SKColorType.Bgra8888, SKAlphaType.Premul));
            s.Canvas.Clear(SKColors.Transparent);
            Draw(s.Canvas, w + Dpi.S(200), h);
            _wide = s.Snapshot();
        }
        int half = w / 2;
        using var p = new SKPaint { BlendMode = SKBlendMode.Src };
        c.DrawImage(_wide, SKRect.Create(0, 0, half, h), SKRect.Create(0, 0, half, h), new SKSamplingOptions(SKFilterMode.Nearest), p);
        c.DrawImage(_wide, SKRect.Create(_wide.Width - (w - half), 0, w - half, h), SKRect.Create(half, 0, w - half, h), new SKSamplingOptions(SKFilterMode.Nearest), p);
    }

    protected override void Dispose(bool disposing)
    {
        _wide?.Dispose();
        _wide = null;
        base.Dispose(disposing);
    }

    internal static void Draw(SKCanvas c, int w, int h)
    {
        float m = Dpi.S(Shade), rad = Dpi.F(SettingsShell.Radius);
        var panel = new SKRect(m, m, w - m, h - m);
        using var edge = new SKRoundRect(panel, rad);
        c.Save();
        c.ClipRoundRect(edge, SKClipOperation.Difference, true);
        using (var p = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(130), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Dpi.F(13)) })
            c.DrawRoundRect(SKRect.Create(panel.Left, panel.Top + Dpi.F(8), panel.Width, panel.Height), rad, rad, p);
        c.Restore();
        using (var p = new SKPaint { IsAntialias = true, Shader = SettingsShell.Shader(panel.Top, panel.Bottom) }) c.DrawRoundRect(panel, rad, rad, p);
    }
}
