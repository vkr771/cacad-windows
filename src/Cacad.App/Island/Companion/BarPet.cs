using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Cacad;

/// <summary>The companion on the taskbar. Three quick clicks on it in the notch and it jumps off: it falls down the
/// screen, growing as it comes, lands on the taskbar with a squash and a dizzy moment, and then lives there. It hops
/// over to the app you're using (on cacad's taskbar), wanders now and then, and curls up asleep when you're away.
/// It keeps the island's moods and outfit. Click it to poke it; three quick clicks and it jumps back up into the
/// notch.
///
/// It's its own small layered window that moves with the cat (only the cat's pixels take clicks).</summary>
internal sealed class BarPet : Form
{
    private readonly IslandWindow _w;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Random _rng = new();
    private double _last;

    private enum State { Fall, Land, Live, Leave, Drag }
    private State _state;
    private float _x, _y, _vy, _px, _pxFrom, _pxTo;          // head top-left on screen, fall speed, cell size (device px)
    private float _fallFrom, _vx, _dragVx, _dragVy, _swing;
    private bool _softLand, _downPending, _dragged;
    private Point _downAt;
    private double _dragFrom;
    private Toy? _toy;
    private float _hop;                                       // 0..1 through the current hop
    private float _targetX;
    private double _stateAt, _nextWander, _lastPaint = -9, _pokedAt = -9;
    private readonly Spring _squash = new(0, (520, 2 * Math.Sqrt(520) * 0.32), 0.002);

    private IntPtr _memDC, _dib, _bits, _old;
    private SKSurface? _surface;
    private int _bw, _bh;
    private bool _gone;

    public BarPet(IslandWindow w, PointF? from, float islandPx, bool drag = false)
    {
        _w = w;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = "cacad pet";
        float scale = DeviceDpi / 96f;
        _pxTo = 2.2f * scale;
        _bw = (int)(300 * scale);
        _bh = (int)(110 * scale);
        Bounds = new Rectangle(-_bw * 2, 0, _bw, _bh);
        if (from is { } f)
        {
            // Off the notch: it starts exactly where it sat, at the island's size, and grows as it falls.
            _x = f.X; _y = f.Y; _fallFrom = f.Y; _pxFrom = _px = islandPx;
            _vy = -260 * scale;                                  // a little hop up first
            _state = State.Fall;
        }
        else
        {
            _px = _pxFrom = _pxTo;
            _x = Screen.PrimaryScreen!.Bounds.Left + Screen.PrimaryScreen.Bounds.Width * 0.62f;
            _y = Ground - CatArt.BodyRows * _px;
            _state = State.Live;
        }
        if (drag)
        {
            // Pulled out of the notch: it's in your hand already.
            _px = _pxFrom = _pxTo;
            var cur = Cursor.Position;
            _x = cur.X - HeadW / 2; _y = cur.Y - 1.5f * _px;
            _state = State.Drag;
            _dragFrom = Now;
        }
        _targetX = _x;
        _stateAt = Now;
        _nextWander = Now + 6;
        _timer.Tick += (_, _) => { try { Frame(); } catch { } };
        Show();
        _timer.Start();
    }

    private double Now => _clock.Elapsed.TotalSeconds;
    private float Scale => DeviceDpi / 96f;
    private float HeadH => 11 * _px;
    private float HeadW => 16 * _px;
    /// <summary>Head to feet: with its body, or just the head when it's curled up asleep (a ball).</summary>
    private float Tall => (Curled ? 11 : CatArt.BodyRows) * _px;
    private bool Curled => _state == State.Live && (IdleSeconds() > 120 || C?.Pose.Motion == "ball");
    private float _gy = float.NaN, _walk, _dir;
    private bool _walking;

    /// <summary>What it stands on at screen x: the top of cacad's taskbar there (each type has its own surface), or
    /// the top of the Windows taskbar. Also how far that surface reaches.</summary>
    private float GroundAt(float x, out float left, out float right)
    {
        // Past the ends of a small surface (the orb): the floor, and it hops up onto it.
        if (Surface(x, out float y, out left, out right))
            return x >= left - HeadW * 0.6f && x <= right + HeadW * 0.6f ? y : Ground;
        return Ground;
    }

