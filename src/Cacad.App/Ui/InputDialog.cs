using System.Drawing.Drawing2D;

namespace Cacad;

/// <summary>A one-line prompt (a timer, a to-do, a city, a calendar link…) in the settings window's style: a rounded
/// card that fades and rises into view, a field that rings violet while you type, and Cancel / Done. It opens
/// centred over the settings window when that is open, otherwise near the top of the screen under the island.</summary>
internal sealed class InputDialog : Form
{
    private readonly TextBox _box;
    private readonly Label _hint;
    private readonly Panel _field;
    private float _focus;
    private bool _closing;

    private const int W = 420, H = 176;

    private InputDialog(string title, string placeholder)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        BackColor = Ui.Card;
        ClientSize = new Size(Dpi.S(W), Dpi.S(H));
        Font = Ui.Font(9.5f);

        var heading = new Label { Text = title, Font = Ui.Font(12f, FontStyle.Bold), ForeColor = Ui.Text, AutoSize = true, BackColor = Color.Transparent, Location = new Point(Dpi.S(24), Dpi.S(20)) };

        // The field: a rounded box drawn by its panel, the text box borderless inside it, and our own hint.
        _field = new Panel { Bounds = new Rectangle(Dpi.S(22), Dpi.S(58), Dpi.S(W - 44), Dpi.S(42)), BackColor = Ui.Card };
        _field.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(Dpi.F(1), Dpi.F(1), _field.Width - Dpi.F(2), _field.Height - Dpi.F(2));
            using var path = Ui.Round(r, Dpi.F(11));
            using (var b = new SolidBrush(Color.FromArgb(40, 40, 46))) g.FillPath(b, path);
            using (var pen = new Pen(PillButton.Mix(Color.FromArgb(56, 56, 64), Ui.Violet, _focus), Dpi.F(1 + _focus))) g.DrawPath(pen, path);
        };
        _box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(40, 40, 46), ForeColor = Ui.Text, Font = Ui.Font(11f) };
        int bh = _box.PreferredHeight;
        _box.SetBounds(Dpi.S(14), (_field.Height - bh) / 2, _field.Width - Dpi.S(28), bh);
        _hint = new Label { Text = placeholder, ForeColor = Color.FromArgb(118, 118, 126), BackColor = Color.FromArgb(40, 40, 46), Font = Ui.Font(10f), AutoSize = false, AutoEllipsis = true, Cursor = Cursors.IBeam };
        _hint.SetBounds(_box.Left, _box.Top, _box.Width, bh);
        _hint.Click += (_, _) => _box.Focus();
        _box.TextChanged += (_, _) => _hint.Visible = _box.TextLength == 0;
        _box.GotFocus += (_, _) => Ring();
        _box.LostFocus += (_, _) => Ring();
        _field.Controls.Add(_hint);
        _field.Controls.Add(_box);
        _hint.BringToFront();
        _field.Click += (_, _) => _box.Focus();

        var keys = new Label { Text = "Enter to confirm · Esc to cancel", Font = Ui.Font(8.5f), ForeColor = Color.FromArgb(118, 118, 126), AutoSize = true, BackColor = Color.Transparent };
        var done = new PillButton("Done", 92) { Primary = true };
        var cancel = new PillButton("Cancel", 92);
        done.Location = new Point(ClientSize.Width - Dpi.S(22) - done.Width, Dpi.S(122));
        cancel.Location = new Point(done.Left - Dpi.S(8) - cancel.Width, done.Top);
        keys.Location = new Point(Dpi.S(24), done.Top + (done.Height - keys.PreferredHeight) / 2);
        done.Click += (_, _) => Finish(DialogResult.OK);
        cancel.Click += (_, _) => Finish(DialogResult.Cancel);

        Controls.AddRange(new Control[] { heading, _field, keys, cancel, done });
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { Finish(DialogResult.OK); e.SuppressKeyPress = true; }
            if (e.KeyCode == Keys.Escape) { Finish(DialogResult.Cancel); e.SuppressKeyPress = true; }
        };
        Deactivate += (_, _) => { if (!_closing && DialogResult == DialogResult.None) Finish(DialogResult.Cancel); };

        // Where: over the settings window if it's up, else under the island.
        var settings = SettingsForm.Instance;
        if (settings is { Visible: true, WindowState: not FormWindowState.Minimized })
            Location = new Point(settings.Left + (settings.Width - Width) / 2, settings.Top + (settings.Height - Height) / 2);
        else
        {
            var mon = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            Location = new Point(mon.Left + (mon.Width - Width) / 2, mon.Top + Dpi.S(200));
        }
    }

    private void Ring() => UiAnim.Run(() => { bool m = UiAnim.Ease(ref _focus, _box.Focused ? 1 : 0, 14); _field.Invalidate(); return m; });

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000;   // CS_DROPSHADOW
            cp.ExStyle |= 0x02000000;   // WS_EX_COMPOSITED
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ui.DarkTitleBar(Handle);
        int r = Dpi.S(18);
        Region = Region.FromHrgn(Native.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, r, r));
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        // A hairline round the card.
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Ui.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Dpi.F(9));
        using var pen = new Pen(Color.FromArgb(40, 255, 255, 255));
        g.DrawPath(pen, path);
    }

    /// <summary>Fade in while rising a little into place.</summary>
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        int home = Top;
        Opacity = 0;
        Top = home + Dpi.S(14);
        Activate();
        _box.Focus();
        var start = DateTime.UtcNow;
        UiAnim.Run(() =>
        {
            if (_closing || IsDisposed) return false;
            float k = (float)Math.Min(1, (DateTime.UtcNow - start).TotalSeconds / 0.24);
            Opacity = Math.Min(1, k * 1.7);
            Top = home + (int)Math.Round(Dpi.S(14) * (1 - UiAnim.OutCubic(k)));
            return k < 1;
        });
    }

    /// <summary>Fade out, then close with the answer.</summary>
    private void Finish(DialogResult result)
    {
        if (_closing) return;
        _closing = true;
        var start = DateTime.UtcNow;
        int from = Top;
        double op = Opacity;
        UiAnim.Run(() =>
        {
            if (IsDisposed) return false;
            float k = (float)Math.Min(1, (DateTime.UtcNow - start).TotalSeconds / 0.14);
            Opacity = op * (1 - k);
            Top = from + (int)(Dpi.S(6) * k);
            if (k < 1) return true;
            DialogResult = result;
            return false;
        });
    }

    /// <param name="theme">Kept for callers; the prompt now always uses the settings window's look.</param>
    public static string? Ask(string title, string placeholder, Theme theme)
    {
        using var d = new InputDialog(title, placeholder);
        return d.ShowDialog() == DialogResult.OK ? d._box.Text : null;
    }
}
