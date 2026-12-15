using SkiaSharp;

namespace Cacad;

/// <summary>Talking instead of typing. Hold the mic and speak, and let go to send; or tap it, talk hands-free, and tap
/// again. Your words show up in your bubble as you say them (see <see cref="VoiceInput"/>: nothing is recorded).</summary>
public sealed partial class ChatPanel
{
    private SKRect _mic, _voiceX;
    private VoiceInput? _voice;
    private bool _micPressed, _micHolding;   // the button is down; and it's down to talk (not to stop)
    private long _micAt;
    private string _beforeVoice = "";        // what was typed already: the words are added to it
    private int? _voiceEdit;                 // talking into a message you're editing
    private static readonly SKColor Live = new(255, 92, 92);

    private string? _voiceNote;              // what went wrong, over the field for a few seconds
    private long _voiceNoteEnd;
    private bool Noting => _voiceNote != null && Environment.TickCount64 < _voiceNoteEnd + 200;

    internal void Tell(string what)
    {
        _voiceNote = what;
        _voiceNoteEnd = Environment.TickCount64 + (what.Length > 40 ? 6000 : 3000);
        Host.Invalidate();
    }

    private void VoiceNote(Frame f)
    {
        if (_voiceNote is not { } note) return;
        float a = f.A * Math.Clamp((_voiceNoteEnd - Environment.TickCount64) / 250f, 0, 1);
        if (a <= 0) { _voiceNote = null; return; }
        using var font = Fonts.Med(11.5f);
        float room = _field.Width - 46;
        string text = G.Ellipsize(note, font, room);
        float w = G.Measure(font, text) + 42;
        var r = SKRect.Create(_field.MidX - w / 2, _field.Top - 34, w, 28);
        G.Fill(f.C, r, 14, new SKColor(52, 30, 32).WithAlpha(G.A(0.97f * a)));
        Icons.Draw(f.C, "mic-off", r.Left + 17, r.MidY, 13, new SKColor(255, 140, 140).WithAlpha(G.A(a)));
        G.Text(f.C, text, r.Left + 30, r.MidY + 4, font, new SKColor(255, 200, 200).WithAlpha(G.A(a)));
    }

    private void MicDown(Companion co)
    {
        _micPressed = true;
        _micHolding = false;
        if (_voice != null) { _voice.Stop(); return; }   // the second tap
        if (co.ChatBusy) return;
        if (Host.Audio.MicMuted)
        {
            Tell("Your microphone is muted");
            return;
        }
        string key = Secret.Unprotect(Host.Settings.ChatKey);
        if (key.Length == 0) return;

        _voiceNote = null;
        Host.Hold(true);   // the card stays while you talk
        _beforeVoice = _input is { IsDisposed: false } i ? i.Typed : "";
        _voiceEdit = _editIndex;
        CloseInput();
        _scrollTarget = 0;
        _micAt = Environment.TickCount64;
        _micHolding = true;
        VoiceInput? v = null;
        v = new VoiceInput(key, new[] { co.ChatName, "cacad" }, (text, problem) =>
        {
            var w = IslandWindow.Instance;
            if (w is { IsDisposed: false, IsHandleCreated: true }) w.BeginInvoke(() => VoiceDone(v!, text, problem));
        });
        _voice = v;
        v.Start();
        Host.Invalidate();
    }

    private void MicUp()
    {
        _micPressed = false;
        // Held: letting go sends. Tapped: it goes on listening until the next tap.
        if (_micHolding && Environment.TickCount64 - _micAt > 400) _voice?.Stop();
        _micHolding = false;
        Host.Invalidate();
    }

    private void VoiceDone(VoiceInput v, string text, string? problem)
    {
        if (v != _voice) return;   // cancelled meanwhile
        var (before, edit) = (_beforeVoice, _voiceEdit);
        EndVoice();
        if (text.Length == 0)
        {
            Tell(problem ?? "I didn't hear anything");
            Restore(before, edit);
            return;
        }
        if (problem != null)
        {
            // Maybe cut short: in the box to check, never sent by itself.
            Tell(problem);
            Restore((before + " " + text).Trim(), edit);
            return;
        }
        if (C is not { } co) return;
        _editIndex = edit;
        Send(co, (before + " " + text).Trim());
    }

    private void CancelVoice()
    {
        var (before, edit) = (_beforeVoice, _voiceEdit);
        EndVoice();
        Restore(before, edit);
    }

