using SkiaSharp;

namespace Cacad;

/// <summary>Dragging things onto the island: selected text is copied, pictures are saved to Downloads and put on the
/// shelf, files go on the shelf as they are (see <see cref="DropIn"/>).</summary>
public sealed partial class IslandWindow
{
    private DropIn.Kind _dropKind;
    private long _dropQuiet;     // the pointer is still on the pill after a drop: let the message be read before the card opens

    private static bool ForShelf(DropIn.Kind k) => k is DropIn.Kind.Files or DropIn.Kind.Picture;

    /// <summary>Always a copy (never a move, which would take the text out of the document); a link if that's all that's offered.</summary>
    private DragDropEffects DropEffect(DragEventArgs e) =>
        _dropKind == DropIn.Kind.None ? DragDropEffects.None
        : (e.AllowedEffect & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy
        : e.AllowedEffect & DragDropEffects.Link;

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        _dropKind = DropIn.Look(e.Data);
        e.Effect = DropEffect(e);
        if (e.Effect == DragDropEffects.None) { _dropKind = DropIn.Kind.None; return; }
        Companion?.Pulse("reach");
        _dragOver = true;
        _leave.Stop();
        _enter.Stop();
        if (!ForShelf(_dropKind))
        {
            // Text needs no card: the pill says what will happen.
            Toast("copy", _dropKind == DropIn.Kind.Link ? "Drop to copy the link" : "Drop to copy the text", null, null, 60_000);
            return;
        }
        if (Settings.LocalSend) _ = LocalSend.Instance.Discover();
        var shelf = _panels.First(p => p is ShelfPanel);
        if (_mode != Mode.Card) { _panel = _shown = shelf; SetMode(Mode.Card); }
        else Choose(shelf);
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effect = DropEffect(e);
        if (!ForShelf(_dropKind)) return;
        _shown.DragOver(ToCard(ToIsland(PointToClient(new Point(e.X, e.Y)))));
        Invalidate();
    }

    protected override void OnDragLeave(EventArgs e)
    {
        base.OnDragLeave(e);
        bool text = _dropKind is DropIn.Kind.Text or DropIn.Kind.Link;
        EndDrag();
        _pointer = null;
        if (text && _mode == Mode.Toast) { _toastTimer.Stop(); SetMode(Mode.Pill); }
        ScheduleClose();
    }

    private void EndDrag()
    {
        foreach (var panel in _panels) panel.DragOver(null);
        _dragOver = false;
        _dropKind = DropIn.Kind.None;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        var kind = _dropKind;
        e.Effect = DropEffect(e);
        var shelf = (ShelfPanel)_panels.First(p => p is ShelfPanel);
        if (e.Data != null)
            switch (kind)
            {
                case DropIn.Kind.Files when e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files:
                    if (DropIn.Fleeting(files)) _ = KeepFiles(shelf, files, shelf.Target);
                    else shelf.Drop(files);
                    if (_shown != shelf) Choose(shelf);
                    break;
                case DropIn.Kind.Picture:
                    _ = KeepPictures(shelf, DropIn.TakePictures(e.Data), shelf.Target);
                    if (_shown != shelf) Choose(shelf);
                    break;
                case DropIn.Kind.Text or DropIn.Kind.Link:
                    DropText(e.Data, kind);
                    break;
            }
        EndDrag();
        Invalidate();
    }

    private void DropText(IDataObject data, DropIn.Kind kind)
    {
        string? text = DropIn.CopyText(data);
        string say = text == null ? "Couldn't copy that. Try again."
            : kind == DropIn.Kind.Link ? "Link copied"
            : "Copied · " + string.Join(' ', (text.Length > 200 ? text[..200] : text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text != null) Companion?.Pulse("done");
        if (_mode != Mode.Card)
        {
            _dropQuiet = Environment.TickCount64 + 2400;
            Toast(text == null ? "x" : "check", say, text == null ? null : new SKColor(70, 210, 120), null, 2400);
        }
        // With the card open, the clipboard shows what came in; the chat stays, and says so.
        else if (_shown is ChatPanel chat) chat.Tell(text == null ? say : kind == DropIn.Kind.Link ? say : "Text copied");
        else if (_panels.FirstOrDefault(p => p is ClipboardPanel && p.Visible) is { } clips) Choose(clips);
    }

    private async Task KeepPictures(ShelfPanel shelf, List<DropIn.Taken> pics, SKPoint? at)
    {
        string folder = Features.Downloads();
        shelf.Saving++;
        var saved = new List<DropIn.Saved>();
        try
        {
            foreach (var pic in pics)
                if (await Task.Run(() => DropIn.Save(pic, folder)) is { } one) saved.Add(one);
        }
        finally { shelf.Saving--; }
        if (IsDisposed) return;
        if (saved.Count > 0)
        {
            shelf.DropAt(saved.Select(s => s.Path).ToArray(), at);
            Companion?.Pulse("gift");
            string size = saved[0].W > 0 ? $" · {saved[0].W} × {saved[0].H}" : "";
            if (saved.Count == 1) shelf.Say("Saved" + size);
            Toast("download", saved.Count == 1 ? "Picture saved" + size : $"{saved.Count} pictures saved to your shelf", new SKColor(70, 210, 120), null, 2600);
        }
        if (saved.Count == 0 || saved.Count < pics.Count) shelf.Problem(saved.Count == 0 ? "Couldn't get that picture" : "Some pictures couldn't be saved");
    }

    private async Task KeepFiles(ShelfPanel shelf, string[] files, SKPoint? at)
    {
        string folder = Features.Downloads();
        shelf.Saving++;
        try { files = await Task.Run(() => DropIn.Settle(files, folder)); }
        finally { shelf.Saving--; }
        if (!IsDisposed) shelf.DropAt(files, at);
    }
}
