using SkiaSharp;

namespace Cacad;

public sealed partial class CacadDock
{
    private static List<ShellApps.Entry>? _allApps;
    private readonly Dictionary<string, App> _foundCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What Command found for the text typed so far (apps from the Start menu).</summary>
    public List<App> Found = new();

    public void LoadAllApps() => _allApps ??= ShellApps.All();

    public void Find(string q)
    {
        q = q.Trim();
        if (q.Length == 0) { Found = new(); return; }
        LoadAllApps();
        var hits = _allApps!.Where(e => e.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(e => e.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) ? 0
                        : e.Name.Split(' ').Any(w => w.StartsWith(q, StringComparison.CurrentCultureIgnoreCase)) ? 1 : 2)
            .ThenBy(e => e.Name.Length).Take(9).ToList();
        var list = new List<App>();
        foreach (var e in hits)
        {
            if (!_foundCache.TryGetValue(e.Id, out var a))
            {
                a = new App { Key = "find:" + e.Id, Pin = e.Path, Name = e.Name, Icon = Image(e.Path) };
                _foundCache[e.Id] = a;
            }
            if (!Found.Contains(a)) { a.Appear.Snap(0); a.Slide.Snap(double.NaN); }
            a.Appear.To(1);
            list.Add(a);
        }
        Found = list;
    }
}

/// <summary>Liquid (a blob of glass that bulges toward the cursor) and Command (a search bar inside the dock that
/// finds your apps as you type).</summary>
internal sealed partial class DockWindow
{
    // ---------- Liquid ----------

    private readonly Spring _blobA = new(0, (170, 2 * Math.Sqrt(170) * 0.3), 0.002);
    private readonly Spring _blobX = new(0, (140, 2 * Math.Sqrt(140) * 0.75), 0.2);

    /// <summary>How far the glass (and what sits in it) bulges up at x.</summary>
    private float Rise(float x)
    {
        if (Type != "liquid") return 0;
        float a = (float)_blobA.Value;
        if (Math.Abs(a) < 0.003f) return 0;
        float d = (x - (float)_blobX.Value) / (_slot * 0.95f);
        return 11 * Scale * a * MathF.Exp(-d * d);
    }

