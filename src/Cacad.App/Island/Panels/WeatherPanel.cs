using System.Globalization;
using SkiaSharp;

namespace Cacad;

/// <summary>The card's weather: a living sky behind everything (sun, clouds, rain, snow, lightning, fog, stars), now in
/// big figures with wind, humidity, UV and rain, and below it the next hours as a temperature curve, the week as range
/// bars, or the sun's path across today. From <see cref="WeatherService"/>.</summary>
public sealed class WeatherPanel : IslandPanel
{
    public WeatherPanel(IIslandHost host) : base(host) { }

    public override string Id => "weather";
    public override string Icon => "cloud-sun";
    public override string Title => "Weather";
    public override float Height => 204;
    public override bool Visible => Host.Settings.Weather;
    public override bool Animating => true;
    public override double FrameInterval => 1 / 24.0;

    private static readonly string[] Views = { "Hours", "Week", "Sun" };
    private readonly SKRect[] _chips = new SKRect[3];
    private SKRect _more;
    private int _view;
    private float _grow;       // the view drawing itself in, 0..1

    private const float Top = 132, Bottom = 198;

    public override void Shown() => _grow = 0;

    public override void DrawBackground(Frame f)
    {
        if (Host.Weather.Current is { } w) WeatherSky.Draw(f.C, f.W, f.H, f.A, f.T, w);
    }

    public override void Draw(Frame f)
    {
        var c = f.C;
        float a = f.A;
        var w = Host.Weather.Current;
        if (w == null)
        {
            using var t = Fonts.Title(15);
            using var s = Fonts.Sub(12.5f);
            Icons.Draw(c, "cloud-sun", f.W / 2, 88, 26, G.Paper(0.35f * a));
            string status = Host.Weather.Status;
            G.Text(c, status.Length == 0 ? "Looking at the sky…" : status, f.W / 2, 128, t, G.Paper(a), SKTextAlign.Center);
            G.Text(c, "Uses Windows' location, or the city you type in Settings › Live.", f.W / 2, 148, s, G.Paper(0.5f * a), SKTextAlign.Center);
            return;
        }
        _grow = G.Ease(_grow, 1, 5, f.Dt);
        Now(f, w);

        float x = 16;
        using (var font = Fonts.Sub(11.5f))
            for (int i = 0; i < Views.Length; i++)
            {
                _chips[i] = Chip(f, "view" + i, Views[i], x, 106, _view == i, h: 19);
                x = _chips[i].Right + 5;
            }
        switch (_view)
        {
            case 0: Hours(f, w); break;
            case 1: Week(f, w); break;
            default: Sun(f, w); break;
        }
    }

