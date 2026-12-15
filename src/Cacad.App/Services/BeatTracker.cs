namespace Cacad;

/// <summary>Finds the beat in the music the PC plays, for the companion's dancing. Fed sixty times a second from the
/// loopback capture with the bass and low-mid loudness, it marks the jumps in loudness (onsets), finds how often they
/// repeat (autocorrelation over the last eight seconds, leaning toward common tempos so it doesn't settle on half or
/// double speed), then where the beats fall (the offset whose pulse train lines up with the onsets best). It only
/// calls the beat <see cref="Locked"/> once the tempo has held steady for a few looks, so the noise when a song starts
/// doesn't set it dancing to nothing.
///
/// Written on the capture thread, read on the UI thread: every value read from outside is a single field.</summary>
public sealed class BeatTracker
{
    private const int Rate = 60, Window = 8 * Rate;
    private readonly float[] _onset = new float[Window];
    private int _head, _filled, _sinceLook;
    private float _lastE, _energy;
    private double _period;                 // samples per beat, 0 when unknown
    private double _candidate;
    private int _agree, _steady;
    private long _originMs;                 // a beat landed at this time (ms, Environment.TickCount64)
    private volatile float _bpm, _confidence, _level;
    private long _origin, _periodMs;        // published copies (Interlocked)
    private volatile bool _locked;

    /// <summary>The tempo, beats a minute (0 until found).</summary>
    public float Bpm => _bpm;
    /// <summary>How punchy the music is lately, 0..1 (for picking livelier moves).</summary>
    public float Energy => _level;
    /// <summary>True while a steady beat is being followed.</summary>
    public bool Locked => _locked;

    /// <summary>The beat count now: whole numbers fall on beats, the fraction is how far through one it is.</summary>
    public double Now()
    {
        long period = Interlocked.Read(ref _periodMs), origin = Interlocked.Read(ref _origin);
        return period <= 0 ? 0 : (Environment.TickCount64 - origin) / (double)period;
    }

    public void Reset()
    {
        Array.Clear(_onset);
        _head = _filled = _sinceLook = _agree = _steady = 0;
        _period = _candidate = 0;
        _lastE = 0;
        _locked = false;
        _bpm = 0;
    }

    /// <summary>One block of sound (1/60 s): the bass and low-mid loudness (RMS, not normalised).</summary>
    public void Push(float bass, float low)
    {
        float e = MathF.Log(1e-5f + bass * 1.0f + low * 0.5f);
        float flux = Math.Max(0, e - _lastE);
        _lastE = e;
        _onset[_head] = flux;
        _head = (_head + 1) % Window;
        if (_filled < Window) _filled++;
        if (++_sinceLook >= Rate / 2 && _filled >= Window / 2) { _sinceLook = 0; Look(); }
    }

    /// <summary>Twice a second: the tempo and where the beats fall, from the onsets heard so far.</summary>
    private void Look()
    {
        int n = _filled;
        // Oldest to newest, the mean taken off.
        var o = new float[n];
        float mean = 0;
        for (int i = 0; i < n; i++) { o[i] = _onset[(_head - n + i + Window) % Window]; mean += o[i]; }
        mean /= n;
        for (int i = 0; i < n; i++) o[i] -= mean;

        double zero = 0;
        for (int i = 0; i < n; i++) zero += o[i] * o[i];
        if (zero < 1e-6) { Lose(); return; }

        // Lags for 68..190 beats a minute, weighted toward 120 (a soft bell an octave wide either side).
        int lo = Rate * 60 / 190, hi = Rate * 60 / 68;
        var acf = new double[hi + 2];
        int best = -1;
        double bestScore = 0;
        for (int lag = lo - 1; lag <= hi + 1; lag++)
        {
            double s = 0;
            for (int i = lag; i < n; i++) s += o[i] * o[i - lag];
            acf[lag] = s / (n - lag);
        }
        for (int lag = lo; lag <= hi; lag++)
        {
            double bpm = 60.0 * Rate / lag, oct = Math.Log2(bpm / 120.0);
            double score = acf[lag] * Math.Exp(-oct * oct / (2 * 0.9 * 0.9));
            if (acf[lag] > acf[lag - 1] && acf[lag] >= acf[lag + 1] && score > bestScore) { bestScore = score; best = lag; }
        }
        double conf = best < 0 ? 0 : acf[best] / (zero / n);
        _confidence = (float)conf;
        if (best < 0 || conf < 0.12) { Lose(); return; }

        // Between the samples: the top of the parabola through the peak and its neighbours.
        double a = acf[best - 1], b = acf[best], c = acf[best + 1], den = a - 2 * b + c;
        double period = best + (Math.Abs(den) > 1e-12 ? 0.5 * (a - c) / den : 0);

        // A new tempo has to show up twice running before it replaces the one being followed.
        if (_period > 0 && Math.Abs(period / _period - 1) < 0.05) { _period = _period * 0.8 + period * 0.2; _steady++; }
        else if (_candidate > 0 && Math.Abs(period / _candidate - 1) < 0.05) { if (++_agree >= 2) { _period = period; _steady = 1; _agree = 0; } }
        else { _candidate = period; _agree = 1; if (_period == 0) _steady = 0; }
        if (_period <= 0) return;

        // Where the beats fall: the offset back from now whose pulse train sums the most onset.
        int p = (int)Math.Round(_period);
        double bestPhase = 0, bestSum = -1;
        for (int off = 0; off < p; off++)
        {
            double s = 0;
            for (double at = n - 1 - off; at >= 0; at -= _period) s += o[(int)at] + 0.5 * (at >= 1 ? o[(int)at - 1] : 0);
            if (s > bestSum) { bestSum = s; bestPhase = off; }
        }
        // How punchy it is: how far the loudness jumps on the beats stand out from the rest (in log terms, so the
        // volume doesn't matter). Noise comes to under 2, hard kicks to 4 or more.
        double onBeats = 0;
        int beatsSeen = 0;
        for (double at = n - 1 - bestPhase; at >= 1; at -= _period, beatsSeen++)
        {
            int i = (int)Math.Round(at);
            onBeats += Math.Max(o[Math.Min(n - 1, i)], Math.Max(o[i - 1], o[Math.Min(n - 1, i + 1)]));
        }
        double salience = onBeats / Math.Max(1, beatsSeen) / Math.Sqrt(zero / n + 1e-9);
        _energy = _energy * 0.7f + (float)Math.Clamp((salience - 1.8) / 3.0, 0, 1) * 0.3f;
        _level = _energy;
        long now = Environment.TickCount64;
        double periodMs = _period * 1000.0 / Rate;
        long beatAt = now - (long)(bestPhase * 1000.0 / Rate);
        if (_originMs == 0 || !_locked) _originMs = beatAt;
        else
        {
            // Nudge the beat clock toward what was heard, rather than jumping (a phase-locked loop).
            double beats = (beatAt - _originMs) / periodMs, err = beats - Math.Round(beats);
            _originMs += (long)(err * periodMs * 0.35);
        }
        Interlocked.Exchange(ref _origin, _originMs);
        Interlocked.Exchange(ref _periodMs, Math.Max(1, (long)periodMs));
        _bpm = (float)(60.0 * Rate / _period);
        _locked = _steady >= 3;
    }

    private void Lose()
    {
        _steady = 0;
        _locked = false;
    }
}
