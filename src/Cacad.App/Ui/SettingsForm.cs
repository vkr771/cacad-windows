using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Cacad;

/// <summary>The settings window. A panel of blue glass that rises into view (see SettingsShell): a sidebar of sections
/// (with search) on the left, which folds to icons; on the right a black sheet where each section is a page of
/// grouped cards, and switching pages crossfades. Every change applies live.</summary>
public sealed class SettingsForm : Form
{
    /// <summary>The window, while there is one: it's built when it's opened, and let go of a while after it closes (its
    /// hundreds of controls and previews take memory nobody needs then).</summary>
    public static SettingsForm? Instance { get; private set; }
    internal static Func<SettingsForm>? Make;

    internal static SettingsForm Ready() => Instance is { IsDisposed: false } f ? f : Make!();
    public static void Open() { if (Make != null) Ready().ShowAndFocus(); }

    private System.Windows.Forms.Timer? _letGo;

    private void LetGoSoon()
    {
        if (!CX2.Balanced) return;
        _letGo ??= new System.Windows.Forms.Timer();
        _letGo.Interval = 15_000;
        _letGo.Tick -= LetGo;
        _letGo.Tick += LetGo;
        _letGo.Stop();
        _letGo.Start();
    }

    private void LetGo(object? sender, EventArgs e)
    {
        _letGo?.Stop();
        if (!Visible && !_closing) Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _letGo?.Dispose();
            _frame?.Dispose();
            if (_follow != null && Updater.Instance is { } up) up.Changed -= _follow;
            if (Instance == this) Instance = null;
        }
        base.Dispose(disposing);
    }

    private readonly SettingsStore _s;
    private readonly IslandWindow _island;

    // Layout, in 96-dpi units (scaled with Dpi.S).
    private const int HostX = SettingsShell.SheetX + 4, PageW = 680, WinW = HostX + PageW + 4 + SettingsShell.Rim, WinH = 664, HostY = SettingsShell.Rim + 2, Pad = 36;
    private const int Top0 = 38;   // the strip the window's buttons are in: pages scroll under its edge, never under the buttons
    private static int ContentW => Dpi.S(PageW);
    private int GroupW => ContentW - Dpi.S(Pad * 2);

    private sealed class Page
    {
        public required string Id, Title, Icon, About;
        public required ScrollPage View;
        public readonly List<Group> Groups = new();
        public int Top;   // where the first group starts (under the title)
    }

    private sealed class Group
    {
        public required Label Header;
        public required GroupCard Card;
    }

    private readonly List<Page> _pages = new();
    private readonly List<(string title, string about, Page page, RowPanel row)> _index = new();
    private Page _page = null!;
    private Group? _group;
    private Page? _shown;

    private readonly Panel _host;
    private readonly SideBar _nav;
    private SettingsFrame? _frame;
    private readonly TextBox _search;
    private readonly ScrollPage _results;
    private readonly PageFade _fade = new();

    public SettingsForm(SettingsStore settings, IslandWindow island)
    {
        _s = settings;
        _island = island;
        Instance = this;

        Text = "cacad settings";
        BackColor = Ui.Bg;
        ForeColor = Ui.Text;
        Font = Ui.Font(9.5f);
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(Dpi.S(WinW), Dpi.S(WinH));
        DoubleBuffered = true;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == System.Windows.Forms.Keys.Escape) Close(); };
        try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        // ----- sidebar -----
        _nav = new SideBar(new[]
        {
            ("look", "Look", "palette"), ("music", "Music", "music"), ("island", "Island", "sliders-horizontal"), ("taskbar", "Taskbar", "panel-bottom"), ("cursor", "Cursor", "mouse-pointer"),
            ("live", "Live", "zap"), ("companion", "Companion", "heart"), ("performance", "Performance", "gauge"), ("about", "About", "globe"),
        }, _s.SettingsNarrow);
        _nav.Bounds = new Rectangle(0, 0, Dpi.S(HostX), ClientSize.Height);
        _nav.Picked += i => { ClearSearch(); Show(_pages[i]); };
        _nav.Grabbed += DragNow;
        _nav.Folded += narrow => { _s.SettingsNarrow = narrow; _s.Save(); };
        _nav.Cut += _ => { Shape(); Surround(); };
        _search = _nav.Search.Box;
        MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) DragNow(); };

        // ----- pages -----
        _host = new Panel { Bounds = new Rectangle(Dpi.S(HostX), Dpi.S(HostY), ContentW, ClientSize.Height - Dpi.S(HostY) * 2), BackColor = Ui.Bg, Padding = new Padding(0, Dpi.S(Top0), 0, 0) };
        int round = Dpi.S((SettingsShell.SheetRadius - 2) * 2);
        IntPtr rgn = Native.CreateRoundRectRgn(0, 0, _host.Width + 1, _host.Height + 1, round, round);   // inside the sheet's round corners
        _host.Region = Region.FromHrgn(rgn);
        DeleteObject(rgn);
        Drag(_host);
        _results = new ScrollPage { Dock = DockStyle.Fill, Visible = false };
        _host.Controls.Add(_results);
        _fade.Dock = DockStyle.Fill;
        _host.Controls.Add(_fade);
        var close = new WinButton(true);
        var min = new WinButton(false);
        close.Location = new Point(ContentW - close.Width - Dpi.S(4), Dpi.S(4));
        min.Location = new Point(close.Left - min.Width, close.Top);
        close.Click += (_, _) => Close();
        min.Click += (_, _) => WindowState = FormWindowState.Minimized;
        _host.Controls.Add(close);
        _host.Controls.Add(min);

        Controls.Add(_host);
        Controls.Add(_nav);

        Build();
        foreach (var p in _pages) { p.View.Dock = DockStyle.Fill; p.View.Visible = false; _host.Controls.Add(p.View); Layout(p); }
        close.BringToFront();
        min.BringToFront();
        _search.TextChanged += (_, _) => Search(_search.Text);
        Show(_pages[0], animate: false);
    }

    // ---------- the window ----------

    // Not WS_EX_COMPOSITED: with it, every small change (the scrollbar, a preview's next frame) repaints the window for
    // 60 ms and more. Each control here draws off screen by itself, and a page in motion is one control (ScrollPage).

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ui.DarkTitleBar(Handle);
        Shape();
    }

    /// <summary>Cuts the window to its panel, from where the sidebar is folded to. A pixel inside it all round: the
    /// frame behind draws the edge itself, smoothly.</summary>
    private void Shape()
    {
        if (!IsHandleCreated) return;
        int d = Dpi.S(SettingsShell.Radius * 2);
        IntPtr h = Native.CreateRoundRectRgn(_nav.CutNow + 1, 1, Width, Height, d, d);
        var old = Region;
        Region = Region.FromHrgn(h);
        DeleteObject(h);
        old?.Dispose();
    }

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);

    /// <summary>Keeps the frame round the window, right behind it.</summary>
    private void Surround()
    {
        if (!IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized) { _frame?.Hide(); return; }
        _frame ??= new SettingsFrame();
        int cut = _nav.CutNow;
        _frame.Follow(new Rectangle(Left + cut, Top, Width - cut, Height), Handle, (float)Opacity);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x47 && !_surrounding)   // WM_WINDOWPOSCHANGED: moved, or brought forward
        {
            _surrounding = true;
            try { Surround(); } finally { _surrounding = false; }
        }
    }

    private bool _surrounding;

    protected override void OnPaintBackground(PaintEventArgs e) => SettingsShell.Paint(e.Graphics, ClientSize);

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) return;
        _frame?.Dispose();   // (a picture as big as the window)
        _frame = null;
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    /// <summary>Dragging this moves the window (it has no title bar).</summary>
    private void Drag(Control c) => c.MouseDown += (_, e) =>
    {
        if (e.Button == MouseButtons.Left) DragNow();
    };

    private void DragNow()
    {
        ReleaseCapture();
        SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);   // WM_NCLBUTTONDOWN on the caption
    }

    private Point _home;
    private bool _closing;
    private RowPanel? _versionRow;
    private Action? _follow;

    /// <summary>The updater starts after this window is built: pick up its status (and follow it) once it exists.</summary>
    private void FollowUpdater()
    {
        if (Updater.Instance is not { } up || _versionRow == null) return;
        _versionRow.About = up.Status;
        if (_follow != null) return;
        _follow = () => { if (_versionRow.IsHandleCreated) _versionRow.BeginInvoke(() => _versionRow.About = up.Status); };
        up.Changed += _follow;
    }

    /// <summary>Open (or bring forward): it fades in while rising a little into place.</summary>
    public void ShowAndFocus()
    {
        _letGo?.Stop();
        if (Visible && !_closing)
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            return;
        }
        _closing = false;
        FollowUpdater();
        if (_home == Point.Empty)
        {
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            _home = new Point(area.Left + (area.Width - Width - _nav.CutNow) / 2, area.Top + (area.Height - Height) / 2);
        }
        Opacity = 0;
        Location = new Point(_home.X, _home.Y + Dpi.S(22));
        if (!Visible) Show();
        Activate();
        ActiveControl = _nav;   // not the search box, so its hint shows
        var start = DateTime.UtcNow;
        UiAnim.Run(() =>
        {
            if (_closing) return false;
            float k = (float)Math.Min(1, (DateTime.UtcNow - start).TotalSeconds / 0.32);
            float e = UiAnim.OutCubic(k);
            Opacity = Math.Min(1, k * 1.8);
            Top = _home.Y + (int)Math.Round(Dpi.S(22) * (1 - e));
            Surround();
            return k < 1;
        });
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        // Remember where the user put it (not while it animates).
        if (Visible && !_closing && Opacity >= 0.999) _home = Location;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            _s.Save();
            e.Cancel = true;
            if (_closing) return;
            // Fade out while sinking a little, then hide.
            _closing = true;
            var start = DateTime.UtcNow;
            int from = Top;
            UiAnim.Run(() =>
            {
                float k = (float)Math.Min(1, (DateTime.UtcNow - start).TotalSeconds / 0.16);
                Opacity = 1 - k;
                Top = from + (int)(Dpi.S(10) * k);
                Surround();
                if (k < 1) return true;
                Hide();
                Top = from;
                _closing = false;
                LetGoSoon();
                return false;
            });
            return;
        }
        base.OnFormClosing(e);
    }

    /// <summary>Dev hook (CACAD_SETTINGS_SHOTS=folder): open, and save a picture of every page into the folder.</summary>
    public void DevShots(string dir)
    {
        ShowAndFocus();
        var t = new System.Windows.Forms.Timer { Interval = 900 };
        int i = -1;
        t.Tick += (_, _) =>
        {
            if (i >= 0)
            {
                using var b = new Bitmap(Width, Height);
                DrawToBitmap(b, new Rectangle(0, 0, Width, Height));
                b.Save(Path.Combine(dir, $"settings-{i}-{_pages[i].Id}.png"));
                // The whole page, past the fold.
                var inner = _pages[i].View.Inner;
                using var full = new Bitmap(inner.Width, inner.Height);
                inner.DrawToBitmap(full, new Rectangle(0, 0, inner.Width, inner.Height));
                full.Save(Path.Combine(dir, $"settings-{i}-{_pages[i].Id}-full.png"));
            }
            i++;
            if (i >= _pages.Count) { t.Dispose(); return; }
            Show(_pages[i], animate: false);
        };
        t.Start();
    }

    private void Changed()
    {
        _island.ApplySettings();
        _s.Save();
    }

    // ---------- pages and their layout ----------

    private void Show(Page p, bool animate = true)
    {
        if (_shown == p && p.View.Visible) return;
        int i = _pages.IndexOf(p);
        if (i >= 0 && _nav.Selected != i) _nav.Selected = i;
        var old = _results.Visible ? _results : _shown?.View;
        if (!animate || old == null || !IsHandleCreated || !Visible)
        {
            foreach (var x in _pages) x.View.Visible = x == p;
            _results.Visible = false;
            _shown = p;
            return;
        }
        var from = Snap(old);
        p.View.ScrollTo(0, animate: false);
        p.View.Visible = true;
        p.View.BringToFront();
        var to = Snap(p.View);
        foreach (var x in _pages) if (x != p) x.View.Visible = false;
        _results.Visible = false;
        _shown = p;
        _fade.Play(from, to);
        foreach (Control c in _host.Controls) if (c is WinButton) c.BringToFront();
    }

    private static Bitmap Snap(Control c)
    {
        var b = new Bitmap(Math.Max(1, c.Width), Math.Max(1, c.Height));
        c.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
        return b;
    }

    /// <summary>Stack the page's groups (each group stacks its rows).</summary>
    private void Layout(Page p)
    {
        int y = p.Top;
        foreach (var g in p.Groups)
        {
            g.Header.Location = new Point(Dpi.S(Pad + 4), y);
            y += Dpi.S(24);
            g.Card.Location = new Point(Dpi.S(Pad), y);
            g.Card.Restack();
            y = g.Card.Bottom + Dpi.S(26);
        }
        p.View.Inner.Height = y + Dpi.S(30);
    }

    private void NewPage(string id, string title, string icon, string about)
    {
        var view = new ScrollPage();
        view.Size = _host.Size;
        _page = new Page { Id = id, Title = title, Icon = icon, About = about, View = view };
        _pages.Add(_page);
        _group = null;
        var t = new Label { Text = title, Font = Ui.Font(21f, FontStyle.Bold), ForeColor = Ui.Text, AutoSize = true, BackColor = Color.Transparent, Location = new Point(Dpi.S(Pad), Dpi.S(2)) };
        var a = new Label { Text = about, Font = Ui.Font(9.5f), ForeColor = Ui.Dim, AutoSize = false, BackColor = Color.Transparent, Location = new Point(Dpi.S(Pad + 1), Dpi.S(42)), Width = GroupW };
        a.Height = TextRenderer.MeasureText(about, a.Font, new Size(GroupW, 999), TextFormatFlags.WordBreak).Height;
        Drag(t); Drag(a); Drag(view.Inner);
        view.Inner.Controls.Add(t);
        view.Inner.Controls.Add(a);
        _page.Top = a.Bottom + Dpi.S(26);
    }

    private void NewGroup(string name)
    {
        var header = new Label { Text = name.ToUpperInvariant(), Font = Ui.Font(8f, FontStyle.Bold), ForeColor = Color.FromArgb(128, 128, 138), AutoSize = true, BackColor = Color.Transparent };
        var card = new GroupCard { Width = GroupW };
        var page = _page;
        card.Grew += () => Layout(page);
        _page.View.Inner.Controls.Add(header);
        _page.View.Inner.Controls.Add(card);
        _group = new Group { Header = header, Card = card };
        _page.Groups.Add(_group);
    }

    /// <summary>A setting: name and a line about it on the left, its control on the right (or underneath when wide).</summary>
    private RowPanel Row(string title, string about, Control control, bool below = false)
    {
        var row = new RowPanel(title, about, control, below, GroupW);
        _group!.Card.Add(row);
        _index.Add((title, about, _page, row));
        return row;
    }

    // ---------- control helpers ----------

    private Segmented Seg(IEnumerable<(string, string)> items, string value, Action<string> set, int width = 300)
    {
        var s = new Segmented(items, value) { Width = Dpi.S(width), Height = Dpi.S(30) }.Snug();
        s.Changed += v => { set(v); Changed(); };
        return s;
    }

    private PreviewPicker Picker(PreviewPicker.Kind kind, IEnumerable<(string, string, string?)> items, string value, Func<string> themeDefault, Action<string> set)
    {
        var p = new PreviewPicker(kind, items, value, themeDefault) { Width = Dpi.S(230), Height = Dpi.S(100) };
        p.Changed += v => { set(v); Changed(); };
        return p;
    }

    private Toggle Switch(bool value, Action<bool> set)
    {
        var t = new Toggle(value);
        t.Changed += v => { set(v); Changed(); };
        return t;
    }

    private ValueSlider Slider(int min, int max, int step, int value, Func<int, string> fmt, Action<int> set)
    {
        var s = new ValueSlider(min, max, step, value, fmt);
        s.Changed += v => { set(v); Changed(); };
        return s;
    }

    private static PillButton Button(string text, int width = 120, string? icon = null) => new(text, width) { IconName = icon };

    private static Label Keys(string keys) => new()
    {
        Text = keys, AutoSize = false, Size = new Size(Dpi.S(140), Dpi.S(28)), TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Ui.Text, BackColor = Ui.Knob, Font = Ui.Font(9f),
    };

    // ---------- search ----------

    private void ClearSearch()
    {
        if (_search.Text.Length > 0) _search.Text = "";
    }

    private void Search(string q)
    {
        q = q.Trim();
        if (q.Length == 0)
        {
            if (_results.Visible && _shown != null) { _results.Visible = false; _shown.View.Visible = true; _shown.View.BringToFront(); }
            return;
        }
        var hits = _index.Where(x => x.title.Contains(q, StringComparison.OrdinalIgnoreCase) || x.about.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.title.StartsWith(q, StringComparison.OrdinalIgnoreCase)).ThenByDescending(x => x.title.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Take(30).ToList();
        var inner = _results.Inner;
        inner.SuspendLayout();
        foreach (Control c in inner.Controls.Cast<Control>().ToList()) { inner.Controls.Remove(c); c.Dispose(); }
        var head = new Label { Text = hits.Count == 0 ? "Nothing found" : $"{hits.Count} {(hits.Count == 1 ? "setting" : "settings")}", Font = Ui.Font(21f, FontStyle.Bold), ForeColor = Ui.Text, AutoSize = true, BackColor = Color.Transparent, Location = new Point(Dpi.S(Pad), Dpi.S(2)) };
        var sub = new Label { Text = hits.Count == 0 ? $"No setting mentions “{q}”." : $"Matching “{q}”. Click one to go to it.", Font = Ui.Font(9.5f), ForeColor = Ui.Dim, AutoSize = true, BackColor = Color.Transparent, Location = new Point(Dpi.S(Pad + 1), Dpi.S(42)) };
        inner.Controls.Add(head);
        inner.Controls.Add(sub);
        int y = Dpi.S(82);
        foreach (var (title, about, page, row) in hits)
        {
            var hit = new SearchHit(title, page.Title, page.Icon) { Bounds = new Rectangle(Dpi.S(Pad), y, GroupW, Dpi.S(52)) };
            var target = (page, row);
            hit.Click += (_, _) => Go(target.page, target.row);
            inner.Controls.Add(hit);
            y += Dpi.S(58);
        }
        inner.Height = y + Dpi.S(30);
        inner.ResumeLayout();
        _results.ScrollTo(0, animate: false);
        if (!_results.Visible)
        {
            _results.Visible = true;
            _results.BringToFront();
            foreach (Control c in _host.Controls) if (c is WinButton) c.BringToFront();
        }
    }

    /// <summary>Jump to a setting: its page, scrolled to it, with the row glowing for a moment.</summary>
    private void Go(Page p, RowPanel row)
    {
        ClearSearch();
        Show(p);
        var card = row.Parent!;
        p.View.ScrollTo(card.Top + row.Top - Dpi.S(80));
        row.Flash();
    }

    // ---------- content ----------

    private void Build()
    {
        // ===== Look =====
        NewPage("look", "Look", "palette", "How the island looks: its shape, its surface and what the pill shows when it rests.");
        NewGroup("Island");
        Row("Shape", "A notch hanging from the top edge, or an island floating just under it.",
            Seg(new[] { ("notch", "Notch"), ("island", "Island") }, _s.Shape, v => _s.Shape = v, 200));
        var surfaces = new SurfaceGrid(Themes.All, _s.ThemeId);
        surfaces.Changed += v => { _s.ThemeId = v; Changed(); };
        Row("Surface", "Glass looks through to what's behind; the drawn ones move gently and bring their own accent. Album paints it from the song playing. Hover one to see it move.", surfaces, below: true);

        NewGroup("Custom surface");
        void CustomChanged() { CustomSurface.Reset(); if (_s.ThemeId != "custom") { _s.ThemeId = "custom"; surfaces.Select("custom"); } Changed(); surfaces.Redraw("custom"); }
        var pick = Button(string.IsNullOrEmpty(_s.CustomImage) ? "Choose image" : Path.GetFileName(_s.CustomImage), 150, "image");
        pick.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Title = "Picture for the island", Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif|All files|*.*" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            _s.CustomImage = dlg.FileName;
            pick.Text = Path.GetFileName(dlg.FileName);
            CustomChanged();
        };
        var clear = Button("Use colours", 110);
        clear.Click += (_, _) => { _s.CustomImage = ""; pick.Text = "Choose image"; CustomChanged(); };
        Row("Picture", "Your own image, cropped to fill the island. Picking one switches the surface to Custom.", Pair(pick, clear));
        PillButton Swatch(Func<string> get, Action<string> set)
        {
            var b = new PillButton("", 54);
            void Paint() => b.Tag = ColorTranslator.FromHtml(get());
            Paint();
            b.Paint += (_, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var br = new SolidBrush((Color)b.Tag!);
                e.Graphics.FillEllipse(br, b.Width / 2f - Dpi.F(9), b.Height / 2f - Dpi.F(9), Dpi.F(18), Dpi.F(18));
            };
            b.Click += (_, _) =>
            {
                using var dlg = new ColorDialog { FullOpen = true, Color = ColorTranslator.FromHtml(get()) };
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                set($"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}");
                Paint();
                b.Invalidate();
                CustomChanged();
            };
            return b;
        }
        Row("Gradient", "Two colours, used when no picture is set.", Pair(Swatch(() => _s.CustomColor1, v => _s.CustomColor1 = v), Swatch(() => _s.CustomColor2, v => _s.CustomColor2 = v)));
        Row("Dim", "Darkens the surface so text stays easy to read.", Slider(0, 80, 5, _s.CustomDim, v => $"{v}%", v => { _s.CustomDim = v; CustomSurface.Reset(); surfaces.Redraw("custom"); }));
        Row("Blur", "Softens the picture.", Slider(0, 30, 2, _s.CustomBlur, v => v == 0 ? "Off" : $"{v}", v => { _s.CustomBlur = v; CustomSurface.Reset(); surfaces.Redraw("custom"); }));

        NewGroup("The resting pill");
        Row("Clock", "Shown in the pill while nothing is playing.", Switch(_s.ShowClock, v => _s.ShowClock = v));
        Row("Clock face", "Scroll on the pill to flip through them too.",
            Picker(PreviewPicker.Kind.Clock, ClockFaces.Styles.Select(s => (s.id, s.name, (string?)null)), ClockFaces.Normalize(_s.PillClockStyle), () => _s.ThemeId, v => _s.PillClockStyle = v), below: true);
        Row("24-hour clock", "", Switch(_s.Clock24h, v => _s.Clock24h = v));


        // ===== Music =====
        NewPage("music", "Music", "music", "What the island does while something plays: the cover, the card behind it, lyrics and the visualizer.");
        NewGroup("Card");
        Row("Cover", "Alive drifts and catches the light like a motion cover, Beat bumps with the bass, Vinyl spins it as a record.",
            Seg(CoverMotion.Styles, _s.CoverMotion, v => _s.CoverMotion = v, 300));
        Row("Background", "Behind the music card: the cover's colours flowing like liquid, as streaks, or the plain surface.",
            Seg(new[] { ("flow", "Flowing"), ("album", "Streaks"), ("plain", "Plain") }, _s.AlbumBackground ? (_s.MusicBackground == "album" ? "album" : "flow") : "plain",
                v => { _s.AlbumBackground = v != "plain"; _s.MusicBackground = v == "plain" ? _s.MusicBackground : v; }, 260));
        string ThemeBar() => ProgressBars.ThemeDefault(_s.ThemeId);
        var barItems = new List<(string, string, string?)> { ("", "Theme", ProgressBars.Styles.First(b => b.id == ThemeBar()).name) };
        barItems.AddRange(ProgressBars.Styles.Select(b => (b.id, b.name, (string?)null)));
        Row("Progress bar", "Hover a style to try it.", Picker(PreviewPicker.Kind.ProgressBar, barItems, _s.BarStyle, ThemeBar, v => _s.BarStyle = v), below: true);

        NewGroup("Pill");
        Row("Lyrics", "The line being sung, in the pill. From lrclib.net (only the title, artist and length are sent), saved on your PC.", Switch(_s.Lyrics, v => _s.Lyrics = v));
        Row("Lyric style", "How the words being sung appear, in the pill and on the Lyrics card. Play a song and click through them.",
            Seg(LyricsView.Looks, _s.LyricStyle, v => _s.LyricStyle = v, 600), below: true);
        Row("Visualizer", "What plays beside the cover in the pill.",
            Picker(PreviewPicker.Kind.Visualizer, Visualizers.Styles.Select(v => (v.id, v.name, (string?)null)), _s.Visualizer, () => "pixels", v => _s.Visualizer = v), below: true);
        Row("Follows the music", "The visualizer listens to the sound your PC plays, instead of a pattern.", Switch(_s.RealVisualizer, v => _s.RealVisualizer = v));

        // ===== Island =====
        NewPage("island", "Island", "sliders-horizontal", "Its size, how it moves, when it gets out of the way, and the ways to drive it.");
        NewGroup("Size");
        Row("Pill width", "", Slider(140, 320, 2, (int)_s.PillWidth, v => $"{v} px", v => _s.PillWidth = v));
        Row("Pill height", "", Slider(28, 48, 1, (int)_s.PillHeight, v => $"{v} px", v => _s.PillHeight = v));
        Row("Card width", "", Slider(360, 520, 4, (int)_s.CardWidth, v => $"{v} px", v => _s.CardWidth = v));
        Row("Notch flare", "How far the notch's top corners curve out into the edge.", Slider(0, 20, 1, (int)_s.CornerFlare, v => $"{v} px", v => _s.CornerFlare = v));
        Row("Island gap", "The space above the floating island.", Slider(0, 30, 1, _s.TopOffset, v => $"{v} px", v => _s.TopOffset = v));

        NewGroup("Motion");
        Row("Open delay", "How long the pointer rests before the card opens.", Slider(0, 1000, 25, _s.OpenDelayMs, v => $"{v} ms", v => _s.OpenDelayMs = v));
        Row("Close delay", "", Slider(0, 1500, 20, _s.CloseDelayMs, v => $"{v} ms", v => _s.CloseDelayMs = v));
        Row("Animation speed", "", Slider(50, 200, 10, _s.AnimationSpeedPct, v => $"{v}%", v => _s.AnimationSpeedPct = v));

        NewGroup("Behaviour");
        Row("Hide until hover", "Keep the top edge clear; it appears when the pointer reaches it.", Switch(_s.HideUntilHover, v => _s.HideUntilHover = v));
        Row("Hide in fullscreen", "Out of the way of games, videos and presentations.", Switch(_s.HideInFullscreen, v => _s.HideInFullscreen = v));
        Row("One mute key", "Ctrl+Alt+M mutes every microphone, in every app.", Switch(_s.MicMuteHotkey, v => _s.MicMuteHotkey = v));
        Row("Start with Windows", "", Switch(StartupRegistrar.IsEnabled, v => { StartupRegistrar.SetEnabled(v); _s.LaunchAtStartup = v; }));

        NewGroup("Gestures and keys");
        Label None() => new() { Width = 1, Height = 1, BackColor = Color.Transparent };
        Row("On the pill", "Swipe sideways (touchpad): next or previous · Middle-click: play or pause · Hold: mute the mic · Scroll: volume while music plays, clock faces otherwise.", None());
        Row("Press and swipe", "Press the pill and drag: left for the next song, right for the one before, down to open the card.", None());
        Row("With a key held", "Scrolling on the island: Ctrl changes the volume, Shift the song, Alt the brightness. Clicking the pill or the card's tabs: Ctrl mutes the sound, Shift takes a screenshot, Alt starts or ends a focus session.", None());
        Row("Side buttons", "The mouse's back and forward buttons, on the island: previous and next song.", None());
        Row("Show or hide the island", "",
            Seg(new[] { ("alt-x", "Alt + X"), ("ctrl-alt-n", "Ctrl + Alt + N") }, _s.ToggleKey, v => _s.ToggleKey = v, 220));
        Row("Open settings", "", Keys("Ctrl + Alt + S"));
        Row("Mute microphone", "", Keys("Ctrl + Alt + M"));
        Row("More shortcut keys", "Turns the ones below on or off.", Switch(_s.MoreHotkeys, v => _s.MoreHotkeys = v));
        foreach (var (_, keys, about) in IslandWindow.MoreKeys) Row(about, "", Keys(keys));

        // ===== Taskbar =====
        NewPage("taskbar", "Taskbar", "panel-bottom", "cacad's own taskbar: its type, its glass and your apps on it. Turn it off and the plain Windows taskbar comes straight back.");
        bool w11 = TaskbarStyler.Windows11;
        if (TaskbarStyler.Rivals() is { Length: > 0 } rivals)
        {
            NewGroup("Heads up");
            Row($"{string.Join(" and ", rivals)} {(rivals.Length > 1 ? "are" : "is")} running",
                "They change the same taskbar, so the two would fight over it. Close them (and take them out of startup) while you use this: cacad does what they do.",
                new Label { Width = 1, Height = 1, BackColor = Color.Transparent });
        }
        NewGroup("cacad taskbar");
        Row("Use cacad's taskbar", "Hides the Windows taskbar and puts cacad's own in its place: Start and search, your apps and Wi-Fi, battery, sound and notifications together in the middle, with a glass highlight that flows from icon to icon and labels that slide in. Turn it off and the Windows taskbar comes straight back.",
            Switch(_s.TaskbarDock, v => _s.TaskbarDock = v));
        var pinApp = Button("Pin an app", 130, "pin");
        pinApp.Click += (_, _) => { if (CacadDock.Instance is { } d && _s.TaskbarDock) d.ShowPicker(); };
        Row("Pinned apps", "Any app can go on cacad's taskbar: pick from all your apps here, right-click a running one, or drop a shortcut or program on the bar.", pinApp);
        Row("Type", "Bubbles: Start and the tray in their own bubbles. Mac: one glass dock, icons swell under the cursor. Capsule: one small pill. Ghost: no bar at all, just icons. Side: a dock down the left edge. Liquid: a blob of glass that bulges toward the cursor. Arc: your apps as a fanned hand of cards; the one under the cursor slides up out of the hand. Orb: one orb in the corner, your apps bloom out of it. Command: a search bar in the dock that finds your apps as you type. The Matrix set, matte black with dot-matrix type and a red accent: Board (a dot clock and a scrolling LED display of what's playing), Halftone (icons made of dots that part to show the real one), Dotfield (a field of dots that swells under the cursor), Paper (the light one) and Modules (clock, date, app tiles and a sound meter as separate blocks).",
            Seg(new[] { ("bubbles", "Bubbles"), ("mac", "Mac"), ("capsule", "Capsule"), ("ghost", "Ghost"), ("side", "Side"), ("liquid", "Liquid"), ("arc", "Arc"), ("orb", "Orb"), ("command", "Command"), ("board", "Board"), ("halftone", "Halftone"), ("dotfield", "Dotfield"), ("paper", "Paper"), ("modules", "Modules") }, _s.DockType, v => _s.DockType = v, 600), below: true);
        Row("Hover", "Flow: a glass highlight glides from icon to icon. Jelly: soft icons that squash when clicked, wobble when an app opens and lean toward the cursor.",
            Seg(new[] { ("flow", "Flow"), ("jelly", "Jelly") }, _s.DockHover, v => _s.DockHover = v, 200));
        Row("Peek", "Tucks the taskbar away until the cursor touches the bottom of the screen.", Switch(_s.DockPeek, v => _s.DockPeek = v));
        Row("Icon size", "How big your apps are on cacad's taskbar. Windows draws them at 24.", Slider(24, 44, 2, _s.DockIconSize, v => $"{v}", v => _s.DockIconSize = v));

        NewGroup("Look");
        Row("Style", "Default leaves it as Windows draws it. Frosted, Liquid and Prism are the island's own glass: on cacad's taskbar they look through to what's behind (frosted and blurred, clear with a bending rim, or a thick colour-splitting prism).",
            Seg(new[] { ("default", "Default"), ("clear", "Clear"), ("blur", "Glass"), ("acrylic", "Acrylic"), ("color", "Colour"), ("frosted", "Frosted"), ("liquid", "Liquid"), ("prism", "Prism") }, _s.TaskbarStyle, v => _s.TaskbarStyle = v, 620), below: true);
        Row("Tint strength", "How much colour shows over the glass.", Slider(0, 100, 5, _s.TaskbarTintPct, v => $"{v}%", v => _s.TaskbarTintPct = v));



        // ===== Cursor =====
        NewPage("cursor", "Cursor", "mouse-pointer", "Skins for the Windows pointer. Windows gives you your own cursors back.");
        NewGroup("Skin");
        CursorGrid CursorPicker()
        {
            var grid = new CursorGrid(_s.CursorSkin);
            grid.Changed += v => { _s.CursorSkin = v; Changed(); };
            return grid;
        }
        Row("Cursor skin", "Hover a skin to see its busy ring spin. Soft: a rounded black pointer. Sharp: a crisp black dart. Neon: black with a pink glow and a glowing spinner. Chrome: polished silver. Puffy: soft grey with a dark inner glow. Bolt: a pink lightning spear. Thorn: cream and thorny, inked in navy. Sword: a pixel-art sword. The link hand, busy spinner, help and not-allowed pointers match; the text and resize pointers stay as Windows draws them. Windows puts your own cursors back.",
            CursorPicker(), below: true);
        Row("Cursor size", "", Slider(100, 200, 25, _s.CursorSize, v => $"{v}%", v => _s.CursorSize = v));

        // ===== Live =====
        NewPage("live", "Live", "zap", "Things happening on your PC that show up in the pill for a moment, and the ones that stay while they last.");
        NewGroup("Peeks");
        Row("Notifications", "Messages from your apps, for a few seconds. Click to open the chat or app it's from; right-click to mute that app.", Switch(_s.Notifications, v => _s.Notifications = v));
        Row("Hide message text", "Show who it's from, not what it says.", Switch(_s.NotificationsPrivate, v => _s.NotificationsPrivate = v));
        Row("Volume and brightness", "A bar in the pill when you change them.", Switch(_s.SystemHud, v => _s.SystemHud = v));
        Row("Hide Windows' volume pop-up", "Windows 10: its own pop-up hides while cacad shows the bar.", Switch(_s.HideWindowsOsd, v => _s.HideWindowsOsd = v));
        Row("Caps Lock and Num Lock", "", Switch(_s.LockPeeks, v => _s.LockPeeks = v));
        Row("Wi-Fi", "The network you joined, or that you went offline.", Switch(_s.NetworkPeeks, v => _s.NetworkPeeks = v));
        Row("Devices", "Bluetooth devices connecting and USB drives plugged in.", Switch(_s.DevicePeeks, v => _s.DevicePeeks = v));
        Row("Screenshots", "The thumbnail, right after: click to open, right-click to save.", Switch(_s.ScreenshotPeeks, v => _s.ScreenshotPeeks = v));
        Row("Smart clipboard", "Copy a code, a colour, an email or an address and the pill offers what to do with it.", Switch(_s.SmartPeeks, v => _s.SmartPeeks = v));

        NewGroup("Power");
        Row("Charging", "A green surge across the pill when you plug in.", Switch(_s.ChargingAnimation, v => _s.ChargingAnimation = v));
        Row("Battery", "When you unplug (with the time left), when it runs low, and when it's full.", Switch(_s.BatteryPeeks, v => _s.BatteryPeeks = v));

        NewGroup("Activities");
        Row("Downloads", "A download shows in the pill while it runs; tap the finished one to open it.", Switch(_s.LiveDownloads, v => _s.LiveDownloads = v));
        Row("Calls", "On a call in Zoom, Teams, Meet, WhatsApp, Discord, Slack and others: mute, camera, open and end buttons in the pill and on the card.", Switch(_s.CallTimer, v => _s.CallTimer = v));
        Row("Focus session", "Right-click the island › Focus. A ring counts down and a chime ends it.", Slider(5, 90, 5, _s.FocusMinutes, v => $"{v} min", v => _s.FocusMinutes = v));

        NewGroup("Screen time");
        Row("Track screen time", "How long each app is in front of you, on the Widgets tab: by day, week and month. App limits are set there too. Kept on this PC only.", Switch(_s.ScreenTime, v => _s.ScreenTime = v));
        var clearTime = Button("Clear", 110, "trash-2");
        clearTime.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Delete all screen time recorded so far? This can't be undone.", "Screen time", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.OK)
                ScreenTime.Instance?.Clear();
        };
        Row("Clear history", "The last 90 days are kept.", clearTime);

        NewGroup("Games");
        Row("Game strip", "CPU, graphics card, memory, battery and the time, over a fullscreen game. Clicks go through it. The game needs to be in borderless or windowed fullscreen.", Switch(_s.GameStrip, v => _s.GameStrip = v));
        Row("Where it sits", "", Seg(new[] { ("left", "Left"), ("middle", "Middle"), ("right", "Right") }, _s.GameStripAt, v => _s.GameStripAt = v, 220));

        NewGroup("Calendar");
        Row("Meeting countdown", "Before each event the pill counts down; tap it to join the Teams, Meet or Zoom call. Reads Windows' calendars on this PC.",
            Switch(_s.CalendarPeeks, v => { _s.CalendarPeeks = v; IslandWindow.Instance?.Features?.Agenda.Refresh(); }));
        Row("Heads-up", "How long before an event the countdown starts.", Slider(1, 30, 1, _s.CalendarLead, v => $"{v} min", v => _s.CalendarLead = v));
        var links = Button("", 150, "link");
        void LinksText() => links.Text = _s.CalendarLinks.Count == 0 ? "Add link" : $"{_s.CalendarLinks.Count} linked · add";
        LinksText();
        links.Click += (_, _) =>
        {
            string? v = InputDialog.Ask("Calendar link", "An .ics address (leave empty to remove all links)", Themes.Get(_s.ThemeId));
            if (v == null) return;
            v = v.Trim();
            if (v.Length == 0) _s.CalendarLinks.Clear();
            else if (Uri.TryCreate(v.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase) ? "https://" + v[9..] : v, UriKind.Absolute, out var u) && u.Scheme == "https")
            { if (!_s.CalendarLinks.Contains(v)) _s.CalendarLinks.Add(v); }
            else { MessageBox.Show(this, "That doesn't look like an https:// or webcal:// calendar address.", "cacad"); return; }
            LinksText();
            IslandWindow.Instance?.Features?.Agenda.Refresh();
            Changed();
        };
        Row("Calendar links", "Calendars Windows doesn't have, as an .ics address (Google Calendar › Settings › \"Secret address in iCal format\").", links);

        NewGroup("Weather");
        Row("Weather", "A Weather tab and a heads-up before rain. From open-meteo.com: only your location is sent.", Switch(_s.Weather, v => { _s.Weather = v; IslandWindow.Instance?.Weather.Refresh(); }));
        var city = Button(string.IsNullOrEmpty(_s.WeatherCity) ? "My location" : _s.WeatherCity, 150, "globe");
        city.Click += (_, _) =>
        {
            string? v = InputDialog.Ask("Weather for", "A city, e.g. Hyderabad (leave empty to use Windows' location)", Themes.Get(_s.ThemeId));
            if (v == null) return;
            _s.WeatherCity = v.Trim();
            city.Text = _s.WeatherCity.Length == 0 ? "My location" : _s.WeatherCity;
            IslandWindow.Instance?.Weather.Refresh();
            Changed();
        };
        Row("Place", "Windows' location needs Settings › Privacy › Location on for desktop apps.", city);
        Row("Temperature", "", Seg(new[] { ("c", "°C"), ("f", "°F") }, _s.WeatherFahrenheit ? "f" : "c", v => { _s.WeatherFahrenheit = v == "f"; IslandWindow.Instance?.Weather.Refresh(); }, 110));

        NewGroup("Phone");
        Row("Send to phone", "Drop files on the island's Send side (or the shelf's send button) to send them with LocalSend, straight over your Wi-Fi. Open LocalSend on the phone.",
            Switch(_s.LocalSend, v => _s.LocalSend = v));

        // ===== Companion =====
        NewPage("companion", "Companion", "heart", "A little friend on the island that reacts to what you're doing.");
        NewGroup("Your companion");
        Row("Companion", "Music, coding, calls, downloads, the battery, the time of day… it notices.", Switch(_s.Companion, v => _s.Companion = v));
        (string, string, string, string) Now() => (_s.CompanionSpecies, _s.CompanionSkin, _s.CompanionStyle, _s.CompanionOutfit);
        var who = Picker(PreviewPicker.Kind.Companion, CatArt.Species.Select(s => (s.Id, s.Name, (string?)null)), _s.CompanionSpecies, () => _s.CompanionSkin, v => _s.CompanionSpecies = v);
        var style = Picker(PreviewPicker.Kind.Style, CatArt.Styles.Select(s => (s.Id, s.Name, (string?)null)), _s.CompanionStyle, () => _s.CompanionSpecies, v => _s.CompanionStyle = v);
        var skin = Picker(PreviewPicker.Kind.Skin, CatArt.Skins.Select(s => (s.Id, s.Name, (string?)null)), _s.CompanionSkin, () => _s.CompanionSpecies, v => _s.CompanionSkin = v);
        var outfit = Picker(PreviewPicker.Kind.Outfit, CatArt.Outfits.Select(o => (o.Id, o.Name, (string?)null)), _s.CompanionOutfit, () => _s.CompanionSpecies, v => _s.CompanionOutfit = v);
        outfit.LockedUntil = id => CatArt.Outfits.FirstOrDefault(o => o.Id == id) is { } o && o.Level > Pet.LevelFor(_s.PetXp) ? o.Level : 0;
        who.CompanionNow = style.CompanionNow = skin.CompanionNow = outfit.CompanionNow = Now;
        Row("Who", "Every companion knows every reaction.", who, below: true);
        Row("Style", "Pixel, anime, toon, cute or sketch. Every companion has every style.", style, below: true);
        Row("Outfit", "Dress it up: hanfu, lion dance, ninjas, Christmas, cowboy, astronaut… More outfits unlock as it levels up (see Level below).", outfit, below: true);
        Row("Fur", "Natural is each one's own coat; the others fit any of them.", skin, below: true);

        NewGroup("Level");
        int level = Pet.LevelFor(_s.PetXp);
        double happy = Math.Clamp(_s.PetHappy - (DateTime.Now - _s.PetFedAt).TotalHours * 3, 0, 100);
        var nextUp = CatArt.Outfits.Where(o => o.Level > level).GroupBy(o => o.Level).OrderBy(g => g.Key).FirstOrDefault();
        string next = nextUp != null ? $" Level {nextUp.Key} unlocks: {string.Join(", ", nextUp.Select(o => o.Name))}." : " Every outfit is unlocked.";
        Row("Level and happiness", "Feed it by finishing focus sessions, timers and to-dos; petting it cheers it up." + next,
            new StatBadge($"Level {level}", $"{_s.PetXp - Pet.Need(level)}/{Pet.Need(level + 1) - Pet.Need(level)} XP · {happy:0}% happy",
                (float)(_s.PetXp - Pet.Need(level)) / Math.Max(1, Pet.Need(level + 1) - Pet.Need(level))));
        var bday = Button(string.IsNullOrEmpty(_s.Birthday) ? "Set" : _s.Birthday, 100);
        bday.Click += (_, _) =>
        {
            string? v = InputDialog.Ask("Your birthday", "Month-day, e.g. 03-27 (leave empty to clear)", Themes.Get(_s.ThemeId));
            if (v == null) return;
            v = v.Trim();
            if (v.Length == 0) _s.Birthday = "";
            else if (DateTime.TryParseExact(v, new[] { "MM-dd", "M-d", "dd/MM", "d/M" }, null, System.Globalization.DateTimeStyles.None, out var d)) _s.Birthday = d.ToString("MM-dd");
            else return;
            bday.Text = string.IsNullOrEmpty(_s.Birthday) ? "Set" : _s.Birthday;
            Changed();
        };
        Row("Birthday", "It wears a party hat on the day.", bday);

        NewGroup("Play");
        Row("Dance to music", "Finds the beat of what's playing and dances on it: sways to slow songs, bounces and grooves, head-bangs to loud fast ones. A spin from level 2, a flip from level 4.",
            Switch(_s.CompanionDance, v => _s.CompanionDance = v));
        PillButton NameButton(string title, string hint, Func<string> get, Action<string> set)
        {
            var b = Button(get().Length > 0 ? get() : "Set", 120);
            b.Click += (_, _) =>
            {
                string? v = InputDialog.Ask(title, hint, Themes.Get(_s.ThemeId));
                if (v == null) return;
                v = v.Trim();
                if (v.Length > 14) v = v[..14];
                set(v);
                b.Text = v.Length > 0 ? v : "Set";
                Changed();
            };
            return b;
        }
        Row("Its name", "Used when it levels up.", NameButton("Your companion's name", "A short name (leave empty to clear)", () => _s.CompanionName, v => _s.CompanionName = v));
        Row("Your name", "It greets you by name and says things now and then about what you're doing.", NameButton("What should it call you?", "A short name (leave empty to clear)", () => _s.YourName, v => _s.YourName = v));
        var ball = Button("Throw a ball", 120);
        ball.Click += (_, _) => IslandWindow.Instance?.CompanionToy("ball");
        var snack = Button("Give a snack", 120);
        snack.Click += (_, _) => IslandWindow.Instance?.CompanionToy("snack");
        Row("Fetch", "It jumps down to the taskbar and the ball is in your hand: click to let go (flick the mouse to throw). It brings it back; click the ball to throw it again.", ball);
        Row("Snack", "Drop it near your companion on the taskbar and it runs over to eat it. A few a day cheer it up.", snack);
        Row("More ways to play", "Pull it out of the notch or off the taskbar to pick it up, and fling it. Wiggle the pointer over it to tickle it; double-click for a high five; rest the pointer on it to pet it. Swing the pointer side to side in a steady rhythm near it and it dances with you. Poke it too much and it sulks until you pet it.",
            new Label { AutoSize = true });

        NewGroup("Chat");
        Row("Chat tab", "Talk with your companion in the card's Chat tab. It answers in character, through Google's Gemini with your own key.",
            Switch(_s.ChatOn, v => _s.ChatOn = v));
        var keyBtn = Button(_s.ChatKey.Length > 0 ? "Change key" : "Add key", 120);
        keyBtn.Click += (_, _) =>
        {
            if (IslandWindow.Instance is not { } isl) return;
            ChatPanel.AddKey(isl, () => { keyBtn.Text = "Change key"; Changed(); });
        };
        var getKey = Button("Get a free key", 130, "external-link");
        getKey.Click += (_, _) => ChatPanel.OpenKeyPage();
        Row("Gemini API key", "Free from Google AI Studio. It's stored encrypted on this PC, and messages go straight from here to Google, not through any cacad server.", keyBtn);
        Row("Get a key", "Opens Google AI Studio, where you can create a key with your Google account.", getKey);
        var curBtn = Button(_s.ChatCurrency.Length > 0 ? _s.ChatCurrency : "Automatic", 120);
        curBtn.Click += (_, _) =>
        {
            string? v = InputDialog.Ask("Your currency", "A three-letter code like INR, USD or EUR (leave empty for your Windows region)", Themes.Get(_s.ThemeId));
            if (v == null) return;
            v = v.Trim().ToUpperInvariant();
            if (v.Length != 0 && (v.Length != 3 || !v.All(char.IsLetter))) return;
            _s.ChatCurrency = v;
            curBtn.Text = v.Length > 0 ? v : "Automatic";
            Changed();
        };
        Row("Your currency", "Ask it \"what's the gold rate today\", \"bitcoin price\", \"100 dollars in rupees\", \"weather in Rome\" or \"best places in Italy\" and the answer comes on a card. Prices show in this currency.", curBtn);
        Row("Tell it what you're doing", "Shares only the kind of app you're in (\"coding\", \"music\"), never window titles or anything on screen.",
            Switch(_s.ChatContext, v => _s.ChatContext = v));
        var editChar = Button("Edit character", 130, "square-pen");
        editChar.Click += (_, _) =>
        {
            Companion.EnsureCharacter();
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{Companion.CharacterPath}\"") { UseShellExecute = true }); } catch { }
        };
        var resetChar = Button("Reset character", 130);
        resetChar.Click += (_, _) => Companion.ResetCharacter();
        Row("Character", "Who it is and how it talks, in a short Markdown file (character.md). It's read before every message, so it stays in character; save the file and the next reply uses it.", editChar);
        Row("Reset character", "Puts the character sheet back to the original.", resetChar);
        var forget = Button("Clear chat", 120);
        forget.Click += (_, _) => IslandWindow.Instance?.Companion?.ClearChat();
        var removeKey = Button("Remove key", 120);
        removeKey.Click += (_, _) => { _s.ChatKey = ""; _s.ChatModel = ""; keyBtn.Text = "Add key"; Changed(); };
        Row("Chat history", "Kept on this PC so it remembers a little. Clearing deletes it.", forget);
        Row("Remove key", "Deletes your Gemini key from this PC.", removeKey);

        NewGroup("Reactions");
        Row("Typing", "Counts how fast you type (never what) for the typing pose, and spots one secret word.",
            Switch(_s.CompanionTyping, v => { _s.CompanionTyping = v; IslandWindow.Instance?.Companion?.SetTyping(v); }));
        foreach (var (id, name, about) in Companion.Groups)
            Row(name, about, Switch(!_s.CompanionOff.Contains(id), v =>
            {
                _s.CompanionOff.Remove(id);
                if (!v) _s.CompanionOff.Add(id);
            }));

        // ===== Performance =====
        NewPage("performance", "Performance", "gauge", "cacad runs on one engine, CX2. Pick what it should go for.");
        NewGroup("CX2 engine");
        string ram = $"{Math.Ceiling(CX2.TotalMemoryGb() * 2 - 0.3) / 2:0.#} GB";
        Row("Mode", $"Your PC has {ram} of memory: {(CX2.Suggested == CX2.BalancedMode ? "Balanced" : "Performance")} suits it.",
            Seg(new[] { (CX2.Performance, "Performance"), (CX2.BalancedMode, "Balanced") }, _s.PowerMode, v => _s.PowerMode = v, 260));
        Row("Performance", "Everything at its smoothest: live refracting glass, pill surfaces that flow at double rate, and a visualizer and dancing companion that move on every frame of your display. cacad's taskbar keeps its live glass and its moving types, and cursor skins spin at 30 frames a second.",
            new Label { AutoSize = true });
        Row("Balanced", "For PCs with little memory, even 2 GB. All features stay except the brightness bar. Surfaces and album covers hold still, Liquid and Prism glass become frosted, the visualizer and the companion's dancing follow a made-up rhythm instead of the real sound, and the companion moves more calmly. On cacad's taskbar, Dotfield and the orb hold still until you touch them and the LED display scrolls slower; cursor skins spin with fewer frames. Opening and closing stay smooth, and your choices come back when you switch.",
            new Label { AutoSize = true });
        NewGroup("Cache");
        var clean = Button("Clear cache", 120);
        var cacheRow = Row("Clear cache", CacheText(null), clean);
        void Measure() => Task.Run(() =>
        {
            long n = CacheCleaner.Size();
            try { if (cacheRow.IsHandleCreated) cacheRow.BeginInvoke(() => cacheRow.About = CacheText(n)); } catch { }
        });
        cacheRow.HandleCreated += (_, _) => Measure();
        clean.Click += (_, _) =>
        {
            if (!clean.Enabled) return;
            clean.Enabled = false;
            clean.Text = "Clearing…";
            Task.Run(() =>
            {
                long freed = 0;
                try { freed = CacheCleaner.Clean(all: true); } catch { }
                try
                {
                    BeginInvoke(() =>
                    {
                        CX2.LetGo();
                        clean.Enabled = true;
                        clean.Text = freed > 0 ? $"Freed {CacheCleaner.Text(freed)}" : "All clear";
                        Measure();
                    });
                }
                catch { }
            });
        };
        NewGroup("Right now");
        var live = new StatBadge("", CX2.Stats(), -1) { Width = Dpi.S(320) };
        var liveTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        liveTimer.Tick += (_, _) => { if (Visible) live.Sub = CX2.Stats(); };
        liveTimer.Start();
        live.Disposed += (_, _) => liveTimer.Dispose();
        Row("cacad's use of your PC", "Live.", live);

        // ===== About =====
        NewPage("about", "About", "globe", $"cacad {Updater.CurrentText} · free and open source under the GPL-3.0.");
        NewGroup("Updates");
        Row("Updates", "New versions come from cacad's GitHub releases. Automatic installs them the next time your PC is idle (a quick restart; settings stay).",
            Seg(new[] { ("auto", "Automatic"), ("notify", "Just tell me"), ("off", "Off") }, _s.Updates, v => _s.Updates = v, 320), below: true);
        var check = Button("Check now", 130, "download");
        check.Primary = true;
        check.Enabled = Updater.Enabled;
        check.Click += (_, _) => { if (Updater.Instance is { } u) _ = u.Check(true); };
        _versionRow = Row($"Version {Updater.CurrentText}", "", check);
        var news = Button("Show", 130, "zap");
        news.Click += (_, _) => WhatsNewForm.Open();
        Row("What's new", "The page that opens after an update.", news);

        NewGroup("Your data");
        var open = Button("Open folder", 130, "folder-open");
        open.Click += (_, _) => Shell.Open(SettingsStore.DataDir);
        Row("Stays on this PC", "Settings, clipboard history, notes, screen time and the shelf live in your AppData folder. cacad goes online only for lyrics, weather, calendar links you add, and updates.", open);
        var repo = Button("GitHub", 110, "external-link");
        repo.Click += (_, _) => Shell.Open("https://github.com/" + Updater.Repo);
        Row("Source code", "Issues and pull requests welcome.", repo);
    }

    private static string CacheText(long? size) =>
        (size is { } n ? $"{CacheCleaner.Text(n)} right now. " : "") +
        "Leftovers of older versions, downloaded chat pictures, saved lyrics and logs. cacad also does this by itself when they grow too big. Your settings, notes, chats, clipboard and shelf are never touched.";

    private static FlowLayoutPanel Pair(Control a, Control b)
    {
        var f = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.Transparent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        a.Margin = new Padding(0, 0, Dpi.S(8), 0);
        b.Margin = Padding.Empty;
        f.Controls.Add(a);
        f.Controls.Add(b);
        return f;
    }
}

