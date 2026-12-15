using SkiaSharp;

namespace Cacad;

/// <summary>Chat with the companion (design A: a message thread). Its face, name, level and mood on top; your
/// messages on the right, its answers on the left; a text field at the bottom. The island never takes the keyboard,
/// so clicking the field opens <see cref="ChatInput"/>, a real text box laid exactly over it, while you type.
/// Without a Gemini key it invites you to add one.</summary>
public sealed partial class ChatPanel : IslandPanel
{
    public ChatPanel(IIslandHost host) : base(host) { }

    public override string Id => "chat";
    public override string Icon => "message-circle";
    public override string Title => "Chat";
    // Taller while its latest answer has a card, so the card fits.
    public override float Height => Host.FullChat ? Host.FullChatHeight : C?.ChatLog.LastOrDefault() is { Me: false, Card: not null } ? 372 : 262;
    public override bool Visible => Host.Settings.Companion && Host.Settings.ChatOn;
    public override bool Animating => C?.ChatBusy == true || _voice != null || Noting || Math.Abs(_scroll - _scrollTarget) > 0.3f;
    public override double FrameInterval => 1 / 20.0;

    private static Companion? C => IslandWindow.Instance?.Companion;
    private Companion? _wired;
    private ChatInput? _input;
    private float _scroll, _scrollTarget, _maxScroll;   // distance up from the newest message
    private SKRect _field, _send, _clear, _addKey, _getKey, _expand, _handle;
    private SKPoint? _downAt;      // pressed on the header or the handle: maybe a pull
    private bool _pulling;
    private bool _inputDismissed;  // full chat: you closed the text box, so it isn't reopened by itself
    private bool Full => Host.FullChat;
    private SKRect _history;
    private bool _showHistory;                       // full chat: the Recent chats list instead of the thread
    private List<Companion.ChatSummary>? _recent;    // read when the list opens
    private float _hScroll, _hMax;
    private static readonly string[] Suggestions = { "Gold rate today", "Weather today", "Best places in Italy", "Tell me a fun fact" };
    private readonly List<(SKRect r, Action act)> _hits = new();   // things on the cards you can click
    private bool _showTop;                                          // a new answer with a card: scroll to its top
    private const float Pad = 14;

    private void Wire()
    {
        if (C is not { } co || co == _wired) return;
        if (_wired != null) _wired.ChatChanged -= OnChat;
        _wired = co;
        co.ChatChanged += OnChat;
    }

    private void OnChat()
    {
        _scrollTarget = 0;
        _showTop = C?.ChatLog.LastOrDefault() is { Me: false, Card: not null };
        Host.Invalidate();
    }

    public override void Hidden() { EndVoice(); CloseInput(); }

    /// <summary>Where the companion sits in the chat's header (top-left of its head, card DIPs) and how big: the
    /// island draws it there, come down from the card's corner, so there's only ever one.</summary>
    public static (float x, float y, float scale) HeaderCat(bool full) => full ? (22, 38, 2.1f) : (Pad + 2, 38, 1.55f);

    // ---------- pulling it down into full chat ----------

    public override bool Down(SKPoint p, MouseButtons button)
    {
        if (button != MouseButtons.Left) return false;
        if (_mic.Contains(p) && !_showHistory && C is { ChatReady: true } talk) { MicDown(talk); return true; }
        bool header = p.Y >= 28 && p.Y < (Full ? 90 : 64) && !_clear.Contains(p) && !_expand.Contains(p);
        if (!header && !_handle.Contains(p)) return false;
        _downAt = p;
        _pulling = false;
        return true;
    }

    public override void Drag(SKPoint p)
    {
        if (_downAt is not { } from) return;
        float dy = p.Y - from.Y;
        if (!_pulling && Math.Abs(dy) < 6) return;
        _pulling = true;
        Host.PullChat(dy, false);
    }

    public override void Up(SKPoint p)
    {
        if (_micPressed) { MicUp(); return; }
        if (_downAt is not { } from) return;
        _downAt = null;
        if (!_pulling) { Click(p, MouseButtons.Left); return; }
        _pulling = false;
        float dy = p.Y - from.Y;
        if (!Full && dy > 70) EnterFull();
        else if (Full && dy < -70) LeaveFull();
        else Host.PullChat(0, true);
    }

    private void EnterFull()
    {
        CloseInput();
        _inputDismissed = false;
        Host.SetFullChat(true);
    }

    private void LeaveFull()
    {
        _showHistory = false;
        CloseInput();
        Host.SetFullChat(false);
    }

