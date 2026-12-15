namespace Cacad;

/// <summary>The text box for chatting with the companion, laid exactly over the field drawn in the Chat tab (the
/// island itself never takes the keyboard). Enter sends and keeps it open for the next message; Esc, or clicking
/// anywhere else, puts it away.</summary>
internal sealed class ChatInput : Form
{
    private readonly TextBox _box;
    private readonly Label _hint;
    private readonly Action<string> _send;
    private static readonly Color Fill = Color.FromArgb(38, 38, 44);
    /// <summary>Full chat: stays open when you click elsewhere; Esc runs this instead of just closing.</summary>
    private readonly Action? _escape;
    /// <summary>A picture pasted with Ctrl+V (from the clipboard, or a picture file copied in Explorer).</summary>
    public Action<Image>? Pasted { get; set; }
    /// <summary>Whether Enter may send with no text (a picture is attached).</summary>
    public Func<bool>? AllowEmpty { get; set; }

    public ChatInput(Rectangle screen, string placeholder, Action<string> send, Action? escape = null)
    {
        _send = send;
        _escape = escape;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        BackColor = Fill;
        Bounds = screen;
        Text = "Chat";

        float scale = DeviceDpi / 96f;
        _box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Fill, ForeColor = Ui.Text, Font = Ui.Font(10.5f), MaxLength = 1000 };
        int bh = _box.PreferredHeight, x = (int)(10 * scale);
        _box.SetBounds(x, (Height - bh) / 2, Width - x - (int)(4 * scale), bh);
        _hint = new Label { Text = placeholder, ForeColor = Color.FromArgb(120, 120, 128), BackColor = Fill, Font = Ui.Font(10.5f), AutoSize = false, AutoEllipsis = true, Cursor = Cursors.IBeam };
        _hint.SetBounds(_box.Left, _box.Top, _box.Width, bh);
        _hint.Click += (_, _) => _box.Focus();
        _box.TextChanged += (_, _) => _hint.Visible = _box.TextLength == 0;
        Controls.Add(_hint);
        Controls.Add(_box);
        _hint.BringToFront();

        // Rounded ends, like the field under it.
        using (var path = Ui.Round(new RectangleF(0, 0, Width, Height), Height / 2f)) Region = new Region(path);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                string t = _box.Text.Trim();
                if (t.Length == 0 && AllowEmpty?.Invoke() != true) return;
                _box.Clear();
                _send(t);
            }
            else if (e.KeyCode == Keys.V && e.Control && Pasted != null && PastedImage() is { } img)
            {
                e.SuppressKeyPress = true;
                Pasted(img);
            }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; if (_escape != null) _escape(); else Close(); }
        };
        if (_escape == null) Deactivate += (_, _) => BeginInvoke(Close);
        Shown += (_, _) => _box.Focus();
    }

    /// <summary>What's typed and not sent yet.</summary>
    public string Typed => _box.Text.Trim();

    public new void Focus() { Activate(); _box.Focus(); }

    /// <summary>Puts text in the box (to edit a message), with the cursor at the end.</summary>
    public void SetText(string text)
    {
        _box.Text = text;
        _box.SelectionStart = _box.TextLength;
        Focus();
    }

    private static Image? PastedImage()
    {
        try
        {
            if (Clipboard.ContainsImage()) return Clipboard.GetImage();
            if (Clipboard.ContainsFileDropList())
                foreach (string? f in Clipboard.GetFileDropList())
                    if (f != null && System.Text.RegularExpressions.Regex.IsMatch(f, @"\.(png|jpe?g|bmp|gif|webp)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        using (var src = Image.FromFile(f)) return new Bitmap(src);
        }
        catch { }
        return null;
    }

    /// <summary>Follows the field when the card moves or grows.</summary>
    public void Place(Rectangle screen)
    {
        if (Bounds == screen) return;
        Bounds = screen;
        float scale = DeviceDpi / 96f;
        int bh = _box.PreferredHeight, x = (int)(12 * scale);
        _box.SetBounds(x, (Height - bh) / 2, Width - x - (int)(4 * scale), bh);
        _hint.SetBounds(_box.Left, _box.Top, _box.Width, bh);
        using (var path = Ui.Round(new RectangleF(0, 0, Width, Height), Height / 2f)) Region = new Region(path);
        BringToFront();
    }
}
