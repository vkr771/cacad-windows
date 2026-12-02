using SkiaSharp;
using Windows.Media.Control;

namespace Cacad;

/// <summary>What is playing, from any app that reports media to Windows (Spotify, browsers, Apple Music, VLC…).
/// Events from WinRT arrive on the thread pool; everything public is updated on the UI thread.</summary>
public sealed class MediaService : IDisposable
{
    private readonly SynchronizationContext _ui;
    private GlobalSystemMediaTransportControlsSessionManager? _mgr;
    private GlobalSystemMediaTransportControlsSession? _session;
    private int _generation;

    public event Action? Changed;

    public bool HasSession { get; private set; }
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string AppId { get; private set; } = "";
    /// <summary>The music is coming from a phone: Phone Link, or a phone playing through the PC over Bluetooth.</summary>
    public bool FromPhone => System.Text.RegularExpressions.Regex.IsMatch(AppId, "YourPhone|PhoneLink|PhoneExperience|Bluetooth|AudioPlaybackConnection", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                             || (PhoneAudio.Instance.Connected != null && AppId.Length == 0);
    public bool IsPlaying { get; private set; }
    public bool CanNext { get; private set; }
    public bool CanPrev { get; private set; }
    public bool CanSeek { get; private set; }
    public AlbumArt? Art { get; private set; }
    /// <summary>Increments on every track change, so views can animate the swap.</summary>
    public int TrackVersion { get; private set; }

    private TimeSpan _position, _duration;
    private DateTime _positionAt;
    private DateTimeOffset _stamp;          // LastUpdatedTime of the timeline last read

    // Some players never say how far into the song they are. For those, a clock of our own from when the track
    // started, running only while it plays.
    private double _ownBase;
    private DateTime? _ownSince;

    public MediaService()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _ = InitAsync();
    }

    /// <summary>The song's length as the player reports it (0: it doesn't).</summary>
    public double ReportedLength => _duration.TotalSeconds;
    /// <summary>The player reports a real timeline, so the position can be trusted and seeking works.</summary>
    public bool Reported => ReportedLength > 0;
    /// <summary>The length from somewhere else (the lyrics database) for players that report none. Reset on every
    /// track change.</summary>
    public double FallbackLength { get; set; }

    public double Duration => Reported ? ReportedLength : FallbackLength;

    /// <summary>Position extrapolated from the last report while playing, or our own clock for players that report
    /// none.</summary>
    public double Position
    {
        get
        {
            double p;
            if (Reported || _position > TimeSpan.Zero)
            {
                p = _position.TotalSeconds;
                if (IsPlaying) p += (DateTime.UtcNow - _positionAt).TotalSeconds;
            }
            else p = _ownBase + (_ownSince is { } s ? (DateTime.UtcNow - s).TotalSeconds : 0);
            return Duration > 0 ? Math.Clamp(p, 0, Duration) : Math.Max(0, p);
        }
    }

    private void RunOwnClock(bool on)
    {
        if (on && _ownSince == null) _ownSince = DateTime.UtcNow;
        if (!on && _ownSince is { } s) { _ownBase += (DateTime.UtcNow - s).TotalSeconds; _ownSince = null; }
    }

    /// <summary>Once a second from the island's housekeeping. Not every player sends timeline events reliably (some
    /// send one and then go quiet), so the timeline is read again while playing; and if the attached player is paused
    /// while another one plays, follow the one that plays.</summary>
    public void Poll()
    {
        if (_mgr == null) return;
        try
        {
            // Follow a player that started while ours is paused. (Windows hands out a new wrapper for the same
            // session on every call, so "is it the same one" can't be asked; switching only when ours isn't playing
            // and another is means it is always a different one.)
            if (!IsPlaying && _mgr.GetSessions().Any(Playing)) Attach();
            if (_session?.GetTimelineProperties() is { } t && t.LastUpdatedTime != _stamp) { ReadTimeline(); Changed?.Invoke(); }        }
        catch { }
    }

    private async Task InitAsync()
    {
        try
        {
            _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _mgr.CurrentSessionChanged += (_, _) => Post(Attach);
            _mgr.SessionsChanged += (_, _) => Post(Attach);
            Post(Attach);
        }
        catch { /* media API unavailable */ }
    }

    private void Post(Action a) => _ui.Post(_ => { try { a(); } catch { } }, null);

    private static bool Playing(GlobalSystemMediaTransportControlsSession s) =>
        s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

    private GlobalSystemMediaTransportControlsSession? Pick()
    {
        if (_mgr == null) return null;
        // Windows' "current" session is the last one it saw, which is not always the one playing (a paused browser
        // tab can hold it while Spotify plays). Prefer what is playing: the current session if it is, else any other.
        // Some players (BitChord) also leave a session behind for every song they played, never closed: an old track,
        // or an empty one. Among several, the one updated last is the live one.
        var current = _mgr.GetCurrentSession();
        var all = _mgr.GetSessions().ToList();
        if (current != null && Playing(current) && !all.Any(s => Playing(s) && Sibling(s, current) && Stamp(s) > Stamp(current))) return current;
        var playing = all.Where(Playing).OrderByDescending(Stamp).FirstOrDefault();
        if (playing != null) return playing;
        if (current != null)
        {
            // A dead session (no song in it) while the same app has a live one: take the live one.
            var newer = all.Where(s => Sibling(s, current) && Stamp(s) > Stamp(current)).OrderByDescending(Stamp).FirstOrDefault();
            return newer ?? current;
        }
        return all.OrderByDescending(Stamp).FirstOrDefault();
    }

    private static bool Sibling(GlobalSystemMediaTransportControlsSession a, GlobalSystemMediaTransportControlsSession b) =>
        !ReferenceEquals(a, b) && string.Equals(a.SourceAppUserModelId, b.SourceAppUserModelId, StringComparison.OrdinalIgnoreCase);

