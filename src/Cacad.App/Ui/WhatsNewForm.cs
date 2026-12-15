using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Cacad;

/// <summary>The "what's new" window: opens by itself once after cacad is updated, and from Settings › About any time.
/// Made like the settings window: cacad's name on blue glass, and on the black sheet a card for each new thing. Which
/// notes the user has seen is kept in <see cref="SettingsStore.SeenNotes"/>; bump <see cref="Id"/> with each new list.</summary>
internal sealed class WhatsNewForm : Form
{
    /// <summary>The notes' id. Change it whenever <see cref="Notes"/> changes, so the window shows again.</summary>
    public const string Id = "2026-12-v140";

    private static readonly (string Icon, string Title, string[] Lines)[] Notes =
    {
        ("message-circle", "Chat with your companion", new[]
        {
            "The new Chat tab. It answers in character, remembers a little, and puts prices, weather, places and recipes on picture cards.",
            "It can open apps, websites and Windows settings for you, set timers and take notes. Needs your own free Gemini key: add it in Settings, under Companion.",
        }),
        ("mic", "Talk instead of typing", new[]
        {
            "Hold the mic, speak and let go to send. Your words appear as you say them, and the sound is never saved.",
        }),
        ("heart", "A livelier companion", new[]
        {
            "It dances to the beat of your music, plays fetch, eats snacks and calls you by name.",
            "Pick it up and fling it, tickle it, or double-click for a high five.",
        }),
        ("scissors", "New outfits and pixel art", new[]
        {
            "Traditional Chinese, ninja and Christmas outfits. The Pixel style is drawn all over again.",
        }),
        ("upload", "Drag and drop", new[]
        {
            "Drop pictures on the island and they're saved in the best quality it can find. Files go on the shelf, and text is copied.",
        }),
        ("gauge", "One engine, two modes", new[]
        {
            "CX2 replaces both old engines. Performance is the smoothest; Balanced is made for PCs with little memory, even 2 GB.",
            "The taskbar and cursor skins are lighter too, and cacad clears its own cache.",
        }),
        ("settings", "New Settings", new[]
        {
            "Blue glass and black, with a sidebar that folds away and much smoother scrolling.",
            "Surfaces show how they really look. Hover one to see it move.",
        }),
    };

    private const int WinW = 760, WinH = 560, PageW = WinW - SettingsShell.SheetX - SettingsShell.Rim - 8, Pad = 24, Top0 = 14;
    private static WhatsNewForm? _open;

    private readonly PillButton _ok;
    private readonly ScrollPage _page;
    private readonly Font _title = Ui.Font(20f, FontStyle.Bold), _text = Ui.Font(9.5f);
    private SettingsFrame? _frame;
    private bool _surrounding, _closing;

    public WhatsNewForm()
    {
        Text = "What's new in cacad";
        BackColor = Ui.Bg;
        ForeColor = Ui.Text;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        TopMost = true;
        DoubleBuffered = true;
        ClientSize = new Size(Dpi.S(WinW), Dpi.S(WinH));
        try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        _ok = new PillButton("Got it", SettingsShell.SheetX - 40) { Primary = true };
        _ok.Location = new Point(Dpi.S(20), ClientSize.Height - Dpi.S(24) - _ok.Height);
        _ok.Click += (_, _) => Close();

        var host = new Panel { BackColor = Ui.Bg, Padding = new Padding(0, Dpi.S(Top0), 0, 0) };
        host.Bounds = new Rectangle(Dpi.S(SettingsShell.SheetX + 4), Dpi.S(SettingsShell.Rim + 2), Dpi.S(PageW), ClientSize.Height - Dpi.S(SettingsShell.Rim + 2) * 2);
        int round = Dpi.S((SettingsShell.SheetRadius - 2) * 2);
        IntPtr rgn = Native.CreateRoundRectRgn(0, 0, host.Width + 1, host.Height + 1, round, round);   // inside the sheet's round corners
        host.Region = Region.FromHrgn(rgn);
        DeleteObject(rgn);

        _page = new ScrollPage { Size = host.Size, Dock = DockStyle.Fill };
        int y = Dpi.S(2);
        foreach (var (icon, title, lines) in Notes)
        {
            var card = new NoteCard(icon, title, lines, host.Width - Dpi.S(Pad * 2)) { Location = new Point(Dpi.S(Pad), y) };
            _page.Inner.Controls.Add(card);
            Drag(card);
            y = card.Bottom + Dpi.S(12);
        }
        _page.Inner.Height = y + Dpi.S(12);

        host.Controls.Add(_page);
        Controls.Add(host);
        Controls.Add(_ok);
        Drag(this); Drag(host); Drag(_page.Inner);
    }

