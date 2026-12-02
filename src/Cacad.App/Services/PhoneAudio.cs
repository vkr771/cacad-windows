using Windows.Devices.Enumeration;
using Windows.Media.Audio;

namespace Cacad;

/// <summary>The PC as a Bluetooth speaker for your phone (Windows 10 2004 and later): a paired phone's music plays
/// through the PC, and the phone's song, artwork and controls show on the island like any other player. Uses
/// Windows' AudioPlaybackConnection; the phone must be paired in Bluetooth settings first.</summary>
public sealed class PhoneAudio
{
    public static PhoneAudio Instance { get; } = new();

    private DeviceWatcher? _watch;
    private readonly Dictionary<string, string> _devices = new();
    private AudioPlaybackConnection? _conn;
    private string? _connId;

    public event Action? Changed;

    /// <summary>The phone playing through this PC, or null.</summary>
    public string? Connected { get; private set; }

    public IReadOnlyList<(string id, string name)> Devices { get { lock (_devices) return _devices.Select(d => (d.Key, d.Value)).OrderBy(d => d.Value).ToList(); } }

    public void Start()
    {
        if (_watch != null) return;
        try
        {
            _watch = DeviceInformation.CreateWatcher(AudioPlaybackConnection.GetDeviceSelector());
            _watch.Added += (_, d) => { lock (_devices) _devices[d.Id] = d.Name; Changed?.Invoke(); };
            _watch.Updated += (_, _) => { };
            _watch.Removed += (_, d) =>
            {
                lock (_devices) _devices.Remove(d.Id);
                if (d.Id == _connId) Disconnect();
                Changed?.Invoke();
            };
            _watch.Start();
        }
        catch { _watch = null; }   // older Windows: no AudioPlaybackConnection
    }

    /// <summary>Open the audio link to a phone. False when the phone isn't in range or refused.</summary>
    public async Task<bool> Connect(string id)
    {
        Disconnect();
        try
        {
            var c = AudioPlaybackConnection.TryCreateFromId(id);
            if (c == null) return false;
            c.StateChanged += (s, _) =>
            {
                if (s.State == AudioPlaybackConnectionState.Closed && ReferenceEquals(s, _conn)) { Disconnect(); }
            };
            await c.StartAsync();
            var r = await c.OpenAsync();
            if (r.Status != AudioPlaybackConnectionOpenResultStatus.Success) { c.Dispose(); return false; }
            _conn = c;
            _connId = id;
            lock (_devices) Connected = _devices.TryGetValue(id, out var n) ? n : "your phone";
            Changed?.Invoke();
            return true;
        }
        catch { return false; }
    }

    public void Disconnect()
    {
        var c = _conn;
        _conn = null;
        _connId = null;
        bool was = Connected != null;
        Connected = null;
        try { c?.Dispose(); } catch { }
        if (was) Changed?.Invoke();
    }
}
