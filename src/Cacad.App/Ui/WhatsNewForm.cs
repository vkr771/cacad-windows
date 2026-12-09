using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Cacad;

/// <summary>The "what's new" window: pops up once after cacad is updated and lists what changed. Which notes the
/// user has seen is kept in <see cref="SettingsStore.SeenNotes"/>; bump <see cref="Id"/> with each new list.</summary>
internal sealed class WhatsNewForm : Form
{
    /// <summary>The notes' id. Change it whenever <see cref="Notes"/> changes, so the window shows again.</summary>
    public const string Id = "2026-12-v135";

    private static readonly (string Icon, string Title, string[] Lines)[] Notes =
    {
        ("phone", "Calls", new[]
        {
            "On a Zoom, Teams, WhatsApp, Discord or Meet call, the pill shows it, with mute, camera, open and hang-up buttons.",
        }),
        ("mic-vocal", "Lyric styles", new[]
        {
            "Ten ways to show lyrics: Glow, Sweep, Bounce, Typewriter, Matrix, Focus, Big word, Wave, Neon and Roll.",
            "Pick one in Settings, under Music. The whole Lyrics tab follows it.",
        }),
        ("cloud-sun", "Weather sky", new[]
        {
            "The weather card shows the sky as it is outside: sun or moon, clouds, rain, snow, lightning or fog.",
        }),
        ("hourglass", "Screen time and app limits", new[]
        {
            "See how long you spend in each app, by day, week or month, on the Widgets tab.",
            "Set a daily limit for an app and get a gentle nudge when it runs out. Nothing is ever closed or blocked.",
        }),
        ("cpu", "Game strip", new[]
        {
            "A small strip over full-screen games with CPU, graphics, memory, battery and the time.",
        }),
        ("zap", "Gestures", new[]
        {
            "Ctrl, Shift or Alt with scroll for volume, songs and brightness. Swipe the pill to change songs.",
            "Ctrl+click mutes, Shift+click takes a screenshot, Alt+click starts a focus session.",
        }),
        ("panel-bottom", "Taskbar", new[]
        {
            "Five new Matrix types: Board, Halftone, Dotfield, Paper and Modules.",
            "Pinned apps show their real icons straight away, and an open app no longer shows twice.",
        }),
        ("palette", "Surfaces and clocks", new[]
        {
            "New surfaces: Silk, Rain and Contour.",
            "New clock faces: Particles, Liquid and Eclipse.",
        }),
        ("mouse-pointer", "Cursor skins", new[]
        {
            "Seven more: Glass, Pixel, Dot matrix, Paper plane, Ink, Blueprint and Feather.",
        }),
        ("check", "Also", new[]
        {
            "A new cacad icon.",
        }),
    };

    private readonly PillButton _ok;
    private readonly int _pad = Dpi.S(28);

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
        KeyPreview = true;
        DoubleBuffered = true;
        try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }
        KeyDown += (_, e) => { if (e.KeyCode is Keys.Escape or Keys.Enter) Close(); };
        MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);   // drag by the window's body
        };

        int w = Dpi.S(520);
        ClientSize = new Size(w, Measure(w));
        _ok = new PillButton("Got it", 110) { Primary = true };
        _ok.Location = new Point(w - _pad - _ok.Width, ClientSize.Height - _pad - _ok.Height);
        _ok.Click += (_, _) => Close();
        Controls.Add(_ok);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.DarkTitleBar(Handle); }
    protected override void OnShown(EventArgs e) { base.OnShown(e); Activate(); _ok.Focus(); }

    private Font Head => Ui.Font(17f, FontStyle.Bold);
    private Font Sub => Ui.Font(9f);
    private Font Section => Ui.Font(10.5f, FontStyle.Bold);
    private Font Body => Ui.Font(9.25f);

    /// <summary>Lays the notes out (drawing when <paramref name="g"/> is given) and returns the height needed.</summary>
    private int Layout(Graphics? g, int w)
    {
        int x = _pad, y = _pad, text = w - _pad * 2 - Dpi.S(34);
        const TextFormatFlags wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;
        Size Box(string s, Font f, int width) => TextRenderer.MeasureText(s, f, new Size(width, int.MaxValue), wrap);

        if (g != null) TextRenderer.DrawText(g, "What's new", Head, new Point(x, y), Ui.Text, TextFormatFlags.NoPadding);
        y += Box("What's new", Head, w).Height + Dpi.S(4);
        string sub = $"cacad {Updater.CurrentText} · here's what changed in this update";
        if (g != null) TextRenderer.DrawText(g, sub, Sub, new Point(x, y), Ui.Dim, TextFormatFlags.NoPadding);
        y += Box(sub, Sub, w).Height + Dpi.S(22);

        foreach (var (icon, title, lines) in Notes)
        {
            if (g != null)
            {
                var r = new Rectangle(x, y - Dpi.S(3), Dpi.S(24), Dpi.S(24));
                using (var path = Ui.Round(r, Dpi.F(7)))
                using (var fill = new SolidBrush(Color.FromArgb(40, Ui.Violet)))
                    g.FillPath(fill, path);
                g.DrawImage(UiIcons.Get(icon, Dpi.S(14), Ui.Violet), r.X + Dpi.S(5), r.Y + Dpi.S(5), Dpi.S(14), Dpi.S(14));
                TextRenderer.DrawText(g, title, Section, new Point(x + Dpi.S(34), y), Ui.Text, TextFormatFlags.NoPadding);
            }
            y += Box(title, Section, text).Height + Dpi.S(6);
            foreach (var line in lines)
            {
                var size = Box(line, Body, text - Dpi.S(12));
                if (g != null)
                {
                    using var dot = new SolidBrush(Ui.Dim);
                    g.FillEllipse(dot, x + Dpi.S(34), y + Dpi.S(7), Dpi.S(4), Dpi.S(4));
                    TextRenderer.DrawText(g, line, Body, new Rectangle(x + Dpi.S(46), y, text - Dpi.S(12), size.Height), Color.FromArgb(200, 200, 206), wrap);
                }
                y += size.Height + Dpi.S(4);
            }
            y += Dpi.S(14);
        }
        return y + Dpi.S(32) + _pad;   // the button and the bottom margin
    }

    private int Measure(int w) => Math.Min(Layout(null, w), Screen.PrimaryScreen?.WorkingArea.Height - Dpi.S(40) ?? 900);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        Layout(g, ClientSize.Width);
        using var pen = new Pen(Ui.Line);
        g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    /// <summary>Shows the window if these notes haven't been seen yet, and marks them seen.</summary>
    public static void ShowIfNew(SettingsStore s)
    {
        if (s.SeenNotes == Id) return;
        s.SeenNotes = Id;
        s.Save();
        new WhatsNewForm().Show();
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