    private void Liquid(SKCanvas c, SKRect r, byte glassA, float s)
    {
        float rad = r.Height / 2;
        using var p = new SKPath();
        p.MoveTo(r.Left + rad, r.Bottom);
        p.ArcTo(new SKRect(r.Left, r.Top, r.Left + 2 * rad, r.Bottom), 90, 180, false);
        for (float x = r.Left + rad; x <= r.Right - rad; x += 2)
        {
            float fade = Math.Clamp(Math.Min(x - (r.Left + rad), r.Right - rad - x) / rad + 0.4f, 0, 1);
            p.LineTo(x, r.Top - Rise(x) * 1.1f * fade);
        }
        p.LineTo(r.Right - rad, r.Top);
        p.ArcTo(new SKRect(r.Right - 2 * rad, r.Top, r.Right, r.Bottom), 270, 180, false);
        p.Close();

        using (var shadow = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(55), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6 * s) })
        { c.Save(); c.Translate(0, 2 * s); c.DrawPath(p, shadow); c.Restore(); }
        float top = r.Top - 12 * s;
        if (GlassPath(c, p, s)) return;
        using (var fill = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, r.Bottom),
                   new[] { new SKColor(58, 60, 72, glassA), new SKColor(20, 20, 26, glassA) }, null, SKShaderTileMode.Clamp) })
            c.DrawPath(p, fill);
        using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = SKColors.White.WithAlpha(38) })
            c.DrawPath(p, rim);
        using (var shine = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f,
                   Shader = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, r.Top + r.Height * 0.5f), new[] { SKColors.White.WithAlpha(90), SKColors.White.WithAlpha(0) }, null, SKShaderTileMode.Clamp) })
            c.DrawPath(p, shine);
        // A glint riding on the bulge.
        float a = (float)Math.Clamp(_blobA.Value, 0, 1);
        if (a > 0.02f)
        {
            float bx = (float)_blobX.Value, by = r.Top - Rise(bx) * 1.1f + 4 * s;
            using var g = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(46 * a)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3 * s) };
            c.DrawOval(bx, by, _slot * 0.42f, 2.5f * s, g);
        }
    }

    // ---------- Command ----------

    public string Query = "";
    private CommandBox? _cmdBox;
    private readonly Spring _searchW = new(double.NaN, (300, 2 * Math.Sqrt(300) * 0.85), 0.2);
    private SKRect _pill;

    private void SearchPill(SKCanvas c, SKRect r, float icon, float s)
    {
        var p = new SKRect(r.Left + 2 * s, r.Top + 5 * s, r.Right - 2 * s, r.Bottom - 5 * s);
        _pill = p;
        float rad = p.Height / 2;
        bool open = _cmdBox != null;
        using (var bg = new SKPaint { IsAntialias = true, Color = open ? new SKColor(46, 46, 54) : SKColors.White.WithAlpha(20) })
            c.DrawRoundRect(p, rad, rad, bg);
        using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = open ? new SKColor(120, 190, 255, 160) : SKColors.White.WithAlpha(30) })
            c.DrawRoundRect(p, rad, rad, rim);
        Icons.Draw(c, "search", p.Left + rad + 2 * s, p.MidY, icon * 0.56f, new SKColor(235, 235, 240), 2f);
        if (!open)
        {
            using var font = Fonts.Med(12.5f * s);
            using var tp = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(140) };
            c.DrawText("Find an app", p.Left + rad * 2 + 6 * s, p.MidY + font.Size * 0.36f, SKTextAlign.Left, font, tp);
        }
        else PlaceBox();
    }

    private void PlaceBox()
    {
        if (_cmdBox == null) return;
        float rad = _pill.Height / 2;
        var tl = PointToScreen(new Point((int)(_pill.Left + rad * 2 + 4 * Scale), (int)(_pill.Top + 2 * Scale)));
        var size = new Size((int)(_pill.Width - rad * 3 - 4 * Scale), (int)(_pill.Height - 4 * Scale));
        if (_cmdBox.Location != tl || _cmdBox.Size != size) _cmdBox.Bounds = new Rectangle(tl, size);
    }

    private void OpenCommand(SKRect r)
    {
        if (_cmdBox != null) { CacadDock.Activate(_cmdBox.Handle); return; }
        _d.LoadAllApps();
        _cmdBox = new CommandBox(Scale);
        _cmdBox.Typed += q => { Query = q; _d.Find(q); _dirty = true; };
        _cmdBox.Enter += () =>
        {
            if (_d.Found.Count > 0) _d.Launch(_d.Found[0]);
            CloseCommand();
        };
        _cmdBox.Gone += () => { _cmdBox = null; Query = ""; _d.Find(""); _dirty = true; };
        _pill = new SKRect(r.Left + 2 * Scale, r.Top + 5 * Scale, r.Right - 2 * Scale, r.Bottom - 5 * Scale);
        PlaceBox();
        _cmdBox.Show();
        CacadDock.Activate(_cmdBox.Handle);
        _cmdBox.FocusText();
        _dirty = true;
    }

    private void CloseCommand()
    {
        var b = _cmdBox;
        _cmdBox = null;
        Query = "";
        _d.Find("");
        try { b?.Close(); } catch { }
        _dirty = true;
    }
}

/// <summary>The text box Command types into: a borderless box laid over the dock's search pill (the dock never takes
/// focus itself, so typing needs a window that can).</summary>
internal sealed class CommandBox : Form
{
    private readonly TextBox _text = new();
    public event Action<string>? Typed;
    public new event Action? Enter;
    public event Action? Gone;
    private bool _gone;

    public CommandBox(float scale)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.FromArgb(46, 46, 54);
        _text.BorderStyle = BorderStyle.None;
        _text.BackColor = BackColor;
        _text.ForeColor = Color.FromArgb(240, 240, 245);
        _text.Font = new Font("Segoe UI", 10.5f);
        _text.PlaceholderText = "Type an app's name";
        _text.TextChanged += (_, _) => Typed?.Invoke(_text.Text);
        _text.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; Enter?.Invoke(); }
            else if (e.KeyCode == Keys.Escape) { e.Handled = e.SuppressKeyPress = true; Close(); }
        };
        Controls.Add(_text);
        Deactivate += (_, _) => BeginInvoke(Close);
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; }   // toolwindow: no taskbar button, no Alt+Tab
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int h = _text.PreferredHeight;
        _text.Bounds = new Rectangle(2, Math.Max(0, (ClientSize.Height - h) / 2), Math.Max(10, ClientSize.Width - 4), h);
    }

    public void FocusText() { _text.Focus(); _text.Select(); }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        if (!_gone) { _gone = true; Gone?.Invoke(); }
    }
}