    /// <summary>cacad's taskbar surface at screen x and its reach, kept on screen (the side dock and the orb sit
    /// right at its edge). Without cacad's taskbar: false, and the reach is the whole screen.</summary>
    private bool Surface(float x, out float y, out float left, out float right)
    {
        var scr = Screen.PrimaryScreen!.Bounds;
        float edgeL = scr.Left + 2 * Scale + HeadW / 2, edgeR = scr.Right - 2 * Scale - HeadW / 2;
        if (CacadDock.Instance is { } d && d.PetGround(x, out y, out left, out right))
        {
            left = Math.Clamp(left, edgeL, edgeR); right = Math.Clamp(right, left, edgeR);
            return true;
        }
        y = Ground; left = edgeL; right = edgeR;
        return false;
    }
    private Companion? C => _w.Companion;

    /// <summary>The top of the taskbar: where the work area ends (cacad's taskbar or Windows').</summary>
    private float Ground
    {
        get
        {
            var scr = Screen.PrimaryScreen!;
            float g = scr.WorkingArea.Bottom;
            // A taskbar that takes no room (Peek, the orb, an auto-hiding one): the bottom of the screen.
            if (g >= scr.Bounds.Bottom - 1) g = scr.Bounds.Bottom - 2 * Scale;
            return g + 2 * Scale;   // sits just on the edge, not floating above it
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8;   // layered, toolwindow, no-activate, topmost
            return cp;
        }
    }

    // ================= the frame =================

    private void Frame()
    {
        if (_gone) return;
        double now = Now, dt = Math.Clamp(now - _last, 0.001, 0.05);
        _last = now;
        var scr = Screen.PrimaryScreen!.Bounds;
        float s = Scale, ground = Ground;
        bool fs = Fullscreen.Active(scr);
        if (fs != !Visible) { if (fs) Hide(); else Show(); }
        if (fs) return;
        bool moving = !_squash.IsSettled;
        _squash.Step(dt);

        switch (_state)
        {
            case State.Drag:
            {
                // Held by the scruff: it hangs from the pointer, swinging as you move it and kicking its legs.
                var cur = Cursor.Position;
                float tx = cur.X - HeadW / 2, ty = cur.Y - 1.5f * _px;
                _dragVx += ((tx - _x) / (float)dt - _dragVx) * 0.35f;
                _dragVy += ((ty - _y) / (float)dt - _dragVy) * 0.35f;
                _x = tx; _y = ty;
                float aim = Math.Clamp(-_dragVx / (25 * s), -38, 38);
                _swing += (aim - _swing) * Math.Min(1, (float)dt * 9);
                _walk = (_walk + (float)dt * 3.2f) % 1;
                if (!LeftDown())
                {
                    // Let go: it drops (or flies, if you flung it).
                    _state = State.Fall;
                    _vx = Math.Clamp(_dragVx, -1800 * s, 1800 * s);
                    _vy = Math.Clamp(_dragVy, -1600 * s, 1400 * s);
                    _fallFrom = _y;
                    _pxFrom = _px = _pxTo;
                    _swing = 0;
                    _stateAt = now;
                }
                moving = true;
                break;
            }
            case State.Fall:
            {
                _vy += 2600 * s * (float)dt;
                _y += _vy * (float)dt;
                _x += _vx * (float)dt;
                _vx *= 1 - Math.Min(1, (float)dt * 0.8f);
                if (_x < scr.Left) { _x = scr.Left; _vx = MathF.Abs(_vx) * 0.5f; }
                if (_x + HeadW > scr.Right) { _x = scr.Right - HeadW; _vx = -MathF.Abs(_vx) * 0.5f; }
                // It steers as it falls, onto the taskbar wherever it is (the side dock, the orb in the corner).
                if (Surface(_x + HeadW / 2, out _, out float fl, out float fr))
                {
                    float cx = _x + HeadW / 2, aim = Math.Clamp(cx, fl, fr);
                    _x += (aim - cx) * Math.Min(1, (float)dt * 6);
                }
                ground = GroundAt(_x + HeadW / 2, out _, out _);
                float k = Math.Clamp((_y - _fallFrom) / Math.Max(1, ground - CatArt.BodyRows * _pxTo - _fallFrom), 0, 1);
                _px = _pxFrom + (_pxTo - _pxFrom) * k;
                if (_y >= ground - Tall)
                {
                    _y = ground - Tall;
                    _gy = ground;
                    _px = _pxTo;
                    _squash.Velocity = -Math.Min(14, _vy / (300 * s));   // splat
                    _softLand = _vy < 1100 * s;                           // set down gently: no dizzy spell
                    _vx = 0;
                    _state = State.Land;
                    _stateAt = now;
                }
                moving = true;
                break;
            }
            case State.Land:
                if (now - _stateAt > (_softLand ? 0.35 : 1.1)) { _state = State.Live; _stateAt = now; if (!_softLand) C?.Pulse("tilt"); }
                break;
            case State.Live:
                moving |= Live(now, (float)dt, scr, ground);
                break;
            case State.Leave:
                _vy -= 900 * s * (float)dt;
                _y += _vy * (float)dt;
                _px = Math.Max(_pxFrom, _px - (float)dt * 2.5f * s);
                if (_y + HeadH < scr.Top - 20 * s) { Finish(); return; }
                moving = true;
                break;
        }

        if (_toy is { IsDisposed: false } toy)
        {
            toy.Step(Toy.Clock, (float)dt, x => GroundAt(x, out _, out _), scr);
            moving = true;
            // A ball brought back and left alone a while, or a forgotten snack: put away.
            if (toy.Landed && !toy.Held && !toy.Carried && Toy.Clock - toy.Since > (toy.Brought ? 30 : 60)) { toy.Dispose(); _toy = null; }
        }
        else _toy = null;
        // The island no longer draws the cat, so the blinks and moods are kept going from here.
        C?.Tick();
        // Blinks, moods and particles want a steady trickle of frames even at rest.
        double every = moving ? 0 : C?.Interval ?? 0.1;
        // Balanced: 30 frames a second while it moves, and only a look now and then while it sits.
        int tick = CX2.Check(15, moving ? 30 : 60);
        if (_timer.Interval != tick) _timer.Interval = tick;
        if (now - _lastPaint < every - 0.004) return;
        _lastPaint = now;
        Paint(now);
    }

