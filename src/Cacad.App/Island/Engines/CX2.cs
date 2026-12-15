using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Cacad;

/// <summary>CX2, cacad's engine. One engine runs the whole app: how often things are drawn, what is kept in memory,
/// and when it all rests. It has two modes (Settings › Performance):
///
///  - Performance: everything cacad can do, at its smoothest. Live refracting glass, moving surfaces at double rate in the pill,
///    the visualizer and the dancing companion on every frame of the display.
///  - Balanced: for PCs with little memory (2 GB) or a slow processor. The same island and the same features, with the
///    costly extras left out: surfaces hold still, glass is plain frosted and looks at the screen only when it
///    changes, nothing listens to the sound, pictures are kept small, and everything unused is let go of quickly.
///    Opening, closing and hovering stay as smooth as in Performance.
///
/// The user's own choices (a Liquid Glass surface, a spinning cover…) are never changed by the mode: Balanced draws
/// them its lighter way, and switching back brings them back.
///
/// In both modes:
///  1. Partial frames: when only the companion moves, only its patch of the pill is redrawn.
///  2. Sleeping between frames: nothing ticks while the next frame is a while off.
///  3. Surfaces ahead of time: a moving material's next frame is rendered on a background thread.
///  4. Rest: when nothing is going on, Windows runs cacad in efficiency mode and unused memory is handed back.</summary>
public static class CX2
{
    // ================= the mode =================

    public const string Performance = "performance", BalancedMode = "balanced";

    public static bool Balanced { get; private set; }
    /// <summary>The mode was switched (window thread).</summary>
    public static event Action? Changed;

    /// <summary>The mode a PC starts with: Balanced with 4 GB of memory or less, Performance above.</summary>
    public static string Suggested => TotalMemoryGb() <= 4.2 ? BalancedMode : Performance;

    private static bool _set;

    public static void Use(string mode)
    {
        bool balanced = mode == BalancedMode;
        if (_set && balanced == Balanced) return;
        bool switched = _set;
        _set = true;
        Balanced = balanced;
        // What Skia itself may keep (scaled pictures, glyphs): up to 100 MB if it isn't told otherwise.
        SKGraphics.SetResourceCacheTotalByteLimit(balanced ? 4 << 20 : 48 << 20);
        SKGraphics.SetFontCacheLimit(balanced ? 1 << 20 : 4 << 20);
        if (!switched) return;
        Changed?.Invoke();
        LetGo();
        Trim();
    }

    // ================= pacing =================

    /// <summary>Nobody has touched the PC for a minute (looked at four times a second).</summary>
    public static bool Away { get; private set; }

    /// <summary>Seconds between frames for something that moves by itself (not the island opening or closing, which
    /// always gets every frame). Balanced never goes faster than <paramref name="balanced"/>.</summary>
    public static double Pace(double wanted, double balanced = 1 / 30.0) => Balanced ? Math.Max(wanted, balanced) : wanted;

    /// <summary>The pill's visualizer.</summary>
    public static double Visualizer => Balanced ? 1 / 20.0 : 1 / 60.0;

    /// <summary>The companion: dancing, lively (bobbing, typing, particles) or calm (breathing, blinking).</summary>
    public static double Companion(bool dancing, bool lively) =>
        dancing ? Balanced ? 1 / 20.0 : 1 / 60.0
        : Away ? Balanced ? 1 / 3.0 : 1 / 10.0
        : lively ? Balanced ? 1 / 12.0 : 1 / 30.0
        : Balanced ? 1 / 6.0 : 1 / 15.0;

    /// <summary>The surface covers just the pill (a few thousand pixels), not the open card.</summary>
    public static bool SmallSurface;

    /// <summary>A moving material's frame time, from its own natural one: twice as often on the pill, where a frame
    /// costs next to nothing. Over the open card that would keep a whole processor core busy.</summary>
    public static double Material(double natural) => Balanced ? double.MaxValue : Away || !SmallSurface ? natural : natural / 2;
    /// <summary>The pill's material is also drawn finer.</summary>
    public static bool FineMaterial => !Balanced && SmallSurface;

    /// <summary>The time surfaces are drawn at: the clock, or in Balanced one good moment they hold still at.</summary>
    public static double SurfaceTime(double now) => Balanced ? 8 : now;

    /// <summary>How a timer (ms) that only checks on things should run.</summary>
    public static int Check(int performance, int balanced) => Balanced ? balanced : performance;

    // ================= lighter looks (Balanced) =================

    /// <summary>The cover's motion: still in Balanced, whatever is picked.</summary>
    public static string Cover(string style) => Balanced ? "still" : style;

    /// <summary>The refracting glass (Liquid, Prism) is drawn as frosted glass in Balanced.</summary>
    public static bool Refract => !Balanced;

    /// <summary>Whether cacad may listen to the sound the PC plays (the real visualizer, dancing on the beat).</summary>
    public static bool Listen => !Balanced;

