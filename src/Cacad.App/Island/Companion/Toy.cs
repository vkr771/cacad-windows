using SkiaSharp;

namespace Cacad;

/// <summary>A ball or a snack for the companion on the taskbar. It starts in your hand (it follows the pointer);
/// click to let go, flicking the mouse as you click to throw it. It falls, bounces and rolls along the taskbar; the
/// companion runs after it: a ball it brings back and drops at your feet (click it to pick it up and throw it again),
/// a snack it eats. Right-click while holding it drops it where it is.
///
/// A tiny layered window of its own around the toy; only the toy's pixels take clicks.</summary>
internal sealed class Toy : Overlay
{
    public readonly string Kind;               // ball or snack
    public float X, Y, Vx, Vy;                 // its middle on screen (device px), and speed
    public bool Held = true, Landed, Carried, Brought;
    public float Home;                         // where it was thrown from: the ball comes back here
    public float R => (Kind == "ball" ? 5.5f : 6.5f) * _s;
    public double Since;                       // when it last changed state
    private readonly float _s;
    private float _spin;
    private readonly Queue<(double t, Point p)> _trail = new();

    public Toy(string kind, float scale) : base("cacad toy", clickThrough: false)
    {
        Kind = kind;
        _s = scale;
        var p = Cursor.Position;
        X = p.X; Y = p.Y;
    }

    public static double Clock => Environment.TickCount64 / 1000.0;

    public bool Resting => Landed && !Held && !Carried && MathF.Abs(Vx) < 25 * _s;

    /// <summary>One frame: in the hand it follows the pointer; let go, it flies, bounces and rolls.</summary>
    public void Step(double now, float dt, Func<float, float> groundAt, Rectangle scr)
    {
        if (Carried) { if (Visible) Hide(); return; }
        if (Held)
        {
            var p = Cursor.Position;
            _trail.Enqueue((now, p));
            while (_trail.Count > 0 && now - _trail.Peek().t > 0.09) _trail.Dequeue();
            X = p.X; Y = p.Y;
            if (now - Since > 25) LetGo(now, false);    // forgotten in the hand: it drops
        }
        else
        {
            float g = groundAt(X);
            Vy += 2400 * _s * dt;
            X += Vx * dt;
            Y += Vy * dt;
            if (X < scr.Left + R) { X = scr.Left + R; Vx = MathF.Abs(Vx) * 0.6f; }
            if (X > scr.Right - R) { X = scr.Right - R; Vx = -MathF.Abs(Vx) * 0.6f; }
            if (Y + R >= g)
            {
                Y = g - R;
                if (Kind == "ball" && Vy > 140 * _s) { Vy = -Vy * 0.55f; Vx *= 0.85f; }
                else { Vy = 0; if (!Landed) Since = now; Landed = true; }
            }
            if (Landed)
            {
                // Rolling (a ball) or sliding to a stop (a snack).
                Vx *= 1 - Math.Min(1, dt * (Kind == "ball" ? 1.3f : 9));
                if (MathF.Abs(Vx) < 6 * _s) Vx = 0;
            }
            _spin += Vx * dt / R * 57.3f;
        }
        Draw();
    }

    public void LetGo(double now, bool fling)
    {
        Held = false;
        Landed = false;
        Since = now;
        Home = X;
        Vx = Vy = 0;
        if (fling && _trail.Count >= 2)
        {
            var (t0, p0) = _trail.Peek();
            double dt = now - t0;
            if (dt > 0.01)
            {
                Vx = Math.Clamp((float)((X - p0.X) / dt), -2600 * _s, 2600 * _s);
                Vy = Math.Clamp((float)((Y - p0.Y) / dt), -2200 * _s, 1600 * _s);
            }
        }
        _trail.Clear();
    }

