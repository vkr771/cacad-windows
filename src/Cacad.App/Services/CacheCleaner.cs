namespace Cacad;

/// <summary>Keeps what cacad leaves on the disk small. Everything it touches is made again when it's next needed:
///  - copies of cacad's own libraries that Windows unpacks into Temp\.net for every version ever run (the copy in use
///    stays);
///  - pictures fetched for the chat's cards, found lyrics, drawn cursor skins that aren't on, log files, and files
///    left over from a send that never finished.
/// It looks shortly after start and every few hours, and trims only what has outgrown its limit; the button in
/// Settings clears the lot. Settings, notes, the clipboard, the shelf, chats and the pictures you sent in them, screen
/// time and keys are not cache and are never touched.</summary>
public static class CacheCleaner
{
    private static string Data => SettingsStore.DataDir;
    private static long Mb(double n) => (long)(n * 1048576);

    /// <summary>The caches with a folder of their own: which files, and how much they may grow to.</summary>
    private static IEnumerable<(string Dir, Func<FileInfo, bool> Is, long Limit)> Folders(string? skinDir)
    {
        // "mine-…" are pictures the user sent: part of the chat, not cache.
        yield return (Path.Combine(Data, "chatimg"), f => !f.Name.StartsWith("mine-", StringComparison.OrdinalIgnoreCase), CX2.Balanced ? Mb(15) : Mb(60));
        yield return (Path.Combine(Data, "lyrics"), f => f.Extension.Equals(".lrc", StringComparison.OrdinalIgnoreCase), Mb(4));
        yield return (Path.Combine(Data, "cursors"), f => skinDir == null || !f.FullName.StartsWith(skinDir, StringComparison.OrdinalIgnoreCase), Mb(12));
        yield return (Path.Combine(Data, "sending"), f => DateTime.Now - f.CreationTime > TimeSpan.FromDays(1), 0);
    }

    private static readonly string[] Logs = { "localsend.log", "loopback.log", "lyrics.log", "notify.log", "update.log", "calendar.log", "dock.log", "crash.log" };
    private const long LogLimit = 512 * 1024, LogKeep = 64 * 1024;

    private static List<FileInfo> Files(string dir, Func<FileInfo, bool> match)
    {
        try { return Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Where(match).ToList() : new(); }
        catch { return new(); }
    }

    // ---------- the unpacked copies of old versions ----------

    /// <summary>Temp\.net\cacad\&lt;id&gt;: a folder of unpacked libraries for each build of cacad that ever ran.</summary>
    internal static List<DirectoryInfo> OldCopies()
    {
        var old = new List<DirectoryInfo>();
        try
        {
            string root = Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR") is { Length: > 0 } b ? b : Path.Combine(Path.GetTempPath(), ".net");
            if (!Directory.Exists(root)) return old;
            string mine = (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "").Replace('/', '\\');
            foreach (var app in new DirectoryInfo(root).EnumerateDirectories("cacad*"))
                foreach (var copy in app.EnumerateDirectories())
                {
                    if (mine.Contains(copy.FullName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (DateTime.Now - copy.CreationTime < TimeSpan.FromMinutes(10)) continue;   // perhaps one starting right now
                    if (copy.EnumerateFiles().All(f => f.Extension.Equals(".dll", StringComparison.OrdinalIgnoreCase)) && !copy.EnumerateDirectories().Any()) old.Add(copy);
                }
        }
        catch { }
        return old;
    }

    private static long Remove(DirectoryInfo copy)
    {
        try
        {
            long size = copy.EnumerateFiles().Sum(f => f.Length);
            // Renamed first: Windows refuses that while any file in it is in use, so a running copy stays whole.
            string gone = copy.FullName + ".old";
            copy.MoveTo(gone);
            Directory.Delete(gone, true);
            return size;
        }
        catch { return 0; }
    }

    private static long Remove(FileInfo f)
    {
        try { long n = f.Length; f.Delete(); return n; } catch { return 0; }
    }

    // ---------- cleaning ----------

    private static readonly object One = new();

    /// <summary>How much "Clear cache" would free.</summary>
    public static long Size()
    {
        long n = 0;
        foreach (var (dir, match, _) in Folders(CursorSkins.Folder)) n += Files(dir, match).Sum(f => f.Length);
        foreach (var l in Logs) try { var f = new FileInfo(Path.Combine(Data, l)); if (f.Exists) n += f.Length; } catch { }
        foreach (var c in OldCopies()) try { n += c.EnumerateFiles().Sum(f => f.Length); } catch { }
        return n;
    }

    /// <summary>Cleans up and returns the bytes freed. <paramref name="all"/>: the whole cache; otherwise only what has
    /// outgrown its limit, oldest first. Not on the window thread (it can take a few seconds).</summary>
    public static long Clean(bool all)
    {
        lock (One)
        {
            long freed = OldCopies().Sum(Remove);
            foreach (var (dir, match, limit) in Folders(CursorSkins.Folder))
            {
                var files = Files(dir, match);
                long size = files.Sum(f => f.Length);
                if (!all && size <= limit) continue;
                // Down to two thirds of the limit, so it isn't back at it tomorrow.
                long aim = all ? 0 : limit * 2 / 3;
                foreach (var f in files.OrderBy(f => f.LastWriteTimeUtc))
                {
                    if (size <= aim && !(all || limit == 0)) break;
                    long n = Remove(f);
                    size -= n;
                    freed += n;
                }
                Empty(dir);
            }
            foreach (var l in Logs) freed += Shorten(Path.Combine(Data, l), all);
            return freed;
        }
    }

    /// <summary>Deletes the folders inside that have nothing left in them.</summary>
    private static void Empty(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
        }
        catch { }
    }

    /// <summary>A log that has grown long keeps its newest part; clearing everything deletes it.</summary>
    private static long Shorten(string path, bool all)
    {
        try
        {
            var f = new FileInfo(path);
            if (!f.Exists) return 0;
            if (all) return Remove(f);
            if (f.Length <= LogLimit) return 0;
            long was = f.Length;
            byte[] tail = new byte[LogKeep];
            using (var s = f.OpenRead()) { s.Seek(-LogKeep, SeekOrigin.End); s.ReadExactly(tail); }
            File.WriteAllBytes(path, tail);
            return was - LogKeep;
        }
        catch { return 0; }
    }

    // ---------- by itself ----------

    private static DateTime _next = DateTime.Now.AddMinutes(1.5);
    private static bool _busy;

    /// <summary>From the island's poll: now and then, cleans what has outgrown its limit, and says so if it was a lot.</summary>
    public static void Poll(IslandWindow w)
    {
        if (_busy || DateTime.Now < _next) return;
        _busy = true;
        _next = DateTime.Now.AddHours(6);
        Task.Run(() =>
        {
            long freed = 0;
            try { freed = Clean(all: false); } catch { }
            _busy = false;
            if (freed > Mb(100)) try { w.BeginInvoke(() => w.Toast("check", $"Cleared {Text(freed)} of old cache", null, null, 4000)); } catch { }
        });
    }

    public static string Text(long bytes) => bytes >= Mb(1024) ? $"{bytes / 1073741824.0:0.0} GB" : bytes >= Mb(10) ? $"{bytes / 1048576.0:0} MB" : $"{bytes / 1048576.0:0.0} MB";
}
