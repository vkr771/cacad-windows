namespace Cacad;

/// <summary>Playing with the companion: it dances to the beat of the music, or to your pointer when you swing it
/// back and forth in a steady rhythm; it leans toward the pointer; a quick wiggle over it tickles; a double click is a
/// high five; poked too much it sulks with its back turned until you pet it; it says things now and then (using your
/// name if you gave it); and the more you play the more it can do (a spin when dancing from level 2, a flip from 4,
/// and happy tricks of its own).</summary>
public sealed partial class Companion
{
    // ---------- dancing ----------

    /// <summary>Dancing to the music: a steady beat is being followed (and dancing is on).</summary>
    public bool Dancing => S.CompanionDance && _w.Loopback.Fresh && _w.Loopback.Beats.Locked;

    private double _groovePeriod, _grooveLast;
    private int _grooveCount;
    private readonly List<double> _turns = new();
    private float _lastX = float.NaN, _turnX, _dirX;

    /// <summary>Dancing with you: the pointer swings back and forth in a steady rhythm near it.</summary>
    public bool Grooving => _groovePeriod > 0 && Now - _grooveLast < _groovePeriod * 1.6 + 0.25;

    private void TickPlay(double t)
    {
        // The beat to dance to: yours when you're swinging the pointer, else the music's.
        if (Grooving) CatArt.DanceBeat = _grooveCount + (t - _grooveLast) / _groovePeriod;
        else if (Dancing) CatArt.DanceBeat = _w.Loopback.Beats.Now();
        var beats = _w.Loopback.Beats;
        float bpm = Grooving ? (float)(60 / _groovePeriod) : beats.Bpm, energy = Grooving ? 0.7f : beats.Energy;
        CatArt.DanceEnergy += (energy - CatArt.DanceEnergy) * 0.05f;
        // The move suits the song: a sway for slow or quiet ones, a head-bang for loud fast ones, and for the rest a
        // bounce and a side-to-side groove taking turns every sixteen beats.
        int phrase = (int)Math.Floor(CatArt.DanceBeat / 16);
        CatArt.DanceMove = bpm < 92 || CatArt.DanceEnergy < 0.28f ? "sway"
            : bpm >= 132 && CatArt.DanceEnergy > 0.62f ? (phrase % 3 == 2 ? "groove" : "bang")
            : phrase % 2 == 0 ? "bounce" : "groove";
        CatArt.DanceLevel = Pet.Level;

        // Leaning toward the pointer; back to the middle a moment after it goes away.
        if (t - _lookAt > 1.2) _lookTo = 0;
        if (Sulking) _lookTo = 0;
        CatArt.LookX += (_lookTo - CatArt.LookX) * 0.18f;
        if (Math.Abs(CatArt.LookX) < 0.004f && _lookTo == 0) CatArt.LookX = 0;
    }

    private float _lookTo;
    private double _lookAt = -9;

    /// <summary>The pointer moved near the companion: how far it is from the cat's middle (DIPs, + to the right), its
    /// x (any steady units: DIPs), and whether it's right over the cat.</summary>
    public void Pointer(float fromCat, float x, bool overCat)
    {
        if (!S.Companion) return;
        double t = Now;
        _lookAt = t;
        _lookTo = Math.Clamp(fromCat / 140f, -1, 1);
        if (float.IsNaN(_lastX)) { _lastX = _turnX = x; return; }
        float d = x - _lastX;
        _lastX = x;
        if (Math.Abs(d) < 0.5f) return;
        float dir = Math.Sign(d);
        if (dir != _dirX)
        {
            // A turn: how far it swung since the last one, and when.
            float swing = Math.Abs(x - _turnX);
            if (_dirX != 0) Turned(t, swing, overCat);
            _dirX = dir;
            _turnX = x;
        }
    }

    private readonly List<double> _rubs = new();
    private double _lastRub = -9;

    /// <summary>The pointer was wiggled over the cat a moment ago (the island holds off opening its card).</summary>
    public bool Rubbing => Now - _lastRub < 0.8;

    private void Turned(double t, float swing, bool overCat)
    {
        // A quick little wiggle over the cat: a tickle.
        if (overCat && swing > 2 && swing < 60)
        {
            _rubs.RemoveAll(r => t - r > 1.1);
            _rubs.Add(t);
            _lastRub = t;
            if (_rubs.Count >= 6 && _event != "giggle")
            {
                _rubs.Clear();
                if (Sulking) { _sulkUntil = Math.Min(_sulkUntil, t + 2); }
                Pulse("giggle");
                Played("tickle");
            }
            return;
        }
        // Wide, steady swings: a rhythm to dance to. Each turn is a beat.
        if (swing < 24) return;
        _turns.RemoveAll(x => t - x > 4);
        _turns.Add(t);
        if (_turns.Count < 5) return;
        var gaps = new List<double>();
        for (int i = Math.Max(1, _turns.Count - 6); i < _turns.Count; i++) gaps.Add(_turns[i] - _turns[i - 1]);
        double mean = gaps.Average(), sd = Math.Sqrt(gaps.Average(g => (g - mean) * (g - mean)));
        if (mean is < 0.22 or > 1.0 || sd / mean > 0.28) return;
        if (!Grooving) { _grooveCount = 0; Played("dance"); }
        else _grooveCount++;
        _groovePeriod = _groovePeriod > 0 && Grooving ? _groovePeriod * 0.6 + mean * 0.4 : mean;
        _grooveLast = t;
    }