    public override void Draw(Frame f)
    {
        Wire();
        _hits.Clear();
        var c = f.C;
        float a = f.A;
        var co = C;
        if (co == null) return;
        var s = Host.Settings;
        _scroll = G.Ease(_scroll, _scrollTarget, 16, f.Dt);

        // Header: its face, its name, level and mood; full chat and clear buttons.
        bool full = Full;
        float pad = full ? 20 : Pad;
        // Its face here is the island's own companion, come down from the card's corner (see HeaderCat).
        string mood = co.ChatBusy ? "typing…" : $"level {co.Pet.Level} · {(co.Pet.Happiness > 60 ? "happy" : co.Pet.Hungry ? "hungry" : "okay")}";
        if (full)
        {
            using var title = Fonts.Title(16);
            using var sub = Fonts.Sub(11.5f);
            float nx = pad + 46;
            G.Text(c, co.ChatName, nx, 58, title, G.Paper(a));
            G.Text(c, mood + " · Gemini", nx, 76, sub, G.Paper(0.45f * a));
            using var line = new SKPaint { Color = G.White(0.07f * a), StrokeWidth = 1 };
            c.DrawLine(pad, 92, f.W - pad, 92, line);
        }
        else
        {
            using var title = Fonts.Title(13.5f);
            using var sub = Fonts.Sub(11);
            float nx = pad + 34;
            G.Text(c, co.ChatName, nx, 52, title, G.Paper(a));
            float tw = G.Measure(title, co.ChatName);
            G.Text(c, mood, nx + tw + 8, 52, sub, G.Paper(0.45f * a));
        }
        float by = full ? 46 : 33;
        _expand = SKRect.Create(f.W - pad - 26, by, 26, 26);
        {
            float k = Hov(f, "expand", G.In(_expand, f.Pointer));
            HoverSquare(f, _expand, 8, k);
            // Up to go back to the card; down (the same chevron turned over) for full chat.
            c.Save();
            if (!full) c.RotateDegrees(180, _expand.MidX, _expand.MidY);
            Icons.Draw(c, "chevron-up", _expand.MidX, _expand.MidY, 15, G.Paper((0.45f + 0.5f * k) * a));
            c.Restore();
        }
        _clear = SKRect.Empty;
        if (co.ChatLog.Count > 0)
        {
            _clear = SKRect.Create(_expand.Left - 30, by, 26, 26);
            float k = Hov(f, "clear", G.In(_clear, f.Pointer));
            HoverSquare(f, _clear, 8, k);
            Icons.Draw(c, full ? "square-pen" : "trash-2", _clear.MidX, _clear.MidY, 14, G.Paper((0.45f + 0.5f * k) * a));
        }
        // Full chat: Recent chats, beside New chat.
        _history = SKRect.Empty;
        if (full)
        {
            _history = SKRect.Create((_clear.IsEmpty ? _expand.Left : _clear.Left) - 30, by, 26, 26);
            float k = Hov(f, "history", G.In(_history, f.Pointer));
            HoverSquare(f, _history, 8, _showHistory ? 1 : k);
            Icons.Draw(c, "clock", _history.MidX, _history.MidY, 14, G.Paper((_showHistory ? 0.95f : 0.45f + 0.5f * k) * a));
        }

        float top = full ? 96 : 66, foot = full ? 64 : 48;
        if (!full) _showHistory = false;
        bool chips = full && co.ChatReady && !co.ChatBusy && !_showHistory && _pending == null && _voice == null;
        if (chips) foot += 32;
        if (_showHistory) foot = 92;
        var view = SKRect.Create(pad - 2, top, f.W - 2 * pad + 4, f.H - top - foot);
        _field = full ? SKRect.Create(pad, f.H - 58, f.W - 2 * pad, 40) : SKRect.Create(Pad, f.H - 42, f.W - 2 * Pad, 32);
        _addKey = _getKey = SKRect.Empty;

        if (_showHistory) History(f, co, view);
        else if (!co.ChatReady && co.ChatLog.Count == 0) Invite(f, co, view);
        else if (co.ChatLog.Count == 0 && !co.ChatBusy && _voice == null) Empty(f, co, view);
        else Thread(f, co, view);

        if (chips) Chips(f, co, _field.Top - 30, pad);
        // Recent chats: how much of today's Gemini allowance is used, where the field was.
        if (_showHistory) { CloseInput(); Usage(f, SKRect.Create(pad, f.H - 82, f.W - 2 * pad, 60)); }
        else if (co.ChatReady || co.ChatLog.Count > 0) { Field(f, co); VoiceNote(f); }

        // The handle at the foot: pull it down for full chat, push it up to go back.
        _handle = SKRect.Create(f.W / 2 - 40, f.H - (full ? 16 : 10), 80, full ? 16 : 10);
        {
            float k = Hov(f, "handle", G.In(_handle, f.Pointer) || _pulling);
            G.Fill(c, SKRect.Create(f.W / 2 - 18, _handle.MidY - 2, 36, 4), 2, G.White((0.2f + 0.25f * k) * a));
        }

        // Full chat keeps its text box open (and on the field as the card settles).
        if (full && co.ChatReady && !_inputDismissed && !_showHistory && _voice == null && Math.Abs(f.H - Height) < 3 && _input == null) OpenInput(co);
        if (_input is { IsDisposed: false } inp) inp.Place(FieldScreen());
        if (!full && _input != null && _persistent) CloseInput();
    }

    // ---------- recent chats ----------

