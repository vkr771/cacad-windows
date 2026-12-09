using System.Globalization;
using SkiaSharp;

namespace Cacad;

/// <summary>Screen time on the Widgets tab: a tile with today's total and top apps; pressing it opens the whole card
/// as a day, week or month of bars and every app used. See <see cref="Cacad.ScreenTime"/>.</summary>
public sealed partial class WidgetsPanel
{
    private static readonly (int days, string label)[] Ranges = { (1, "Day"), (7, "Week"), (30, "Month") };

    private bool _detail;          // the full view is open
    private float _detailK;        // 0 tiles .. 1 full view
    private int _range = 7;
    private float _scroll, _scrollTo, _maxScroll;
    private SKRect _timeTile, _back;
    private readonly SKRect[] _rangeChips = new SKRect[3];
    private ScreenTime? _sample;   // test pictures

    private ScreenTime? Time => _sample ?? ScreenTime.Instance;

    private void OpenDetail(bool open)
    {
        _detail = open;
        _scroll = _scrollTo = 0;
        Host.Relayout();
    }

    private void DrawTimeTile(Frame f, SKRect r)
    {
        var c = f.C;
        float a = f.A;
        _timeTile = r;
        float k = Hov(f, "time", G.In(r, f.Pointer));
        Tile(f, r, k);
        using var head = Fonts.Med(12);
        using var sub = Fonts.Sub(11.5f);
        using var mono = Fonts.Mono(10);
        Icons.Draw(c, "clock", r.Left + 21, r.Top + 16, 13, G.Paper(0.7f * a));
        G.Text(c, "Screen time", r.Left + 32, r.Top + 20, head, G.Paper(a));
        Icons.Draw(c, "chevron-right", r.Right - 16, r.Top + 16, 12, G.Paper((0.4f + 0.5f * k) * a));
        if (Time is not { } st) return;
        var today = st.Get(1);
        if (today.Total > 0) G.Text(c, ScreenTime.Format(today.Total), r.Right - 26, r.Top + 20, mono, G.Paper(0.8f * a), SKTextAlign.Right);
        if (today.Apps.Count == 0)
        {
            G.Text(c, st.On ? "Counting from now" : "Off in Settings › Live", r.Left + 14, r.Top + 46, sub, G.Paper(0.45f * a));
            return;
        }
        for (int i = 0; i < Math.Min(2, today.Apps.Count); i++)
            AppRow(f, today.Apps[i], today.Apps[0].Seconds, r.Left + 14, r.Top + 28 + i * 20, r.Width - 28, 13);
    }

    /// <summary>An app: its icon, name, time, and a bar against the most used one.</summary>
    private static void AppRow(Frame f, ScreenTime.Use app, double most, float x, float y, float w, float icon)
    {
        var c = f.C;
        float a = f.A, tx = x + icon + 7;
        using var sub = Fonts.Sub(11.5f);
        using var mono = Fonts.Mono(10);
        string time = ScreenTime.Format(app.Seconds);
        var img = app.Path.Length > 0 ? ShellImages.Get(app.Path, 48) : null;
        if (img != null) G.Image(c, img, SKRect.Create(x, y + 1, icon, icon), a);
        else Icons.Draw(c, "monitor", x + icon / 2, y + 1 + icon / 2, icon, G.Paper(0.6f * a));
        G.Text(c, G.Ellipsize(app.Name, sub, x + w - tx - G.Measure(mono, time) - 8), tx, y + 10, sub, G.Paper(0.85f * a));
        G.Text(c, time, x + w, y + 10, mono, G.Paper(0.6f * a), SKTextAlign.Right);
        float bw = x + w - tx;
        G.Pill(c, tx, y + 13.5f, bw, 2.5f, G.White(0.1f * a));
        G.Pill(c, tx, y + 13.5f, Math.Max(2.5f, bw * (float)(app.Seconds / Math.Max(1, most))), 2.5f, f.Theme.Accent.WithAlpha(G.A(0.9f * a)));
    }