    /// <summary>Living on the bar: walk to the app you're using, wander now and then, sleep when you're away. It
    /// walks along whatever taskbar is there (the glass's top, the icons, the side dock, the orb, the fan's rim) and
    /// hops up when the surface steps up under it.</summary>
    private bool Live(double now, float dt, Rectangle scr, float ground)
    {
        float s = Scale;
        bool away = IdleSeconds() > 120;
        // Back after a restart, or the taskbar changed to one far above (the side dock): it's simply there.
        if (Surface(_x + HeadW / 2, out float sy, out float sl, out float sr) && (float.IsNaN(_gy) || _gy - sy > 80 * s))
        {
            _x = Math.Clamp(_x + HeadW / 2, sl, sr) - HeadW / 2;
            if (!float.IsNaN(_gy)) _gy = GroundAt(_x + HeadW / 2, out _, out _);
        }
        float g = GroundAt(_x + HeadW / 2, out float l, out float r);
        float lo = l - HeadW / 2, hi = Math.Max(lo, r - HeadW / 2);
        Pointing(now);
        bool chasing = Chase(now, g);
        bool dancing = C?.Pose.Motion == "dance";
        // Just poked: it stays put a moment (so three quick clicks land on it).
        if (chasing) { }
        else if (now - _pokedAt < 2 || dancing) _targetX = _x;
        else if (!away)
        {
            if (CacadDock.Instance?.ActiveAppX() is { } ax) _targetX = ax - HeadW / 2;
            else if (now > _nextWander || _targetX < lo - 1 || _targetX > hi + 1)
            {
                _targetX = lo + (hi - lo) * (0.1f + 0.8f * (float)_rng.NextDouble());
                _nextWander = now + 8 + _rng.NextDouble() * 10;
            }
        }
        _targetX = Math.Clamp(_targetX, lo, hi);
        float d = _targetX - _x;
        _walking = Math.Abs(d) > 2 * s;
        if (_walking)
        {
            float speed = Math.Clamp(Math.Abs(d) * 2.5f, 30 * s, chasing ? 200 * s : 110 * s);
            float mv = Math.Min(Math.Abs(d), speed * dt);
            _x += Math.Sign(d) * mv;
            _walk = (_walk + mv / (7 * _px)) % 1;
            _dir = Math.Sign(d);
        }
        else { _dir = 0; }

        // Follow the surface: a step up is a hop, a step down a little drop; small changes it just walks over.
        if (float.IsNaN(_gy)) _gy = g;
        if (_hop <= 0 && g < _gy - 5 * s) { _hop = 0.001f; }
        if (_hop > 0)
        {
            _hop += dt * 2.8f;
            if (_hop >= 1) { _hop = 0; _squash.Velocity = -4; }
        }
        _gy += (g - _gy) * Math.Min(1, dt * (_hop > 0 ? 7 : 16));
        float bob = _walking ? MathF.Abs(MathF.Sin(_walk * MathF.PI * 2)) * 0.6f * _px : 0;
        _y = _gy - Tall - bob - (_hop > 0 ? MathF.Sin(_hop * MathF.PI) * 10 * s : 0);
        return _walking || _hop > 0 || Math.Abs(g - _gy) > 0.5f;
    }