/// <summary>One card of settings rows, rounded, with hairlines between the rows.</summary>
internal sealed class GroupCard : Panel
{
    private readonly List<RowPanel> _rows = new();
    public event Action? Grew;

    public GroupCard()
    {
        DoubleBuffered = true;
        BackColor = Color.Transparent;
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
    }

    public void Add(RowPanel row)
    {
        _rows.Add(row);
        Controls.Add(row);
        row.SizeChanged += (_, _) => { Restack(); Grew?.Invoke(); };
        Restack();
    }

    public void Restack()
    {
        int y = Dpi.S(4);
        foreach (var r in _rows)
        {
            r.Location = new Point(Dpi.S(4), y);
            r.Width = Width - Dpi.S(8);
            y += r.Height + 1;   // the hairline between rows shows in the gap
        }
        Height = y + Dpi.S(4);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Ui.Bg);
        PaintCard(e.Graphics);
    }

    /// <summary>The card without its rows, at the graphics' origin.</summary>
    public void PaintCard(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using var path = Ui.Round(r, Dpi.F(16));
        using (var b = new SolidBrush(Ui.Card)) g.FillPath(b, path);
        using (var pen = new Pen(Color.FromArgb(34, 255, 255, 255))) g.DrawPath(pen, path);
        using var line = new Pen(Color.FromArgb(22, 255, 255, 255));
        for (int i = 1; i < _rows.Count; i++)
            g.DrawLine(line, Dpi.F(22), _rows[i].Top - 1, Width - Dpi.F(22), _rows[i].Top - 1);
    }
}

