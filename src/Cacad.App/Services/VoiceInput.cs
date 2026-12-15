using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Cacad;

/// <summary>Talking to the companion: the microphone goes straight to Gemini's live transcription as you speak, and
/// the words come back while you're still talking. Nothing is recorded: the sound only ever exists in memory, on its
/// way out, and the microphone is open only between <see cref="Start"/> and <see cref="Stop"/>.</summary>
internal sealed class VoiceInput
{
    // The current live transcription model, then the one before it if a key doesn't have it.
    private static readonly string[] Models = { "gemini-transcribe-live-1", "gemini-3.5-transcribe-live" };
    private const string Url = "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";
    private const int Rate = 16000, ChunkBytes = Rate * 2 / 10;   // 100 ms of 16-bit mono
    private const int MaxSeconds = 120;                           // it stops by itself, in case it's forgotten

    private readonly string _key;
    private readonly string[] _words;
    private readonly Action<string, string?> _done;
    private readonly CancellationTokenSource _cancel = new();
    private readonly Channel<byte[]> _sound = Channel.CreateUnbounded<byte[]>();
    private readonly TaskCompletionSource _micOff = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _stop;
    private volatile string? _problem;

    private readonly object _lock = new();
    private readonly StringBuilder _final = new();
    private string _interim = "";

    /// <summary>How loud it has been lately, newest last, 0 to 1: the waveform.</summary>
    public readonly float[] Levels = new float[128];
    public DateTime StartedAt { get; } = DateTime.Now;
    /// <summary>The microphone is off and the last words are on their way.</summary>
    public bool Finishing => _stop;

    /// <param name="words">Names it should know how to spell.</param>
    /// <param name="done">Called once, on another thread, with the words (maybe none) and what went wrong, if
    /// anything: with both, the words may be cut short. Never called after <see cref="Cancel"/>.</param>
    public VoiceInput(string key, string[] words, Action<string, string?> done)
    {
        _key = key;
        _words = words;
        _done = done;
    }

    private int _voiced;          // how many twentieths of a second had any sound worth the name
    private bool Heard => Volatile.Read(ref _voiced) >= 4;

    /// <summary>The words so far. Given silence the transcriber may guess one of the names it was told, so nothing
    /// counts until something was actually said, and a lone name only once it's sure.</summary>
    public string Text
    {
        get
        {
            if (!Heard) return "";
            lock (_lock)
            {
                if (_final.Length == 0 && _words.Contains(_interim.Trim(' ', '.', ',', '!', '?'), StringComparer.OrdinalIgnoreCase)) return "";
                return Join(_final.ToString(), _interim);
            }
        }
    }

    public void Start()
    {
        var t = new Thread(Listen) { IsBackground = true, Name = "cacad voice" };
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        _ = Run();
    }

    /// <summary>Done talking: the microphone closes and the last words come in.</summary>
    public void Stop() => _stop = true;

    /// <summary>Never mind: everything is dropped.</summary>
    public void Cancel()
    {
        _stop = true;
        _cancel.Cancel();
    }

    private static string Join(string a, string b)
    {
        a = a.Trim(); b = b.Trim();
        return a.Length == 0 ? b : b.Length == 0 ? a : a + " " + b;
    }

    // ---------- to Gemini and back ----------

    private async Task Run()
    {
        string? problem = null;
        try { problem = await Talk(); }
        catch (OperationCanceledException) { if (!_cancel.IsCancellationRequested) problem = "Voice took too long to answer. Try again."; }
        catch (Exception) { problem = "Couldn't reach Gemini. Check your connection."; }
        finally { _stop = true; }
        if (_cancel.IsCancellationRequested) return;
        string text = Text;
        _done(text, _problem ?? problem);
    }