    private CatPose Pose(double now)
    {
        var mood = C?.Pose ?? new CatPose(CatFace.Open);
        switch (_state)
        {
            case State.Fall: return new CatPose(CatFace.Surprised, Worn: "pawsup");
            case State.Land: return new CatPose(CatFace.Spiral, Particles: now - _stateAt < 0.9 ? "sparkles" : null);
            case State.Leave: return new CatPose(CatFace.Happy, Worn: "pawsup");
            case State.Drag: return new CatPose(now - _dragFrom < 0.6 ? CatFace.Surprised : CatFace.Happy, Bubble: MathF.Abs(_dragVx) > 900 * Scale ? "wheee" : null);
        }
        if (_state == State.Land && _softLand) return new CatPose(CatFace.Happy);
        if (_toy is { Carried: true }) return new CatPose(CatFace.Happy, Side: "ball");
        if (now - _pokedAt < 1.2) return mood;
        if (IdleSeconds() > 120) return new CatPose(CatFace.Closed, Motion: "ball", Particles: "zzz");
        // A hop is no time for a speech bubble or a jump on top of a jump.
        if (_hop > 0) return mood with { Bubble = null, Motion = mood.Motion is "jump" or "bob" ? "idle" : mood.Motion };
        return mood;
    }

    // ================= drawing =================