/// <summary>A row of a group: its name, a line about it, and its control. Lights up softly under the pointer.</summary>
internal sealed class RowPanel : Panel
{
    private readonly Label _title, _about;
    private readonly Control _control;
    private readonly bool _below;
    private float _hover, _flash;

    public RowPanel(string title, string about, Control control, bool below, int width)
    {
        _control = control;
        _below = below;
        DoubleBuffered = true;
        BackColor = Color.Transparent;
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        _title = new Label { Text = title, Font = Ui.Font(9.75f, FontStyle.Bold), ForeColor = Ui.Text, AutoSize = false, BackColor = Color.Transparent };
        _about = new Label { Text = about, Font = Ui.Font(8.75f), ForeColor = Ui.Dim, AutoSize = false, BackColor = Color.Transparent };
        try { control.BackColor = Color.Transparent; } catch (ArgumentException) { control.BackColor = Ui.Card; }   // some controls can't be see-through
        Controls.Add(_title);
        Controls.Add(_about);
        Controls.Add(control);
        Width = width - Dpi.S(8);
        foreach (Control c in new Control[] { this, _title, _about })
        {
            c.MouseEnter += (_, _) => Hover();
            c.MouseLeave += (_, _) => Hover();
        }
        control.MouseEnter += (_, _) => Hover();
        control.MouseLeave += (_, _) => Hover();
        control.SizeChanged += (_, _) => Arrange();
        Arrange();
    }