    private void DrawDetail(Frame f)
    {
        var c = f.C;
        float a = f.A;
        using var head = Fonts.Med(13);
        using var sub = Fonts.Sub(11.5f);
        using var mono = Fonts.Mono(9.5f);

        // Back, the title, and the period on the right.
        Back(f);
        G.Text(c, "Screen time", 42, 49.5f, head, G.Paper(a));
        float cx = f.W - 16;
        for (int i = Ranges.Length - 1; i >= 0; i--)
        {
            cx -= G.Measure(sub, Ranges[i].label) + 20;
            _rangeChips[i] = Chip(f, "range" + i, Ranges[i].label, cx, 34, _range == Ranges[i].days);
            cx -= 6;
        }
        if (Time is not { } st) return;
        var rep = st.Get(_range);
        if (rep.Apps.Count == 0)
        {
            Icons.Draw(c, "clock", f.W / 2, 104, 24, G.Paper(0.35f * a));
            G.Text(c, st.On ? "Nothing yet. Your apps show up here as you use them." : "Screen time is off. Turn it on in Settings › Live.",
                f.W / 2, 140, sub, G.Paper(0.5f * a), SKTextAlign.Center);
            return;
        }

        // Left: the total and the bars. Pointing at a bar reads it out.
        float left = 16, colW = MathF.Floor((f.W - 32 - 18) * 0.46f);
        const float chartTop = 112, chartBottom = 178;
        int n = rep.Bars.Length;
        float step = colW / n, barW = Math.Max(1.5f, step * (n <= 7 ? 0.62f : 0.68f));
        double most = _range == 1 ? 3600 : Math.Max(1, rep.Bars.Max());
        int over = f.Pointer is { } p && p.X >= left && p.X < left + colW && p.Y >= chartTop - 6 && p.Y < 198 ? Math.Min(n - 1, (int)((p.X - left) / step)) : -1;
        string total, about;
        if (over >= 0)
        {
            total = ScreenTime.Format(rep.Bars[over]);
            about = _range == 1 ? $"{Hour(over)} – {Hour((over + 1) % 24)}" : rep.First.AddDays(over).ToString("ddd d MMM", CultureInfo.InvariantCulture);
        }
        else
        {
            total = ScreenTime.Format(rep.Total);
            about = _range == 1 ? "today" : $"last {_range} days · {ScreenTime.Format(rep.Average)} a day";
        }
        using (var big = Fonts.Title(24)) G.Text(c, total, left, 86, big, G.Paper(a));
        G.Text(c, G.Ellipsize(about, sub, colW), left, 102, sub, G.Paper(0.55f * a));
        int nowBar = _range == 1 ? DateTime.Now.Hour : n - 1;
        for (int i = 0; i < n; i++)
        {
            float x = left + i * step + (step - barW) / 2, rad = Math.Min(3, barW / 2);
            float h = (float)Math.Min(1, rep.Bars[i] / most) * (chartBottom - chartTop);
            if (h < 0.5f) { G.Fill(c, x, chartBottom - 2, barW, 2, 1, G.White(0.12f * a)); continue; }
            h = Math.Max(3, h);
            float on = i == over ? 1 : i == nowBar && over < 0 ? 0.95f : over >= 0 ? 0.35f : 0.55f;
            G.Fill(c, x, chartBottom - h, barW, h, rad, f.Theme.Accent.WithAlpha(G.A(on * a)));
        }
        for (int i = 0; i < n; i++)
        {
            string? label = _range switch
            {
                1 => i % 6 == 0 ? Hour(i) : null,
                7 => rep.First.AddDays(i).ToString("ddd", CultureInfo.InvariantCulture)[..1],
                _ => i % 7 == 1 ? rep.First.AddDays(i).Day.ToString() : null,
            };
            if (label != null) G.Text(c, label, left + (i + 0.5f) * step, 192, mono, G.Paper((i == nowBar ? 0.9f : 0.45f) * a), _range == 1 && i == 0 ? SKTextAlign.Left : SKTextAlign.Center);
        }

        // Right: every app, most used first.
        const float rowH = 24;
        var view = SKRect.Create(left + colW + 18, 66, f.W - 16 - (left + colW + 18), 130);
        _maxScroll = Math.Max(0, rep.Apps.Count * rowH - view.Height);
        _scrollTo = Math.Clamp(_scrollTo, 0, _maxScroll);
        _scroll = G.Ease(_scroll, _scrollTo, 16, f.Dt);
        if (Math.Abs(_scroll - _scrollTo) < 0.3f) _scroll = _scrollTo; else Host.Invalidate();
        c.Save();
        c.ClipRect(view);
        for (int i = Math.Max(0, (int)(_scroll / rowH)); i < rep.Apps.Count; i++)
        {
            float y = view.Top + i * rowH - _scroll;
            if (y > view.Bottom) break;
            AppRow(f, rep.Apps[i], rep.Apps[0].Seconds, view.Left, y + 2, view.Width - 8, 16);
        }
        c.Restore();
        if (_maxScroll > 0)
        {
            float th = Math.Max(18, view.Height * view.Height / (rep.Apps.Count * rowH));
            G.Pill(c, view.Right - 2.5f, view.Top + (view.Height - th) * (_scroll / _maxScroll), 2.5f, th, G.White(0.22f * a));
        }
    }

