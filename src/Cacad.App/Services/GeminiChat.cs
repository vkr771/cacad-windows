using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cacad;

/// <summary>Talks to Google's Gemini API with the user's own key, straight from this PC (no cacad server). The key
/// goes in a request header, never in the URL. Which model: whatever the newest standard Flash model is that the
/// key can use, found by asking the API for its list of models when the key is added (Google renames models
/// often, so none is hard-coded beyond a fallback). For a pet's short answers it takes Flash-Lite: it answers in
/// well under a second, where the full Flash "thinks" first and can take most of a minute when Google is busy.</summary>
internal static class GeminiChat
{
    private const string Base = "https://generativelanguage.googleapis.com/v1beta/";
    private const string Fallback = "gemini-flash-lite-latest";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public sealed record Result(bool Ok, string Text)
    {
        /// <summary>A card to show under the answer (live numbers from a lookup, or a list it wrote), or null.</summary>
        public ChatCard? Card { get; init; }
        /// <summary>Worth trying again on another model (busy, rate-limited, slow, or the model is gone).</summary>
        public bool Retry { get; init; }
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string key)
    {
        var r = new HttpRequestMessage(method, Base + path);
        r.Headers.Add("x-goog-api-key", key);
        r.Headers.UserAgent.Add(new ProductInfoHeaderValue("cacad", "1"));
        return r;
    }