    public string About
    {
        get => _about.Text;
        set { _about.Text = value; Arrange(); }
    }

    private void Arrange()
    {
        int padX = Dpi.S(20), padY = Dpi.S(14);
        int textW = _below ? Width - padX * 2 : Width - _control.Width - padX * 2 - Dpi.S(20);
        textW = Math.Max(Dpi.S(80), textW);
        _title.SetBounds(padX, padY, textW, Dpi.S(20));
        int aboutH = string.IsNullOrEmpty(_about.Text) ? 0 : TextRenderer.MeasureText(_about.Text, _about.Font, new Size(textW, 999), TextFormatFlags.WordBreak).Height;
        _about.SetBounds(padX, padY + Dpi.S(21), textW, aboutH);
        int textBottom = string.IsNullOrEmpty(_about.Text) ? padY + Dpi.S(20) : _about.Bottom;
        int h;
        if (_below)
        {
            _control.Width = Width - padX * 2;
            _control.Location = new Point(padX, textBottom + Dpi.S(12));
            h = _control.Bottom + padY + Dpi.S(2);
        }
        else
        {
            h = Math.Max(textBottom + padY, _control.Height + padY * 2);
            _control.Location = new Point(Width - _control.Width - padX, (h - _control.Height) / 2);
        }
        if (Height != h) Height = h;
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }

    private void Hover() => UiAnim.Run(() =>
    {
        bool inside = Visible && ClientRectangle.Contains(PointToClient(Cursor.Position));
        bool m = UiAnim.Ease(ref _hover, inside ? 1 : 0, 12) | UiAnim.Ease(ref _flash, 0, 1.6f);
        Invalidate();
        return m;
    });

    /// <summary>Glow for a moment (found through search).</summary>
    public void Flash() { _flash = 1; Hover(); }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.Card);
        float a = Math.Max(_hover * 0.05f, _flash * 0.22f);
        if (a <= 0.003f) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Ui.Round(new RectangleF(Dpi.F(2), Dpi.F(2), Width - Dpi.F(4), Height - Dpi.F(4)), Dpi.F(12));
        var col = _flash > _hover * 0.25f ? Ui.Blue : Color.White;
        using var b = new SolidBrush(Color.FromArgb((int)(255 * a), col));
        g.FillPath(b, path);
    }
}

/// <summary>A small readout: a bold line, a dim line, and optionally a progress bar.</summary>
internal sealed class StatBadge : Control
{
    private readonly string _main;
    private string _sub;
    private readonly float _progress;
    private float _shown;

    public StatBadge(string main, string sub, float progress)
    {
        _main = main; _sub = sub; _progress = progress;
        Size = new Size(Dpi.S(230), Dpi.S(main.Length == 0 ? 26 : 48));
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        if (progress >= 0) UiAnim.Run(() => { bool m = UiAnim.Ease(ref _shown, Math.Clamp(_progress, 0, 1), 4); Invalidate(); return m; });
    }

