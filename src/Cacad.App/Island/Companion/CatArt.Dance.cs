namespace Cacad;

/// <summary>Dancing, and the lean toward the pointer. The companion sets these each frame; every pose with the
/// "dance" motion moves on the beat with them, in the island and on the taskbar alike.
///
/// The moves hit a pose on each beat (a squash on landing, a stretch going up, keeping its volume), and every eighth
/// beat brings something bigger: a spin, and from level 4 a flip on loud songs. Which move depends on the song:
/// a sway for slow or quiet ones, a bounce or a side-to-side groove for most, a head-bang for loud fast ones.</summary>
public static partial class CatArt
{
    /// <summary>The beat count: whole numbers land on beats.</summary>
    public static double DanceBeat;
    /// <summary>sway, bounce, groove or bang.</summary>
    public static string DanceMove = "bounce";
    /// <summary>How hard it dances, 0..1 (the bass's loudness).</summary>
    public static float DanceEnergy = 0.6f;
    /// <summary>Its level: the spin comes at 2, the flip at 4.</summary>
    public static int DanceLevel = 1;
    /// <summary>-1..1: leaning toward the pointer on its left or right.</summary>
    public static float LookX;

    private static float Smooth(float k) { k = Math.Clamp(k, 0, 1); return k * k * (3 - 2 * k); }

    /// <summary>The dance's offset, tilt and squash for this moment (about the feet; offsets in DIPs).</summary>
    public static void Dance(float px, out float dx, out float dy, out float rot, out float sx, out float sy)
    {
        double beat = DanceBeat;
        int n = (int)Math.Floor(beat);
        float f = (float)(beat - n), e = 0.55f + 0.45f * DanceEnergy;
        float hit = MathF.Exp(-f * 7);                           // a sharp accent right on the beat
        float pre = Smooth((f - 0.82f) / 0.18f);                 // the little dip just before the next one
        dx = dy = rot = 0; sx = sy = 1;
        switch (DanceMove)
        {
            case "sway":
                rot = 9 * e * MathF.Sin((float)beat * MathF.PI);
                dx = 0.9f * px * MathF.Sin((float)beat * MathF.PI);
                dy = -0.5f * px * MathF.Abs(MathF.Sin((float)beat * MathF.PI));
                sy = 1 - 0.04f * hit;
                break;
            case "bang":
                // A nod down on every beat.
                dy = hit * 1.6f * px * e;
                sy = 1 - 0.16f * hit * e;
                rot = ((n & 1) == 0 ? 1 : -1) * 4 * hit;
                break;
            case "groove":
            {
                // Lean to one side on a beat, the other on the next, dipping into each.
                float from = (n & 1) == 0 ? -1 : 1, to = -from, k = Smooth(f * 2.2f);
                float side = from + (to - from) * k;
                rot = side * 10 * e;
                dx = side * 1.1f * px;
                dy = hit * 0.9f * px - pre * 0.3f * px;
                sy = 1 - 0.07f * hit;
                break;
            }
            default: // bounce
            {
                float up = MathF.Sin(f * MathF.PI);
                dy = -up * 2.6f * px * e;
                sy = 1 + 0.07f * up - 0.15f * Smooth(1 - f / 0.14f) - 0.06f * pre;
                break;
            }
        }
        // Every eighth beat, something bigger.
        if (n % 8 == 7)
        {
            bool flip = DanceLevel >= 4 && DanceEnergy > 0.55f && n % 16 == 15;
            if (flip)
            {
                dy = -MathF.Sin(f * MathF.PI) * 6 * px;
                rot = 360 * Smooth(f);
            }
            else if (DanceLevel >= 2)
            {
                sx = MathF.Cos(f * MathF.PI * 2);                // a spin: it turns right round
                if (MathF.Abs(sx) < 0.16f) sx = 0.16f * MathF.Sign(sx == 0 ? 1 : sx);
                dy = -MathF.Sin(f * MathF.PI) * 1.4f * px;
            }
        }
        // Keep its volume: taller is thinner.
        if (Math.Abs(sy - 1) > 0.001f) sx *= 1 / MathF.Sqrt(sy);
    }
}