    // ---------- sulking ----------

    private double _sulkUntil = -9, _petFrom;

    private bool Sulking => Now < _sulkUntil;

    // ---------- a growing friendship ----------

    /// <summary>Played with (a tickle, a high five, fetch, dancing together): a little XP, a few times a day; now and
    /// then, once it's grown a bit, a trick of its own to say thanks.</summary>
    public void Played(string what)
    {
        string today = DateTime.Now.ToString("yyyy-MM-dd");
        if (S.PetSnackDay != today) { S.PetSnackDay = today; S.PetSnacksToday = 0; S.PetPlayToday = 0; }
        if (S.PetPlayToday < 12) { S.PetPlayToday++; Pet.Feed("play"); }
        if (Pet.Level >= 3 && what is "fetch" or "tickle" && _rng.NextDouble() < 0.3) _trickAt = Now + 2.2;
    }

    /// <summary>A snack: eaten with a munch, and it cheers it up (a few a day count).</summary>
    public void Snack()
    {
        string today = DateTime.Now.ToString("yyyy-MM-dd");
        if (S.PetSnackDay != today) { S.PetSnackDay = today; S.PetSnacksToday = 0; S.PetPlayToday = 0; }
        if (S.PetSnacksToday < 3) { S.PetSnacksToday++; Pet.Feed("snack"); }
        Pulse("munch");
    }

    private double _trickAt = -9, _nextTrick = 60 * 20, _nextChat = 60 * 12;
    private string _chatText = "...";

    private void PollPlay(double t, string mood)
    {
        // Sulking: petting it a little while makes up; or it gets over it by itself.
        if (_sulkUntil > 0 && t >= _sulkUntil) { _sulkUntil = -9; Pulse("forgive"); }
        if (Sulking && _petting && t - _petFrom > 1.4) { _sulkUntil = -9; Pulse("forgive"); }

        if (_trickAt > 0 && t >= _trickAt && _event == null) { _trickAt = -9; Pulse(Pet.Level >= 4 ? "trick" : "highfive"); }
        // A happy, grown companion shows off now and then.
        if (t > _nextTrick && _event == null && mood is "neutral" or "weekend" && Pet.Level >= 4 && Pet.Happiness > 60)
        {
            _nextTrick = t + 60 * (25 + _rng.Next(30));
            Pulse("trick");
        }
        // A few words now and then, about what you're doing.
        if (t > _nextChat && _event == null && !Sulking && Features.IdleSeconds() < 60
            && mood is not ("call" or "callmuted" or "meeting" or "gaming" or "focus" or "presenting" or "critical" or "sleep" or "curled"))
        {
            _nextChat = t + 60 * (30 + _rng.Next(30));
            _chatText = SmallTalk(mood).Replace("{you}", S.YourName.Trim().Length > 0 ? ", " + S.YourName.Trim() : "");
            Pulse("chat");
        }
    }

    private string SmallTalk(string mood)
    {
        string[] lines = mood switch
        {
            "coding" or "typing" => new[] { "nice code{you}", "ship it!", "no bugs pls", "looks clean!" },
            "writing" or "writefast" => new[] { "good words!", "keep going{you}", "love this bit" },
            "music" or "singing" => new[] { "great song!", "turn it up!", "this one slaps" },
            "popcorn" => new[] { "what's on?", "popcorn?", "no spoilers!" },
            "browsing" or "scrolling" => new[] { "find anything?", "one more tab?", "ooh what's that" },
            "chatting" => new[] { "say hi for me", "who's that?" },
            "spreadsheet" => new[] { "so many cells", "numbers!" },
            "drawing" or "editing" => new[] { "looks great!", "so pretty" },
            "studying" or "reading" => new[] { "smart{you}!", "learn me too" },
            "lunch" => new[] { "lunch time?", "share snacks?" },
            "latenight" => new[] { "bed soon{you}?", "so late..." },
            _ => new[] { "hey{you}!", "doing great{you}", "I'm here!", "play with me?", "hi hi" },
        };
        return lines[_rng.Next(lines.Length)];
    }
}