    private void History(Frame f, Companion co, SKRect view)
    {
        var c = f.C;
        float a = f.A;
        _recent ??= co.RecentChats();
        using var head = Fonts.Title(14);
        using var name = Fonts.Med(13);
        using var sub = Fonts.Sub(11);
        G.Text(c, "Recent chats", view.Left + 4, view.Top + 22, head, G.Paper(a));
        if (_recent.Count == 0)
        {
            G.Text(c, "No earlier chats yet. Start a new chat and this one will wait here.", view.MidX, view.MidY, sub, G.Paper(0.5f * a), SKTextAlign.Center);
            return;
        }
        var list = SKRect.Create(view.Left, view.Top + 34, view.Width, view.Height - 34);
        const float rowH = 52;
        _hMax = Math.Max(0, _recent.Count * rowH - list.Height);
        _hScroll = Math.Clamp(_hScroll, 0, _hMax);
        c.Save();
        c.ClipRect(list);
        for (int i = 0; i < _recent.Count; i++)
        {
            var it = _recent[i];
            var row = SKRect.Create(list.Left, list.Top + i * rowH - _hScroll, list.Width, rowH - 4);
            if (row.Bottom < list.Top || row.Top > list.Bottom) continue;
            bool over = f.Pointer is { } pt && row.Contains(pt) && list.Contains(pt);
            float k = Hov(f, $"rc{it.Id}", over);
            G.Fill(c, row, 12, G.White((0.05f + 0.06f * k) * a));
            var del = SKRect.Create(row.Right - 34, row.MidY - 13, 26, 26);
            float right = row.Right - 12;
            if (k > 0.02f)
            {
                float kd = Hov(f, $"rcd{it.Id}", f.Pointer is { } p2 && del.Contains(p2));
                HoverSquare(f, del, 8, kd);
                Icons.Draw(c, "trash-2", del.MidX, del.MidY, 13, G.Paper((0.4f + 0.5f * kd) * k * a));
                right = del.Left - 6;
                string id = it.Id;
                var dv = SKRect.Intersect(del, list);
                if (!dv.IsEmpty) _hits.Add((dv, () => { co.DeleteChat(id); _recent = null; }));
            }
            G.Text(c, G.Ellipsize(it.Title, name, right - row.Left - 14), row.Left + 14, row.Top + 21, name, G.Paper(0.95f * a));
            G.Text(c, $"{When(it.At)} · {it.Count} messages", row.Left + 14, row.Top + 38, sub, G.Paper(0.45f * a));
            string open = it.Id;
            var rv = SKRect.Intersect(row, list);
            if (!rv.IsEmpty) _hits.Add((rv, () => { co.OpenChat(open); _showHistory = false; _recent = null; }));
        }
        c.Restore();
    }

    private static void Usage(Frame f, SKRect r)
    {
        var c = f.C;
        float a = f.A;
        var (req, tokens, minute, limited) = ChatUsage.Today();
        var left = ChatUsage.ResetsIn();
        G.Fill(c, r, 14, G.White(0.07f * a));
        float x = r.Left + 14, right = r.Right - 14;
        using var head = Fonts.Med(12.5f);
        using var val = Fonts.Med(12);
        using var sub = Fonts.Sub(10.5f);
        Icons.Draw(c, "gauge", x + 6, r.Top + 17, 13, G.Paper(0.7f * a));
        G.Text(c, "Gemini today", x + 19, r.Top + 21, head, G.Paper(a));
        string count = limited ? "Limit reached" : $"{req:N0} of about {ChatUsage.PerDay:N0} requests";
        float frac = limited ? 1 : Math.Clamp(req / (float)ChatUsage.PerDay, 0, 1);
        var col = limited || frac > 0.9f ? new SKColor(255, 120, 120) : frac > 0.7f ? new SKColor(255, 190, 90) : f.Theme.Accent;
        G.Text(c, count, right, r.Top + 21, val, (limited ? col : G.Paper(0.85f)).WithAlpha(G.A(a)), SKTextAlign.Right);

        // The bar.
        var bar = SKRect.Create(x, r.Top + 30, right - x, 6);
        G.Fill(c, bar, 3, G.White(0.1f * a));
        if (frac > 0) G.Fill(c, SKRect.Create(bar.Left, bar.Top, Math.Max(6, bar.Width * frac), bar.Height), 3, col.WithAlpha(G.A(a)));

        string tk = tokens >= 1_000_000 ? $"{tokens / 1e6:0.0}M" : tokens >= 1000 ? $"{tokens / 1e3:0.#}K" : tokens.ToString();
        string resets = left.TotalHours >= 1 ? $"{(int)left.TotalHours}h {left.Minutes}m" : $"{left.Minutes}m";
        G.Text(c, $"{tk} tokens · {minute} of {ChatUsage.PerMinute} this minute", x, r.Bottom - 10, sub, G.Paper(0.45f * a));
        G.Text(c, $"Resets in {resets}", right, r.Bottom - 10, sub, G.Paper(0.45f * a), SKTextAlign.Right);
    }

