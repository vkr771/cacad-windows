using SkiaSharp;

namespace Cacad;

/// <summary>Sending files to a phone with LocalSend, from the island: drop files on the "Send to" side of the shelf,
/// or use the shelf's send button. The pill shows it going (waiting for the phone to accept, then a ring filling up),
/// and says when it's there.</summary>
public static class PhoneSend
{
    private static readonly SKColor Sky = new(100, 200, 255);
    private static CancellationTokenSource? _cts;

    public static bool Busy => _cts != null;

    /// <summary>Find phones if needed, then send: straight away to the only one, or ask which.</summary>
    public static async void Pick(IIslandHost host, string[] files)
    {
        files = Stage(files).files;   // before looking around: temporary files are gone after the drop
        var ls = LocalSend.Instance;
        if (ls.Devices.Count == 0 || ls.Searching)
        {
            host.StartActivity(new LiveActivity
            {
                Id = "localsend",
                Priority = 35,
                Icon = "send",
                Color = Sky,
                Title = () => "Looking for your phone",
                Value = () => "LocalSend",
                Progress = () => float.NaN,
                Interval = 1 / 30.0,
                Width = 290,
            });
            await ls.Discover(force: ls.Devices.Count == 0);
            host.EndActivity("localsend");
        }
        var devices = ls.Devices;
        if (devices.Count == 0) { NoPhone(host); return; }
        if (devices.Count == 1) { Send(host, devices[0], files); return; }

        host.Hold(true);
        var menu = new ContextMenuStrip { Renderer = new DarkMenuRenderer(), ShowImageMargin = false, BackColor = Color.FromArgb(28, 28, 31), ForeColor = Color.FromArgb(239, 237, 232) };
        if (Fonts.UiFont(9.5f) is { } font) menu.Font = font;
        menu.Items.Add(new ToolStripLabel("Send to") { ForeColor = Color.FromArgb(150, 150, 155) });
        foreach (var d in devices)
        {
            var dev = d;
            menu.Items.Add(Describe(d), null, (_, _) => Send(host, dev, files));
        }
        menu.Closed += (_, _) => { host.Hold(false); IslandWindow.Instance?.BeginInvoke(menu.Dispose); };
        menu.Show(Cursor.Position);
    }

    public static string Describe(LocalSendDevice d) => d.Model.Length > 0 && !d.Alias.Contains(d.Model, StringComparison.OrdinalIgnoreCase) ? $"{d.Alias} · {d.Model}" : d.Alias;

    /// <summary>Files dragged out of WinRAR, 7-Zip, a browser or a chat app are temporary copies their app deletes as
    /// soon as the drop is over, before they could be sent. Copy those (anything in the temp folder) somewhere of ours
    /// first; the copy is removed once sending is done.</summary>
    private static (string[] files, string? dir) Stage(string[] files)
    {
        string temp = Path.GetFullPath(Path.GetTempPath());
        if (!files.Any(f => Path.GetFullPath(f).StartsWith(temp, StringComparison.OrdinalIgnoreCase))) return (files, null);
        string dir = Path.Combine(SettingsStore.DataDir, "sending", DateTime.Now.Ticks.ToString());
        var result = new List<string>();
        foreach (var f in files)
        {
            try
            {
                if (!Path.GetFullPath(f).StartsWith(temp, StringComparison.OrdinalIgnoreCase)) { result.Add(f); continue; }
                string to = Path.Combine(dir, Path.GetFileName(f.TrimEnd('\\')));
                if (File.Exists(f)) { Directory.CreateDirectory(dir); File.Copy(f, to, true); result.Add(to); }
                else if (Directory.Exists(f)) { CopyDir(f, to); result.Add(to); }
                else result.Add(f);
            }
            catch { result.Add(f); }
        }
        return (result.ToArray(), dir);
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    public static void NoPhone(IIslandHost host)
    {
        host.Collapse();   // toasts show on the pill
        host.Toast("smartphone", "No phone found · open LocalSend on it, on the same Wi-Fi", null, null, 5000);
    }

    public static async void Send(IIslandHost host, LocalSendDevice to, string[] files)
    {
        if (Busy) { host.Toast("send", "Still sending the last files", null, null, 2000); return; }
        // Runs inside the drop, before anything is awaited: grab our own copy of temporary files now.
        var (keep, staging) = Stage(files);
        files = keep;
        // An empty folder has nothing in it to send (LocalSend sends files, and folders' files).
        if (!files.Any(f => File.Exists(f) || (Directory.Exists(f) && Directory.EnumerateFiles(f, "*", SearchOption.AllDirectories).Any())))
        {
            host.Collapse();
            host.Toast("folder", files.Length == 1 && Directory.Exists(files[0]) ? $"{Path.GetFileName(files[0].TrimEnd('\\'))} is empty · nothing to send" : "Nothing to send", null, null, 3500);
            return;
        }
        host.Collapse();   // the pill shows it going
        var cts = _cts = new CancellationTokenSource();
        var stage = LocalSend.Stage.Asking;
        long sent = 0, total = 1;
        int count = files.Length;
        string what = count == 1 ? Path.GetFileName(files[0].TrimEnd('\\')) : $"{count} files";
        host.StartActivity(new LiveActivity
        {
            Id = "localsend",
            Priority = 35,
            Icon = "send",
            Color = Sky,
            Title = () => stage == LocalSend.Stage.Asking ? $"Waiting for {to.Alias} to accept" : $"Sending {what} to {to.Alias}",
            Value = () => stage == LocalSend.Stage.Asking ? "" : $"{Math.Min(100, sent * 100 / Math.Max(1, total))}%",
            Progress = () => stage == LocalSend.Stage.Asking ? float.NaN : (float)sent / Math.Max(1, total),
            Stop = ("Cancel sending", () => cts.Cancel()),
            Interval = 1 / 30.0,
            Width = 330,
        });
        var ui = SynchronizationContext.Current;
        var result = await Task.Run(() => LocalSend.Instance.Send(to, files, (s, n, t) =>
        {
            stage = s;
            sent = n;
            total = Math.Max(1, t);
            ui?.Post(_ => host.Invalidate(), null);
        }, cts.Token));
        _cts = null;
        cts.Dispose();
        // Our copies of temporary files (from here, or from Pick before it went looking) are done with.
        try { Directory.Delete(Path.Combine(SettingsStore.DataDir, "sending"), true); } catch { }
        host.EndActivity("localsend");
        try { File.AppendAllText(Path.Combine(SettingsStore.DataDir, "localsend.log"), $"{DateTime.Now:HH:mm:ss} send {count} file(s), {total} bytes -> {to.Alias}: {result}\r\n"); } catch { }
        switch (result)
        {
            case LocalSend.Stage.Done:
                host.Toast("check", $"Sent {what} to {to.Alias}", new SKColor(120, 200, 140), null, 3500);
                IslandWindow.Instance?.Companion?.Pulse("gift");
                break;
            case LocalSend.Stage.Declined: host.Toast("x", $"{to.Alias} said no", null, null, 3000); break;
            case LocalSend.Stage.Busy: host.Toast("send", $"{to.Alias} is busy with another transfer", null, null, 3500); break;
            case LocalSend.Stage.Cancelled: host.Toast("x", "Sending cancelled", null, null, 2000); break;
            default: host.Toast("x", $"Couldn't send to {to.Alias} · is LocalSend open on it?", new SKColor(255, 95, 87), null, 4500); break;
        }
    }
}