    /// <summary>How wide (pixels) a chat picture is kept in memory, and how much all of them may take.</summary>
    public static int PictureWidth => Balanced ? 360 : 1280;
    public static long PictureBytes => Balanced ? 6L << 20 : 48L << 20;
    /// <summary>How much the Pixel style's ready-made sprites may take.</summary>
    public static long SpriteBytes => Balanced ? 2L << 20 : 12L << 20;

    // ================= the taskbar =================

    /// <summary>Milliseconds between frames of cacad's taskbar while something on it moves: every frame in both modes,
    /// or every other one in Balanced on a PC that takes long (<paramref name="paintMs"/>) to draw one.</summary>
    public static int TaskbarMoving(double paintMs) => Balanced && paintMs > 4 ? 30 : 15;

    /// <summary>And while nothing does. The mouse or a window opening wakes it at once, whatever this is.</summary>
    public static int TaskbarRest => Away ? 250 : Balanced ? 100 : 50;

    /// <summary>Seconds between full looks at which windows are open. Windows says when one opens, closes or comes
    /// forward, so this is only for what it doesn't say.</summary>
    public static double TaskbarLook => Balanced || Away ? 4 : 2;

    /// <summary>A hand is on something of cacad's that isn't the island: no resting now.</summary>
    public static void Touched()
    {
        _busyAt = DateTime.Now;
        if (Resting) Wake();
    }

    // ================= cursor skins =================

    /// <summary>Frames in a turn of the busy ring. Performance turns it at 30 a second, unless the cursor is so big
    /// that Windows would have to hold several MB of it; Balanced at 10.</summary>
    public static int CursorFrames(int size) => Balanced ? 8 : size <= 128 ? 24 : 12;

    // ================= glass =================

    private static int _stillShape = -1, _stillCount;

    /// <summary>Something changed behind the island (another app came forward): look again soon, whatever the pacing.</summary>
    public static void Kick() { _stillCount = 0; _stillShape = -1; }

    /// <summary>How long until the next look at the screen behind the glass (ms). It backs off step by step while the
    /// island's shape and the screen stay the same; a change of either brings it back at once.</summary>
    public static int GlassInterval(int shapeGen, int unchangedCaptures)
    {
        if (shapeGen != _stillShape) { _stillShape = shapeGen; _stillCount = 0; return Balanced ? 500 : 250; }
        _stillCount++;
        if (Balanced) return _stillCount < 3 ? 1000 : unchangedCaptures < 2 ? 2500 : 6000;
        if (_stillCount < 4) return 250;
        return unchangedCaptures switch { < 2 => 400, < 6 => 800, _ => 1500 };
    }

    private static byte[]? _mask;

    /// <summary>The mask handed to the glass worker, reused instead of allocated for every look.</summary>
    public static byte[] MaskBuffer(int n) => _mask is { } m && m.Length == n ? m : _mask = new byte[n];

    // ================= materials ahead of time =================

    private static readonly object AheadLock = new();
    private static SKImage? _ahead;
    private static object? _aheadShape;
    private static int _aheadFrame = int.MinValue, _working;

    /// <summary>Dev hook: render materials on the spot (for test sheets).</summary>
    public static bool Sync;

    /// <summary>The newest material frame the worker finished for this size and place (null if none newer than
    /// <paramref name="shownFrame"/>), and asks the worker for <paramref name="wantFrame"/> if it is not on it yet.
    /// The caller keeps showing its last frame until one lands, a step behind at most.</summary>
    public static (SKImage? img, int frame) Ahead(object shape, int shownFrame, int wantFrame, Func<SKImage?> render)
    {
        SKImage? got = null;
        int gotFrame = 0;
        lock (AheadLock)
        {
            if (_ahead != null && Equals(_aheadShape, shape) && _aheadFrame != shownFrame)
            {
                got = _ahead;
                gotFrame = _aheadFrame;
                _ahead = null;
            }
        }
        if (gotFrame != wantFrame && Interlocked.CompareExchange(ref _working, 1, 0) == 0)
            Task.Run(() =>
            {
                try
                {
                    var img = render();
                    lock (AheadLock)
                    {
                        _ahead?.Dispose();
                        _ahead = img;
                        _aheadShape = shape;
                        _aheadFrame = wantFrame;
                    }
                }
                catch { }
                finally { Volatile.Write(ref _working, 0); }
            });
        return (got, gotFrame);
    }

    // ================= sleeping between frames =================

    private static System.Threading.Timer? _wake;
    private static Action? _wakeAction;
    private static Control? _wakeOn;