    private void Drag(Control c) => c.MouseDown += (_, e) =>
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);   // WM_NCLBUTTONDOWN on the caption
    };

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        switch (key)
        {
            case Keys.Escape or Keys.Enter or Keys.Space: Close(); return true;
            case Keys.Down: _page.By(Dpi.F(70)); return true;
            case Keys.Up: _page.By(-Dpi.F(70)); return true;
            case Keys.PageDown: _page.By(_page.Height * 0.85f); return true;
            case Keys.PageUp: _page.By(-_page.Height * 0.85f); return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }

    // ---------- the window ----------

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ui.DarkTitleBar(Handle);
        // A pixel inside the panel all round: the frame behind draws the edge itself, smoothly.
        int d = Dpi.S(SettingsShell.Radius * 2);
        IntPtr h = Native.CreateRoundRectRgn(1, 1, Width, Height, d, d);
        Region = Region.FromHrgn(h);
        DeleteObject(h);
    }

    /// <summary>Opens it (or brings it forward): it fades in while rising a little into place, as Settings does.</summary>
    public static void Open()
    {
        if (_open is { IsDisposed: false } f) { f.Activate(); return; }
        _open = f = new WhatsNewForm { Opacity = 0 };
        f.Show();
        int home = f.Top;
        f.Top = home + Dpi.S(22);
        f.Activate();
        f._ok.Focus();
        f._page.Kick();   // shows its scrollbar for a moment: there is more below
        var start = DateTime.UtcNow;
        UiAnim.Run(() =>
        {
            if (f._closing || f.IsDisposed) return false;
            float k = (float)Math.Min(1, (DateTime.UtcNow - start).TotalSeconds / 0.32);
            f.Opacity = Math.Min(1, k * 1.8);
            f.Top = home + (int)Math.Round(Dpi.S(22) * (1 - UiAnim.OutCubic(k)));
            f.Surround();
            return k < 1;
        });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason != CloseReason.UserClosing || (_closing && Opacity <= 0)) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        var start = DateTime.UtcNow;
        int from = Top;
        UiAnim.Run(() =>
        {
            if (IsDisposed) return false;
            float k = (float)Math.Min(1, (DateTime.UtcNow - start).TotalSeconds / 0.16);
            Opacity = 1 - k;
            Top = from + (int)(Dpi.S(10) * k);
            Surround();
            if (k < 1) return true;
            Close();
            return false;
        });
    }

    private void Surround()
    {
        if (!IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized) { _frame?.Hide(); return; }
        _frame ??= new SettingsFrame();
        _frame.Follow(Bounds, Handle, (float)Opacity);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x020A) { _page.Wheel(m); return; }   // the wheel over the glass scrolls the notes as well
        base.WndProc(ref m);
        if (m.Msg == 0x47 && !_surrounding)   // WM_WINDOWPOSCHANGED: moved, or brought forward
        {
            _surrounding = true;
            try { Surround(); } finally { _surrounding = false; }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _frame?.Dispose();
            _title.Dispose();
            _text.Dispose();
            if (_open == this) _open = null;
        }
        base.Dispose(disposing);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        SettingsShell.Paint(g, ClientSize);
        g.PixelOffsetMode = PixelOffsetMode.Default;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        int x = Dpi.S(22), y = Dpi.S(30), w = Dpi.S(SettingsShell.SheetX - 36);
        if (SideBar.Logo(Dpi.S(64)) is { } logo) g.DrawImage(logo, x, y, logo.Width, logo.Height);
        y += Dpi.S(64 + 20);
        void Words(string s, Font f, int alpha)
        {
            using var b = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255));
            g.DrawString(s, f, b, new RectangleF(x, y, w, Dpi.S(200)), StringFormat.GenericTypographic);
            y += (int)Math.Ceiling(g.MeasureString(s, f, w, StringFormat.GenericTypographic).Height);
        }
        Words("What's new", _title, 255);
        y += Dpi.S(4);
        Words($"cacad {Updater.CurrentText}", _text, 190);
        y += Dpi.S(18);
        Words("This is a big one. Here's what the update brings.", _text, 225);
    }

    /// <summary>Shows the window if these notes haven't been seen yet, and marks them seen.</summary>
    public static void ShowIfNew(SettingsStore s)
    {
        if (s.SeenNotes == Id) return;
        s.SeenNotes = Id;
        s.Save();
        Open();
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
}

/// <summary>One new thing: its icon on a disc of the blue glass, its name, and a line or two about it.</summary>
internal sealed class NoteCard : Control
{
    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
    private readonly string _icon, _title;
    private readonly string[] _lines;
    private readonly Font _bold = Ui.Font(11f, FontStyle.Bold), _body = Ui.Font(9.25f);

    public NoteCard(string icon, string title, string[] lines, int width)
    {
        _icon = icon; _title = title; _lines = lines;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Ui.Bg;
        Width = width;
        Height = Arrange(null);
    }

    /// <summary>Lays it out (drawing when <paramref name="g"/> is given) and returns the height it needs.</summary>
    private int Arrange(Graphics? g)
    {
        int pad = Dpi.S(18), disc = Dpi.S(38), x = pad + disc + Dpi.S(14), w = Width - x - pad, y = pad;
        if (g != null) TextRenderer.DrawText(g, _title, _bold, new Point(x, y), Ui.Text, TextFormatFlags.NoPadding);
        y += TextRenderer.MeasureText(_title, _bold, new Size(w, 999), Wrap).Height + Dpi.S(5);
        for (int i = 0; i < _lines.Length; i++)
        {
            int h = TextRenderer.MeasureText(_lines[i], _body, new Size(w, 999), Wrap).Height;
            if (g != null) TextRenderer.DrawText(g, _lines[i], _body, new Rectangle(x, y, w, h), Color.FromArgb(176, 176, 184), Wrap);
            y += h + (i < _lines.Length - 1 ? Dpi.S(6) : 0);
        }
        return Math.Max(y, pad + disc) + pad;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Ui.Round(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Dpi.F(16)))
        {
            using (var b = new SolidBrush(Ui.Card)) g.FillPath(b, path);
            using (var pen = new Pen(Color.FromArgb(34, 255, 255, 255))) g.DrawPath(pen, path);
        }
        int d = Dpi.S(38), at = Dpi.S(18), ip = Dpi.S(18);
        var disc = new Rectangle(at, at, d, d);
        using (var b = new LinearGradientBrush(Rectangle.Inflate(disc, 1, 1), SettingsShell.At(0), SettingsShell.At(0.5f), 90f)) g.FillEllipse(b, disc);
        g.DrawImage(UiIcons.Get(_icon, ip, Color.White), at + (d - ip) / 2, at + (d - ip) / 2, ip, ip);
        Arrange(g);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _bold.Dispose(); _body.Dispose(); }
        base.Dispose(disposing);
    }
}