    /// <summary>Put down at the companion's feet (a fetched ball).</summary>
    public void Drop(double now, float x, float ground)
    {
        Carried = false; Brought = true; Landed = true; Held = false;
        X = x; Y = ground - R; Vx = Vy = 0;
        Since = now;
    }

    private void Draw()
    {
        int box = (int)MathF.Ceiling(R * 2 + 8 * _s);
        var r = new Rectangle((int)MathF.Round(X - box / 2f), (int)MathF.Round(Y - box / 2f), box, box);
        Present(r, c =>
        {
            float cx = X - r.X, cy = Y - r.Y;
            if (Kind == "ball") Ball(c, cx, cy);
            else Fish(c, cx, cy);
        });
    }

    private void Ball(SKCanvas c, float cx, float cy)
    {
        float rr = R;
        using var edge = new SKPaint { IsAntialias = true, Color = new SKColor(120, 20, 40) };
        c.DrawCircle(cx, cy, rr + 0.8f * _s, edge);
        using var fill = new SKPaint { IsAntialias = true, Shader = SKShader.CreateRadialGradient(new SKPoint(cx - rr * 0.35f, cy - rr * 0.4f), rr * 1.5f,
            new[] { new SKColor(255, 120, 130), new SKColor(226, 48, 72), new SKColor(170, 24, 50) }, new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp) };
        c.DrawCircle(cx, cy, rr, fill);
        // A stripe round it, turning as it rolls.
        c.Save();
        c.RotateDegrees(_spin, cx, cy);
        using var stripe = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.3f * _s, Color = SKColors.White.WithAlpha(230) };
        using (var clip = new SKPath()) { clip.AddCircle(cx, cy, rr); c.ClipPath(clip, SKClipOperation.Intersect, true); }
        c.DrawOval(cx, cy, rr * 0.38f, rr * 1.2f, stripe);
        c.Restore();
        using var shine = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(150) };
        c.DrawCircle(cx - rr * 0.38f, cy - rr * 0.42f, rr * 0.22f, shine);
    }

    private void Fish(SKCanvas c, float cx, float cy)
    {
        float w = R * 1.25f, h = R * 0.62f;
        using var body = new SKPath();
        body.MoveTo(cx - w, cy);
        body.CubicTo(cx - w * 0.5f, cy - h * 1.5f, cx + w * 0.55f, cy - h * 1.2f, cx + w * 0.7f, cy);
        body.CubicTo(cx + w * 0.55f, cy + h * 1.2f, cx - w * 0.5f, cy + h * 1.5f, cx - w, cy);
        body.Close();
        using var tail = new SKPath();
        tail.MoveTo(cx + w * 0.55f, cy);
        tail.LineTo(cx + w * 1.15f, cy - h * 1.05f);
        tail.LineTo(cx + w * 1.0f, cy);
        tail.LineTo(cx + w * 1.15f, cy + h * 1.05f);
        tail.Close();
        using var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f * _s, Color = new SKColor(120, 60, 20), StrokeJoin = SKStrokeJoin.Round };
        c.DrawPath(tail, edge);
        c.DrawPath(body, edge);
        using var fill = new SKPaint { IsAntialias = true, Color = new SKColor(255, 160, 70) };
        c.DrawPath(tail, fill);
        c.DrawPath(body, fill);
        using var belly = new SKPaint { IsAntialias = true, Color = new SKColor(255, 214, 150) };
        c.DrawOval(cx - w * 0.15f, cy + h * 0.35f, w * 0.5f, h * 0.35f, belly);
        using var eye = new SKPaint { IsAntialias = true, Color = new SKColor(40, 24, 16) };
        c.DrawCircle(cx - w * 0.55f, cy - h * 0.2f, 0.9f * _s, eye);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        double now = Clock;
        if (Held) LetGo(now, e.Button == MouseButtons.Left);
        else if (!Carried && e.Button == MouseButtons.Left) { Held = true; Brought = false; Landed = false; Since = now; _trail.Clear(); }
    }
}
