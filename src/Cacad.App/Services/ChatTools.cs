using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace Cacad;

/// <summary>A card under one of the companion's answers: a live number (gold, a coin, a currency, the weather), a
/// list of options (places, ideas, steps) or a short fact from Wikipedia.</summary>
public sealed record ChatCard
{
    public string Type { get; init; } = "list";     // stat | list | info
    public string Title { get; init; } = "";
    public string Icon { get; init; } = "";
    public string? Value { get; init; }
    public string? Unit { get; init; }
    public string? Change { get; init; }
    public bool Up { get; init; }
    public List<CardRow>? Rows { get; init; }
    public List<CardItem>? Items { get; init; }
    public bool Numbered { get; init; }
    public string? Text { get; init; }
    public string? Note { get; init; }
    public string? Source { get; init; }
    public string? Link { get; init; }
    /// <summary>The picture behind the card ("a|b": b if a fails), or null.</summary>
    public string? Image { get; init; }
    /// <summary>The picture is a logo or a flag, shown small on a wash of its colours, not as a photo.</summary>
    public bool Logo { get; init; }
    /// <summary>A weather card: its WMO code and whether it's day there, for the live sky behind it.</summary>
    public int? Sky { get; init; }
    public bool SkyDay { get; init; }
    /// <summary>Top right of the card: a date, a year, or when the number was looked up.</summary>
    public string? Date { get; init; }

    /// <summary>One line about the card, for the conversation history (so it can talk about it afterwards).</summary>
    public string Summary() => Type switch
    {
        "stat" => $"[card shown: {Title}: {Value} {Unit}{(Rows is { Count: > 0 } ? "; " + string.Join("; ", Rows.Select(r => $"{r.Label} {r.Value}")) : "")}]",
        "info" or "recipe" => $"[card shown: {Title}]",
        "translate" => $"[card shown: {Text} = {Value} ({Unit})]",
        "countdown" => $"[card shown: {Title}: {Value} {Unit}, {Date}]",
        "done" => $"[done: {Title}: {Text}]",
        "search" => $"[opened in {Note}: {(Source == "Website" ? Title : $"a {Source} search for {Title}")}]",
        "tasks" => $"[done: {string.Join("; ", Items?.Select(i => $"{i.Name} ({i.Text})") ?? Enumerable.Empty<string>())}]",
        "video" => $"[playing on YouTube in {Note}: {Title}{(Unit != null ? " by " + Unit : "")}]",
        "clocks" => $"[card shown: {string.Join(", ", Items?.Select(i => $"{i.Name} {i.Text}") ?? Enumerable.Empty<string>())}]",
        _ => $"[card shown: {Title}: {string.Join(", ", Items?.Select(i => i.Name) ?? Enumerable.Empty<string>())}]",
    };
}

public sealed record CardRow(string Label, string Value);
public sealed record CardItem(string Name, string? Text = null, string? Tag = null, string? Wiki = null, string? Image = null, string? Link = null, string? Value = null);

