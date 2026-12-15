using System.Collections.Specialized;
using SkiaSharp;

namespace Cacad;

/// <summary>A place to park files: drop them on the island, drag them back out into any app. Pictures dragged from a
/// web page are saved to Downloads first. While files are dragged
/// in, the shelf splits in two: keep them here, or send them to a phone nearby with LocalSend (see <see cref="PhoneSend"/>).</summary>
public sealed class ShelfPanel : IslandPanel
{
    public ShelfPanel(IIslandHost host) : base(host)
    {
        host.Settings.Shelf.RemoveAll(p => !File.Exists(p) && !Directory.Exists(p));
        LocalSend.Instance.Changed += () =>
        {
            try { IslandWindow.Instance?.BeginInvoke(host.Invalidate); } catch { }
        };
    }

    public override string Id => "shelf";
    public override string Icon => "folder";
    public override string Title => "Shelf";
    public override float Height => 156;
    public override bool Animating => Math.Abs(_scroll - _scrollTarget) > 0.3f || _dragAt != null || _saving > 0 || Environment.TickCount64 < _noteUntil;

    private int _saving;
    /// <summary>How many drops are still being saved.</summary>
    public int Saving { get => _saving; set { _saving = Math.Max(0, value); Host.Invalidate(); } }
    private string _note = "";
    private long _noteUntil;
    /// <summary>A few words beside the title for a moment.</summary>
    public void Say(string what) { _note = what; _noteUntil = Environment.TickCount64 + 4000; Host.Invalidate(); }
    public void Problem(string what) { Say(what); Host.Toast("x", what, null, null, 3000); }

    /// <summary>Where the drag is now, to drop there once it has been saved (<see cref="DropAt"/>).</summary>
    public SKPoint? Target => _dragAt;
    public void DropAt(string[] files, SKPoint? at)
    {
        var now = _dragAt;
        _dragAt = at;
        Drop(files);
        _dragAt = now;
    }

    private List<string> Files => Host.Settings.Shelf;
    private const float Pitch = 76, TileTop = 54;
    private float _scroll, _scrollTarget, _maxScroll;
    private readonly List<(SKRect tile, SKRect remove, string path)> _tiles = new();
    private SKRect _copy, _reveal, _clear, _send;
    private SKPoint? _dragAt;
    private SKRect _keepZone, _sendZone;
    private readonly List<(SKRect r, LocalSendDevice d)> _phones = new();
    private string? _downOn;
    private SKPoint _downAt;
    private bool _dragged;

    public override void Draw(Frame f)
    {
        var c = f.C;
        float a = f.A;
        _scroll = G.Ease(_scroll, _scrollTarget, 16, f.Dt);

        using (var t = Fonts.Med(13))
        using (var s = Fonts.Sub(13))
        {
            G.Text(c, "Shelf", 18, 46, t, G.Paper(a));
            float tw = G.Measure(t, "Shelf");
            string note = Environment.TickCount64 < _noteUntil ? " · " + _note : _saving > 0 ? " · Getting the best quality…"
                : Files.Count == 0 ? "" : $" · {Files.Count} {(Files.Count == 1 ? "file" : "files")}";
            G.Text(c, note, 18 + tw, 46, s, G.Paper(0.55f * a));
        }

        _copy = _reveal = _clear = _send = SKRect.Empty;
        if (Files.Count > 0)
        {
            _clear = IconButton(f, "clear", "trash-2", f.W - 16 - 26);
            _reveal = IconButton(f, "reveal", "folder-open", f.W - 16 - 56);
            _copy = IconButton(f, "copy", "copy", f.W - 16 - 86);
            if (Host.Settings.LocalSend) _send = IconButton(f, "send", "send", f.W - 16 - 116);
        }
        if (_dragAt != null && Host.Settings.LocalSend) { DrawZones(f); return; }

        _tiles.Clear();
        if (Files.Count == 0)
        {
            var box = SKRect.Create(16, 56, f.W - 32, 84);
            using (var dash = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, Color = G.White(0.2f * a), PathEffect = SKPathEffect.CreateDash(new[] { 5f, 4f }, 0) })
                c.DrawRoundRect(box, 14, 14, dash);
            Icons.Draw(c, "upload", box.MidX, box.MidY - 12, 20, G.Paper(0.45f * a));
            using var sub = Fonts.Sub(12.5f);
            G.Text(c, "Drop files or pictures on the island to keep them here", box.MidX, box.MidY + 18, sub, G.Paper(0.55f * a), SKTextAlign.Center);
            return;
        }