    private static string Deg(double v) => $"{Math.Round(v)}°";
    private string Clock(DateTime t) => t.ToString(Host.Settings.Clock24h ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant();

    // ---------- now ----------

    private void Now(Frame f, WeatherService.Now w)
    {
        var c = f.C;
        float a = f.A;
        const float tileW = 76, tileH = 31, gap = 5;
        float tilesX = f.W - 16 - tileW * 2 - gap;
        float textX;
        using (var big = Fonts.Din(56, SKFontStyleWeight.Medium, SKFontStyleWidth.Normal))
        {
            string t = Deg(w.Temp);
            G.Text(c, t, 16, 92, big, G.Paper(a));
            textX = 16 + G.Measure(big, t) + 10;
        }
        float room = tilesX - textX - 10;
        using (var title = Fonts.Title(14))
            G.Text(c, G.Ellipsize(WeatherService.Describe(w.Code), title, room), textX, 57, title, G.Paper(a));
        using (var sub = Fonts.Sub(11.5f))
        {
            G.Text(c, G.Ellipsize($"Feels {Deg(w.Feels)}", sub, room), textX, 74, sub, G.Paper(0.8f * a));
            G.Text(c, G.Ellipsize($"H {Deg(w.High)}   L {Deg(w.Low)}", sub, room), textX, 90, sub, G.Paper(0.65f * a));
        }

        var tiles = new (string Icon, string Label, string Value)[]
        {
            ("wind", "Wind", $"{Math.Round(w.Wind)} {w.WindUnit}"),
            ("droplet", "Humidity", $"{w.Humidity}%"),
            ("sun", "UV", w.Uv < 0.5 ? "None" : $"{Math.Round(w.Uv)} {(w.Uv < 3 ? "low" : w.Uv < 6 ? "mid" : w.Uv < 8 ? "high" : "max")}"),
            ("umbrella", "Rain", $"{w.RainChance}%"),
        };
        using var label = Fonts.Sub(9.5f);
        using var value = Fonts.Med(11.5f);
        for (int i = 0; i < tiles.Length; i++)
        {
            var r = SKRect.Create(tilesX + i % 2 * (tileW + gap), 36 + i / 2 * (tileH + gap), tileW, tileH);
            G.Fill(c, r, 9, G.Black(0.18f * a));
            G.Fill(c, r, 9, G.White(0.1f * a));
            Icons.Draw(c, tiles[i].Icon, r.Left + 14, r.MidY, 13, G.Paper(0.85f * a));
            G.Text(c, tiles[i].Label, r.Left + 26, r.MidY - 2.5f, label, G.Paper(0.6f * a));
            G.Text(c, G.Ellipsize(tiles[i].Value, value, r.Right - 4 - (r.Left + 26)), r.Left + 26, r.MidY + 10, value, G.Paper(a));
        }
    }

    /// <summary>The line right of the chips: where this is, or what the pointer is on.</summary>
    private void Readout(Frame f, string text)
    {
        using var sub = Fonts.Sub(11.5f);
        float left = _chips[^1].Right + 12;
        text = G.Ellipsize(text, sub, f.W - 16 - left);
        float tw = G.Measure(sub, text);
        _more = SKRect.Create(f.W - 16 - tw, 104, tw, 23);
        float k = Hov(f, "more", G.In(_more, f.Pointer));
        G.Text(f.C, text, f.W - 16, 119.5f, sub, G.Paper((0.65f + 0.35f * k) * f.A), SKTextAlign.Right);
    }

    // ---------- the next hours ----------

    private void Hours(Frame f, WeatherService.Now w)
    {
        var c = f.C;
        float a = f.A;
        // Every second hour, for the next sixteen.
        var all = w.Hours.Where(h => h.At > DateTime.Now.AddMinutes(-60)).Take(17).ToList();
        if (all.Count < 3) { Readout(f, w.Place); return; }
        float L = 30, R = f.W - 30, step = (R - L) / (all.Count - 1);
        double lo = all.Min(h => h.Temp), hi = all.Max(h => h.Temp), span = Math.Max(3, hi - lo);
        const float curveTop = 160, curveBottom = 178;
        float Y(double t) => curveBottom - (float)((t - lo) / span) * (curveBottom - curveTop) * _grow;

        int over = f.Pointer is { } p && p.Y > Top - 6 && p.Y < Bottom + 4 && p.X > L - 14 && p.X < R + 14 ? Math.Clamp((int)MathF.Round((p.X - L) / step), 0, all.Count - 1) : -1;
        Readout(f, over >= 0 ? $"{Clock(all[over].At)} · {Deg(all[over].Temp)} · {WeatherService.Describe(all[over].Code)}{(all[over].Rain >= 5 ? $" · {all[over].Rain}% rain" : "")}" : w.Place);

        // Rain: a soft blue column under each hour, as tall as it is likely.
        for (int i = 0; i < all.Count; i++)
            if (all[i].Rain >= 10)
            {
                float h = all[i].Rain / 100f * 26 * _grow;
                G.Fill(c, L + i * step - 3, 186 - h, 6, h, 3, new SKColor(120, 190, 255, G.A(0.45f * a)));
            }

        using var line = new SKPath();
        for (int i = 0; i < all.Count; i++)
        {
            float x = L + i * step, y = Y(all[i].Temp);
            if (i == 0) { line.MoveTo(x, y); continue; }
            float px = x - step, py = Y(all[i - 1].Temp);
            line.CubicTo(px + step * 0.5f, py, x - step * 0.5f, y, x, y);
        }
        using (var fill = new SKPath(line))
        {
            fill.LineTo(R, 186);
            fill.LineTo(L, 186);
            fill.Close();
            using var sh = SKShader.CreateLinearGradient(new SKPoint(0, curveTop), new SKPoint(0, 186), new[] { G.White(0.28f * a), G.White(0) }, null, SKShaderTileMode.Clamp);
            using var fp = new SKPaint { IsAntialias = true, Shader = sh };
            c.DrawPath(fill, fp);
        }
        // Coloured by how warm it is: cold blue, mild green, warm gold, hot red.
        using (var sh = SKShader.CreateLinearGradient(new SKPoint(L, 0), new SKPoint(R, 0), all.Select(h => Heat(h.Temp).WithAlpha(G.A(a))).ToArray(), null, SKShaderTileMode.Clamp))
        using (var lp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f, StrokeCap = SKStrokeCap.Round, Shader = sh })
            c.DrawPath(line, lp);

        using var temp = Fonts.Med(11);
        using var time = Fonts.Sub(9.5f);
        for (int i = 0; i < all.Count; i++)
        {
            float x = L + i * step, y = Y(all[i].Temp);
            bool on = i == over;
            if (on)
            {
                using var guide = new SKPaint { Color = G.White(0.22f * a), StrokeWidth = 1 };
                c.DrawLine(x, Top + 6, x, 186, guide);
            }
            if (i % 2 == 0)
            {
                Icons.Draw(c, WeatherService.Icon(all[i].Code, w.IsDay(all[i].At)), x, Top + 5, 13, G.Paper((on ? 1 : 0.85f) * a));
                G.Text(c, Deg(all[i].Temp), x + 1.5f, y - 6, temp, G.Paper(a), SKTextAlign.Center);
                G.Text(c, i == 0 ? "Now" : all[i].At.ToString(Host.Settings.Clock24h ? "HH" : "htt", CultureInfo.InvariantCulture).ToLowerInvariant(), x, Bottom, time, G.Paper((i == 0 ? 0.95f : 0.6f) * a), SKTextAlign.Center);
            }
            if (on || i == 0) G.Circle(c, x, y, 3.4f, G.White(a));
        }
    }