/// <summary>Things the companion can look up while it answers (Gemini's function calling): free public sources that
/// need no account. Each returns the facts for Gemini to talk about, and a card built here from the real numbers
/// (Gemini never types a live number onto a card). Only the question's subject goes out (a metal, a coin, a city,
/// a topic), never anything about you.</summary>
internal static partial class ChatTools
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static ChatTools() => Http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("cacad", "1"));

    public static string Country => Try(() => RegionInfo.CurrentRegion.EnglishName, "");
    public static string Currency => IslandWindow.Instance?.Settings.ChatCurrency is { Length: 3 } c ? c : Try(() => RegionInfo.CurrentRegion.ISOCurrencySymbol, "USD");

    private static T Try<T>(Func<T> f, T fallback) { try { return f(); } catch { return fallback; } }

    /// <summary>The functions, as Gemini's tool declarations.</summary>
    public static JsonArray Declarations()
    {
        static JsonObject Str(string d) => new() { ["type"] = "STRING", ["description"] = d };
        static JsonObject Fn(string name, string desc, JsonObject props, params string[] required) => new()
        {
            ["name"] = name,
            ["description"] = desc,
            ["parameters"] = new JsonObject { ["type"] = "OBJECT", ["properties"] = props, ["required"] = new JsonArray(required.Select(r => (JsonNode)r!).ToArray()) },
        };
        var all = new JsonArray
        {
            Fn("metal_price", "Live spot price of a precious metal (gold, silver, platinum, palladium), per gram, 10 grams, kilogram and troy ounce, in a currency.",
                new JsonObject { ["metal"] = Str("gold, silver, platinum or palladium"), ["currency"] = Str($"ISO currency code; the user's is {Currency}") }, "metal"),
            Fn("crypto_price", "Live price and 24-hour change of a cryptocurrency.",
                new JsonObject { ["coin"] = Str("coin name or symbol, e.g. bitcoin, ETH, solana"), ["currency"] = Str($"ISO currency code; the user's is {Currency}") }, "coin"),
            Fn("exchange_rate", "Today's exchange rate between two currencies, optionally converting an amount.",
                new JsonObject { ["from"] = Str("ISO code, e.g. USD"), ["to"] = Str("ISO code, e.g. INR"), ["amount"] = new JsonObject { ["type"] = "NUMBER", ["description"] = "amount to convert, default 1" } }, "from", "to"),
            Fn("weather", "Current weather and today's and tomorrow's forecast for a place. Leave place empty for where the user is.",
                new JsonObject { ["place"] = Str("city name, or empty for the user's own location") }),
            Fn("wikipedia", "Short encyclopedia summary of a person, place, thing or event.",
                new JsonObject { ["topic"] = Str("what to look up") }, "topic"),
        };
        foreach (var d in MoreDeclarations()) all.Add(d!.DeepClone());
        foreach (var d in PcDeclarations()) all.Add(d!.DeepClone());
        return all;
    }

    /// <summary>Runs one function. Returns what to tell Gemini and, when it worked, a card.</summary>
    public static async Task<(JsonObject result, ChatCard? card)> Run(string name, JsonObject? args, CancellationToken ct)
    {
        string Arg(string k) => (args?[k] as JsonValue)?.ToString()?.Trim() ?? "";
        try
        {
            return name switch
            {
                "metal_price" => await Metal(Arg("metal"), Cur(Arg("currency")), ct),
                "crypto_price" => await Crypto(Arg("coin"), Cur(Arg("currency")), ct),
                "exchange_rate" => await Exchange(Cur(Arg("from")), Cur(Arg("to")), double.TryParse(Arg("amount"), NumberStyles.Float, CultureInfo.InvariantCulture, out var amt) && amt > 0 ? amt : 1, ct),
                "weather" => await Weather(Arg("place"), ct),
                "wikipedia" => await Wiki(Arg("topic"), ct),
                "dictionary" => await Dictionary(Arg("word"), ct),
                "calculate" => Calculate(Arg("expression"), Arg("label")),
                "convert_units" => ConvertUnits(Num(Arg("value")), Arg("from"), Arg("to")),
                "world_time" => await WorldTime(args?["places"] as JsonArray, Arg("time"), Arg("from_place"), ct),
                "countdown" => await Countdown(Arg("event"), Arg("date"), ct),
                "recipe" => await Recipe(Arg("dish"), ct),
                "set_reminder" => await OnUi(() => Remind(Arg("text"), Num(Arg("minutes")), Arg("at"))),
                "add_note" => await OnUi(() => AddNote(Arg("text"))),
                "start_focus" => await OnUi(() => Focus(Num(Arg("minutes")))),
                "music" => await OnUi(() => Music(Arg("action"))),
                "open_app" => await Task.Run(() => OpenApp(Arg("name")), ct),
                "open_folder" => OpenFolder(Arg("folder")),
                "play_video" => await PlayVideo(Arg("query"), Arg("browser"), ct),
                "web_search" => WebSearch(Arg("query"), Arg("site"), Arg("browser")),
                "open_website" => OpenWebsite(Arg("url"), Arg("browser")),
                "open_settings" => OpenSettings(Arg("page")),
                _ => (Error("unknown function"), null),
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return (Error("the lookup failed; tell the user you couldn't check it right now"), null); }
    }

    private static JsonObject Error(string why) => new() { ["error"] = why };
    private static string Cur(string c) => c.Length == 3 ? c.ToUpperInvariant() : Currency;

    private static async Task<JsonNode?> Get(string url, CancellationToken ct) => JsonNode.Parse(await Http.GetStringAsync(url, ct));

    private static string Stamp() => DateTime.Now.ToString("d MMM, h:mm tt", CultureInfo.InvariantCulture);

    // ---------- pictures ----------

    /// <summary>A Wikipedia thumbnail address, asked for at 500 pixels (with the original small one to fall back on).</summary>
    private static string? WikiPic(string? thumb)
    {
        if (string.IsNullOrEmpty(thumb)) return null;
        if (thumb.StartsWith("//")) thumb = "https:" + thumb;
        int q = thumb.IndexOf('?');
        if (q > 0) thumb = thumb[..q];
        string big = System.Text.RegularExpressions.Regex.Replace(thumb, @"/\d+px-", "/500px-");
        if (big == thumb) return thumb;
        string mid = System.Text.RegularExpressions.Regex.Replace(thumb, @"/\d+px-", "/330px-");
        return big + "|" + mid + "|" + thumb;
    }

    /// <summary>The best Wikipedia page for a phrase: its title, address and picture.</summary>
    private static async Task<(string title, string link, string? pic)?> WikiFind(string q, CancellationToken ct)
    {
        var page = (await Get($"https://en.wikipedia.org/w/rest.php/v1/search/page?limit=1&q={Uri.EscapeDataString(q)}", ct))?["pages"]?.AsArray().FirstOrDefault();
        if (page?["key"]?.GetValue<string>() is not { } key) return null;
        string title = page["title"]?.GetValue<string>() ?? q, link = "https://en.wikipedia.org/wiki/" + Uri.EscapeDataString(key);
        // The search only has a 60-pixel preview; the page summary says how big the real picture is.
        var sum = await Get($"https://en.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(key)}", ct);
        return (title, link, BestPic(sum) ?? WikiPic(page["thumbnail"]?["url"]?.GetValue<string>()));
    }

    /// <summary>A page summary's picture at a good size: the original if it's small (film posters are about 250
    /// pixels, and Wikipedia makes no bigger copy), else its 500-pixel copy.</summary>
    private static string? BestPic(JsonNode? sum)
    {
        static string Bare(string u) { int q = u.IndexOf('?'); return q > 0 ? u[..q] : u; }
        var orig = sum?["originalimage"];
        if (orig?["source"]?.GetValue<string>() is { } src && (orig["width"]?.GetValue<int>() ?? 9999) <= 960
            && !src.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            return Bare(src);
        return WikiPic(sum?["thumbnail"]?["source"]?.GetValue<string>());
    }

    /// <summary>Pictures (and pages to learn more on) for a list the companion wrote, looked up on Wikipedia all at
    /// once; a few seconds at most, and the card shows without them if they don't come.</summary>
    public static async Task<ChatCard> Enrich(ChatCard card, CancellationToken ct)
    {
        if (card.Items is not { Count: > 0 } items) return card;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(6));
        async Task<(string, string, string?)?> Find(string q)
        {
            try { return await WikiFind(q, cts.Token); } catch { return null; }
        }
        if (card.Numbered)
        {
            // Steps: one picture of what they make, at the top.
            var top = await Find(card.Title);
            return top is { } t ? card with { Image = t.Item3, Link = t.Item2 } : card;
        }
        var found = await Task.WhenAll(items.Select(i => Find(i.Wiki ?? i.Name)));
        var list = items.Select((it, n) => found[n] is { } f ? it with { Image = f.Item3, Link = f.Item2 } : it).ToList();
        return card with { Items = list };
    }

    /// <summary>The flag for a currency (the euro has its own).</summary>
    private static string? Flag(string cur)
    {
        if (cur == "EUR") return "https://flagcdn.com/w320/eu.png";
        string? region = Try(() => CultureInfo.GetCultures(CultureTypes.SpecificCultures).Select(c => Try(() => new RegionInfo(c.Name), null))
            .FirstOrDefault(r => r != null && r.ISOCurrencySymbol == cur && (cur != "USD" || r.TwoLetterISORegionName == "US"))?.TwoLetterISORegionName, null);
        return region is { Length: 2 } ? $"https://flagcdn.com/w320/{region.ToLowerInvariant()}.png" : null;
    }

    // ---------- money ----------

    private static readonly Dictionary<string, CultureInfo> MoneyCultures = new();

    /// <summary>An amount the way people where that currency is used write it (₹1,23,456 · $1,234.56 · 1.234,56 €).</summary>
    public static string Money(double v, string cur)
    {
        CultureInfo? ci;
        lock (MoneyCultures)
            if (!MoneyCultures.TryGetValue(cur, out ci))
            {
                ci = Try(() => new RegionInfo(CultureInfo.CurrentCulture.Name).ISOCurrencySymbol == cur ? CultureInfo.CurrentCulture : null, null)
                     ?? CultureInfo.GetCultures(CultureTypes.SpecificCultures)
                        .Where(c => Try(() => new RegionInfo(c.Name).ISOCurrencySymbol == cur, false))
                        .OrderBy(c => c.TwoLetterISOLanguageName == "en" ? 0 : 1).FirstOrDefault()
                     ?? CultureInfo.InvariantCulture;
                MoneyCultures[cur] = ci;
            }
        int dec = Math.Abs(v) >= 1000 ? 0 : Math.Abs(v) >= 1 ? 2 : 4;
        if (ci == CultureInfo.InvariantCulture) return v.ToString("N" + dec, CultureInfo.InvariantCulture) + " " + cur;
        return v.ToString("C" + dec, ci);
    }

    private static async Task<double> Rate(string from, string to, CancellationToken ct)
    {
        if (from == to) return 1;
        var j = await Get($"https://open.er-api.com/v6/latest/{from}", ct);
        return j?["rates"]?[to]?.GetValue<double>() ?? throw new InvalidOperationException("no rate");
    }

    // ---------- metals ----------

    private static async Task<(JsonObject, ChatCard?)> Metal(string metal, string cur, CancellationToken ct)
    {
        metal = metal.ToLowerInvariant();
        var (sym, title) = metal switch
        {
            var m when m.Contains("silver") => ("XAG", "Silver"),
            var m when m.Contains("platinum") => ("XPT", "Platinum"),
            var m when m.Contains("palladium") => ("XPD", "Palladium"),
            _ => ("XAU", "Gold"),
        };
        var picTask = WikiFind(title, ct);
        var j = await Get($"https://api.gold-api.com/price/{sym}", ct);
        double usdOz = j?["price"]?.GetValue<double>() ?? throw new InvalidOperationException();
        double oz = usdOz * await Rate("USD", cur, ct);
        const double gPerOz = 31.1034768;
        double g = oz / gPerOz;
        var rows = new List<CardRow>();
        if (sym == "XAU")
        {
            rows.Add(new("10 grams", Money(g * 10, cur)));
            rows.Add(new("22K, per gram", Money(g * 22 / 24, cur)));
        }
        else rows.Add(new("1 kilogram", Money(g * 1000, cur)));
        rows.Add(new("1 troy ounce", Money(oz, cur)));
        var card = new ChatCard
        {
            Type = "stat", Icon = "scale", Title = sym == "XAU" ? "Gold, 24K" : title,
            Value = Money(g, cur), Unit = "per gram", Rows = rows,
            Note = "World spot price. Shops add taxes and making charges.", Source = "gold-api.com",
            Image = await Pic(picTask), Date = Stamp(),
        };
        var result = new JsonObject
        {
            ["metal"] = title, ["currency"] = cur, ["per_gram"] = card.Value, ["per_10_grams"] = Money(g * 10, cur),
            ["per_kg"] = Money(g * 1000, cur), ["per_troy_ounce"] = Money(oz, cur),
            ["note"] = "international spot price for pure metal; local shop prices are higher (taxes, duties, making charges)",
        };
        return (result, card);
    }

    // ---------- crypto ----------

    private static readonly Dictionary<string, string> Coins = new(StringComparer.OrdinalIgnoreCase)
    {
        ["btc"] = "bitcoin", ["eth"] = "ethereum", ["ether"] = "ethereum", ["sol"] = "solana", ["doge"] = "dogecoin",
        ["xrp"] = "ripple", ["ada"] = "cardano", ["bnb"] = "binancecoin", ["usdt"] = "tether", ["usdc"] = "usd-coin",
        ["ltc"] = "litecoin", ["dot"] = "polkadot", ["trx"] = "tron", ["ton"] = "the-open-network", ["shib"] = "shiba-inu",
        ["avax"] = "avalanche-2", ["link"] = "chainlink", ["matic"] = "matic-network", ["pol"] = "polygon-ecosystem-token",
    };

    private static async Task<(JsonObject, ChatCard?)> Crypto(string coin, string cur, CancellationToken ct)
    {
        string id = Coins.TryGetValue(coin, out var known) ? known : coin.ToLowerInvariant().Replace(' ', '-');
        string vs = cur.ToLowerInvariant();
        async Task<JsonNode?> Price(string coinId) => (await Get($"https://api.coingecko.com/api/v3/simple/price?ids={Uri.EscapeDataString(coinId)}&vs_currencies={vs},usd&include_24hr_change=true", ct))?[coinId];
        // The search finds the coin's proper name and logo (and the coin itself, if it was asked for oddly).
        var s = await Get($"https://api.coingecko.com/api/v3/search?query={Uri.EscapeDataString(Coins.ContainsKey(coin) ? id : coin)}", ct);
        var hits = s?["coins"]?.AsArray() ?? new JsonArray();
        var first = hits.FirstOrDefault(h => h?["id"]?.GetValue<string>() == id) ?? hits.FirstOrDefault();
        if (first?["id"]?.GetValue<string>() is { } found) id = found;
        var p = await Price(id);
        if (p == null) return (Error($"no coin called {coin}"), null);
        string name = first?["name"]?.GetValue<string>() ?? Pretty(id);
        string? logo = first?["large"]?.GetValue<string>();
        if (p?[vs] is null) return (Error("price not available"), null);
        double v = p[vs]!.GetValue<double>();
        double ch = p[vs + "_24h_change"]?.GetValue<double>() ?? 0;
        var rows = new List<CardRow>();
        if (vs != "usd" && p["usd"] is { } usd) rows.Add(new("In US dollars", Money(usd.GetValue<double>(), "USD")));
        var card = new ChatCard
        {
            Type = "stat", Icon = "trending-up", Title = name, Value = Money(v, cur), Unit = "",
            Change = $"{(ch >= 0 ? "+" : "−")}{Math.Abs(ch).ToString("0.0", CultureInfo.InvariantCulture)}% · 24h", Up = ch >= 0,
            Rows = rows, Note = "Crypto prices move fast. Not financial advice.", Source = "CoinGecko",
            Image = logo, Logo = logo != null, Date = Stamp(),
        };
        return (new JsonObject { ["coin"] = name, ["price"] = card.Value, ["change_24h_percent"] = Math.Round(ch, 2) }, card);
    }

    private static async Task<string?> Pic(Task<(string title, string link, string? pic)?> t)
    {
        try { return (await t)?.pic; } catch { return null; }
    }

    private static readonly string Months = "January|February|March|April|May|June|July|August|September|October|November|December";

    /// <summary>The date to show on a fact card: a full date near the start of the summary ("July 20, 1969"), else the
    /// years in its description ("1815–1852"), else none.</summary>
    private static string? DateOf(string? description, string extract)
    {
        string head = extract.Length > 520 ? extract[..520] : extract;
        var m = System.Text.RegularExpressions.Regex.Match(head, $@"\b(?:(?:{Months}) \d{{1,2}}, \d{{4}}|\d{{1,2}} (?:{Months}) \d{{4}})\b");
        if (m.Success) return m.Value;
        var y = System.Text.RegularExpressions.Regex.Match(description ?? "", @"\(([^()]*\d{3,4}[^()]*)\)");
        return y.Success && y.Groups[1].Value.Length <= 24 ? y.Groups[1].Value : null;
    }

    private static string Pretty(string id) => string.Join(' ', id.Split('-', ' ').Select(w => w.Length > 0 ? char.ToUpperInvariant(w[0]) + w[1..] : w));

    // ---------- currencies ----------

    private static async Task<(JsonObject, ChatCard?)> Exchange(string from, string to, double amount, CancellationToken ct)
    {
        var j = await Get($"https://open.er-api.com/v6/latest/{from}", ct);
        if (j?["rates"]?[to] is not { } r) return (Error($"no rate for {from} to {to}"), null);
        double rate = r.GetValue<double>();
        string when = j["time_last_update_utc"]?.GetValue<string>() is { } t && DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d) ? d.ToString("d MMM", CultureInfo.InvariantCulture) : "today";
        var card = new ChatCard
        {
            Type = "stat", Icon = "globe", Title = $"{from} → {to}",
            Value = Money(amount * rate, to), Unit = amount == 1 ? $"for 1 {from}" : $"for {Money(amount, from)}",
            Rows = new() { new($"1 {from}", Money(rate, to)), new($"1 {to}", Money(1 / rate, from)) },
            Note = $"Mid-market rate, updated {when}. Banks add a margin.", Source = "ExchangeRate-API",
            Image = Flag(to), Logo = true, Date = when,
        };
        return (new JsonObject { ["from"] = from, ["to"] = to, ["rate"] = rate, ["amount"] = amount, ["converted"] = card.Value }, card);
    }

    // ---------- weather ----------

    private static async Task<(JsonObject, ChatCard?)> Weather(string place, CancellationToken ct)
    {
        var s = IslandWindow.Instance?.Settings;
        bool f = s?.WeatherFahrenheit == true;
        string T(double c) => $"{Math.Round(f ? c * 9 / 5 + 32 : c)}°";
        double lat, lon;
        string name;
        bool here = place.Length == 0 || place.Equals("here", StringComparison.OrdinalIgnoreCase);
        if (here && IslandWindow.Instance?.Weather.Current is { } now)
        {
            var card0 = new ChatCard
            {
                Type = "stat", Icon = WeatherService.Icon(now.Code, now.Day), Title = now.Place.Length > 0 ? now.Place : "Where you are",
                Value = T(now.Temp), Unit = $"{WeatherService.Describe(now.Code)} · feels {T(now.Feels)}",
                Rows = new() { new("Today", $"{T(now.High)} / {T(now.Low)}"), new("Chance of rain", $"{now.RainChance}%") },
                Source = "Open-Meteo", Sky = now.Code, SkyDay = now.Day, Date = Stamp(),
            };
            return (new JsonObject { ["place"] = card0.Title, ["now"] = card0.Value + " " + card0.Unit, ["today_high_low"] = $"{T(now.High)} / {T(now.Low)}", ["rain_chance"] = now.RainChance }, card0);
        }
        if (here)
        {
            string city = s?.WeatherCity.Trim() ?? "";
            if (city.Length == 0) return (Error("the user's location isn't set; ask which city"), null);
            place = city;
        }
        var g = (await Get($"https://geocoding-api.open-meteo.com/v1/search?count=1&name={Uri.EscapeDataString(place)}", ct))?["results"]?.AsArray().FirstOrDefault();
        if (g == null) return (Error($"couldn't find a place called {place}"), null);
        lat = g["latitude"]!.GetValue<double>();
        lon = g["longitude"]!.GetValue<double>();
        name = g["name"]?.GetValue<string>() ?? place;
        if (g["country"]?.GetValue<string>() is { } country) name += ", " + country;
        string inv(double d) => d.ToString(CultureInfo.InvariantCulture);
        var w = await Get($"https://api.open-meteo.com/v1/forecast?latitude={inv(lat)}&longitude={inv(lon)}&current=temperature_2m,apparent_temperature,weather_code,is_day" +
                          "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max&forecast_days=2&timezone=auto", ct);
        var cur = w?["current"];
        var day = w?["daily"];
        if (cur == null || day == null) return (Error("no weather data"), null);
        double temp = cur["temperature_2m"]!.GetValue<double>(), feels = cur["apparent_temperature"]!.GetValue<double>();
        int code = cur["weather_code"]!.GetValue<int>();
        bool isDay = cur["is_day"]?.GetValue<int>() != 0;
        double D(string k, int i) => day[k]?[i]?.GetValue<double>() ?? 0;
        int rain = (int)D("precipitation_probability_max", 0);
        var card = new ChatCard
        {
            Type = "stat", Icon = WeatherService.Icon(code, isDay), Title = name,
            Value = T(temp), Unit = $"{WeatherService.Describe(code)} · feels {T(feels)}",
            Rows = new()
            {
                new("Today", $"{T(D("temperature_2m_max", 0))} / {T(D("temperature_2m_min", 0))}"),
                new("Chance of rain", $"{rain}%"),
                new("Tomorrow", $"{WeatherService.Describe((int)D("weather_code", 1))}, {T(D("temperature_2m_max", 1))} / {T(D("temperature_2m_min", 1))}"),
            },
            Source = "Open-Meteo", Sky = code, SkyDay = isDay, Date = DateTime.Now.ToString("d MMM", CultureInfo.InvariantCulture),
        };
        return (new JsonObject
        {
            ["place"] = name, ["now"] = $"{card.Value}, {card.Unit}", ["today_high_low"] = card.Rows[0].Value, ["rain_chance_today"] = rain, ["tomorrow"] = card.Rows[2].Value,
        }, card);
    }

    // ---------- Wikipedia ----------

    private static async Task<(JsonObject, ChatCard?)> Wiki(string topic, CancellationToken ct)
    {
        var hit = (await Get($"https://en.wikipedia.org/w/rest.php/v1/search/title?limit=1&q={Uri.EscapeDataString(topic)}", ct))?["pages"]?.AsArray().FirstOrDefault();
        if (hit?["key"]?.GetValue<string>() is not { } key) return (Error($"nothing found for {topic}"), null);
        var sum = await Get($"https://en.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(key)}", ct);
        string title = sum?["title"]?.GetValue<string>() ?? topic;
        string extract = sum?["extract"]?.GetValue<string>() ?? "";
        if (extract.Length == 0) return (Error($"nothing found for {topic}"), null);
        string text = extract.Length > 420 ? extract[..extract.LastIndexOf(' ', 417)] + "…" : extract;
        var card = new ChatCard
        {
            Type = "info", Icon = "bookmark", Title = title, Unit = sum?["description"]?.GetValue<string>(), Text = text,
            Source = "Wikipedia", Link = sum?["content_urls"]?["desktop"]?["page"]?.GetValue<string>(),
            Image = BestPic(sum), Date = DateOf(sum?["description"]?.GetValue<string>(), extract),
        };
        return (new JsonObject { ["title"] = title, ["summary"] = extract.Length > 1500 ? extract[..1500] : extract }, card);
    }
}
