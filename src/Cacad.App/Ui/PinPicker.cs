using System.Drawing.Drawing2D;
using System.Drawing.Text;
using SkiaSharp;

namespace Cacad;

/// <summary>"Pin an app": every app in the Start menu (desktop programs and Store apps), with a search box. Click
/// one to pin it to cacad's taskbar, or click a pinned one to unpin it.</summary>
internal sealed class PinPicker : Form
{
    private readonly CacadDock _dock;
    private readonly TextBox _search = new();
    private readonly ListBox _list = new();
    private List<ShellApps.Entry> _all = new();
    private readonly Dictionary<string, Bitmap?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private int _hot = -1;

    private static readonly Color Bg = Color.FromArgb(22, 22, 26), Row = Color.FromArgb(34, 34, 40), Text1 = Color.FromArgb(240, 240, 245),
        Text2 = Color.FromArgb(150, 150, 160), Accent = Color.FromArgb(120, 190, 255);

    public PinPicker(CacadDock dock)
    {
        _dock = dock;
        Text = "Pin an app";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(420, 560);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = MinimizeBox = false;
        BackColor = Bg;
        Font = new Font("Segoe UI", 10f);
        try { base.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        var header = new Label { Text = "Pick an app to pin it to cacad's taskbar. Pinned ones are ticked: click one to unpin it.",
            ForeColor = Text2, Dock = DockStyle.Top, Height = 62, Padding = new Padding(14, 12, 14, 0) };
        var box = new Panel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(14, 6, 14, 8), BackColor = Bg };
        _search.Dock = DockStyle.Fill;
        _search.BorderStyle = BorderStyle.FixedSingle;
        _search.BackColor = Row;
        _search.ForeColor = Text1;
        _search.Font = new Font("Segoe UI", 11f);
        _search.PlaceholderText = "Search apps";
        _search.TextChanged += (_, _) => Filter();
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Down && _list.Items.Count > 0) { _list.Focus(); _list.SelectedIndex = 0; e.Handled = true; }
            else if (e.KeyCode == Keys.Enter && _list.Items.Count > 0) { Toggle(0); e.Handled = e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) Close();
        };
        box.Controls.Add(_search);

        _list.Dock = DockStyle.Fill;
        _list.BorderStyle = BorderStyle.None;
        _list.BackColor = Bg;
        _list.DrawMode = DrawMode.OwnerDrawFixed;
        _list.ItemHeight = LogicalToDeviceUnits(44);
        _list.IntegralHeight = false;
        _list.DrawItem += DrawRow;
        _list.MouseMove += (_, e) => { int i = _list.IndexFromPoint(e.Location); if (i != _hot) { _hot = i; _list.Invalidate(); } };
        _list.MouseLeave += (_, _) => { _hot = -1; _list.Invalidate(); };
        _list.MouseClick += (_, e) => { int i = _list.IndexFromPoint(e.Location); if (i >= 0) Toggle(i); };
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && _list.SelectedIndex >= 0) Toggle(_list.SelectedIndex); else if (e.KeyCode == Keys.Escape) Close(); };
        var listPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 8, 8), BackColor = Bg };
        listPad.Controls.Add(_list);

        Controls.Add(listPad);
        Controls.Add(box);
        Controls.Add(header);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ui.DarkTitleBar(Handle);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _search.Focus();
        Cursor = Cursors.AppStarting;
        BeginInvoke(() =>
        {
            _all = ShellApps.All();
            Cursor = Cursors.Default;
            Filter();
        });
    }

    private void Filter()
    {
        string q = _search.Text.Trim();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var a in _all)
            if (q.Length == 0 || a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)) _list.Items.Add(a);
        _list.EndUpdate();
        _hot = -1;
    }

    private void Toggle(int i)
    {
        if (i < 0 || i >= _list.Items.Count || _list.Items[i] is not ShellApps.Entry a) return;
        if (_dock.IsPinned(a.Path)) _dock.Unpin(a.Path); else _dock.Pin(a.Path);
        _list.Invalidate();
    }

    private void DrawRow(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || _list.Items[e.Index] is not ShellApps.Entry a) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var r = e.Bounds;
        using (var bg = new SolidBrush(Bg)) g.FillRectangle(bg, r);
        bool pinned = _dock.IsPinned(a.Path);
        if (e.Index == _hot || (e.State & DrawItemState.Selected) != 0)
        {
            var rr = Rectangle.Inflate(r, -2, -2);
            using var path = Ui.Round(rr, LogicalToDeviceUnits(10));
            using var hb = new SolidBrush(Row);
            g.FillPath(hb, path);
        }
        int icon = LogicalToDeviceUnits(28), pad = LogicalToDeviceUnits(12);
        if (AppIcon(a) is { } bmp) g.DrawImage(bmp, r.Left + pad, r.Top + (r.Height - icon) / 2, icon, icon);
        var textR = new Rectangle(r.Left + pad * 2 + icon, r.Top, r.Width - pad * 4 - icon * 2, r.Height);
        TextRenderer.DrawText(g, a.Name, _list.Font, textR, Text1, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (pinned)
        {
            int cs = LogicalToDeviceUnits(20);
            var cr = new Rectangle(r.Right - pad - cs, r.Top + (r.Height - cs) / 2, cs, cs);
            using var cb = new SolidBrush(Accent);
            g.FillEllipse(cb, cr);
            using var pen = new Pen(Color.FromArgb(20, 20, 24), LogicalToDeviceUnits(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(pen, new[] { new PointF(cr.Left + cs * 0.28f, cr.Top + cs * 0.52f), new PointF(cr.Left + cs * 0.44f, cr.Top + cs * 0.68f), new PointF(cr.Left + cs * 0.73f, cr.Top + cs * 0.34f) });
        }
    }

    private Bitmap? AppIcon(ShellApps.Entry a)
    {
        if (_icons.TryGetValue(a.Id, out var b)) return b;
        b = null;
        try
        {
            if (AppIcons.Get(a.Path, 64) is { } img)
            {
                using var data = img.Encode(SKEncodedImageFormat.Png, 100);
                using var ms = new MemoryStream(data.ToArray());
                b = new Bitmap(ms);
            }
        }
        catch { }
        return _icons[a.Id] = b;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var b in _icons.Values) b?.Dispose();
        base.Dispose(disposing);
        // Every app's icon was loaded for the list: only the bar's own are still needed.
        if (disposing) CacadDock.LetGo(icons: true);
    }
}
