using SkiaSharp;

namespace Cacad;

public sealed partial class CacadDock
{
    /// <summary>What the pet stands on at screen x <paramref name="sx"/>: the top of cacad's taskbar there (screen
    /// y), and how far it reaches left and right. False while cacad's taskbar is off, hidden or tucked away.</summary>
    public bool PetGround(float sx, out float sy, out float left, out float right)
    {
        sy = left = right = 0;
        return _on && !_fullscreen && _win is { Visible: true } w && w.PetGround(sx, out sy, out left, out right);
    }
}

/// <summary>The surface of each taskbar type, for the pet to walk on: the glass's top edge, the icons' tops where
/// there's no glass (Ghost, the apps between the bubbles), the side dock's top, the orb's dome and the fan's rim.</summary>
internal sealed partial class DockWindow
{
    public bool PetGround(float sx, out float sy, out float left, out float right)
    {
        sy = left = right = 0;
        if (_show.Value < 0.6) return false;
        if (Type == "orb" ? _orbR <= 0 : _leftB.Width <= 0) return false;
        float x = sx - Left, s = Scale, y;
        float l, r;
        switch (Type)
        {
            case "side":
                // On top of the side dock.
                l = _leftB.Left + 4 * s; r = _leftB.Right - 4 * s;
                y = _leftB.Top + 1 * s;
                break;
            case "orb":
            {
                // On the orb's dome.
                float rr = _orbR;
                l = _orb.X - rr * 0.7f; r = _orb.X + rr * 0.7f;
                float dx = Math.Clamp(x - _orb.X, -rr, rr);
                y = _orb.Y - MathF.Sqrt(Math.Max(0, rr * rr - dx * dx)) + 1 * s;
                break;
            }
            case "arc":
            {
                // Along the fan's rim, from the first card to the last.
                if (_cards.Count == 0) return false;
                float th0 = _cards.Min(c => c.Angle), th1 = _cards.Max(c => c.Angle);
                float rim = FanR + CardH / 2;
                l = _fanC.X + rim * MathF.Sin(th0); r = _fanC.X + rim * MathF.Sin(th1);
                float dx = Math.Clamp(x - _fanC.X, -rim, rim);
                y = _fanC.Y - MathF.Sqrt(Math.Max(0, rim * rim - dx * dx)) + 2 * s;
                break;
            }
            default:
            {
                l = _leftB.Left + 6 * s; r = _rightB.Right - 6 * s;
                float iconTop = _leftB.MidY - _icon / 2 + 1 * s;
                bool glassEverywhere = Dots || Type is "mac" or "capsule" or "liquid";
                if (Type == "ghost") y = iconTop;
                else if (glassEverywhere || x <= _leftB.Right || x >= _rightB.Left) y = _leftB.Top - Rise(x) + 1 * s;
                else y = iconTop;   // Bubbles: the apps sit bare between the two bubbles
                break;
            }
        }
        sy = Top + y + (float)((1 - _show.Value) * (_barH + 10 * s));
        left = Left + l;
        right = Left + r;
        return true;
    }
}