    private SKColor Heat(double t)
    {
        if (Host.Settings.WeatherFahrenheit) t = (t - 32) / 1.8;
        var stops = new (double T, SKColor C)[] { (-5, new(140, 160, 255)), (8, new(110, 200, 255)), (18, new(120, 230, 170)), (26, new(255, 215, 100)), (34, new(255, 150, 80)), (42, new(255, 85, 85)) };
        for (int i = 1; i < stops.Length; i++)
            if (t <= stops[i].T)
            {
                float k = (float)Math.Clamp((t - stops[i - 1].T) / (stops[i].T - stops[i - 1].T), 0, 1);
                var (x, y) = (stops[i - 1].C, stops[i].C);
                return new SKColor((byte)G.Lerp(x.Red, y.Red, k), (byte)G.Lerp(x.Green, y.Green, k), (byte)G.Lerp(x.Blue, y.Blue, k));
            }
        return stops[^1].C;
    }

    // ---------- the week ----------

    private void Week(Frame f, WeatherService.Now w)
    {
        var c = f.C;
        float a = f.A;
        var days = w.Days;
        if (days is not { Count: > 1 }) { Readout(f, w.Place); return; }
        float L = 16, cw = (f.W - 32) / days.Count;
        double lo = days.Min(d => d.Low), hi = days.Max(d => d.High), span = Math.Max(1, hi - lo);
        int over = f.Pointer is { } p && p.Y > Top - 6 && p.Y < Bottom + 4 ? (int)MathF.Floor((p.X - L) / cw) : -1;
        if (over < 0 || over >= days.Count) over = -1;
        Readout(f, over >= 0 ? $"{days[over].Date.ToString("dddd", CultureInfo.InvariantCulture)} · {WeatherService.Describe(days[over].Code)} · {days[over].Rain}% rain" : w.Place);
        using var name = Fonts.Med(10.5f);
        using var num = Fonts.Sub(10);
        for (int i = 0; i < days.Count; i++)
        {
            var d = days[i];
            float x = L + cw * (i + 0.5f);
            var tile = SKRect.Create(L + cw * i + 2, Top - 1, cw - 4, Bottom - Top + 2);
            G.Fill(c, tile, 10, G.White((i == over ? 0.17f : i == 0 ? 0.12f : 0.06f) * a));
            G.Text(c, i == 0 ? "Today" : d.Date.ToString("ddd", CultureInfo.InvariantCulture), x, Top + 12, name, G.Paper((i == 0 ? 1 : 0.8f) * a), SKTextAlign.Center);
            Icons.Draw(c, WeatherService.Icon(d.Code, true), x, Top + 24, 14, G.Paper(0.95f * a));
            // The day's range against the week's, low on the left, high on the right.
            float bl = tile.Left + 8, bw = tile.Width - 16;
            G.Text(c, Deg(d.High), x, Top + 45, num, G.Paper(a), SKTextAlign.Center);
            float x0 = bl + bw * (float)((d.Low - lo) / span), x1 = bl + bw * (float)((d.High - lo) / span);
            G.Pill(c, bl, Top + 49, bw, 3.5f, G.Black(0.25f * a));
            using (var sh = SKShader.CreateLinearGradient(new SKPoint(x0, 0), new SKPoint(Math.Max(x0 + 1, x1), 0), new[] { Heat(d.Low).WithAlpha(G.A(a)), Heat(d.High).WithAlpha(G.A(a)) }, null, SKShaderTileMode.Clamp))
            using (var bp = new SKPaint { IsAntialias = true, Shader = sh })
                c.DrawRoundRect(SKRect.Create(x0, Top + 49, Math.Max(4, (x1 - x0) * _grow), 3.5f), 1.75f, 1.75f, bp);
            G.Text(c, Deg(d.Low), x, Top + 63, num, G.Paper(0.6f * a), SKTextAlign.Center);
        }
    }

