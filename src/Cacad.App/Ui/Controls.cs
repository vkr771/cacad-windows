using System.Drawing.Drawing2D;

namespace Cacad;

/// <summary>Colours and helpers for the dark WinForms surfaces (settings, dialogs).</summary>
internal static class Ui
{
    public static readonly Color Bg = Color.FromArgb(0, 0, 0);
    public static readonly Color Card = Color.FromArgb(19, 20, 23);
    public static readonly Color Line = Color.FromArgb(44, 44, 49);
    public static readonly Color Text = Color.FromArgb(239, 237, 232);
    public static readonly Color Dim = Color.FromArgb(150, 150, 158);
    public static readonly Color Knob = Color.FromArgb(58, 58, 64);
    public static readonly Color Accent = Color.FromArgb(239, 237, 232);
    public static readonly Color Blue = Color.FromArgb(46, 144, 226);      // the settings window's accent

    public static Font Font(float size, FontStyle style = FontStyle.Regular)
        => Fonts.UiFont(size, style) ?? new Font("Segoe UI", size, style);

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void DarkTitleBar(IntPtr hwnd)
    {
        int on = 1;
        Native.DwmSetWindowAttribute(hwnd, 20, ref on, 4);   // DWMWA_USE_IMMERSIVE_DARK_MODE
        int round = 2;
        Native.DwmSetWindowAttribute(hwnd, 33, ref round, 4); // DWMWA_WINDOW_CORNER_PREFERENCE (Win 11)
    }
}

/// <summary>A row of pill buttons, one selected. Wraps onto more lines when narrow.</summary>
internal sealed class Segmented : Control
{
    private readonly (string value, string label)[] _items;
    private readonly List<RectangleF> _rects = new();
    private int _hover = -1;
    private RectangleF _pill;
    private bool _pillSet;
    public string Value { get; private set; }
    public event Action<string>? Changed;

    private void Slide() => UiAnim.Run(() =>
    {
        int i = Array.FindIndex(_items, it => it.value == Value);
        if (i < 0 || i >= _rects.Count) return false;
        var t = _rects[i];
        float x = _pill.X, y = _pill.Y, w = _pill.Width, h = _pill.Height;
        bool m = UiAnim.Ease(ref x, t.X, 16) | UiAnim.Ease(ref y, t.Y, 16) | UiAnim.Ease(ref w, t.Width, 16) | UiAnim.Ease(ref h, t.Height, 16);
        _pill = new RectangleF(x, y, w, h);
        Invalidate();
        return m;
    });

    public Segmented(IEnumerable<(string, string)> items, string value)
    {
        _items = items.ToArray();
        Value = value;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Font = Ui.Font(9f);
        Cursor = Cursors.Hand;
        BackColor = Color.Transparent;
    }

    public void SetValue(string v) { Value = v; Slide(); }

    /// <summary>Only as wide as its buttons, when they fit on one line, so they end where the row does.</summary>
    public Segmented Snug()
    {
        float w = _items.Sum(i => TextRenderer.MeasureText(i.label, Font).Width + Dpi.F(22)) + Dpi.F(4) * (_items.Length - 1);
        if (w < Width) Width = (int)Math.Ceiling(w) + 1;
        return this;
    }