    /// <summary>One conversation with the transcriber. Returns what went wrong, or null.</summary>
    private async Task<string?> Talk()
    {
        var ct = _cancel.Token;
        string? why = null;
        foreach (string model in Models)
        {
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("x-goog-api-key", _key);   // in a header, so it's never part of an address
            ws.Options.CollectHttpResponseDetails = true;
            using (var slow = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                slow.CancelAfter(8000);
                try
                {
                    await ws.ConnectAsync(new Uri(Url), slow.Token);
                    await Send(ws, Setup(model), slow.Token);
                    // Nothing may be sent until it says it's ready; a model this key can't use closes instead.
                    JsonNode? hello;
                    do hello = await Receive(ws, slow.Token); while (hello != null && hello["setupComplete"] == null);
                    if (hello == null) { why = Why(ws); continue; }
                }
                catch (WebSocketException) { why = Why(ws); continue; }
            }

            var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var listening = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var hear = Hear(ws, ended, listening.Token);
            string? broke = null;
            try
            {
                await Send(ws, new JsonObject { ["realtimeInput"] = new JsonObject { ["activityStart"] = new JsonObject() } }, ct);
                using var late = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _ = _micOff.Task.ContinueWith(_ => { try { late.CancelAfter(10_000); } catch (ObjectDisposedException) { } }, TaskScheduler.Default);
                while (await _sound.Reader.WaitToReadAsync(late.Token))
                {
                    // Behind (a slow moment on the line): everything waiting, up to a second, goes in one message.
                    using var pcm = new MemoryStream();
                    while (pcm.Length < Rate * 2 && _sound.Reader.TryRead(out var piece)) pcm.Write(piece);
                    await Send(ws, new JsonObject
                    {
                        ["realtimeInput"] = new JsonObject { ["audio"] = new JsonObject { ["data"] = Convert.ToBase64String(pcm.ToArray()), ["mimeType"] = $"audio/pcm;rate={Rate}" } },
                    }, late.Token);
                }
                if (!Heard) { listening.Cancel(); ws.Abort(); return null; }
                await Send(ws, new JsonObject { ["realtimeInput"] = new JsonObject { ["activityEnd"] = new JsonObject() } }, late.Token);
                // The finished text follows in a moment.
                await ended.Task.WaitAsync(late.Token);
                lock (_lock) if (_interim.Length > 0) broke = Slow;   // it ended with words still unsure
            }
            catch (WebSocketException) { broke = Why(ws); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { broke = Slow; }
            ct.ThrowIfCancellationRequested();
            if (broke == null && ws.CloseStatus is { } cs && cs != WebSocketCloseStatus.NormalClosure) broke = Why(ws);
            listening.Cancel();
            try { await hear; } catch { }
            return broke;
        }
        return why ?? "Voice isn't available with this key.";
    }

    private const string Slow = "Slow connection: check the words, then send";

    private JsonObject Setup(string model) => new()
    {
        ["setup"] = new JsonObject
        {
            ["model"] = "models/" + model,
            ["generationConfig"] = new JsonObject { ["responseModalities"] = new JsonArray("TEXT") },
            ["inputAudioTranscription"] = new JsonObject
            {
                ["languageCodes"] = new JsonArray(),   // whatever language you speak
                ["customVocabulary"] = new JsonArray(_words.Select(w => (JsonNode)w!).ToArray()),
            },
            // You say when you start and stop (the button), not a guess from the silence.
            ["realtimeInputConfig"] = new JsonObject { ["automaticActivityDetection"] = new JsonObject { ["disabled"] = true } },
        },
    };

    private async Task Hear(ClientWebSocket ws, TaskCompletionSource ended, CancellationToken ct)
    {
        try
        {
            while (await Receive(ws, ct) is { } m)
            {
                var sc = m["serverContent"];
                if (sc == null) continue;
                lock (_lock)
                {
                    if (sc["interimInputTranscription"]?["text"]?.GetValue<string>() is { } guess) _interim = guess;
                    if (sc["inputTranscription"]?["text"]?.GetValue<string>() is { Length: > 0 } sure)
                    {
                        // A finished stretch replaces the guesses for it.
                        string all = Join(_final.ToString(), sure);
                        _final.Clear().Append(all);
                        _interim = "";
                    }
                }
                if (sc["turnComplete"] != null || sc["generationComplete"] != null) ended.TrySetResult();
            }
        }
        catch (Exception) { }
        finally { ended.TrySetResult(); }
    }

    private static string Why(ClientWebSocket ws)
    {
        string d = ws.CloseStatusDescription ?? "";
        int http = 0;
        try { http = (int)ws.HttpStatusCode; } catch { }
        if (http == 429 || d.Contains("quota", StringComparison.OrdinalIgnoreCase) || d.Contains("rate", StringComparison.OrdinalIgnoreCase) && d.Contains("limit", StringComparison.OrdinalIgnoreCase))
            return "Voice has reached its free limit. Try again in a minute.";
        if (http is 401 or 403) return "Gemini didn't accept your key for voice.";
        return "Voice isn't answering right now. Try again.";
    }

    private static Task Send(ClientWebSocket ws, JsonObject o, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(o.ToJsonString()), WebSocketMessageType.Text, true, ct);

    /// <summary>The next whole message, or null once it has closed.</summary>
    private static async Task<JsonNode?> Receive(ClientWebSocket ws, CancellationToken ct)
    {
        var buf = new byte[16384];
        using var all = new MemoryStream();
        while (true)
        {
            var r = await ws.ReceiveAsync(buf, ct);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            all.Write(buf, 0, r.Count);
            if (r.EndOfMessage) return JsonNode.Parse(all.ToArray()) ?? new JsonObject();
        }
    }

    // ---------- the microphone ----------

    private void Listen()
    {
        AudioLoopback.IAudioClient? client = null;
        AudioLoopback.IAudioCaptureClient? capture = null;
        try
        {
            _problem = OpenMic(out client, out capture);
            if (_problem != null || client!.Start() != 0)
            {
                _problem ??= "Couldn't start the microphone.";
                return;
            }
            var chunk = new byte[ChunkBytes];
            int at = 0;
            long stopAt = long.MaxValue, limit = Environment.TickCount64 + MaxSeconds * 1000;
            while (!_cancel.IsCancellationRequested)
            {
                long now = Environment.TickCount64;
                if (now > limit) _stop = true;
                // A breath after you let go, so the last word isn't clipped.
                if (_stop && stopAt == long.MaxValue) stopAt = now + 200;
                if (now >= stopAt) break;
                Thread.Sleep(10);
                if (capture!.GetNextPacketSize(out uint packet) != 0) { _problem = "The microphone was disconnected."; break; }
                while (packet > 0)
                {
                    if (capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _) != 0) break;
                    int bytes = (int)frames * 2, from = 0;
                    while (from < bytes)
                    {
                        int n = Math.Min(bytes - from, chunk.Length - at);
                        if ((flags & 0x2) != 0) Array.Clear(chunk, at, n);   // marked silent
                        else Marshal.Copy(data + from, chunk, at, n);
                        from += n;
                        at += n;
                        if (at == chunk.Length) { Push(chunk); at = 0; }
                    }
                    capture.ReleaseBuffer(frames);
                    if (capture.GetNextPacketSize(out packet) != 0) packet = 0;
                }
            }
            if (at > 0) Push(chunk[..at]);
            client.Stop();
        }
        catch (Exception) { _problem ??= "Couldn't use the microphone."; }
        finally
        {
            _stop = true;
            _sound.Writer.TryComplete();
            _micOff.TrySetResult();
            if (capture != null) Marshal.ReleaseComObject(capture);
            if (client != null) Marshal.ReleaseComObject(client);
        }
    }