    /// <summary>Checks a key and picks the model to use with it. Ok: the model's name; not ok: what went wrong.</summary>
    public static async Task<Result> Check(string key, CancellationToken ct = default)
    {
        try
        {
            using var req = Request(HttpMethod.Get, "models?pageSize=200", key);
            using var res = await Http.SendAsync(req, ct);
            string body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) return new(false, Problem(res.StatusCode, body));
            var names = new List<string>();
            foreach (var m in JsonNode.Parse(body)?["models"]?.AsArray() ?? new JsonArray())
            {
                var methods = m?["supportedGenerationMethods"]?.AsArray().Select(x => x?.GetValue<string>()) ?? Enumerable.Empty<string?>();
                string? name = m?["name"]?.GetValue<string>();
                if (name != null && methods.Contains("generateContent")) names.Add(name.Replace("models/", ""));
            }
            return new(true, Pick(names));
        }
        catch (TaskCanceledException) { return new(false, "Gemini took too long to answer. Try again."); }
        catch (HttpRequestException) { return new(false, "Can't reach Gemini. Check your internet connection."); }
        catch (Exception) { return new(false, "Something went wrong checking the key."); }
    }

    /// <summary>Google's own "latest Flash-Lite" name if the key has it (it follows new releases by itself), else the
    /// newest plain Flash-Lite (not image, audio, live or embedding), stable before preview, else a Flash.</summary>
    internal static string Pick(IEnumerable<string> names)
    {
        static double Version(string n)
        {
            var m = System.Text.RegularExpressions.Regex.Match(n, @"gemini-(\d+(?:\.\d+)?)");
            return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
        }
        var list = names.ToList();
        if (list.Contains(Fallback)) return Fallback;
        string[] skip = { "image", "tts", "audio", "live", "embedding", "vision", "thinking", "exp", "learnlm", "robotics", "computer", "native", "omni" };
        var plain = list.Where(n => n.StartsWith("gemini-") && n.Contains("flash") && !skip.Any(n.Contains)).ToList();
        var lite = plain.Where(n => n.Contains("lite")).ToList();
        var best = (lite.Count > 0 ? lite : plain)
            .OrderBy(n => n.Contains("preview") ? 1 : 0)
            .ThenByDescending(Version)
            .ThenBy(n => n.Length)                     // gemini-3.8-flash before gemini-3.8-flash-002
            .FirstOrDefault();
        return best ?? list.FirstOrDefault(n => n.Contains("flash")) ?? Fallback;
    }

    /// <summary>One turn of the conversation; yours may carry a picture (a file on this PC).</summary>
    public sealed record Turn(bool Me, string Text, string? Image = null);

    /// <summary>One reply: the persona, then the conversation so far (oldest first, ending with the user's message).
    /// The answer streams in: <paramref name="partial"/> gets the text so far as it grows.</summary>
    public static async Task<Result> Reply(string key, string model, string persona, IReadOnlyList<Turn> turns, Action<string>? partial = null, CancellationToken ct = default)
    {
        bool streamed = false;
        Action<string>? p = partial == null ? null : t => { streamed = true; partial(t); };
        var first = await ReplyWith(key, model, persona, turns, p, ct);
        // Busy, rate-limited or slow (before any of it showed): once more, on Google's latest Flash-Lite.
        if (!first.Ok && first.Retry && !streamed && model != Fallback && !ct.IsCancellationRequested)
            return await ReplyWith(key, Fallback, persona, turns, p, ct);
        return first;
    }

    /// <summary>Whether a message is a plain order to do something on the PC or in cacad: it starts (after a greeting,
    /// a name, "please" or "can you") with open, launch, search, google, remind me, play … on, pause, skip…</summary>
    private static bool IsCommand(string text)
    {
        var t = text.Trim().ToLowerInvariant();
        t = System.Text.RegularExpressions.Regex.Replace(t, @"^((hey|hi|hello|ok|okay|yo|oi)\b[\s,!.]*)?(\p{L}+[,!.]\s*|\p{L}+\s+(?=(please|can|could|would|open|launch|start|search|google|remind|play|pause|skip|show|go|take|bring|add|set|find|look)\b))?", "");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"^(please\s+|(can|could|would|will) you\s+(please\s+)?)", "");
        return System.Text.RegularExpressions.Regex.IsMatch(t,
            @"^(open|launch|start|run|search|google|remind me|set (a |an )?(reminder|timer)|add .+ to (my )?notes|pause|resume|skip|next song|previous song|go to|take me to|bring up|show me (my )?(downloads|documents|desktop|pictures|folder|files|settings)|play\b|find .+ on (amazon|flipkart|youtube|maps|google)|look up .+ on)\b");
    }

    /// <summary>The picture as Gemini wants it: a JPEG, base64.</summary>
    private static JsonObject? Picture(string path)
    {
        try
        {
            byte[] data = File.ReadAllBytes(path);
            string mime = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
            return new JsonObject { ["inline_data"] = new JsonObject { ["mime_type"] = mime, ["data"] = Convert.ToBase64String(data) } };
        }
        catch { return null; }
    }

    private static async Task<Result> ReplyWith(string key, string model, string persona, IReadOnlyList<Turn> turns, Action<string>? partial, CancellationToken ct)
    {
        var contents = new JsonArray();
        // Pictures cost a lot to send: only the last two go along.
        var withPics = turns.Select((t, i) => (t, i)).Where(x => x.t.Image != null).TakeLast(2).Select(x => x.i).ToHashSet();
        for (int i = 0; i < turns.Count; i++)
        {
            var t = turns[i];
            var parts = new JsonArray();
            if (withPics.Contains(i) && Picture(t.Image!) is { } pic) parts.Add(pic);
            else if (t.Image != null) parts.Add(new JsonObject { ["text"] = "[a picture was shared here]" });
            if (t.Text.Length > 0 || parts.Count == 0) parts.Add(new JsonObject { ["text"] = t.Text.Length > 0 ? t.Text : "(see the picture)" });
            contents.Add(new JsonObject { ["role"] = t.Me ? "user" : "model", ["parts"] = parts });
        }
        ChatCard? toolCard = null;
        var doneCards = new List<ChatCard>();
        // A plain command ("open file explorer", "search ear pods in edge", "remind me…"): it must actually do it, not
        // just say it will, so the first round may only answer with one of the doing tools.
        bool command = turns.Count > 0 && turns[^1].Me && IsCommand(turns[^1].Text);
        try
        {
            // It may look things up first (a price, the weather): run what it asks for and send the answers back, a
            // few rounds at most, until it writes its reply.
            for (int round = 0; ; round++)
            {
                var body = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = persona }) },
                    ["contents"] = contents.DeepClone(),
                    ["generationConfig"] = new JsonObject { ["temperature"] = 0.9, ["maxOutputTokens"] = 1024 },
                };
                if (round < 5) body["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = ChatTools.Declarations() });
                if (round == 0 && command)
                    body["toolConfig"] = new JsonObject
                    {
                        ["functionCallingConfig"] = new JsonObject
                        {
                            ["mode"] = "ANY",
                            ["allowedFunctionNames"] = new JsonArray(ChatTools.Actions.Select(a => (JsonNode)a!).ToArray()),
                        },
                    };
                using var req = Request(HttpMethod.Post, $"models/{Uri.EscapeDataString(model)}:streamGenerateContent?alt=sse", key);
                req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
                using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!res.IsSuccessStatusCode)
                {
                    string err = await res.Content.ReadAsStringAsync(ct);
                    ChatUsage.Count(err, res.StatusCode == HttpStatusCode.TooManyRequests);
                    return new(false, Problem(res.StatusCode, err)) { Retry = res.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.NotFound or >= HttpStatusCode.InternalServerError };
                }

                // The answer arrives in pieces ("data: {...}" lines): text grows; a lookup comes whole.
                using var slow = CancellationTokenSource.CreateLinkedTokenSource(ct);
                slow.CancelAfter(TimeSpan.FromSeconds(45));
                using var stream = await res.Content.ReadAsStreamAsync(slow.Token);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var parts = new JsonArray();
                var got = new StringBuilder();
                JsonNode? last = null;
                string? finish = null;
                while (await reader.ReadLineAsync(slow.Token) is { } line)
                {
                    if (!line.StartsWith("data:")) continue;
                    JsonNode? chunk;
                    try { chunk = JsonNode.Parse(line[5..].Trim()); } catch { continue; }
                    if (chunk == null) continue;
                    last = chunk;
                    var cand0 = chunk["candidates"]?.AsArray().FirstOrDefault();
                    finish = cand0?["finishReason"]?.GetValue<string>() ?? finish;
                    bool grew = false;
                    foreach (var part in cand0?["content"]?["parts"]?.AsArray() ?? new JsonArray())
                    {
                        if (part == null) continue;
                        if (part["functionCall"] != null || part["thoughtSignature"] != null && part["text"] == null) parts.Add(part.DeepClone());
                        else if (part["thought"]?.GetValue<bool>() != true && part["text"] is { } t) { got.Append(t.GetValue<string>()); grew = true; }
                    }
                    if (grew && partial != null) partial(Visible(got.ToString()));
                }
                ChatUsage.Count(last?.ToJsonString() ?? "", false);
                var root = last;

                var calls = parts.Where(p => p?["functionCall"] != null).Select(p => p!["functionCall"]!).ToList();
                if (calls.Count > 0 && round < 5)
                {
                    // Its turn goes back exactly as it came (Gemini wants its thought signatures returned), then ours.
                    var mine = new JsonArray();
                    if (got.Length > 0) mine.Add(new JsonObject { ["text"] = got.ToString() });
                    foreach (var p in parts) mine.Add(p!.DeepClone());
                    contents.Add(new JsonObject { ["role"] = "model", ["parts"] = mine });
                    var answers = new JsonArray();
                    foreach (var call in calls)
                    {
                        string name = call["name"]?.GetValue<string>() ?? "";
                        var (result, card) = await ChatTools.Run(name, call["args"] as JsonObject, ct);
                        if (card != null) toolCard = card;
                        if (card != null && ChatTools.IsDone(card)) doneCards.Add(card);
                        var fr = new JsonObject { ["name"] = name, ["response"] = result };
                        if (call["id"] is { } id) fr["id"] = id.DeepClone();
                        answers.Add(new JsonObject { ["functionResponse"] = fr });
                    }
                    contents.Add(new JsonObject { ["role"] = "user", ["parts"] = answers });
                    continue;
                }

                string raw = got.ToString();
                var listCard = TakeCard(ref raw);
                // A recipe it wrote itself: the real one (photo, ingredients, steps) if there is one.
                if (listCard != null && toolCard == null && System.Text.RegularExpressions.Regex.IsMatch(listCard.Title, @"\brecipe\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    toolCard = await ChatTools.RecipeCard(System.Text.RegularExpressions.Regex.Replace(listCard.Title, @"\brecipe\b|\bhow to make\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim(), ct);
                if (listCard != null && toolCard == null) listCard = await ChatTools.Enrich(listCard, ct);
                string text = Clean(raw);
                // Several things done at once ("play…, search…, open…"): one card listing them all.
                if (doneCards.Count > 1) toolCard = ChatTools.Together(doneCards);
                var shown = toolCard ?? listCard;
                if (text.Length == 0 && shown != null) text = "Here you go!";
                if (text.Length == 0)
                {
                    string? why = finish ?? root?["promptFeedback"]?["blockReason"]?.GetValue<string>();
                    return new(false, why is "SAFETY" or "PROHIBITED_CONTENT" or "BLOCKLIST" ? "It'd rather not talk about that." : "No answer came back. Try again.");
                }
                return new(true, text) { Card = shown };
            }
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return new(false, "Gemini took too long to answer. Try again.") { Retry = true }; }
        catch (HttpRequestException) { return new(false, "Can't reach Gemini. Check your internet connection."); }
        catch (OperationCanceledException) { return new(false, ""); }
        catch (Exception) { return new(false, "Something went wrong. Try again."); }
    }

    /// <summary>What to show of a reply still coming in: no card line, no Markdown.</summary>
    private static string Visible(string s)
    {
        int at = s.IndexOf("CARD", StringComparison.OrdinalIgnoreCase);
        if (at >= 0) s = s[..at];
        int fence = s.IndexOf("```", StringComparison.Ordinal);
        if (fence >= 0) s = s[..fence];
        return Clean(s);
    }

    /// <summary>Takes the list card out of its answer: a last line "CARD: {json}" (sometimes in a code fence). Only
    /// lists are taken from it; live numbers only ever come from a lookup.</summary>
    internal static ChatCard? TakeCard(ref string s)
    {
        int at = s.IndexOf("CARD:", StringComparison.OrdinalIgnoreCase);
        int open = at >= 0 ? s.IndexOf('{', at) : -1;
        if (open < 0)
        {
            // No marker, but a fenced JSON block with items.
            var m = System.Text.RegularExpressions.Regex.Match(s, @"```(?:json)?\s*(\{[\s\S]*\})\s*```");
            if (!m.Success || !m.Groups[1].Value.Contains("\"items\"")) return null;
            at = m.Index;
            open = m.Groups[1].Index;
        }
        int close = s.LastIndexOf('}');
        if (close < open) return null;
        ChatCard? card = null;
        try
        {
            var j = JsonNode.Parse(s[open..(close + 1)]) as JsonObject;
            string? J(string k) => (j?[k] as JsonValue)?.ToString()?.Trim() is { Length: > 0 } v ? v : null;
            if (J("type") == "translate" && J("result") is { } result)
            {
                // A translation: what you said, and how to say it (with how it sounds).
                card = new ChatCard
                {
                    Type = "translate", Icon = "globe", Title = $"{J("from") ?? "Detected"} → {J("to") ?? ""}".Trim(),
                    Text = J("text"), Value = result, Unit = J("say"), Note = J("note"),
                };
            }
            var items = new List<CardItem>();
            foreach (var it in j?["items"]?.AsArray() ?? new JsonArray())
            {
                string? Str(string k) => (it?[k] as JsonValue)?.ToString()?.Trim() is { Length: > 0 } v ? Clean(v) : null;
                if (Str("name") is { } name) items.Add(new CardItem(name, Str("text"), Str("tag"), Str("wiki")));
            }
            if (items.Count > 0 && card == null)
                card = new ChatCard
                {
                    Type = "list", Title = Clean((j?["title"] as JsonValue)?.ToString() ?? ""), Items = items.Take(8).ToList(),
                    Numbered = (j?["numbered"] as JsonValue)?.TryGetValue<bool>(out var n) == true && n,
                };
            // Steps it forgot to number ("Step 1", "Step 2" tags): numbered, without the tags.
            if (card is { Type: "list", Numbered: false, Items: { Count: > 1 } li } && li.All(i => i.Tag != null && System.Text.RegularExpressions.Regex.IsMatch(i.Tag, @"^step\s*\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                card = card with { Numbered = true, Items = li.Select(i => i with { Tag = null }).ToList() };
        }
        catch { }
        // The JSON never shows as text, card or not.
        int end = s.IndexOf("```", close, StringComparison.Ordinal) is var f && f >= 0 && f - close < 6 ? f + 3 : close + 1;
        int start = at;
        int fence = s.LastIndexOf("```", at, StringComparison.Ordinal);
        if (fence >= 0 && at - fence < 12) start = Math.Min(start, fence);
        s = (s[..start] + s[end..]).Trim();
        return card;
    }

    /// <summary>Plain text for a bubble: no Markdown marks, no runs of blank lines.</summary>
    private static string Clean(string s)
    {
        s = s.Replace("**", "").Replace("__", "").Replace("`", "").Replace("\r", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"^\s*[#>*-]+\s+", "", System.Text.RegularExpressions.RegexOptions.Multiline);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\n{2,}", "\n");
        return s.Trim();
    }

    /// <summary>What to tell the user when Gemini says no (never the raw error).</summary>
    private static string Problem(HttpStatusCode code, string body)
    {
        string msg = "";
        try { msg = JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>() ?? ""; } catch { }
        if (body.Contains("API_KEY_INVALID") || msg.Contains("API key not valid", StringComparison.OrdinalIgnoreCase))
            return "That key didn't work. Check it in Settings → Companion.";
        return code switch
        {
            HttpStatusCode.TooManyRequests => "Too many messages for your key right now. Try again in a minute.",
            HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => "Your key isn't allowed to use Gemini. Check it in Google AI Studio.",
            HttpStatusCode.NotFound => "That Gemini model isn't available. Re-add your key to pick another.",
            HttpStatusCode.BadRequest when msg.Contains("location", StringComparison.OrdinalIgnoreCase) => "Gemini isn't available in your region.",
            >= HttpStatusCode.InternalServerError => "Gemini is having trouble. Try again soon.",
            _ => "Gemini couldn't answer. Try again.",
        };
    }
}