    private static DateTimeOffset Stamp(GlobalSystemMediaTransportControlsSession s)
    {
        try { return s.GetTimelineProperties()?.LastUpdatedTime ?? default; } catch { return default; }
    }

    private void Attach()
    {
        var s = Pick();
        if (ReferenceEquals(s, _session)) return;
        if (_session != null)
        {
            _session.MediaPropertiesChanged -= OnProps;
            _session.PlaybackInfoChanged -= OnPlayback;
            _session.TimelinePropertiesChanged -= OnTimeline;
        }
        _session = s;
        HasSession = s != null;
        if (s == null)
        {
            Title = Artist = AppId = "";
            IsPlaying = false;
            SetArt(null);
            Changed?.Invoke();
            return;
        }
        AppId = s.SourceAppUserModelId ?? "";
        _stamp = default;
        s.MediaPropertiesChanged += OnProps;
        s.PlaybackInfoChanged += OnPlayback;
        s.TimelinePropertiesChanged += OnTimeline;
        ReadPlayback();
        ReadTimeline();
        _ = ReadPropsAsync(sameIsFine: true);
    }

    private void OnProps(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => Post(() => _ = ReadPropsAsync());
    private void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => Post(() => { ReadPlayback(); ReadTimeline(); Changed?.Invoke(); });
    private void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e) => Post(() => { ReadTimeline(); Changed?.Invoke(); });

    private void ReadPlayback()
    {
        var info = _session?.GetPlaybackInfo();
        if (info == null) return;
        bool was = IsPlaying;
        double pos = Position;
        IsPlaying = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        CanNext = info.Controls?.IsNextEnabled ?? false;
        CanPrev = info.Controls?.IsPreviousEnabled ?? false;
        CanSeek = info.Controls?.IsPlaybackPositionEnabled ?? false;
        if (was != IsPlaying && _position > TimeSpan.Zero)
        {
            _position = TimeSpan.FromSeconds(pos);
            _positionAt = DateTime.UtcNow;
        }
        RunOwnClock(IsPlaying);
    }

    private void ReadTimeline()
    {
        var t = _session?.GetTimelineProperties();
        if (t == null) return;
        _stamp = t.LastUpdatedTime;
        _duration = t.EndTime - t.StartTime;
        _position = t.Position - t.StartTime;
        var updated = t.LastUpdatedTime.UtcDateTime;
        // Some apps report a stale LastUpdatedTime; never extrapolate further back than now.
        _positionAt = updated > DateTime.UtcNow || updated.Year < 2000 ? DateTime.UtcNow : updated;
        if (IsPlaying && Duration > 0 && Position >= Duration) _positionAt = DateTime.UtcNow;
    }

    /// <param name="sameIsFine">Attaching to a player: if it is still on the song we show, keep the artwork we have
    /// (no reload, no flash). A properties event always reloads it (the cover often arrives after the title).</param>
    private async Task ReadPropsAsync(bool sameIsFine = false)
    {
        var s = _session;
        if (s == null) return;
        int gen = ++_generation;
        GlobalSystemMediaTransportControlsSessionMediaProperties? props;
        try { props = await s.TryGetMediaPropertiesAsync(); }
        catch { return; }
        if (gen != _generation || props == null) return;

        string title = props.Title ?? "", artist = props.Artist ?? "";
        if (string.IsNullOrEmpty(artist)) artist = props.AlbumArtist ?? "";
        bool newTrack = title != Title || artist != Artist;
        Title = title;
        Artist = artist;
        if (!newTrack && sameIsFine && Art != null) { Changed?.Invoke(); return; }
        if (newTrack)
        {
            TrackVersion++;
            FallbackLength = 0;
            _ownBase = 0;
            _ownSince = IsPlaying ? DateTime.UtcNow : null;
        }

        SKBitmap? bmp = null;
        if (props.Thumbnail != null)
        {
            try
            {
                using var ras = await props.Thumbnail.OpenReadAsync();
                using var stream = ras.AsStreamForRead();
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                ms.Position = 0;
                bmp = SKBitmap.Decode(ms);
            }
            catch { bmp = null; }
        }
        if (gen != _generation) { bmp?.Dispose(); return; }
        SetArt(AlbumArt.From(bmp));
        bmp?.Dispose();
        Changed?.Invoke();
    }

    private void SetArt(AlbumArt? art)
    {
        var old = Art;
        Art = art;
        old?.Dispose();
    }

    public async void TogglePlay()
    {
        if (_session == null) return;
        // Optimistic: flip now so the morph starts on the click, the real state follows.
        double pos = Position;
        IsPlaying = !IsPlaying;
        if (_position > TimeSpan.Zero) { _position = TimeSpan.FromSeconds(pos); _positionAt = DateTime.UtcNow; }
        RunOwnClock(IsPlaying);
        Changed?.Invoke();
        try { await _session.TryTogglePlayPauseAsync(); } catch { }
    }

    public async void Next() { try { if (_session != null) await _session.TrySkipNextAsync(); } catch { } }
    public async void Previous() { try { if (_session != null) await _session.TrySkipPreviousAsync(); } catch { } }

    public async void Seek(double seconds)
    {
        if (_session == null || !Reported) return;
        _position = TimeSpan.FromSeconds(seconds);
        _positionAt = DateTime.UtcNow;
        try
        {
            var start = _session.GetTimelineProperties()?.StartTime ?? TimeSpan.Zero;
            await _session.TryChangePlaybackPositionAsync((start + TimeSpan.FromSeconds(seconds)).Ticks);
        }
        catch { }
    }

    public void Dispose() => SetArt(null);
}
