using System.Drawing.Drawing2D;

namespace Cacad;

/// <summary>The cursor skin picker: a tile per skin showing its arrow, link hand and busy ring (which spins while
/// you hover the tile), and a ring that glides to the one chosen. Windows' tile stands for your own cursors.</summary>
internal sealed class CursorGrid : Control
{
    private readonly (string Id, string Name)[] _skins = CursorSkins.All;
    private readonly List<RectangleF> _tiles = new();
    private readonly Dictionary<int, float> _hover = new();
    private readonly Dictionary<(string, int), Bitmap[]> _art = new();
    private readonly System.Windows.Forms.Timer _spin = new() { Interval = 66 };
    private RectangleF _ring;
    private bool _ringSet;
    private int _over = -1, _frame;
    public string Value { get; private set; }
    public event Action<string>? Changed;

    public CursorGrid(string value)
    {
        Value = value;
        Font = Ui.Font(8.25f);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
        _spin.Interval = CX2.Check(66, 133);
        _spin.Tick += (_, _) =>
        {
            _frame = (_frame + CX2.Check(1, 2)) % CursorSkins.SpinFrames;
            // Only the tile that spins.
            if (_over >= 0 && _over < _tiles.Count) Invalidate(Rectangle.Ceiling(_tiles[_over]));
        };
    }

    private void Forget(string skin)
    {
        foreach (var k in _art.Keys.Where(k => k.Item1 == skin && k.Item2 != 3).ToList())
        {
            foreach (var b in _art[k]) b.Dispose();
            _art.Remove(k);
        }
    }

    private void LayoutTiles()
    {
        _tiles.Clear();
        float gap = Dpi.F(10), min = Dpi.F(104), labelH = Dpi.F(20);
        int per = Math.Max(1, (int)((Width + gap) / (min + gap)));
        float m = Dpi.F(4);   // room for the ring round the outer ones
        float w = (Width - 2 * m - gap * (per - 1)) / per, h = Dpi.F(60);
        for (int i = 0; i < _skins.Length; i++)
            _tiles.Add(new RectangleF(m + i % per * (w + gap), m + i / per * (h + labelH + gap), w, h));
        int rows = (_skins.Length + per - 1) / per;
        int need = (int)Math.Ceiling(m + rows * (h + labelH + gap));
        if (Height != need) Height = need;
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutTiles(); _ringSet = false; }

    /// <summary>A skin's three previews at one frame of the spin (made once, then kept).</summary>
    private Bitmap[] Art(string skin, int frame)
    {
        if (_art.TryGetValue((skin, frame), out var a)) return a;
        a = CursorSkins.Preview(skin, Dpi.S(30), frame).Select(png => { using var ms = new MemoryStream(png); using var b = new Bitmap(ms); return new Bitmap(b); }).ToArray();
        _art[(skin, frame)] = a;
        return a;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (_tiles.Count != _skins.Length) LayoutTiles();
        for (int i = 0; i < _skins.Length; i++)
        {
            var (id, name) = _skins[i];
            var r = _tiles[i];
            if (!e.ClipRectangle.IntersectsWith(Rectangle.Inflate(Rectangle.Ceiling(r), Dpi.S(8), Dpi.S(24)))) continue;
            _hover.TryGetValue(i, out float hk);
            var rr = RectangleF.Inflate(r, -Dpi.F(2) * (1 - hk) + Dpi.F(0.5f) * hk, -Dpi.F(2) * (1 - hk) + Dpi.F(0.5f) * hk);
            // A light tile, so the black pointers read as they would on a window (Neon gets a dark one).
            bool dark = id is "neon";
            using (var path = Ui.Round(rr, Dpi.F(10)))
            using (var brush = new LinearGradientBrush(rr, dark ? Color.FromArgb(44, 40, 58) : Color.FromArgb(236, 238, 244),
                       dark ? Color.FromArgb(24, 22, 32) : Color.FromArgb(206, 210, 222), 35f))
            {
                g.FillPath(brush, path);
                using var pen = new Pen(Color.FromArgb(40, 255, 255, 255));
                g.DrawPath(pen, path);
            }
            if (id.Length == 0)
            {
                TextRenderer.DrawText(g, "Your own", Ui.Font(9f), Rectangle.Round(rr), Color.FromArgb(60, 64, 76),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            else
            {
                var art = Art(id, i == _over ? _frame : 3);
                float size = Dpi.F(30), step = Math.Min(Dpi.F(32), (rr.Width - Dpi.F(10)) / 3);
                float x0 = rr.X + (rr.Width - step * 3) / 2 + (step - size) / 2, y = rr.Y + (rr.Height - size) / 2;
                for (int k = 0; k < art.Length; k++) g.DrawImage(art[k], x0 + k * step, y, size, size);
            }
            bool on = id == Value;
            TextRenderer.DrawText(g, name, Font, new Rectangle((int)r.X - 4, (int)(r.Bottom + Dpi.F(3)), (int)r.Width + 8, Dpi.S(16)),
                on ? Ui.Text : Ui.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
        int sel = Array.FindIndex(_skins, s => s.Id == Value);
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
        for (int i = 0; i < _skins.Length; i++)
        {
            _hover.TryGetValue(i, out float v);
            moving |= UiAnim.Ease(ref v, i == _over ? 1 : 0, 16);
            _hover[i] = v;
        }
        int sel = Array.FindIndex(_skins, s => s.Id == Value);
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
        if (o == _over) return;
        // The spinning frames of the one just left won't be needed again soon.
        if (_over >= 0) Forget(_skins[_over].Id);
        _over = o;
        _spin.Enabled = o >= 0 && _skins[o].Id.Length > 0;
        Animate();
    }

    protected override void OnMouseLeave(EventArgs e) { if (_over >= 0) Forget(_skins[_over].Id); _over = -1; _spin.Enabled = false; Animate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        int i = _tiles.FindIndex(r => r.Contains(e.Location));
        if (i < 0 || _skins[i].Id == Value) return;
        Value = _skins[i].Id;
        Animate();
        Changed?.Invoke(Value);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _spin.Dispose();
            foreach (var a in _art.Values) foreach (var b in a) b.Dispose();
        }
        base.Dispose(disposing);
    }
}
