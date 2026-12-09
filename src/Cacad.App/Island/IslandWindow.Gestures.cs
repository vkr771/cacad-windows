using SkiaSharp;

namespace Cacad;

/// <summary>The island's quicker gestures and shortcut keys.
/// Anywhere on it: Ctrl+scroll volume, Shift+scroll song, Alt+scroll brightness; the mouse's side buttons change the
/// song. On the pill or the open card's tabs: Ctrl+click mutes the sound, Shift+click takes a screenshot, Alt+click
/// starts a focus session; press and swipe sideways for the next or previous song, down to open.</summary>
public sealed partial class IslandWindow
{
    private SKPoint? _swipeFrom;
    private long _wheelTrack;

    /// <summary>Ctrl+Alt plus these.</summary>
    internal static readonly (uint Key, string Keys, string About)[] MoreKeys =
    {
        (0x20, "Ctrl + Alt + Space", "Open or close the card"),
        ('P', "Ctrl + Alt + P", "Play or pause"),
        (0xBE, "Ctrl + Alt + .", "Next song"),
        (0xBC, "Ctrl + Alt + ,", "Previous song"),
        ('F', "Ctrl + Alt + F", "Start or end a focus session"),
        ('H', "Ctrl + Alt + H", "End the call you're on"),
    };

    private void MoreKey(uint key)
    {
        switch (key)
        {
            case 0x20:
                if (_mode == Mode.Card) Collapse();
                else { if (_hiddenByToggle) ToggleVisibility(); OpenFromPill(); }
                break;
            case 'P': if (Media.HasSession) { Media.TogglePlay(); Toast("music", Media.IsPlaying ? "Playing" : "Paused"); } break;
            case 0xBE: Track(1); break;
            case 0xBC: Track(-1); break;
            case 'F': ToggleFocus(); break;
            case 'H': Calls.Instance?.Do(Calls.End); break;
        }
        Invalidate();
    }

    private void ToggleFocus()
    {
        if (FindActivity("focus") != null) { EndActivity("focus"); Toast("leaf", "Focus ended"); }
        else Features?.StartFocus();
    }

    private void Track(int way)
    {
        if (!Media.HasSession) return;
        if (way > 0) Media.Next(); else Media.Previous();
        if (_mode != Mode.Card) Toast("music", way > 0 ? "Next track" : "Previous track");
    }

    private bool GestureWheel(int delta)
    {
        int way = Math.Sign(delta);
        switch (ModifierKeys)
        {
            case Keys.Control:
                Audio.Volume = Math.Clamp(MathF.Round((Audio.Volume + way * 0.05f) * 20) / 20f, 0, 1);
                break;
            case Keys.Shift:
                // One song a moment, however fast the wheel spins.
                if (Environment.TickCount64 - _wheelTrack < 500) return true;
                _wheelTrack = Environment.TickCount64;
                Track(-way);
                break;
            case Keys.Alt:
                if (Brightness.Supported && Brightness.Level >= 0) Brightness.Set(Brightness.Level + way * 5);
                break;
            default: return false;
        }
        _enter.Stop();
        Invalidate();
        return true;
    }

    private bool GestureClick(SKPoint p, MouseButtons button)
    {
        if (button == MouseButtons.XButton1) { Track(-1); return true; }
        if (button == MouseButtons.XButton2) { Track(1); return true; }
        // On the card, only over the tabs: below them, modified clicks belong to what's there.
        if (button != MouseButtons.Left || _mode == Mode.Card && p.Y > 27) return false;
        if (ModifierKeys is not (Keys.Control or Keys.Shift or Keys.Alt)) return false;
        _longPress.Stop();
        if (_longPressFired) { _longPressFired = false; return true; }
        switch (ModifierKeys)
        {
            case Keys.Control:
                Audio.Muted = !Audio.Muted;
                Toast(Audio.Muted ? "volume-x" : "volume-2", Audio.Muted ? "Sound off" : "Sound on");
                break;
            case Keys.Shift:
                Collapse();
                // Let the card close before the picture is taken.
                var t = new System.Windows.Forms.Timer { Interval = 450 };
                t.Tick += (_, _) =>
                {
                    t.Dispose();
                    if (Screenshots.Capture(MonitorBounds) == null) return;
                    Toast("camera", "Screenshot saved and copied");
                    Companion?.Pulse("screenshot");
                };
                t.Start();
                break;
            case Keys.Alt: ToggleFocus(); break;
        }
        Invalidate();
        return true;
    }

    /// <summary>The end of a press: a swipe, if it went far enough.</summary>
    private bool FinishSwipe(SKPoint p, MouseButtons button)
    {
        if (_swipeFrom is not { } from || button != MouseButtons.Left) return false;
        _swipeFrom = null;
        float dx = p.X - from.X, dy = p.Y - from.Y;
        bool sideways = Math.Abs(dx) >= 50 && Math.Abs(dx) > Math.Abs(dy) * 1.5f, down = !sideways && dy >= 30;
        if (!sideways && !down) return false;
        _longPress.Stop();
        if (_longPressFired) { _longPressFired = false; return true; }
        if (sideways) Track(dx < 0 ? 1 : -1);
        else if (_mode != Mode.Card) OpenFromPill();
        if (!InsideIsland(p)) { _pointer = null; ScheduleClose(); }
        Invalidate();
        return true;
    }
}