    /// <summary>Calls <paramref name="action"/> on the window's thread after <paramref name="seconds"/>.
    /// A newer request replaces an older one.</summary>
    public static void WakeIn(double seconds, Action action, Control on)
    {
        _wakeAction = action;
        _wakeOn = on;
        _wake ??= new System.Threading.Timer(_ =>
        {
            var a = _wakeAction;
            var w = _wakeOn;
            if (a == null || w == null || w.IsDisposed) return;
            try { w.BeginInvoke(a); } catch { }
        });
        _wake.Change(TimeSpan.FromSeconds(seconds), Timeout.InfiniteTimeSpan);
    }

    // ================= rest and memory =================

    private static DateTime _busyAt = DateTime.Now, _trimmedAt = DateTime.MinValue, _sizedAt = DateTime.Now;
    public static bool Resting { get; private set; }

    /// <summary>More than this (private memory) is more than cacad ever needs: it is let go of without waiting.</summary>
    private static long Unusual => (Balanced ? 120L : 300L) << 20;

    /// <summary>Called from the island's poll (4 times a second, window thread).</summary>
    public static void Update(bool busy)
    {
        Away = Features.IdleSeconds() > 60;
        if (busy) { _busyAt = DateTime.Now; if (Resting) Wake(); }
        else if (!Resting && (DateTime.Now - _busyAt).TotalSeconds > (Balanced ? 8 : 20)) Rest();
        else if (Resting && (DateTime.Now - _trimmedAt).TotalMinutes > 10) Trim();

        if ((DateTime.Now - _sizedAt).TotalMinutes < 1) return;
        _sizedAt = DateTime.Now;
        if ((DateTime.Now - _trimmedAt).TotalMinutes > 5 && PrivateBytes() > Unusual) { LetGo(); Trim(); }
    }

    private static void Rest()
    {
        Resting = true;
        Efficiency(true);
        try { using var p = Process.GetCurrentProcess(); p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        if (Balanced) LetGo();
        Trim();
    }

    private static void Wake()
    {
        Resting = false;
        Efficiency(false);
        try { using var p = Process.GetCurrentProcess(); p.PriorityClass = ProcessPriorityClass.Normal; } catch { }
    }

    /// <summary>Drops what can be made again when it's next needed: chat pictures, file icons, sprites (window thread).</summary>
    public static void LetGo()
    {
        ChatImages.LetGo();
        ShellImages.LetGo();
        CatArt.LetGoSprites();
        CacadDock.LetGo();
    }

    private static void Trim()
    {
        _trimmedAt = DateTime.Now;
        // Off the window thread: a compacting collection, then the pages go back to Windows.
        Task.Run(() =>
        {
            try
            {
                SKGraphics.PurgeAllCaches();
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Aggressive, true, true);
                GC.WaitForPendingFinalizers();
                SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
            }
            catch { }
        });
    }

    // EcoQoS: PROCESS_POWER_THROTTLING_EXECUTION_SPEED (Windows 10 1709+, efficiency mode on Windows 11).
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottling { public uint Version, ControlMask, StateMask; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PowerThrottling info, uint size);
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();

    private static void Efficiency(bool on)
    {
        try
        {
            var t = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = on ? 1u : 0u };
            SetProcessInformation(GetCurrentProcess(), 4 /* ProcessPowerThrottling */, ref t, (uint)Marshal.SizeOf<PowerThrottling>());
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus { public uint Length, Load; public ulong Total, Free, TotalPage, FreePage, TotalVirtual, FreeVirtual, Extended; }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus s);

    public static double TotalMemoryGb()
    {
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref m) ? m.Total / 1073741824.0 : 8;
    }

    private static long PrivateBytes()
    {
        using var p = Process.GetCurrentProcess();
        return p.PrivateMemorySize64;
    }

    // ================= stats for Settings =================

    private static TimeSpan _cpu0;
    private static DateTime _cpuAt;
    private static int _frames;
    private static DateTime _fpsAt = DateTime.Now;
    private static double _fps;

    public static void CountFrame()
    {
        _frames++;
        double secs = (DateTime.Now - _fpsAt).TotalSeconds;
        if (secs < 2) return;
        _fps = _frames / secs;
        _frames = 0;
        _fpsAt = DateTime.Now;
    }

    /// <summary>"CPU 0.4%  ·  32 MB  ·  21 fps  ·  resting".</summary>
    public static string Stats()
    {
        using var p = Process.GetCurrentProcess();
        var cpu = p.TotalProcessorTime;
        double pct = 0;
        if (_cpuAt != default)
        {
            double wall = (DateTime.Now - _cpuAt).TotalMilliseconds;
            if (wall > 0) pct = (cpu - _cpu0).TotalMilliseconds / wall * 100 / Environment.ProcessorCount;
        }
        _cpu0 = cpu;
        _cpuAt = DateTime.Now;
        string frames = (DateTime.Now - _fpsAt).TotalSeconds > 6 ? "0 fps" : $"{_fps:0} fps";
        return $"CPU {pct:0.0}%  ·  {p.PrivateMemorySize64 / 1048576.0:0} MB  ·  {frames}" + (Resting ? "  ·  resting" : "");
    }
}
