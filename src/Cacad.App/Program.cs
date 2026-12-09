namespace Cacad;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("CACAD_COVER_TEST") is { Length: > 0 } cov) { CoverMotion.Sheet(cov); FlowBackground.Sheet(cov); return; }
        if (Environment.GetEnvironmentVariable("CACAD_ICS_TEST") is { Length: > 0 } ics) { Agenda.TestIcs(ics); return; }
        if (Environment.GetEnvironmentVariable("CACAD_OUTFIT_TEST") is { Length: > 0 } outf) { foreach (var st in CatArt.Styles) CatArt.RenderOutfits(Path.Combine(outf, $"outfits-{st.Id}.png")); return; }
        // The taskbar guard: gives the Windows taskbar back if cacad dies while its own taskbar is on.
        if (args.Length == 2 && args[0] == "--taskbar-guard" && int.TryParse(args[1], out int guardPid)) { CacadDock.Guard(guardPid); return; }
        if (args.Length == 2 && args[0] == "--render-screentime") { WidgetsPanel.RenderSheet(args[1]); return; }
        if (args.Length == 2 && args[0] == "--render-cursors") { CursorSkins.Sheet(args[1]); return; }
        if (args.Length == 2 && args[0] == "--render-moods") { Companion.RenderSheet(args[1]); return; }
        if (args.Length == 2 && args[0] == "--render-bodies") { CatArt.RenderBodies(args[1]); return; }
        bool updated = args.Contains("--updated");
        using var mutex = new Mutex(true, "Local\\cacad-single-instance", out var isNew);
        // Just updated: the previous copy is closing. Wait for it instead of handing over to it.
        if (!isNew && updated)
        {
            try { isNew = mutex.WaitOne(TimeSpan.FromSeconds(20)); }
            catch (AbandonedMutexException) { isNew = true; }
        }
        if (!isNew)
        {
            var hwnd = Native.FindWindow(null, "cacad");
            if (hwnd != IntPtr.Zero)
                Native.PostMessage(hwnd, Native.WM_CACAD_SHOW_SETTINGS, IntPtr.Zero, IntPtr.Zero);
            return;
        }

        Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); // PerMonitorV2

        // Recoverable UI exceptions are logged and the island keeps running; fatal ones are logged before exit.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => LogCrash(e.Exception);
        // If cacad goes down, give the taskbar back its own look first.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { CacadDock.Instance?.Restore(); TaskbarStyler.Instance?.Restore(); CursorSkins.Restore(); LogCrash(e.ExceptionObject as Exception); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { CacadDock.Instance?.Restore(); TaskbarStyler.Instance?.Restore(); CursorSkins.Restore(); };

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using var app = new App(updated);
        Application.Run(app);
    }

    private static void LogCrash(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            File.AppendAllText(Path.Combine(SettingsStore.DataDir, "crash.log"), $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss}\r\n{ex}\r\n\r\n");
        }
        catch { /* nowhere to report */ }
    }
}