    private void Measure(Graphics g)
    {
        _rects.Clear();
        float x = 0, y = 0, h = Dpi.F(30), gap = Dpi.F(4);
        foreach (var (_, label) in _items)
        {
            float w = TextRenderer.MeasureText(label, Font).Width + Dpi.F(22);
            if (x > 0 && x + w > Width) { x = 0; y += h + gap; }
            _rects.Add(new RectangleF(x, y, w, h));
            x += w + gap;
        }
        int needed = (int)Math.Ceiling(y + h) + 1;
        if (Height != needed) Height = needed;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        Measure(g);
        for (int i = 0; i < _items.Length; i++)
        {
            using var path = Ui.Round(_rects[i], _rects[i].Height / 2);
            using var b = new SolidBrush(i == _hover ? Color.FromArgb(50, 50, 56) : Color.FromArgb(36, 36, 40));
            g.FillPath(b, path);
        }
        int sel = Array.FindIndex(_items, it => it.value == Value);
        if (sel >= 0)
        {
            if (!_pillSet) { _pill = _rects[sel]; _pillSet = true; }
            using var path = Ui.Round(_pill, _pill.Height / 2);
            using var b = new SolidBrush(Ui.Accent);
            g.FillPath(b, path);
        }
        for (int i = 0; i < _items.Length; i++)
        {
            // Text turns dark where the white pill sits under it.
            var r = _rects[i];
            float cover = Math.Clamp((Math.Min(r.Right, _pill.Right) - Math.Max(r.Left, _pill.Left)) / r.Width, 0, 1) * (Math.Abs(r.Y - _pill.Y) < 2 ? 1 : 0);
            TextRenderer.DrawText(g, _items[i].label, Font, Rectangle.Round(r), PillButton.Mix(Ui.Text, Color.FromArgb(14, 14, 16), cover),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = _rects.FindIndex(r => r.Contains(e.Location));
        if (h != _hover) { _hover = h; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        int i = _rects.FindIndex(r => r.Contains(e.Location));
        if (i < 0 || _items[i].value == Value) return;
        Value = _items[i].value;
        Slide();
        Changed?.Invoke(Value);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        using var g = CreateGraphics();
        Measure(g);
        _pillSet = false;
    }
}

internal sealed class Toggle : Control
{
    private bool _on;
    private float _k;
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 15 };
    public event Action<bool>? Changed;

    public Toggle(bool on)
    {
        _on = on;
        _k = on ? 1 : 0;
        Size = new Size(Dpi.S(44), Dpi.S(24));
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        _anim.Tick += (_, _) =>
        {
            float t = _on ? 1 : 0;
            _k += (t - _k) * 0.3f;
            if (Math.Abs(_k - t) < 0.01f) { _k = t; _anim.Stop(); }
            Invalidate();
        };
    }

    public bool On
    {
        get => _on;
        set { if (_on == value) return; _on = value; _anim.Start(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (var path = Ui.Round(r, r.Height / 2))
        {
            using var track = new SolidBrush(PillButton.Mix(Ui.Knob, Ui.Blue, _k));
            g.FillPath(track, path);
        }
        // The knob stretches a little mid-travel, like a drop of liquid.
        float pad = Dpi.F(3), d = Height - pad * 2, stretch = (1 - Math.Abs(_k * 2 - 1)) * Dpi.F(6);
        float x = pad + (Width - pad * 2 - d - stretch) * _k;
        using (var shadow = new SolidBrush(Color.FromArgb(50, 0, 0, 0)))
        using (var sp = Ui.Round(new RectangleF(x, pad + Dpi.F(1), d + stretch, d), d / 2)) g.FillPath(shadow, sp);
        using (var knob = new SolidBrush(Color.White))
        using (var kp = Ui.Round(new RectangleF(x, pad, d + stretch, d), d / 2)) g.FillPath(knob, kp);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        On = !On;
        Changed?.Invoke(_on);
    }
}

internal sealed class ValueSlider : Control
{
    private readonly int _min, _max, _step;
    private readonly Func<int, string> _format;
    private bool _drag;
    private float _hover;
    public int Value { get; private set; }
    public event Action<int>? Changed;

    public ValueSlider(int min, int max, int step, int value, Func<int, string> format)
    {
        _min = min; _max = max; _step = Math.Max(1, step); _format = format;
        Value = Math.Clamp(value, min, max);
        Size = new Size(Dpi.S(240), Dpi.S(28));
        Font = Ui.Font(8.5f);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
    }

    private RectangleF Track => new(Dpi.F(9), Height / 2f - Dpi.F(2), Width - Dpi.F(78), Dpi.F(4));

    private void Animate() => UiAnim.Run(() =>
    {
        bool inside = Visible && ClientRectangle.Contains(PointToClient(Cursor.Position));
        bool m = UiAnim.Ease(ref _hover, inside || _drag ? 1 : 0, 16);
        Invalidate();
        return m;
    });

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Animate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Animate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var t = Track;
        float k = (Value - _min) / (float)(_max - _min);
        using (var p = Ui.Round(t, t.Height / 2)) { using var b = new SolidBrush(Ui.Knob); g.FillPath(b, p); }
        using (var p = Ui.Round(new RectangleF(t.X, t.Y, Math.Max(t.Height, t.Width * k), t.Height), t.Height / 2)) { using var b = new SolidBrush(Ui.Blue); g.FillPath(b, p); }
        float cx = t.X + t.Width * k, rad = Dpi.F(7) + Dpi.F(2) * _hover;
        if (_hover > 0.01f) using (var halo = new SolidBrush(Color.FromArgb((int)(45 * _hover), Ui.Blue))) g.FillEllipse(halo, cx - rad - Dpi.F(5), Height / 2f - rad - Dpi.F(5), (rad + Dpi.F(5)) * 2, (rad + Dpi.F(5)) * 2);
        using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, cx - rad, Height / 2f - rad, rad * 2, rad * 2);
        TextRenderer.DrawText(g, _format(Value), Font, new Rectangle((int)t.Right + Dpi.S(10), 0, Width - (int)t.Right - Dpi.S(10), Height), PillButton.Mix(Ui.Dim, Ui.Text, _hover),
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }

    private void SetFrom(int x)
    {
        var t = Track;
        float k = Math.Clamp((x - t.X) / t.Width, 0, 1);
        int v = _min + (int)Math.Round(k * (_max - _min) / _step) * _step;
        v = Math.Clamp(v, _min, _max);
        if (v == Value) return;
        Value = v;
        Invalidate();
        Changed?.Invoke(v);
    }

    protected override void OnMouseDown(MouseEventArgs e) { _drag = true; SetFrom(e.X); Animate(); }
    protected override void OnMouseMove(MouseEventArgs e) { if (_drag) SetFrom(e.X); }
    protected override void OnMouseUp(MouseEventArgs e) { _drag = false; Animate(); }
}

/// <summary>A dark multi-line editor for the Notes tab. Saves on close; Esc closes too.</summary>
internal sealed class NoteEditor : Form
{
    private readonly TextBox _box;

    private NoteEditor(string text)
    {
        Text = "cacad notes";
        BackColor = Ui.Bg;
        ForeColor = Ui.Text;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(520, 420);
        ShowInTaskbar = true;
        TopMost = true;
        KeyPreview = true;
        _box = new TextBox
        {
            Multiline = true,
            AcceptsReturn = true,
            AcceptsTab = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Ui.Card,
            ForeColor = Ui.Text,
            Font = Ui.Font(11f),
            Text = text,
        };
        var hint = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 26,
            Text = "  # heading     - [ ] checkbox     - bullet     ·  saves when you close (Esc)",
            ForeColor = Ui.Dim,
            BackColor = Ui.Bg,
            Font = Ui.Font(8.5f),
            TextAlign = ContentAlignment.MiddleLeft,
        };
        Controls.Add(_box);
        Controls.Add(hint);
        Padding = new Padding(10);
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ui.DarkTitleBar(Handle);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        _box.Focus();
        _box.SelectionStart = _box.TextLength;
    }

    public static string? Edit(string text)
    {
        using var f = new NoteEditor(text);
        f.ShowDialog();
        return f._box.Text;
    }
}