        _maxScroll = Math.Max(0, Files.Count * Pitch - (f.W - 32) + 4);
        _scrollTarget = Math.Clamp(_scrollTarget, 0, _maxScroll);
        c.Save();
        c.ClipRect(SKRect.Create(12, TileTop - 6, f.W - 24, 100));
        using var name = Fonts.Sub(11);
        for (int i = 0; i < Files.Count; i++)
        {
            float x = 16 + i * Pitch - _scroll;
            if (x > f.W || x + Pitch < 0) continue;
            string path = Files[i];
            var tile = SKRect.Create(x, TileTop, 68, 90);
            float k = Hov(f, "tile" + i, G.In(tile, f.Pointer));
            if (k > 0.003f) G.Fill(c, tile, 12, G.White(0.08f * k * a));
            var img = ShellImages.Get(path, 96);
            var ir = SKRect.Create(x + 10, TileTop + 6, 48, 48);
            if (img != null)
            {
                bool photo = img.Width != img.Height || IsImage(path);
                if (photo) G.ImageCover(c, img, ir, a, 6); else G.Image(c, img, ir, a);
            }
            else Icons.Draw(c, "file", ir.MidX, ir.MidY, 30, G.Paper(0.6f * a));
            G.Text(c, G.EllipsizeMiddle(Path.GetFileName(path.TrimEnd('\\')), name, 64), tile.MidX, TileTop + 72, name, G.Paper(0.8f * a), SKTextAlign.Center);

            var remove = SKRect.Create(tile.Right - 18, tile.Top + 2, 16, 16);
            if (k > 0.05f)
            {
                G.Circle(c, remove.MidX, remove.MidY, 8, new SKColor(60, 60, 66, G.A(a * k)));
                Icons.Draw(c, "x", remove.MidX, remove.MidY, 10, G.Paper(a * k), 2.2f);
            }
            _tiles.Add((tile, remove, path));
        }
        c.Restore();
    }

    /// <summary>While files are dragged in: "Keep on shelf" on the left, the phones LocalSend can see on the right.</summary>
    private void DrawZones(Frame f)
    {
        var c = f.C;
        float a = f.A, top = 58, h = 88, gap = 8, half = (f.W - 32 - gap) / 2;
        _keepZone = SKRect.Create(16, top, half, h);
        _sendZone = SKRect.Create(16 + half + gap, top, half, h);
        var at = _dragAt!.Value;
        var ls = LocalSend.Instance;
        var phones = ls.Devices.Take(3).ToList();

        void Zone(SKRect r, bool hot)
        {
            G.Fill(c, r, 14, G.White((hot ? 0.16f : 0.06f) * a));
            using var dash = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.3f, Color = G.White((hot ? 0.55f : 0.22f) * a), PathEffect = SKPathEffect.CreateDash(new[] { 5f, 4f }, (float)f.T * 12) };
            c.DrawRoundRect(r, 14, 14, dash);
        }

        using var label = Fonts.Med(12.5f);
        using var sub = Fonts.Sub(11);
        bool keepHot = _keepZone.Contains(at);
        Zone(_keepZone, keepHot);
        Icons.Draw(c, "folder", _keepZone.MidX, _keepZone.MidY - 12, 20, G.Paper((keepHot ? 1 : 0.6f) * a));
        G.Text(c, "Keep on shelf", _keepZone.MidX, _keepZone.MidY + 16, label, G.Paper(a), SKTextAlign.Center);

        _phones.Clear();
        bool sendHot = _sendZone.Contains(at);
        Zone(_sendZone, sendHot && phones.Count <= 1);
        if (phones.Count == 0)
        {
            bool looking = ls.Searching;
            if (looking)
            {
                using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2, StrokeCap = SKStrokeCap.Round, Color = G.Paper(0.8f * a) };
                using var arc = new SKPath();
                arc.AddArc(SKRect.Create(_sendZone.MidX - 10, _sendZone.MidY - 22, 20, 20), (float)(f.T * 360 % 360), 100);
                c.DrawPath(arc, ring);
            }
            else Icons.Draw(c, "smartphone", _sendZone.MidX, _sendZone.MidY - 12, 20, G.Paper(0.45f * a));
            G.Text(c, looking ? "Looking for phones…" : "No phone found", _sendZone.MidX, _sendZone.MidY + 14, label, G.Paper((looking ? 0.8f : 0.6f) * a), SKTextAlign.Center);
            if (!looking) G.Text(c, "Open LocalSend on it", _sendZone.MidX, _sendZone.MidY + 30, sub, G.Paper(0.45f * a), SKTextAlign.Center);
            return;
        }
        if (phones.Count == 1)
        {
            _phones.Add((_sendZone, phones[0]));
            Icons.Draw(c, "send", _sendZone.MidX, _sendZone.MidY - 12, 19, G.Paper((sendHot ? 1 : 0.7f) * a));
            G.Text(c, G.Ellipsize("Send to " + phones[0].Alias, label, _sendZone.Width - 16), _sendZone.MidX, _sendZone.MidY + 16, label, G.Paper(a), SKTextAlign.Center);
            if (phones[0].Model.Length > 0) G.Text(c, G.Ellipsize(phones[0].Model, sub, _sendZone.Width - 16), _sendZone.MidX, _sendZone.MidY + 31, sub, G.Paper(0.5f * a), SKTextAlign.Center);
            return;
        }
        // Several: one row each.
        float rh = (h - 8) / phones.Count;
        for (int i = 0; i < phones.Count; i++)
        {
            var r = SKRect.Create(_sendZone.Left + 4, _sendZone.Top + 4 + i * rh, _sendZone.Width - 8, rh - 2);
            bool hot = r.Contains(at);
            if (hot) G.Fill(c, r, 10, G.White(0.16f * a));
            Icons.Draw(c, "smartphone", r.Left + 16, r.MidY, 14, G.Paper((hot ? 1 : 0.6f) * a));
            G.Text(c, G.Ellipsize(phones[i].Alias, label, r.Width - 36), r.Left + 30, r.MidY + 4.5f, label, G.Paper((hot ? 1 : 0.8f) * a));
            _phones.Add((r, phones[i]));
        }
    }

    public override void DragOver(SKPoint? p)
    {
        _dragAt = p;
        Host.Invalidate();
    }

    private static bool IsImage(string p) => Path.GetExtension(p).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".heic";

    private SKRect IconButton(Frame f, string key, string icon, float x)
    {
        var r = SKRect.Create(x, 30, 26, 26);
        float k = Hov(f, key, G.In(r, f.Pointer));
        HoverSquare(f, r, 8, k);
        Icons.Draw(f.C, icon, r.MidX, r.MidY, 15, G.Paper((0.6f + 0.4f * k) * f.A));
        return r;
    }

    public override bool Drop(string[] files)
    {
        // Dropped on a phone: send them, and keep nothing on the shelf.
        if (_dragAt is { } at && Host.Settings.LocalSend && _sendZone.Contains(at))
        {
            _dragAt = null;
            var hit = _phones.FirstOrDefault(x => x.r.Contains(at));
            if (hit.d != null) PhoneSend.Send(Host, hit.d, files);
            else if (LocalSend.Instance.Searching) PhoneSend.Pick(Host, files);
            else PhoneSend.NoPhone(Host);
            Host.Invalidate();
            return true;
        }
        _dragAt = null;
        foreach (var file in files)
            if (!Files.Contains(file, StringComparer.OrdinalIgnoreCase)) Files.Add(file);
        Host.Settings.Save();
        _scrollTarget = _maxScroll + Pitch * files.Length;
        Host.Invalidate();
        return true;
    }

    public override bool Down(SKPoint p, MouseButtons b)
    {
        _dragged = false;
        _downOn = null;
        if (b != MouseButtons.Left) return false;
        foreach (var (tile, remove, path) in _tiles)
            if (tile.Contains(p) && !remove.Contains(p)) { _downOn = path; _downAt = p; return true; }
        return false;
    }

    public override void Drag(SKPoint p)
    {
        if (_downOn == null || _dragged) return;
        if (Math.Abs(p.X - _downAt.X) + Math.Abs(p.Y - _downAt.Y) < 5) return;
        _dragged = true;
        string file = _downOn;
        _downOn = null;
        Host.DragFilesOut(new[] { file });
    }

    public override void Up(SKPoint p)
    {
        if (_downOn != null && !_dragged && (File.Exists(_downOn) || Directory.Exists(_downOn))) Shell.Open(_downOn);
        _downOn = null;
    }

    public override void Click(SKPoint p, MouseButtons b)
    {
        if (_send.Contains(p) && Files.Count > 0) { PhoneSend.Pick(Host, Files.ToArray()); return; }
        if (_clear.Contains(p)) { Files.Clear(); Host.Settings.Save(); Host.Invalidate(); return; }
        if (_reveal.Contains(p) && Files.Count > 0) { Shell.Reveal(Files[^1]); return; }
        if (_copy.Contains(p) && Files.Count > 0)
        {
            var sc = new StringCollection();
            sc.AddRange(Files.ToArray());
            try { Clipboard.SetFileDropList(sc); Host.Toast("copy", $"{Files.Count} {(Files.Count == 1 ? "file" : "files")} copied"); } catch { }
            return;
        }
        foreach (var (tile, remove, path) in _tiles)
        {
            if (remove.Contains(p) || (b == MouseButtons.Right && tile.Contains(p)))
            {
                Files.Remove(path);
                Host.Settings.Save();
                Host.Invalidate();
                return;
            }
        }
    }

    public override bool Wheel(SKPoint p, int delta)
    {
        _scrollTarget = Math.Clamp(_scrollTarget - Math.Sign(delta) * Pitch, 0, _maxScroll);
        Host.Invalidate();
        return true;
    }
}