    public string Sub { get => _sub; set { _sub = value; Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int y = 0;
        if (_main.Length > 0)
        {
            using var f = Ui.Font(10.5f, FontStyle.Bold);
            TextRenderer.DrawText(g, _main, f, new Rectangle(0, 0, Width, Dpi.S(20)), Ui.Text, TextFormatFlags.Right | TextFormatFlags.NoPadding);
            y = Dpi.S(20);
        }
        using (var f = Ui.Font(8.75f))
            TextRenderer.DrawText(g, _sub, f, new Rectangle(0, y, Width, Dpi.S(18)), Ui.Dim, TextFormatFlags.Right | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        if (_progress < 0) return;
        var track = new RectangleF(Width - Dpi.F(150), Height - Dpi.F(6), Dpi.F(150), Dpi.F(4));
        using (var p = Ui.Round(track, Dpi.F(2))) using (var b = new SolidBrush(Ui.Knob)) g.FillPath(b, p);
        using (var p = Ui.Round(new RectangleF(track.X, track.Y, Math.Max(Dpi.F(4), track.Width * _shown), track.Height), Dpi.F(2))) using (var b = new SolidBrush(Ui.Blue)) g.FillPath(b, p);
    }
}

/// <summary>The sidebar's search field: a rounded box with a magnifier.</summary>
internal sealed class SearchBox : Panel
{
    public readonly TextBox Box;
    private readonly Label _hint;
    private float _focus;

    public SearchBox()
    {
        DoubleBuffered = true;
        BackColor = Color.Transparent;
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        Cursor = Cursors.IBeam;
        Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(31, 31, 35), ForeColor = Ui.Text, Font = Ui.Font(9.5f) };
        // Our own hint over the box (Windows hides a placeholder while the box has focus, and it gets focus on open).
        _hint = new Label { Text = "Search settings", ForeColor = Color.FromArgb(118, 118, 126), BackColor = Color.FromArgb(31, 31, 35), Font = Ui.Font(9.5f), AutoSize = false, Cursor = Cursors.IBeam };
        _hint.Click += (_, _) => Box.Focus();
        Box.TextChanged += (_, _) => _hint.Visible = Box.TextLength == 0;
        Controls.Add(_hint);
        Controls.Add(Box);
        _hint.BringToFront();
        Click += (_, _) => Box.Focus();
        Box.GotFocus += (_, _) => Animate();
        Box.LostFocus += (_, _) => Animate();
        Box.KeyDown += (_, e) => { if (e.KeyCode == System.Windows.Forms.Keys.Escape && Box.Text.Length > 0) { Box.Text = ""; e.SuppressKeyPress = true; e.Handled = true; } };
    }

    /// <summary>The colour of the pill: solid, because a text box can't be see-through.</summary>
    public Color Fill { get; private set; }

    public void SetFill(Color c)
    {
        Fill = c;
        Box.BackColor = _hint.BackColor = c;
        _hint.ForeColor = PillButton.Mix(c, Color.White, 0.6f);
        Invalidate();
    }

    private void Animate() => UiAnim.Run(() => { bool m = UiAnim.Ease(ref _focus, Box.Focused ? 1 : 0, 14); Invalidate(); return m; });

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        int h = Box.PreferredHeight;
        Box.SetBounds(Dpi.S(38), (Height - h) / 2, Width - Dpi.S(54), h);
        _hint.SetBounds(Box.Left, Box.Top, Box.Width, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using var path = Ui.Round(r, r.Height / 2);
        using (var b = new SolidBrush(Fill)) g.FillPath(b, path);
        using (var pen = new Pen(Color.FromArgb((int)(24 + 130 * _focus), 255, 255, 255), Dpi.F(1))) g.DrawPath(pen, path);
        int ip = Dpi.S(16);
        g.DrawImage(UiIcons.Get("search", ip, Color.FromArgb(230, 255, 255, 255)), (Height - ip) / 2, (Height - ip) / 2);
    }
}

/// <summary>A search result: the setting's name and the page it lives on.</summary>
internal sealed class SearchHit : Control
{
    private readonly string _page, _icon;
    private float _hover;