    // ---------- the sun ----------

    private void Sun(Frame f, WeatherService.Now w)
    {
        var c = f.C;
        float a = f.A;
        if (w.Sunrise == default || w.Sunset <= w.Sunrise) { Readout(f, w.Place); return; }
        var now = DateTime.Now;
        double k = (now - w.Sunrise) / (w.Sunset - w.Sunrise);
        var len = w.Sunset - w.Sunrise;
        Readout(f, now < w.Sunrise ? $"Sunrise in {ScreenTime.Format((w.Sunrise - now).TotalSeconds)}" : now < w.Sunset ? $"Sunset in {ScreenTime.Format((w.Sunset - now).TotalSeconds)}" : "The sun has set");

        float L = 112, R = f.W - 112, ground = 188, rise = 46;
        SKPoint At(double t) => new(L + (R - L) * (float)t, ground - rise * MathF.Sin((float)(t * Math.PI)));
        using var path = new SKPath();
        using var done = new SKPath();
        double upto = Math.Clamp(k, 0, 1) * _grow;
        for (int i = 0; i <= 60; i++)
        {
            double t = i / 60.0;
            var p = At(t);
            if (i == 0) path.MoveTo(p); else path.LineTo(p);
        }
        for (int i = 0; i <= 60; i++)
        {
            var p = At(upto * i / 60);
            if (i == 0) done.MoveTo(p); else done.LineTo(p);
        }
        using (var dash = SKPathEffect.CreateDash(new[] { 3f, 5f }, 0))
        using (var pp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f, Color = G.White(0.35f * a), PathEffect = dash })
            c.DrawPath(path, pp);
        using (var dp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f, StrokeCap = SKStrokeCap.Round, Color = new SKColor(255, 205, 100, G.A(a)) })
            if (k > 0) c.DrawPath(done, dp);
        using (var gp = new SKPaint { IsAntialias = true, StrokeWidth = 1, Color = G.White(0.25f * a) }) c.DrawLine(L - 16, ground, R + 16, ground, gp);
        if (k is > 0 and < 1)
        {
            var s = At(upto);
            using var glow = new SKPaint { IsAntialias = true, Color = new SKColor(255, 200, 90, G.A(0.5f * a)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6) };
            c.DrawCircle(s, 9, glow);
            G.Circle(c, s.X, s.Y, 6, new SKColor(255, 222, 130, G.A(a)));
        }
        using var big = Fonts.Med(13);
        using var sub = Fonts.Sub(10.5f);
        G.Text(c, "Sunrise", 18, 166, sub, G.Paper(0.6f * a));
        G.Text(c, Clock(w.Sunrise), 18, 183, big, G.Paper(a));
        G.Text(c, "Sunset", f.W - 18, 166, sub, G.Paper(0.6f * a), SKTextAlign.Right);
        G.Text(c, Clock(w.Sunset), f.W - 18, 183, big, G.Paper(a), SKTextAlign.Right);
        G.Text(c, $"{(int)len.TotalHours}h {len.Minutes}m of daylight", f.W / 2, 180, sub, G.Paper(0.7f * a), SKTextAlign.Center);
    }

    public override void Click(SKPoint p, MouseButtons b)
    {
        if (Host.Weather.Current == null) return;
        for (int i = 0; i < _chips.Length; i++)
            if (_chips[i].Contains(p)) { if (_view != i) { _view = i; _grow = 0; } return; }
        // The place's name opens a full forecast.
        if (!_more.Contains(p)) return;
        string q = Host.Settings.WeatherCity.Length > 0 ? Host.Settings.WeatherCity + " weather" : "weather";
        Shell.Open($"https://www.bing.com/search?q={Uri.EscapeDataString(q)}");
    }

    public override bool Wheel(SKPoint p, int delta)
    {
        _view = (_view + (delta < 0 ? 1 : Views.Length - 1)) % Views.Length;
        _grow = 0;
        Host.Invalidate();
        return true;
    }
}