    /// <summary>Sends a piece of sound on its way, and notes how loud it was (two bars for each tenth of a second).</summary>
    private void Push(byte[] pcm)
    {
        var s = MemoryMarshal.Cast<byte, short>(pcm);
        int half = Math.Max(1, s.Length / 2);
        for (int h = 0; h < 2; h++)
        {
            double e = 0;
            for (int i = h * half; i < Math.Min(s.Length, (h + 1) * half); i++) e += (double)s[i] * s[i];
            float rms = (float)Math.Sqrt(e / half) / 32768f;
            if (rms > 0.003f) Interlocked.Increment(ref _voiced);
            lock (Levels)
            {
                Array.Copy(Levels, 1, Levels, 0, Levels.Length - 1);
                Levels[^1] = Math.Clamp(MathF.Pow(rms * 7, 0.7f), 0, 1);
            }
        }
        _sound.Writer.TryWrite((byte[])pcm.Clone());
    }

    /// <summary>The default microphone, set up to hand over 16 kHz 16-bit mono (Windows converts) but not started.
    /// Returns what's wrong, or null.</summary>
    private static string? OpenMic(out AudioLoopback.IAudioClient? client, out AudioLoopback.IAudioCaptureClient? capture)
    {
        client = null;
        capture = null;
        const int Denied = unchecked((int)0x80070005);
        const string Blocked = "Allow the mic in Windows Settings → Privacy → Microphone";
        var en = (AudioLoopback.IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
        if (en.GetDefaultAudioEndpoint(1 /* capture */, 0 /* console */, out var dev) != 0) return "No microphone found.";
        var iid = typeof(AudioLoopback.IAudioClient).GUID;
        int hr = dev.Activate(ref iid, 23, IntPtr.Zero, out object o);
        if (hr != 0) return hr == Denied ? Blocked : "Couldn't open the microphone.";
        client = (AudioLoopback.IAudioClient)o;

        IntPtr fmt = Marshal.AllocCoTaskMem(18);
        try
        {
            Marshal.WriteInt16(fmt, 0, 1);            // PCM
            Marshal.WriteInt16(fmt, 2, 1);            // mono
            Marshal.WriteInt32(fmt, 4, Rate);
            Marshal.WriteInt32(fmt, 8, Rate * 2);     // bytes a second
            Marshal.WriteInt16(fmt, 12, 2);           // bytes a frame
            Marshal.WriteInt16(fmt, 14, 16);          // bits
            Marshal.WriteInt16(fmt, 16, 0);
            const uint Convert16k = 0x80000000 /* AUTOCONVERTPCM */ | 0x08000000 /* SRC_DEFAULT_QUALITY */;
            hr = client.Initialize(0, Convert16k, 2_000_000, 0, fmt, IntPtr.Zero);
        }
        finally { Marshal.FreeCoTaskMem(fmt); }
        if (hr != 0) return hr == Denied ? Blocked : "Another app is holding the microphone.";
        var cid = typeof(AudioLoopback.IAudioCaptureClient).GUID;
        if (client.GetService(ref cid, out object co) != 0) return "Couldn't open the microphone.";
        capture = (AudioLoopback.IAudioCaptureClient)co;
        return null;
    }
}