    private void Paint(double now)
    {
        Ensure();
        var c = _surface!.Canvas;
        c.Clear(SKColors.Transparent);
        var pose = Pose(now);
        float s = Scale;
        // The window follows the cat: the head sits near the bottom-left, with room for props, a bubble and particles.
        int wx = (int)MathF.Round(_x - CatArt.Whisker * _px - 6 * s), wy = (int)MathF.Round(_y + Tall + 4 * s - _bh);
        float hx = _x - wx, hy = _y - wy;
        // Shadow on the bar, smaller the higher it is.
        float floor = float.IsNaN(_gy) ? Ground : _gy;
        float lift = Math.Max(0, floor - Tall - _y);
        if (_state != State.Leave)
        {
            float k = Math.Clamp(1 - lift / (200 * s), 0, 1);
            using var sh = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha((byte)(70 * k)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3 * s) };
            float gy = floor - wy;
            if (gy < _bh) c.DrawOval(hx + HeadW / 2, gy - 1.5f * s, HeadW * 0.42f * (0.6f + 0.4f * k), 2.6f * s, sh);
        }
        // Squash and stretch about the feet.
        float q = (float)_squash.Value;
        float sx = 1 - 0.18f * q, sy = 1 + 0.18f * q;
        if (_state == State.Fall) { sx = 0.92f; sy = 1.1f; }
        c.Save();
        float walk = _walking ? _walk : -1;
        if (_state == State.Drag)
        {
            // Hanging from the scruff, swinging; legs kicking, front paws flailing.
            c.RotateDegrees(_swing + MathF.Sin((float)now * 4.5f) * 5, hx + HeadW / 2, hy + 1.5f * _px);
            walk = _walk;
            CatArt.ArmsUp = 0.55f;
            CatArt.ArmWaveL = MathF.Sin((float)now * 15);
            CatArt.ArmWaveR = MathF.Sin((float)now * 15 + 2);
        }
        else if (!Curled && pose.Motion == "dance")
        {
            // Dancing with its whole body: the dance moves it all, about its feet; the paws step to the beat and,
            // on the second half of each eight, wave in the air.
            CatArt.Dance(_px, out float ddx, out float ddy, out float drot, out float dsx, out float dsy);
            float pivot = Math.Abs(drot) > 40 ? hy + Tall / 2 : hy + Tall;   // a flip turns about its middle
            c.Translate(hx + HeadW / 2 + ddx, pivot + ddy);
            c.RotateDegrees(drot);
            c.Scale(dsx, dsy);
            c.Translate(-(hx + HeadW / 2), -pivot);
            double beat = CatArt.DanceBeat;
            int n = (int)Math.Floor(beat);
            if (CatArt.DanceMove != "sway") walk = (float)(beat * 0.5 % 1);
            bool wave = n % 8 >= 4 || CatArt.DanceMove == "bang";
            CatArt.ArmsUp = wave ? 1 : 0;
            CatArt.ArmWaveL = MathF.Sin((float)beat * MathF.PI);
            CatArt.ArmWaveR = CatArt.DanceMove == "bang" ? CatArt.ArmWaveL : -CatArt.ArmWaveL;
            pose = pose with { Motion = "idle" };
        }
        else if (C?.Mood == "highfive") { CatArt.ArmsUp = 1; CatArt.ArmWaveL = -0.6f; CatArt.ArmWaveR = 0.6f; }
        // Bobbing to music and jumping move the whole pet now, not just its head off its body.
        if (!Curled && pose.Motion is "bob" or "jump")
        {
            float t = (float)(C?.Time ?? now);
            float up = pose.Motion == "bob" ? (C?.Beat ?? 0.5f) * 1.4f * _px : MathF.Abs(MathF.Sin(t * 9)) * 3 * _px;
            c.Translate(0, -up);
            pose = pose with { Motion = "idle" };
        }
        c.Scale(sx, sy, hx + HeadW / 2, hy + Tall);
        var co = C;
        var set = _w.Settings;
        if (!Curled && pose.Motion != "ball")
            CatArt.DrawBody(c, hx, hy, _px, 1, co?.Time ?? now, walk, _dir, set.CompanionSpecies, set.CompanionSkin, set.CompanionStyle, co?.Pet.OutfitId);
        CatArt.ArmsUp = 0;
        CatArt.Draw(c, pose, hx, hy, _px, 1, co?.Time ?? now, co?.Beat ?? 0.5f, co?.Pop ?? 0, co?.Blink ?? false, co?.EarTwitch ?? false,
            set.CompanionSpecies, set.CompanionSkin, set.CompanionStyle, co?.Pet.OutfitId);
        c.Restore();
        c.Flush();
        Present(wx, wy);
    }

    // ================= clicks =================

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && _state is State.Live or State.Land) { _downPending = true; _downAt = Cursor.Position; }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _downPending = false;
        if (_dragged) { _dragged = false; return; }    // that was picking it up, not a poke
        if (_state is State.Fall or State.Leave or State.Drag || C == null) return;
        if (e.Button == MouseButtons.Right) { Menu(); return; }
        if (e.Button != MouseButtons.Left) return;
        _pokedAt = Now;
        if (C.Poke())
        {
            // Back up into the notch.
            _state = State.Leave;
            _vy = -900 * Scale;
            _squash.Velocity = 6;
            return;
        }
        _squash.Velocity = 7;   // a startled little bounce
    }

    // ================= playing =================

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    private static bool LeftDown()
    {
        // The primary button, wherever the pointer is (swapped buttons: the right one).
        int vk = SystemInformation.MouseButtonsSwapped ? 0x02 : 0x01;
        return (GetAsyncKeyState(vk) & 0x8000) != 0;
    }

    /// <summary>Where the pointer is: it leans toward it, a wiggle over it tickles, a steady swing nearby is a rhythm
    /// to dance to, resting on it pets it; and pressing on it and pulling picks it up.</summary>
    private void Pointing(double now)
    {
        if (C is not { } co) return;
        var cur = Cursor.Position;
        float s = Scale, cx = _x + HeadW / 2;
        bool over = cur.X >= _x && cur.X <= _x + HeadW && cur.Y >= _y && cur.Y <= _y + Tall;
        if (MathF.Abs(cur.X - cx) < 420 * s && MathF.Abs(cur.Y - (_y + Tall / 2)) < 260 * s)
            co.Pointer((cur.X - cx) / s, cur.X / s, over);
        co.Hover(over && !LeftDown());
        if (_downPending)
        {
            if (!LeftDown()) _downPending = false;
            else if (Math.Abs(cur.X - _downAt.X) + Math.Abs(cur.Y - _downAt.Y) > 6 * s)
            {
                _downPending = false;
                _dragged = true;
                _state = State.Drag;
                _dragFrom = now;
                _dragVx = _dragVy = 0;
                _hop = 0;
            }
        }
    }

    /// <summary>Running after a toy: a ball it picks up and brings back to where it was thrown from, a snack it eats.
    /// True while it's busy with one (it goes where the toy is, not where it would wander).</summary>
    private bool Chase(double now, float ground)
    {
        if (_toy is not { IsDisposed: false } toy || toy.Held || C == null) return false;
        float cx = _x + HeadW / 2;
        if (toy.Carried)
        {
            _targetX = toy.Home - HeadW / 2;
            if (MathF.Abs(cx - toy.Home) < 4 * Scale)
            {
                toy.Drop(Toy.Clock, cx + _dir * HeadW * 0.6f + HeadW * 0.55f, ground);
                C.Played("fetch");
                C.Pulse("highfive");
            }
            return true;
        }
        if (toy.Brought) return false;                 // it brought it back: your turn
        if (!toy.Landed && toy.Y < ground - 60 * Scale) { _targetX = toy.X - HeadW / 2; return true; }
        _targetX = toy.X - HeadW / 2;
        if (MathF.Abs(cx - toy.X) < HeadW * 0.4f && MathF.Abs(toy.Vx) < 140 * Scale && toy.Y > ground - 30 * Scale)
        {
            if (toy.Kind == "ball") { toy.Carried = true; toy.Since = Toy.Clock; }
            else { toy.Dispose(); _toy = null; C.Snack(); }
        }
        return true;
    }

    /// <summary>A ball or a snack in your hand, to throw or drop for it.</summary>
    public void GiveToy(string kind)
    {
        _toy?.Dispose();
        _toy = new Toy(kind, Scale) { Since = Toy.Clock };
    }

    private void Menu()
    {
        var menu = new ContextMenuStrip { Renderer = new DarkMenuRenderer(), ShowImageMargin = false, BackColor = Color.FromArgb(28, 28, 31), ForeColor = Color.FromArgb(239, 237, 232) };
        var font = Fonts.UiFont(9.5f);
        if (font != null) menu.Font = font;
        menu.Items.Add("Throw a ball", null, (_, _) => GiveToy("ball"));
        menu.Items.Add("Give a snack", null, (_, _) => GiveToy("snack"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Back to the notch", null, (_, _) => { if (_state == State.Live) { _state = State.Leave; _vy = -900 * Scale; _squash.Velocity = 6; } });
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(Cursor.Position);
    }

    private void Finish()
    {
        _gone = true;
        _timer.Stop();
        _w.CatHome();
        BeginInvoke(() => { Close(); Dispose(); });
    }

    // ================= the layered surface =================

    private void Ensure()
    {
        if (_surface != null) return;
        var bmi = new Native.BITMAPINFO { BmiHeader = new Native.BITMAPINFOHEADER { BiSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(), BiWidth = _bw, BiHeight = -_bh, BiPlanes = 1, BiBitCount = 32 } };
        _memDC = Native.CreateCompatibleDC(IntPtr.Zero);
        _dib = Native.CreateDIBSection(_memDC, ref bmi, Native.DIB_RGB_COLORS, out _bits, IntPtr.Zero, 0);
        _old = Native.SelectObject(_memDC, _dib);
        _surface = SKSurface.Create(new SKImageInfo(_bw, _bh, SKColorType.Bgra8888, SKAlphaType.Premul), _bits, _bw * 4);
    }

    private void Present(int x, int y)
    {
        var dst = new Native.POINT { X = x, Y = y };
        var size = new Native.SIZE { Cx = _bw, Cy = _bh };
        var src = new Native.POINT();
        var blend = new Native.BLENDFUNCTION { BlendOp = Native.AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = Native.AC_SRC_ALPHA };
        Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, _memDC, ref src, 0, ref blend, Native.ULW_ALPHA);
        // Above cacad's taskbar, which re-asserts itself as topmost every second.
        if (_clock.Elapsed.TotalSeconds - _topAt > 1) { _topAt = _clock.Elapsed.TotalSeconds; CacadDock.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); }
    }

    private double _topAt = -9;

    protected override void Dispose(bool disposing)
    {
        _gone = true;
        try { _toy?.Dispose(); } catch { }
        _toy = null;
        _timer.Dispose();
        _surface?.Dispose();
        _surface = null;
        if (_memDC != IntPtr.Zero) { if (_old != IntPtr.Zero) Native.SelectObject(_memDC, _old); Native.DeleteDC(_memDC); _memDC = IntPtr.Zero; }
        if (_dib != IntPtr.Zero) { Native.DeleteObject(_dib); _dib = IntPtr.Zero; }
        base.Dispose(disposing);
    }

    // ================= how long since you touched the PC =================

    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize, dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    private static double IdleSeconds()
    {
        var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref li) ? (Environment.TickCount - (int)li.dwTime) / 1000.0 : 0;
    }
}