    /// <summary>What was typed before talking goes back in the box.</summary>
    private void Restore(string before, int? edit)
    {
        if (before.Length == 0 || C is not { } co) return;
        _editIndex = edit;
        OpenInput(co);
        _input?.SetText(before);
    }

    private void EndVoice()
    {
        if (_voice is not { } v) return;
        _voice = null;
        _micHolding = false;
        _beforeVoice = "";
        _voiceEdit = null;
        v.Cancel();
        Host.Hold(false);
        Host.Invalidate();
    }

    /// <summary>Your bubble while you talk.</summary>
    private string VoiceWords()
    {
        string now = _voice?.Text ?? "";
        string all = (_beforeVoice + " " + now).Trim();
        if (now.Length > 0) return all;
        string hint = _micHolding ? "Listening… let go to send" : "Listening… tap the mic to send";
        return _beforeVoice.Length > 0 ? _beforeVoice + " …" : _voice?.Finishing == true ? "…" : hint;
    }

    /// <summary>The field while you talk: never mind, your voice as a moving line of bars, how long, the mic, send.</summary>
    private void Talking(Frame f)
    {
        if (_voice is not { } v) return;
        var c = f.C;
        float a = f.A, sz = _send.Width;
        bool off = v.Finishing;

        _voiceX = SKRect.Create(_field.Left + 4, _field.Top + 4, sz, sz);
        float kx = Hov(f, "voicex", G.In(_voiceX, f.Pointer));
        HoverSquare(f, _voiceX, sz / 2, kx);
        Icons.Draw(c, "x", _voiceX.MidX, _voiceX.MidY, 13, G.Paper((0.5f + 0.5f * kx) * a));

        using var font = Fonts.Sub(11);
        var t = DateTime.Now - v.StartedAt;
        string time = $"{(int)t.TotalMinutes}:{t.Seconds:00}";
        float tr = _mic.Left - 8, tw = G.Measure(font, "0:00");
        if (!off) G.Text(c, time, tr, _field.MidY + 4, font, G.Paper(0.5f * a), SKTextAlign.Right);

        // The newest sound on the right, running left.
        float left = _voiceX.Right + 8, right = tr - tw - 10;
        const float step = 5;
        int n = Math.Min(v.Levels.Length, (int)((right - left) / step));
        float max = _field.Height - 14;
        lock (v.Levels)
            for (int i = 0; i < n; i++)
            {
                float lv = v.Levels[v.Levels.Length - 1 - i];
                float h = Math.Max(3, lv * max), x = right - 3 - i * step;
                float fade = Math.Clamp((n - i) / 8f, 0.15f, 1);
                G.Fill(c, SKRect.Create(x, _field.MidY - h / 2, 3, h), 1.5f, G.Paper((off ? 0.25f : 0.35f + 0.55f * lv) * fade * a));
            }

        // The mic, live: red, with a ring that swells with your voice.
        float now = 0;
        lock (v.Levels) now = Math.Max(v.Levels[^1], v.Levels[^2]);
        if (!off)
            using (var ring = new SKPaint { IsAntialias = true, Color = Live.WithAlpha(G.A((0.18f + 0.2f * now) * a)) })
                c.DrawCircle(_mic.MidX, _mic.MidY, sz / 2 + 1 + 3 * now, ring);
        using (var dot = new SKPaint { IsAntialias = true, Color = (off ? G.White(0.12f * a) : Live.WithAlpha(G.A(a))) })
            c.DrawCircle(_mic.MidX, _mic.MidY, sz / 2 - 2, dot);
        Icons.Draw(c, "mic", _mic.MidX, _mic.MidY, 13, SKColors.White.WithAlpha(G.A((off ? 0.4f : 1) * a)));

        var accent = f.Theme.Accent;
        bool light = accent.Red * 0.3 + accent.Green * 0.59 + accent.Blue * 0.11 > 170;
        float ks = Hov(f, "send", G.In(_send, f.Pointer));
        G.Fill(c, _send, sz / 2, accent.WithAlpha(G.A((off ? 0.4f : 0.8f + 0.2f * ks) * a)));
        Icons.Draw(c, "send", _send.MidX - 0.5f, _send.MidY + 0.5f, 12, (light ? new SKColor(20, 20, 24) : SKColors.White).WithAlpha(G.A(a)));
    }
}
