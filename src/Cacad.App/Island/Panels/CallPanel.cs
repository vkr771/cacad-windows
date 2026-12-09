using SkiaSharp;

namespace Cacad;

/// <summary>The card's tab while you're on a call: which app, how long, and big mute, camera, open and end buttons.</summary>
public sealed class CallPanel : IslandPanel
{
    public CallPanel(IIslandHost host) : base(host) { }

    public override string Id => "call";
    public override string Icon => "phone";
    public override string Title => "Call";
    public override float Height => 168;
    public override bool Visible => Calls.Instance?.Active == true;
    public override bool Animating => true;

    private readonly Dictionary<string, SKRect> _hits = new();

    public override void Draw(Frame f)
    {
        if (Calls.Instance is not { } call) return;
        var c = f.C;
        float a = f.A;
        using var title = Fonts.Title(16);
        using var mono = Fonts.Mono(12);
        using var sub = Fonts.Sub(11);
        G.Text(c, call.Active ? $"On a call · {call.Name}" : "Call ended", f.W / 2, 54, title, G.Paper(a), SKTextAlign.Center);
        _hits.Clear();
        if (!call.Active) return;
        G.Text(c, call.Length, f.W / 2, 72, mono, G.Paper(0.6f * a), SKTextAlign.Center);
        const float gap = 78;
        float x = f.W / 2 - gap * (Calls.Buttons.Length - 1) / 2;
        foreach (var b in Calls.Buttons)
        {
            var r = SKRect.Create(x - 34, 84, 68, 72);
            _hits[b] = r;
            float k = Hov(f, b, G.In(r, f.Pointer));
            Calls.Button(c, b, x, 110, 21 + k, a, k);
            string label = b switch { Calls.Mic => call.Muted ? "Unmute" : "Mute", Calls.Cam => "Camera", Calls.Show => "Open", _ => "End" };
            G.Text(c, label, x, 148, sub, G.Paper((0.6f + 0.4f * k) * a), SKTextAlign.Center);
            x += gap;
        }
    }

    public override void Click(SKPoint p, MouseButtons b)
    {
        foreach (var (what, r) in _hits)
            if (r.Contains(p)) { Calls.Instance?.Do(what); return; }
    }
}
