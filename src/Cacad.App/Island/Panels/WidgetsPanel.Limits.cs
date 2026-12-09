using SkiaSharp;

namespace Cacad;

/// <summary>App time limits on the Widgets tab: a line at the foot of the clock tile with the limit closest to running
/// out; pressing it opens today's apps, each with − and + for its daily limit. See <see cref="AppLimits"/>.</summary>
public sealed partial class WidgetsPanel
{
    private SKRect _limitRow;
    private bool _limits;          // the full view shows limits (not screen time)
    private readonly List<(SKRect R, string App, int Way)> _steps = new();

    private static readonly SKColor LimitAmber = new(255, 190, 80), LimitRed = new(255, 105, 97);

    private static SKColor LimitColor(Frame f, double used, double limit) =>
        used >= limit ? LimitRed : used >= limit * 0.8 ? LimitAmber : f.Theme.Accent;

    private void DrawLimitRow(Frame f, SKRect r)
    {
        var c = f.C;
        float a = f.A;
        _limitRow = SKRect.Create(r.Left + 8, r.Bottom - 27, r.Width - 16, 22);
        float k = Hov(f, "limits", G.In(_limitRow, f.Pointer));
        HoverSquare(f, _limitRow, 6, k);
        using var sub = Fonts.Sub(11.5f);
        using var mono = Fonts.Mono(10);
        float y = _limitRow.MidY;
        Icons.Draw(c, "hourglass", r.Left + 19, y, 12, G.Paper(0.6f * a));
        var all = AppLimits.Instance?.All();
        if (all is not { Count: > 0 })
        {
            G.Text(c, "Set app limits", r.Left + 30, y + 4, sub, G.Paper(0.75f * a));
            Icons.Draw(c, "chevron-right", r.Right - 18, y, 12, G.Paper((0.4f + 0.5f * k) * a));
            return;
        }
        var (_, name, _, used, limit) = all[0];
        string left = used >= limit ? "time's up" : $"{ScreenTime.Format(limit - used)} left";
        float tw = G.Measure(mono, left), right = r.Right - 14;
        G.Text(c, G.Ellipsize(name, sub, right - tw - 8 - (r.Left + 30)), r.Left + 30, y + 2, sub, G.Paper(0.8f * a));
        G.Text(c, left, right, y + 2, mono, LimitColor(f, used, limit).WithAlpha(G.A(0.95f * a)), SKTextAlign.Right);
        float x = r.Left + 30, w = right - x;
        G.Pill(c, x, y + 6.5f, w, 2.5f, G.White(0.1f * a));
        G.Pill(c, x, y + 6.5f, Math.Max(2.5f, w * (float)Math.Min(1, used / limit)), 2.5f, LimitColor(f, used, limit).WithAlpha(G.A(0.9f * a)));
    }