    private void Back(Frame f)
    {
        _back = SKRect.Create(12, 33, 24, 24);
        float k = Hov(f, "back", G.In(_back, f.Pointer));
        HoverSquare(f, _back, 8, k);
        Icons.Draw(f.C, "chevron-left", _back.MidX, _back.MidY, 14, G.Paper((0.7f + 0.3f * k) * f.A));
    }

    private string Hour(int h) => _sample == null && Host.Settings.Clock24h ? $"{h:00}" : $"{(h + 11) % 12 + 1}{(h < 12 ? "am" : "pm")}";

    private void ClickDetail(SKPoint p)
    {
        if (_back.Contains(p)) { OpenDetail(false); return; }
        for (int i = 0; i < Ranges.Length; i++)
            if (_rangeChips[i].Contains(p)) { _range = Ranges[i].days; _scroll = _scrollTo = 0; return; }
    }

    public override bool Wheel(SKPoint p, int delta)
    {
        if (!_detail) return false;
        _scrollTo = Math.Clamp(_scrollTo - Math.Sign(delta) * 48, 0, _maxScroll);
        Host.Invalidate();
        return true;
    }

    public override void Hidden() { _detail = false; _detailK = 0; }

    /// <summary>Dev: the tile and the three views on made-up data, as one picture.</summary>
    internal static void RenderSheet(string path)
    {
        var store = new ScreenTime.Store();
        string[] exes = { "brave", "Code", "Discord", "explorer", "notepad", "steam", "Spotify", "A very long application name that goes on" };
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var e in exes) store.Apps[e] = new() { Name = e, Path = e == "explorer" ? win + @"\explorer.exe" : e == "notepad" ? win + @"\notepad.exe" : "" };
        var rnd = new Random(4);
        for (int d = 0; d < 30; d++)
        {
            var day = new ScreenTime.Day();
            for (int i = 0; i < exes.Length; i++) day.Apps[exes[i]] = rnd.Next(20, 9000) / (i + 1);
            double left = day.Apps.Values.Sum();
            for (int h = 9; h < 24; h++) { double v = Math.Min(left, rnd.Next(600, 3600)); day.Hours[h] = v; left -= v; }
            store.Days[DateTime.Today.AddDays(-d).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)] = day;
        }
        const int W = 440, H = 210;
        using var surface = SKSurface.Create(new SKImageInfo(W * 4 + 20, H * 4 + 20));
        var c = surface.Canvas;
        c.Clear(new SKColor(60, 60, 66));
        c.Scale(2);
        for (int i = 0; i < 4; i++)
        {
            var panel = new WidgetsPanel(null!) { _sample = ScreenTime.Sample(store), _range = i == 0 ? 7 : Ranges[i - 1].days };
            c.Save();
            c.Translate(i % 2 * (W + 5), i / 2 * (H + 5));
            G.Fill(c, SKRect.Create(0, 0, W, 204), 24, SKColors.Black);
            var f = new Frame { C = c, A = 1, W = W, H = 204, Dt = 0.016f };
            if (i == 0) panel.DrawTimeTile(f, SKRect.Create(228, 34, 196, 72)); else panel.DrawDetail(f);
            c.Restore();
        }
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }
}