    public SearchHit(string title, string page, string icon)
    {
        Text = title; _page = page; _icon = icon;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Bg;
    }

    private void Animate() => UiAnim.Run(() =>
    {
        bool inside = Visible && ClientRectangle.Contains(PointToClient(Cursor.Position));
        bool m = UiAnim.Ease(ref _hover, inside ? 1 : 0, 16);
        Invalidate();
        return m;
    });

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Animate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Animate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using var path = Ui.Round(r, Dpi.F(14));
        using (var b = new SolidBrush(PillButton.Mix(Ui.Card, Color.FromArgb(42, 42, 48), _hover))) g.FillPath(b, path);
        using (var pen = new Pen(Color.FromArgb(30 + (int)(40 * _hover), 255, 255, 255))) g.DrawPath(pen, path);
        int ip = Dpi.S(17);
        g.DrawImage(UiIcons.Get(_icon, ip, PillButton.Mix(Ui.Dim, Ui.Blue, _hover)), Dpi.S(18), (Height - ip) / 2);
        using var tf = Ui.Font(9.75f, FontStyle.Bold);
        TextRenderer.DrawText(g, Text, tf, new Rectangle(Dpi.S(48), 0, Width - Dpi.S(200), Height), Ui.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        using var pf = Ui.Font(8.75f);
        TextRenderer.DrawText(g, _page + "  ›", pf, new Rectangle(0, 0, Width - Dpi.S(20), Height), Ui.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
    }
}

internal static class StartupRegistrar
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue("cacad") != null;
            }
            catch { return false; }
        }
    }

    public static void SetEnabled(bool enable)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (key == null) return;
            if (enable) key.SetValue("cacad", $"\"{Environment.ProcessPath ?? Application.ExecutablePath}\"");
            else key.DeleteValue("cacad", false);
        }
        catch { /* non-fatal */ }
    }
}