    private void DrawLimits(Frame f)
    {
        var c = f.C;
        float a = f.A;
        using var head = Fonts.Med(13);
        using var sub = Fonts.Sub(11.5f);
        using var mono = Fonts.Mono(10.5f);
        Back(f);
        G.Text(c, "App limits", 42, 49.5f, head, G.Paper(a));
        G.Text(c, "a day, per app", 42 + G.Measure(head, "App limits") + 8, 49.5f, sub, G.Paper(0.45f * a));
        _steps.Clear();
        if (Time is not { } st || AppLimits.Instance is not { } limits) return;

        // The apps with a limit first, then the rest used in the last week.
        var rows = limits.All().Select(l => (l.Key, l.Name, l.Path)).ToList();
        rows.AddRange(st.Get(7).Apps.Where(u => rows.All(r => r.Key != u.Key)).Take(40).Select(u => (u.Key, u.Name, u.Path)));
        if (rows.Count == 0 || !st.On)
        {
            Icons.Draw(c, "hourglass", f.W / 2, 104, 24, G.Paper(0.35f * a));
            G.Text(c, st.On ? "Nothing yet. Apps you use show up here to set a limit on." : "Limits need screen time. Turn it on in Settings › Live.", f.W / 2, 140, sub, G.Paper(0.5f * a), SKTextAlign.Center);
            return;
        }

        const float rowH = 33;
        var view = SKRect.Create(16, 64, f.W - 32, 134);
        _maxScroll = Math.Max(0, rows.Count * rowH - view.Height);
        _scrollTo = Math.Clamp(_scrollTo, 0, _maxScroll);
        _scroll = G.Ease(_scroll, _scrollTo, 16, f.Dt);
        if (Math.Abs(_scroll - _scrollTo) < 0.3f) _scroll = _scrollTo; else Host.Invalidate();
        c.Save();
        c.ClipRect(view);
        for (int i = 0; i < rows.Count; i++)
        {
            float y = view.Top + i * rowH - _scroll;
            if (y + rowH < view.Top || y > view.Bottom) continue;
            var (key, name, path) = rows[i];
            double used = st.Today(key), limit = limits.Limit(key);
            float L = view.Left, R = view.Right - 8, mid = y + 13;
            var img = path.Length > 0 ? ShellImages.Get(path, 48) : null;
            if (img != null) G.Image(c, img, SKRect.Create(L, mid - 10, 20, 20), a);
            else Icons.Draw(c, "monitor", L + 10, mid, 18, G.Paper(0.6f * a));

            // −  1h  +
            var plus = SKRect.Create(R - 24, mid - 12, 24, 24);
            var minus = SKRect.Create(R - 102, mid - 12, 24, 24);
            void Button(SKRect r, string icon, int way, bool on)
            {
                bool over = view.Contains(r.MidX, r.MidY) && G.In(r, f.Pointer);
                float k = Hov(f, icon + key, over && on);
                G.Fill(c, r, 8, G.White((on ? 0.08f + 0.1f * k : 0.04f) * a));
                Icons.Draw(c, icon, r.MidX, r.MidY, 12, G.Paper((on ? 0.7f + 0.3f * k : 0.25f) * a));
                if (on && r.MidY > view.Top && r.MidY < view.Bottom) _steps.Add((r, key, way));
            }
            Button(minus, "minus", -1, limit > 0);
            Button(plus, "plus", 1, true);
            G.Text(c, limit > 0 ? ScreenTime.Format(limit) : "no limit", (minus.Right + plus.Left) / 2, mid + 4, mono, G.Paper((limit > 0 ? 0.95f : 0.4f) * a), SKTextAlign.Center);

            float tx = L + 29, tw = minus.Left - 14 - tx;
            string t = used > 0 ? $"{ScreenTime.Format(used)} today" : "not today";
            float uw = G.Measure(mono, t);
            G.Text(c, G.Ellipsize(name, sub, tw - uw - 8), tx, mid + 1, sub, G.Paper(0.9f * a));
            G.Text(c, t, tx + tw, mid + 1, mono, G.Paper(0.5f * a), SKTextAlign.Right);
            G.Pill(c, tx, mid + 7, tw, 2.5f, G.White(0.1f * a));
            if (limit > 0) G.Pill(c, tx, mid + 7, Math.Max(2.5f, tw * (float)Math.Min(1, used / limit)), 2.5f, LimitColor(f, used, limit).WithAlpha(G.A(0.9f * a)));
        }
        c.Restore();
        if (_maxScroll > 0)
        {
            float th = Math.Max(18, view.Height * view.Height / (rows.Count * rowH));
            G.Pill(c, view.Right - 2.5f, view.Top + (view.Height - th) * (_scroll / _maxScroll), 2.5f, th, G.White(0.22f * a));
        }
    }

    private void ClickLimits(SKPoint p)
    {
        if (_back.Contains(p)) { OpenDetail(false); return; }
        foreach (var (r, app, way) in _steps)
            if (r.Contains(p)) { AppLimits.Instance?.Step(app, way); return; }
    }
}
