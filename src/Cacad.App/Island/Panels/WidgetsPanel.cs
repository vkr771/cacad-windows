using SkiaSharp;

namespace Cacad;

public sealed partial class WidgetsPanel : IslandPanel
{
    public WidgetsPanel(IIslandHost host) : base(host) { }

    public override string Id => "widgets";
    public override string Icon => "layout-grid";
    public override string Title => "Widgets";
    public override float Height => _detail ? 204 : 192;
    public override bool Animating => true; // clock seconds and live stats; throttled by the island

    public override void Draw(Frame f)
    {
        Host.Stats.Sample();
        // The tiles and the full screen time view cross-fade; only the one that is open answers the pointer.
        float to = _detail ? 1 : 0;
        _detailK = G.Ease(_detailK, to, 16, f.Dt);
        if (Math.Abs(_detailK - to) < 0.01f) _detailK = to; else Host.Invalidate();
        var (a, pointer) = (f.A, f.Pointer);
        if (_detailK < 1)
        {
            f.A = a * (1 - _detailK);
            f.Pointer = _detail ? null : pointer;
            DrawTiles(f);
        }
        if (_detailK > 0)
        {
            f.A = a * _detailK;
            f.Pointer = _detail ? pointer : null;
            if (_limits) DrawLimits(f); else DrawDetail(f);
        }
        (f.A, f.Pointer) = (a, pointer);
    }

    private void DrawTiles(Frame f)
    {
        float colW = (f.W - 32 - 8) / 2, l = 16, r = 16 + colW + 8, top = 34, rowH = 72;
        DrawClock(f, SKRect.Create(l, top, colW, rowH));
        DrawTimeTile(f, SKRect.Create(r, top, colW, rowH));
        DrawStats(f, SKRect.Create(l, top + rowH + 8, colW, rowH));
        DrawBattery(f, SKRect.Create(r, top + rowH + 8, colW, rowH));
    }

    private void DrawClock(Frame f, SKRect r)
    {
        var c = f.C;
        float a = f.A;
        Tile(f, r);
        var now = DateTime.Now;
        bool h24 = Host.Settings.Clock24h;
        using var big = Fonts.Title(28);
        using var ampm = Fonts.Med(12);
        using var small = Fonts.Med(11);
        string time = now.ToString(h24 ? "HH:mm" : "h:mm");
        G.Text(c, time, r.Left + 14, r.Top + 36, big, G.Paper(a));
        if (!h24) G.Text(c, now.ToString("tt"), r.Left + 18 + G.Measure(big, time), r.Top + 36, ampm, G.Paper(0.7f * a));
        G.Text(c, now.ToString("ddd").ToUpperInvariant(), r.Right - 14, r.Top + 22, small, G.Paper(0.7f * a), SKTextAlign.Right);

        DrawLimitRow(f, r);
    }

    private void DrawStats(Frame f, SKRect r)
    {
        var c = f.C;
        float a = f.A;
        Tile(f, r);
        var s = Host.Stats;
        using var head = Fonts.Med(12);
        using var mono = Fonts.Mono(11);
        Icons.Draw(c, "cpu", r.Left + 21, r.Top + 16, 13, G.Paper(0.7f * a));
        G.Text(c, "This PC", r.Left + 32, r.Top + 20, head, G.Paper(a));
        Meter(f, r.Left + 14, r.Top + 38, r.Width - 28, "CPU", s.Cpu, $"{s.Cpu * 100:0}%");
        Meter(f, r.Left + 14, r.Top + 58, r.Width - 28, "RAM", s.Ram, $"{s.RamUsedGb:0.0}/{s.RamTotalGb:0} GB");
    }

    private void Meter(Frame f, float x, float y, float w, string label, float value, string text)
    {
        using var mono = Fonts.Mono(10);
        G.Text(f.C, label, x, y, mono, G.Paper(0.55f * f.A));
        G.Text(f.C, text, x + w, y, mono, G.Paper(0.8f * f.A), SKTextAlign.Right);
        G.Pill(f.C, x, y + 4, w, 4, G.White(0.12f * f.A));
        var col = value > 0.85f ? new SKColor(255, 110, 100) : f.Theme.Accent;
        G.Pill(f.C, x, y + 4, Math.Max(4, w * value), 4, col.WithAlpha(G.A(f.A)));
    }

    private void DrawBattery(Frame f, SKRect r)
    {
        var c = f.C;
        float a = f.A;
        Tile(f, r);
        var (has, level, charging) = SystemStats.Battery();
        using var head = Fonts.Med(12);
        using var big = Fonts.Title(22);
        using var sub = Fonts.Sub(11.5f);
        if (!has)
        {
            Icons.Draw(c, "zap", r.Left + 21, r.Top + 16, 13, G.Paper(0.7f * a));
            G.Text(c, "Power", r.Left + 32, r.Top + 20, head, G.Paper(a));
            var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
            G.Text(c, up.TotalDays >= 1 ? $"{(int)up.TotalDays}d {up.Hours}h" : $"{up.Hours}h {up.Minutes}m", r.Left + 14, r.Top + 50, big, G.Paper(a));
            G.Text(c, "uptime · plugged in", r.Left + 14, r.Top + 64, sub, G.Paper(0.5f * a));
            return;
        }
        Icons.Draw(c, charging ? "battery-charging" : "battery", r.Left + 21, r.Top + 16, 14, G.Paper(0.7f * a));
        G.Text(c, "Battery", r.Left + 33, r.Top + 20, head, G.Paper(a));
        G.Text(c, $"{level * 100:0}%", r.Right - 14, r.Top + 50, big, G.Paper(a), SKTextAlign.Right);
        G.Text(c, charging ? "Plugged in" : "On battery", r.Left + 14, r.Top + 50, sub, G.Paper(0.55f * a));
        var col = level < 0.2f && !charging ? new SKColor(255, 110, 100) : new SKColor(80, 220, 120);
        G.Pill(c, r.Left + 14, r.Bottom - 14, r.Width - 28, 5, G.White(0.12f * a));
        G.Pill(c, r.Left + 14, r.Bottom - 14, Math.Max(5, (r.Width - 28) * level), 5, col.WithAlpha(G.A(a)));
    }

    public override void Click(SKPoint p, MouseButtons b)
    {
        if (_detail && _limits) ClickLimits(p);
        else if (_detail) ClickDetail(p);
        else if (_limitRow.Contains(p)) { _limits = true; OpenDetail(true); }
        else if (_timeTile.Contains(p)) { _limits = false; OpenDetail(true); }
        Host.Invalidate();
    }
}