    private static string When(DateTime t)
    {
        var d = DateTime.Today - t.Date;
        string time = t.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
        if (d.TotalDays < 1) return $"Today, {time}";
        if (d.TotalDays < 2) return $"Yesterday, {time}";
        if (d.TotalDays < 7) return t.ToString("dddd", System.Globalization.CultureInfo.InvariantCulture);
        return t.ToString(t.Year == DateTime.Now.Year ? "d MMM" : "d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }

    private void Chips(Frame f, Companion co, float y, float pad)
    {
        float x = pad;
        for (int i = 0; i < Suggestions.Length; i++)
        {
            using var font = Fonts.Sub(11.5f);
            if (x + G.Measure(font, Suggestions[i]) + 20 > f.W - pad) break;
            string text = Suggestions[i];
            var r = Chip(f, $"sug{i}", text, x, y, false, null, 24);
            _hits.Add((r, () => co.Say(text)));
            x = r.Right + 6;
        }
    }

    // ---------- the thread ----------

    private sealed record Item(int Index, bool Me, string Text, List<string> Lines, float W, float Bh, float H, ChatCard? Card, string? Image, SKSize Pic);

    private void Thread(Frame f, Companion co, SKRect view)
    {
        var c = f.C;
        bool full = Full;
        // Full chat: its answers sit beside its little face, bubbles a comfortable width, cards not too wide.
        float indent = full ? 30 : 0;
        float a = f.A, maxW = full ? Math.Min(view.Width * 0.72f, 420) : view.Width * 0.76f;
        using var font = Fonts.Sub(full ? 13 : 12.5f);
        float lineH = full ? 17.5f : 16.5f, padX = full ? 13 : 11, padY = full ? 8 : 7, gap = full ? 9 : 6;

        // Laid out from the newest up.
        float cardW = full ? Math.Min(view.Width - 4 - indent, 460) : view.Width - 4;
        Item Lay(int index, bool me, string text, ChatCard? card, string? image)
        {
            var lines = text.Length > 0 ? Wrap(text, font, maxW - 2 * padX) : new List<string>();
            SKSize pic = SKSize.Empty;
            if (image != null)
            {
                // A picture you sent: at most 180 by 140, its own shape once it has loaded.
                var p = ChatImages.Get(image);
                float iw = p?.Sharp.Width ?? 4, ih = p?.Sharp.Height ?? 3, k = Math.Min(180 / iw, 140 / ih);
                pic = new SKSize(iw * k, ih * k);
            }
            float w = Math.Max(lines.Count > 0 ? lines.Max(x => G.Measure(font, x)) + 2 * padX : 0, pic.Width > 0 ? pic.Width + 10 : 0);
            float bh = (lines.Count > 0 ? lines.Count * lineH + 2 * padY - 3 : 0) + (pic.Height > 0 ? pic.Height + (lines.Count > 0 ? 5 : 10) : 0);
            return new Item(index, me, text, lines, w, bh, bh + (card != null ? 5 + CardHeight(card, cardW) : 0), card, image, pic);
        }
        var log = co.ChatLog;
        int from = Math.Max(0, log.Count - 40);
        var items = new List<Item>();
        for (int i = from; i < log.Count; i++) items.Add(Lay(i, log[i].Me, log[i].Text, log[i].Card, log[i].Image));
        // The answer coming in, as it's written.
        Item? live = co.ChatBusy && !string.IsNullOrEmpty(co.ChatStreaming) ? Lay(-1, false, co.ChatStreaming!, null, null) : null;

        // What you're saying, as you say it.
        Item? said = _voice != null ? Lay(-2, true, VoiceWords(), null, null) : null;

        float total = (said != null ? said.H + gap : 0) + items.Sum(i => i.H + gap) + (co.ChatBusy ? (live?.H ?? 28) + gap : 0) + (co.ChatNote != null ? 22 : 0);
        _maxScroll = Math.Max(0, total - view.Height + 4);
        if (_showTop && items.Count > 0)
        {
            // A new answer with a card: start at its top (the card is read top down).
            _scrollTarget = Math.Max(0, items[^1].H - view.Height + 6);
            _showTop = false;
        }
        _scrollTarget = Math.Clamp(_scrollTarget, 0, _maxScroll);

        var accent = f.Theme.Accent;
        bool lightAccent = accent.Red * 0.3 + accent.Green * 0.59 + accent.Blue * 0.11 > 170;
        void Bubble(Item it, SKRect r)
        {
            if (full && !it.Me) Face(f, co, view.Left + 2, r.Bottom - 20);
            G.Fill(c, r, full ? 15 : 13, it.Me ? accent.WithAlpha(G.A(a)) : G.White(0.1f * a));
            float ty = r.Top;
            if (it.Image != null)
            {
                var pr = SKRect.Create(r.Left + 5, r.Top + 5, it.Pic.Width, it.Pic.Height);
                if (ChatImages.Get(it.Image) is { } p) G.Image(c, p.Sharp, pr, a, 10);
                else G.Fill(c, pr, 10, G.Black(0.2f * a));
                ty = pr.Bottom;
            }
            var col = it.Me ? (lightAccent ? new SKColor(20, 20, 24) : SKColors.White).WithAlpha(G.A(a)) : G.Paper(a);
            for (int j = 0; j < it.Lines.Count; j++)
                Rich(c, it.Lines[j], r.Left + padX, ty + padY + 10.5f + j * lineH, font, col);
        }

        c.Save();
        c.ClipRect(view);
        float y = view.Bottom - 2 + _scroll;
        if (co.ChatNote is { } note)
        {
            using var nf = Fonts.Sub(11);
            G.Text(c, G.Ellipsize(note, nf, view.Width - 8), view.MidX, y - 6, nf, new SKColor(255, 140, 140).WithAlpha(G.A(0.9f * a)), SKTextAlign.Center);
            y -= 22;
        }
        if (said != null)
        {
            Bubble(said, SKRect.Create(view.Right - 2 - said.W, y - said.H, said.W, said.Bh));
            y -= said.H + gap;
        }
        if (live != null)
        {
            var r = SKRect.Create(view.Left + 2 + indent, y - live.H, live.W, live.Bh);
            Bubble(live, r);
            y -= live.H + gap;
        }
        else if (co.ChatBusy)
        {
            // Typing: three dots bouncing in its bubble.
            var r = SKRect.Create(view.Left + 2 + indent, y - 28, 50, 28);
            G.Fill(c, r, 14, G.White(0.1f * a));
            if (full) Face(f, co, view.Left + 2, r.Bottom - 20);
            for (int i = 0; i < 3; i++)
            {
                float k = 0.5f + 0.5f * MathF.Sin((float)f.T * 7 - i * 0.9f);
                using var dot = new SKPaint { IsAntialias = true, Color = G.Paper((0.35f + 0.5f * k) * a) };
                c.DrawCircle(r.Left + 15 + i * 10, r.MidY - k * 2, 2.6f, dot);
            }
            y -= 28 + gap;
        }
        int lastReply = log.FindLastIndex(l => !l.Me);
        for (int i = items.Count - 1; i >= 0 && y > view.Top - 400; i--)
        {
            var it = items[i];
            var r = SKRect.Create(it.Me ? view.Right - 2 - it.W : view.Left + 2 + indent, y - it.H, it.W, it.Bh);
            if (it.Card != null && y >= view.Top && y - it.H + it.Bh + 5 <= view.Bottom)
                DrawCard(f, it.Card, SKRect.Create(view.Left + 2 + indent, r.Bottom + 5, cardW, it.H - it.Bh - 5), view, it.Index);
            if (r.Bottom >= view.Top)
            {
                Bubble(it, r);
                // Under the pointer: copy it; its last answer can be tried again; yours can be edited.
                bool over = f.Pointer is { } pt && view.Contains(pt) && pt.Y >= r.Top - 2 && pt.Y <= r.Bottom + 2;
                float k = Hov(f, $"msg{it.Index}", over && !co.ChatBusy);
                if (k > 0.02f) Actions(f, co, it, r, view, k, it.Index == lastReply);
            }
            y -= it.H + gap;
        }
        c.Restore();
    }

    private int? _editIndex;          // editing your message at this index
    private int _copied = -2;         // the message just copied (a tick shows for a moment)
    private long _copiedAt;

    private void Actions(Frame f, Companion co, Item it, SKRect r, SKRect view, float k, bool last)
    {
        var c = f.C;
        var list = new List<(string icon, string key, Action act)>();
        bool justCopied = _copied == it.Index && Environment.TickCount64 - _copiedAt < 1400;
        if (justCopied) Host.Invalidate();
        list.Add((justCopied ? "check" : "copy", "copy", () =>
        {
            string text = it.Card is { Type: "translate", Value: { } v } ? $"{it.Text}\n{v}" : it.Text;
            try { Clipboard.SetText(text.Length > 0 ? text : " "); _copied = it.Index; _copiedAt = Environment.TickCount64; } catch { }
            Host.Invalidate();
        }));
        if (it.Me) list.Add(("square-pen", "edit", () => StartEdit(co, it.Index, it.Text)));
        else if (last) list.Add(("refresh", "retry", co.Retry));
        const float s = 22;
        for (int i = 0; i < list.Count; i++)
        {
            var (icon, key, act) = list[i];
            float x = it.Me ? r.Left - 6 - s - i * (s + 2) : r.Right + 6 + i * (s + 2);
            var b = SKRect.Create(x, r.Bottom - s, s, s);
            float h = Hov(f, $"act{key}{it.Index}", G.In(b, f.Pointer));
            HoverSquare(f, b, 7, h);
            var col = G.Paper((0.4f + 0.5f * h) * k * f.A);
            if (icon == "refresh") Refresh(c, b.MidX, b.MidY, 6, col);
            else Icons.Draw(c, icon, b.MidX, b.MidY, 13, col);
            var v = SKRect.Intersect(b, view);
            if (!v.IsEmpty) _hits.Add((v, act));
        }
    }

    /// <summary>A "try again" arrow: most of a circle with a head.</summary>
    private static void Refresh(SKCanvas c, float x, float y, float rad, SKColor col)
    {
        using var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, StrokeCap = SKStrokeCap.Round, Color = col };
        using var path = new SKPath();
        path.AddArc(SKRect.Create(x - rad, y - rad, 2 * rad, 2 * rad), -60, 300);
        c.DrawPath(path, p);
        float ex = x + rad * MathF.Cos(-60 * MathF.PI / 180), ey = y + rad * MathF.Sin(-60 * MathF.PI / 180);
        c.DrawLine(ex, ey, ex - 3.5f, ey - 1f, p);
        c.DrawLine(ex, ey, ex + 0.5f, ey + 3.6f, p);
    }

    private void StartEdit(Companion co, int index, string text)
    {
        _editIndex = index;
        OpenInput(co);
        _input?.SetText(text);
        Host.Invalidate();
    }

    /// <summary>Its little face beside its answers in full chat.</summary>
    private static void Face(Frame f, Companion co, float x, float y)
    {
        var s = IslandWindow.Instance?.Settings;
        if (s == null) return;
        CatArt.Draw(f.C, co.Pose with { Bubble = null, Side = null, Particles = null }, x, y, 1.1f, f.A, co.Time, co.Beat, co.Pop, co.Blink, co.EarTwitch,
            s.CompanionSpecies, s.CompanionSkin, s.CompanionStyle, co.Pet.OutfitId);
    }

    private static readonly Dictionary<int, SKTypeface?> Faces = new();

    /// <summary>Text with emoji: runs the bubble's font can't draw are drawn in a font that can (Segoe UI Emoji).</summary>
    private static void Rich(SKCanvas c, string s, float x, float y, SKFont font, SKColor col)
    {
        if (font.ContainsGlyphs(s)) { G.Text(c, s, x, y, font, col); return; }
        var run = new System.Text.StringBuilder();
        SKTypeface? runFace = null;
        void Flush()
        {
            if (run.Length == 0) return;
            string t = run.ToString();
            if (runFace == null) { G.Text(c, t, x, y, font, col); x += G.Measure(font, t); }
            else
            {
                using var f2 = new SKFont(runFace, font.Size);
                G.Text(c, t, x, y, f2, col);
                x += G.Measure(f2, t);
            }
            run.Clear();
        }
        foreach (var rune in s.EnumerateRunes())
        {
            string ch = rune.ToString();
            SKTypeface? face = null;
            // Joiners and variation selectors stay with the emoji before them.
            bool glue = rune.Value is 0x200D or (>= 0xFE00 and <= 0xFE0F) or (>= 0x1F3FB and <= 0x1F3FF);
            if (glue) face = runFace;
            else if (!font.ContainsGlyphs(ch))
                lock (Faces)
                    if (!Faces.TryGetValue(rune.Value, out face))
                        Faces[rune.Value] = face = SKFontManager.Default.MatchCharacter("Segoe UI Emoji", SKFontStyle.Normal, null, rune.Value);
            if (face != runFace) { Flush(); runFace = face; }
            run.Append(ch);
        }
        Flush();
    }

    private static List<string> Wrap(string text, SKFont font, float width)
    {
        var lines = new List<string>();
        foreach (var para in text.Split('\n'))
        {
            string line = "";
            foreach (var word in para.Split(' '))
            {
                string w = word;
                // A word too long for a line (a link): broken where it must be.
                while (G.Measure(font, w) > width && w.Length > 1)
                {
                    int n = w.Length;
                    while (n > 1 && G.Measure(font, (line.Length > 0 ? line + " " : "") + w[..n]) > width) n--;
                    if (n <= 1 && line.Length > 0) { lines.Add(line); line = ""; continue; }
                    lines.Add((line.Length > 0 ? line + " " : "") + w[..n]);
                    line = "";
                    w = w[n..];
                }
                string tryLine = line.Length > 0 ? line + " " + w : w;
                if (G.Measure(font, tryLine) > width && line.Length > 0) { lines.Add(line); line = w; }
                else line = tryLine;
            }
            lines.Add(line);
        }
        return lines;
    }

    // ---------- empty states ----------

    private void Invite(Frame f, Companion co, SKRect view)
    {
        var c = f.C;
        float a = f.A, cy = view.MidY - 14;
        using var title = Fonts.Title(14);
        using var sub = Fonts.Sub(11.5f);
        G.Text(c, $"Chat with {co.ChatName}", f.W / 2, cy, title, G.Paper(a), SKTextAlign.Center);
        G.Text(c, "Add your own Gemini API key to start. It's free from Google.", f.W / 2, cy + 20, sub, G.Paper(0.55f * a), SKTextAlign.Center);
        G.Text(c, "Your key stays encrypted on this PC.", f.W / 2, cy + 36, sub, G.Paper(0.4f * a), SKTextAlign.Center);
        using var cf = Fonts.Sub(11.5f);
        float w1 = G.Measure(cf, "Add key") + 36, w2 = G.Measure(cf, "Get a free key") + 36, x = f.W / 2 - (w1 + w2 + 8) / 2;
        _addKey = Chip(f, "addkey", "Add key", x, cy + 52, true, "plus", 26);
        _getKey = Chip(f, "getkey", "Get a free key", x + _addKey.Width + 8, cy + 52, false, "external-link", 26);
    }

    private void Empty(Frame f, Companion co, SKRect view)
    {
        var c = f.C;
        float a = f.A, cy = view.MidY;
        if (Full)
        {
            // A big hello in the middle of the sheet; the suggestions sit over the field.
            var s = Host.Settings;
            CatArt.Draw(c, co.Pose with { Bubble = null, Side = null, Particles = null }, f.W / 2 - 8 * 3.2f, cy - 92, 3.2f, a, co.Time, co.Beat, co.Pop, co.Blink, co.EarTwitch,
                s.CompanionSpecies, s.CompanionSkin, s.CompanionStyle, co.Pet.OutfitId);
            using var big = Fonts.Title(20);
            using var sub2 = Fonts.Sub(12.5f);
            string you = s.YourName.Trim();
            G.Text(c, you.Length > 0 ? $"What's on your mind, {you}?" : "What's on your mind?", f.W / 2, cy + 8, big, G.Paper(a), SKTextAlign.Center);
            G.Text(c, $"Ask {co.ChatName} anything: prices, the weather, places, facts, or just chat.", f.W / 2, cy + 30, sub2, G.Paper(0.5f * a), SKTextAlign.Center);
            return;
        }
        using var title = Fonts.Title(14);
        using var sub = Fonts.Sub(11.5f);
        G.Text(c, $"Say hi to {co.ChatName}", f.W / 2, cy - 4, title, G.Paper(a), SKTextAlign.Center);
        G.Text(c, "Ask how its day is going, or tell it about yours.", f.W / 2, cy + 16, sub, G.Paper(0.5f * a), SKTextAlign.Center);
        G.Text(c, "Try \"gold rate today\" or \"best places in Italy\".", f.W / 2, cy + 32, sub, G.Paper(0.38f * a), SKTextAlign.Center);
    }

    // ---------- the field ----------

    private void Field(Frame f, Companion co)
    {
        var c = f.C;
        float a = f.A;
        bool typing = _input is { IsDisposed: false, Visible: true };
        float k = Hov(f, "field", G.In(_field, f.Pointer));
        G.Fill(c, _field, _field.Height / 2, G.White((0.08f + 0.04f * k) * a));
        float sz = _field.Height - 8;
        _send = SKRect.Create(_field.Right - sz - 4, _field.Top + 4, sz, sz);
        _mic = co.ChatReady ? SKRect.Create(_send.Left - sz - 2, _send.Top, sz, sz) : SKRect.Empty;
        if (_voice != null) { _attach = SKRect.Empty; Talking(f); Pending(f); return; }
        float km = Hov(f, "mic", G.In(_mic, f.Pointer));
        HoverSquare(f, _mic, sz / 2, km);
        if (!_mic.IsEmpty) Icons.Draw(c, "mic", _mic.MidX, _mic.MidY, 14, G.Paper((co.ChatBusy ? 0.2f : 0.45f + 0.5f * km) * a));
        // A picture: the button at the start of the field (or paste one with Ctrl+V while typing).
        _attach = SKRect.Create(_field.Left + 4, _field.Top + 4, sz, sz);
        float ka = Hov(f, "attach", G.In(_attach, f.Pointer));
        HoverSquare(f, _attach, sz / 2, ka);
        Icons.Draw(c, "image", _attach.MidX, _attach.MidY, 14, G.Paper((0.45f + 0.5f * ka) * a));
        if (!typing)
        {
            using var font = Fonts.Sub(Full ? 13 : 12.5f);
            string hint = _editIndex != null ? "Edit your message" : Full ? $"Message {co.ChatName}" : $"Say something to {co.ChatName}";
            G.Text(c, G.Ellipsize(hint, font, _field.Width - 56 - 2 * sz), _attach.Right + 6, _field.MidY + 4.5f, font, G.Paper(0.4f * a));
        }
        Pending(f);
        float ks = Hov(f, "send", G.In(_send, f.Pointer));
        G.Fill(c, _send, sz / 2, f.Theme.Accent.WithAlpha(G.A((0.8f + 0.2f * ks) * a)));
        var accent = f.Theme.Accent;
        bool lightAccent = accent.Red * 0.3 + accent.Green * 0.59 + accent.Blue * 0.11 > 170;
        Icons.Draw(c, "send", _send.MidX - 0.5f, _send.MidY + 0.5f, 12, (lightAccent ? new SKColor(20, 20, 24) : SKColors.White).WithAlpha(G.A(a)));
    }

    public override bool Wheel(SKPoint p, int delta)
    {
        if (_showHistory)
        {
            _hScroll = Math.Clamp(_hScroll - delta / 120f * 40, 0, _hMax);
            Host.Invalidate();
            return true;
        }
        if (C is not { ChatLog.Count: > 0 }) return false;
        _scrollTarget = Math.Clamp(_scrollTarget + delta / 120f * 40, 0, _maxScroll);
        Host.Invalidate();
        return true;
    }

    public override void Click(SKPoint p, MouseButtons button)
    {
        if (button != MouseButtons.Left || C is not { } co) return;
        if (_voice != null)
        {
            // Talking: send it, or never mind. Everything else waits.
            if (_send.Contains(p)) _voice.Stop();
            else if (_voiceX.Contains(p)) CancelVoice();
            return;
        }
        foreach (var (r, act) in _hits)
            if (r.Contains(p)) { act(); return; }
        if (_addKey.Contains(p)) { AddKey(Host); return; }
        if (_getKey.Contains(p)) { OpenKeyPage(); return; }
        if (_history.Contains(p)) { _showHistory = !_showHistory; _recent = null; _hScroll = 0; Host.Invalidate(); return; }
        if (_clear.Contains(p))
        {
            // Full chat: a new chat (this one goes to Recent chats). The small card's bin clears it.
            if (Full) { co.NewChat(); _showHistory = false; } else co.ClearChat();
            return;
        }
        if (_expand.Contains(p)) { if (Full) LeaveFull(); else EnterFull(); return; }
        if (_pendingX.Contains(p)) { _pending = null; Host.Invalidate(); return; }
        if (_attach.Contains(p) && co.ChatReady) { PickPicture(co); return; }
        if (_field.Contains(p) && (co.ChatReady || co.ChatLog.Count > 0)) OpenInput(co);
    }

    private void OpenInput(Companion co)
    {
        if (_input is { IsDisposed: false }) { _input.Focus(); return; }
        Host.Hold(true);
        _persistent = Full;
        _input = _persistent
            ? new ChatInput(FieldScreen(), $"Message {co.ChatName}", text => Send(co, text), LeaveFull)
            : new ChatInput(FieldScreen(), $"Say something to {co.ChatName}", text => Send(co, text));
        _input.Pasted = img => Attach(img);
        _input.AllowEmpty = () => _pending != null;
        _input.FormClosed += (_, _) => { _input = null; _persistent = false; _editIndex = null; Host.Hold(false); Host.Invalidate(); };
        _input.Show();
        _input.Activate();
        Host.Invalidate();
    }

    private bool _persistent;

    /// <summary>Where the real text box goes: over the field, short of the send button.</summary>
    private Rectangle FieldScreen() => Host.CardToScreen(SKRect.Create(_field.Left + _field.Height, _field.Top + 2, _field.Width - 2 * _field.Height + 4 - (_field.Height - 6), _field.Height - 4));

    // ---------- pictures you send ----------

    private SKRect _attach, _pendingX;
    private string? _pending;        // a picture waiting to go with your next message

    private void Send(Companion co, string text)
    {
        if (_editIndex is int i) { _editIndex = null; co.Edit(i, text); }
        else { co.Say(text, _pending); _pending = null; }
        Host.Invalidate();
    }

    private void Attach(Image img)
    {
        if (Companion.KeepPicture(img) is { } file) _pending = file;
        img.Dispose();
        Host.Invalidate();
    }

    private void PickPicture(Companion co)
    {
        Host.Hold(true);
        try
        {
            using var dlg = new OpenFileDialog { Title = "Send a picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp" };
            if (dlg.ShowDialog() == DialogResult.OK)
                using (var src = Image.FromFile(dlg.FileName)) Attach(new Bitmap(src));
        }
        catch { }
        finally { Host.Hold(false); }
        OpenInput(co);
    }

    /// <summary>The picture waiting to be sent, just over the field, with a cross to take it off.</summary>
    private void Pending(Frame f)
    {
        _pendingX = SKRect.Empty;
        if (_pending == null) return;
        var c = f.C;
        float a = f.A;
        var r = SKRect.Create(_field.Left, _field.Top - 50, 200, 44);
        G.Fill(c, r, 12, G.Black(0.55f * a));
        G.Fill(c, r, 12, G.White(0.1f * a));
        var th = SKRect.Create(r.Left + 5, r.Top + 5, 34, 34);
        if (ChatImages.Get(_pending) is { } p) G.ImageCover(c, p.Sharp, th, a, 8);
        else G.Fill(c, th, 8, G.Black(0.3f * a));
        using var font = Fonts.Med(12);
        using var sub = Fonts.Sub(10.5f);
        G.Text(c, "Picture attached", th.Right + 9, r.Top + 19, font, G.Paper(a));
        G.Text(c, "Ask about it, or just send", th.Right + 9, r.Top + 34, sub, G.Paper(0.5f * a));
        _pendingX = SKRect.Create(r.Right - 24, r.Top + 4, 20, 20);
        float k = Hov(f, "pendx", G.In(_pendingX, f.Pointer));
        HoverSquare(f, _pendingX, 10, k);
        Icons.Draw(c, "x", _pendingX.MidX, _pendingX.MidY, 11, G.Paper((0.5f + 0.5f * k) * a));
    }

    private void CloseInput()
    {
        if (_input is { IsDisposed: false } i) i.Close();
        _input = null;
    }

    internal static void OpenKeyPage()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://aistudio.google.com/apikey") { UseShellExecute = true }); } catch { }
    }

    /// <summary>Ask for a Gemini key, check it, and keep it (encrypted) with the model it can use.</summary>
    internal static async void AddKey(IIslandHost host, Action? done = null)
    {
        string? key = host.Prompt("Gemini API key", "Paste your key from Google AI Studio");
        if (string.IsNullOrWhiteSpace(key)) return;
        key = key.Trim();
        host.Toast("message-circle", "Checking your key…");
        var res = await GeminiChat.Check(key);
        if (!res.Ok) { host.Toast("x", res.Text, new SKColor(255, 120, 120), null, 5000); return; }
        host.Settings.ChatKey = Secret.Protect(key);
        host.Settings.ChatModel = res.Text;
        host.Settings.Save();
        host.Toast("check", "Key added. Say hi!", null, null, 3000);
        host.Invalidate();
        done?.Invoke();
    }
}
