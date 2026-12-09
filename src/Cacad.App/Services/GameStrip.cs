using System.Runtime.InteropServices;
using SkiaSharp;

namespace Cacad;

/// <summary>A small strip over a game with the CPU, graphics card, memory, battery and time. It's click-through and
/// never takes focus. Only while a game fills the screen in front; a game in exclusive fullscreen draws over every other
/// window, so the strip needs "borderless" or "windowed fullscreen" there.</summary>
internal sealed class GameStrip : Overlay
{
    private readonly IslandWindow _w;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly GpuMeter _gpu = new();
    private readonly SystemStats _stats = new();
    private float _gpuNow = -1;
    private bool _sampling, _gone;

    public GameStrip(IslandWindow w) : base("cacad game strip", clickThrough: true)
    {
        _w = w;
        _timer.Tick += (_, _) => { try { Tick(); } catch { } };
        _timer.Start();
    }

    private void Tick()
    {
        var hwnd = _w.Settings.GameStrip ? Game() : IntPtr.Zero;
        if (hwnd == IntPtr.Zero)
        {
            if (Visible) { Hide(); Task.Run(_gpu.Close); _gpuNow = -1; }
            return;
        }
        _stats.Sample();
        if (!_sampling)
        {
            _sampling = true;
            Task.Run(() => { float v = _gone ? -1 : _gpu.Read(); _gpuNow = v; _sampling = false; });
        }
        Paint(Screen.FromHandle(hwnd).Bounds);
    }

    /// <summary>The game filling the screen in front, if there is one.</summary>
    private static IntPtr Game()
    {
        var h = Native.GetForegroundWindow();
        if (h == IntPtr.Zero || !Fullscreen.Active(Screen.FromHandle(h).Bounds)) return IntPtr.Zero;
        string path = AppWindows.PathOf(h).ToLowerInvariant();
        return Companion.IsGame(Path.GetFileNameWithoutExtension(path), path, AppWindows.Title(h)) ? h : IntPtr.Zero;
    }

    private void Paint(Rectangle screen)
    {
        var cells = new List<(string Label, string Value, float Load)>
        {
            ("CPU", $"{_stats.Cpu * 100:0}%", _stats.Cpu),
        };
        if (_gpuNow >= 0) cells.Add(("GPU", $"{_gpuNow * 100:0}%", _gpuNow));
        cells.Add(("RAM", $"{_stats.RamUsedGb:0.0} GB", _stats.Ram));
        var (has, level, charging) = SystemStats.Battery();
        if (has) cells.Add(("BAT", $"{level * 100:0}%", !charging && level < 0.2f ? 1 : 0));
        cells.Add(("", DateTime.Now.ToString(_w.Settings.Clock24h ? "HH:mm" : "h:mm tt"), 0));

        using var mono = Fonts.Mono(11);
        using var small = Fonts.Mono(9.5f);
        float Wide((string Label, string Value, float Load) x) => (x.Label.Length > 0 ? G.Measure(small, x.Label) + 5 : 0) + G.Measure(mono, x.Value);
        const float gap = 14, pad = 12, h = 24;
        float w = pad * 2 + cells.Sum(Wide) + gap * (cells.Count - 1), s = DeviceDpi / 96f;
        int pw = (int)Math.Ceiling(w * s), ph = (int)(h * s), m = (int)(10 * s);
        int x = _w.Settings.GameStripAt switch { "left" => screen.Left + m, "middle" => screen.Left + (screen.Width - pw) / 2, _ => screen.Right - pw - m };
        Present(new Rectangle(x, screen.Top + m, pw, ph), c =>
        {
            c.Scale(s);
            G.Fill(c, SKRect.Create(0, 0, w, h), h / 2, new SKColor(8, 8, 10, 170));
            float cx = pad;
            foreach (var cell in cells)
            {
                float at = cx;
                if (cell.Label.Length > 0)
                {
                    G.Text(c, cell.Label, at, h / 2 + 3.6f, small, G.Paper(0.5f));
                    at += G.Measure(small, cell.Label) + 5;
                }
                var col = cell.Load > 0.92f ? new SKColor(255, 110, 100) : cell.Load > 0.75f ? new SKColor(255, 200, 100) : G.Paper(0.95f);
                G.Text(c, cell.Value, at, h / 2 + 4, mono, col);
                cx += Wide(cell) + gap;
            }
        });
    }

    protected override void Dispose(bool disposing)
    {
        _gone = true;
        _timer.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>How busy the graphics card is, from Windows' own counters (the ones Task Manager shows). Not on the UI
/// thread: a reading can take a few milliseconds.</summary>
internal sealed class GpuMeter
{
    private readonly object _lock = new();
    private IntPtr _query, _counter;
    private bool _failed;

    /// <summary>0..1, or -1 when there's no reading yet.</summary>
    public float Read()
    {
        lock (_lock)
        {
            if (_failed) return -1;
            try
            {
                if (_query == IntPtr.Zero)
                {
                    if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; _failed = true; return -1; }
                    if (PdhAddEnglishCounter(_query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _counter) != 0) { _failed = true; return -1; }
                    PdhCollectQueryData(_query);   // the first reading only sets the start
                    return -1;
                }
                if (PdhCollectQueryData(_query) != 0) return -1;
                uint size = 0;
                if (PdhGetFormattedCounterArray(_counter, 0x200 /* double */, ref size, out uint n, IntPtr.Zero) != 0x800007D2 /* more data */) return -1;
                var buf = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (PdhGetFormattedCounterArray(_counter, 0x200, ref size, out n, buf) != 0) return -1;
                    // One entry per process per adapter: the busiest adapter is its processes added up.
                    var adapters = new Dictionary<string, double>();
                    int each = Marshal.SizeOf<Item>();
                    for (int i = 0; i < n; i++)
                    {
                        var it = Marshal.PtrToStructure<Item>(buf + i * each);
                        if (it.Status > 1) continue;
                        string name = Marshal.PtrToStringUni(it.Name) ?? "";
                        int a = name.IndexOf("luid_", StringComparison.Ordinal), b = name.IndexOf("_phys", StringComparison.Ordinal);
                        string key = a >= 0 && b > a ? name[a..b] : "";
                        adapters[key] = adapters.GetValueOrDefault(key) + it.Value;
                    }
                    return adapters.Count == 0 ? -1 : (float)Math.Clamp(adapters.Values.Max() / 100, 0, 1);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch { _failed = true; return -1; }
        }
    }

    public void Close()
    {
        lock (_lock)
        {
            if (_query != IntPtr.Zero) PdhCloseQuery(_query);
            _query = _counter = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Item { public IntPtr Name; public uint Status; public double Value; }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQuery(string? source, IntPtr data, out IntPtr query);
    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr data, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
}
