using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cacad;

/// <summary>More things the companion can look up or do: a dictionary, a calculator and unit converter (worked out
/// here, exactly), world clocks, countdowns, recipes, and a few of cacad's own features (a reminder timer, a line in
/// your notes, a focus session, the music).</summary>
internal static partial class ChatTools
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static JsonArray MoreDeclarations()
    {
        static JsonObject Str(string d) => new() { ["type"] = "STRING", ["description"] = d };
        static JsonObject Number(string d) => new() { ["type"] = "NUMBER", ["description"] = d };
        static JsonObject Fn(string name, string desc, JsonObject props, params string[] required) => new()
        {
            ["name"] = name,
            ["description"] = desc,
            ["parameters"] = new JsonObject { ["type"] = "OBJECT", ["properties"] = props, ["required"] = new JsonArray(required.Select(r => (JsonNode)r!).ToArray()) },
        };
        return new JsonArray
        {
            Fn("dictionary", "Meaning, pronunciation and an example of an English word.",
                new JsonObject { ["word"] = Str("the word") }, "word"),
            Fn("calculate", "Works out arithmetic exactly. Supports + - * / ^, parentheses, % (as in 18% = 0.18), sqrt, sin, cos, tan, log, ln, abs, round, pi.",
                new JsonObject { ["expression"] = Str("e.g. 0.18*2450 or (12+8)^2/3"), ["label"] = Str("short title for the card, e.g. '18% of 2,450'") }, "expression"),
            Fn("convert_units", "Converts between units of length, weight, volume, temperature, speed, area, data size or time.",
                new JsonObject { ["value"] = Number("the amount"), ["from"] = Str("unit, e.g. mi, kg, °F, cups, GB"), ["to"] = Str("unit, e.g. km, lb, °C, ml, MB") }, "value", "from", "to"),
            Fn("world_time", "The time now in one or more places, or what a given time in one place is elsewhere.",
                new JsonObject
                {
                    ["places"] = new JsonObject { ["type"] = "ARRAY", ["items"] = new JsonObject { ["type"] = "STRING" }, ["description"] = "cities, e.g. [\"New York\", \"London\"]" },
                    ["time"] = Str("optional: a time to convert, 24-hour HH:mm, e.g. 21:00"),
                    ["from_place"] = Str("optional: the city that time is in (empty: the user's own time)"),
                }, "places"),
            Fn("countdown", "Days until (or since) a date. Work out the date of the event yourself (holidays, festivals, birthdays) and pass it.",
                new JsonObject { ["event"] = Str("what it is, e.g. Diwali"), ["date"] = Str("YYYY-MM-DD") }, "event", "date"),
            Fn("recipe", "A recipe for a dish: photo, ingredients and steps.",
                new JsonObject { ["dish"] = Str("the dish, e.g. biryani, pancakes") }, "dish"),
            Fn("set_reminder", "Sets a reminder (a timer in the user's notch). Give minutes from now, or a clock time.",
                new JsonObject { ["text"] = Str("what to remind about"), ["minutes"] = Number("minutes from now"), ["at"] = Str("or a time today/tomorrow, 24-hour HH:mm") }, "text"),
            Fn("add_note", "Adds a to-do line to the user's notes in cacad.",
                new JsonObject { ["text"] = Str("the line to add") }, "text"),
            Fn("start_focus", "Starts a focus session in cacad.",
                new JsonObject { ["minutes"] = Number("how long; leave out for the user's usual length") }),
            Fn("music", "Controls the music that's playing on the PC.",
                new JsonObject { ["action"] = Str("play, pause, next or previous") }, "action"),
        };
    }

    private static double Num(string s) => double.TryParse(s, NumberStyles.Float, Inv, out var v) ? v : double.NaN;

    /// <summary>Things that touch the island run on its thread.</summary>
    private static Task<(JsonObject, ChatCard?)> OnUi(Func<(JsonObject, ChatCard?)> f)
    {
        var w = IslandWindow.Instance;
        if (w == null) return Task.FromResult<(JsonObject, ChatCard?)>((Error("cacad isn't ready"), null));
        if (!w.InvokeRequired) return Task.FromResult(f());
        return Task.FromResult(((JsonObject, ChatCard?))w.Invoke(() => f()));
    }

    /// <summary>A number as people write it: 1,234.5678 → "1,234.5678"; tiny or huge ones in short scientific form.</summary>
    public static string Fmt(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "—";
        double a = Math.Abs(v);
        if (a != 0 && (a >= 1e15 || a < 1e-4)) return v.ToString("G4", Inv);
        return v.ToString(a >= 100 ? "#,0.##" : "#,0.####", Inv);
    }

    private static ChatCard Done(string icon, string title, string text) => new() { Type = "done", Icon = icon, Title = title, Text = text };

    // ---------- dictionary ----------

    private static async Task<(JsonObject, ChatCard?)> Dictionary(string word, CancellationToken ct)
    {
        word = word.Trim().ToLowerInvariant();
        JsonArray? entries;
        try { entries = (await Get($"https://api.dictionaryapi.dev/api/v2/entries/en/{Uri.EscapeDataString(word)}", ct)) as JsonArray; }
        catch (HttpRequestException) { return (Error($"no dictionary entry for {word}; explain it yourself briefly"), null); }
        var e = entries?.FirstOrDefault();
        if (e == null) return (Error("not found"), null);
        string? phonetic = e["phonetic"]?.GetValue<string>() ?? e["phonetics"]?.AsArray().Select(p => p?["text"]?.GetValue<string>()).FirstOrDefault(t => !string.IsNullOrEmpty(t));
        var items = new List<CardItem>();
        string? example = null;
        foreach (var m in entries!.SelectMany(x => x?["meanings"]?.AsArray() ?? new JsonArray()))
        {
            string pos = m?["partOfSpeech"]?.GetValue<string>() ?? "";
            var d = m?["definitions"]?.AsArray().FirstOrDefault();
            string? def = d?["definition"]?.GetValue<string>();
            example ??= m?["definitions"]?.AsArray().Select(x => x?["example"]?.GetValue<string>()).FirstOrDefault(x => !string.IsNullOrEmpty(x));
            if (def != null && items.All(i => i.Name != pos)) items.Add(new CardItem(pos, def));
            if (items.Count == 3) break;
        }
        if (items.Count == 0) return (Error("not found"), null);
        var card = new ChatCard
        {
            Type = "word", Icon = "bookmark", Title = e["word"]?.GetValue<string>() ?? word, Unit = phonetic, Items = items,
            Text = example, Source = "Wiktionary", Link = e["sourceUrls"]?.AsArray().FirstOrDefault()?.GetValue<string>(),
        };
        return (new JsonObject { ["word"] = card.Title, ["meanings"] = string.Join(" | ", items.Select(i => $"{i.Name}: {i.Text}")) }, card);
    }

    // ---------- calculator ----------

    private static (JsonObject, ChatCard?) Calculate(string expr, string label)
    {
        double v;
        try { v = new Calc(expr).Run(); }
        catch { return (Error($"couldn't work out '{expr}'"), null); }
        if (double.IsNaN(v)) return (Error("not a number"), null);
        var card = new ChatCard
        {
            Type = "stat", Icon = "plus", Title = label.Length > 0 ? label : "Calculator", Value = Fmt(v), Unit = "",
            Note = $"{expr.Trim()} = {Fmt(v)}",
        };
        return (new JsonObject { ["result"] = v, ["shown"] = card.Value }, card);
    }

    /// <summary>A small, safe arithmetic reader (no code is run).</summary>
    private sealed class Calc
    {
        private readonly string _s;
        private int _i;

        public Calc(string s) => _s = s.Replace("×", "*").Replace("÷", "/").Replace(" x ", " * ").Replace(",", "").Replace("**", "^").ToLowerInvariant();

        public double Run()
        {
            double v = Sum();
            Skip();
            if (_i < _s.Length) throw new FormatException();
            return v;
        }

        private void Skip() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }
        private bool Eat(char c) { Skip(); if (_i < _s.Length && _s[_i] == c) { _i++; return true; } return false; }

        private double Sum()
        {
            double v = Product();
            while (true)
                if (Eat('+')) v += Product();
                else if (Eat('-')) v -= Product();
                else return v;
        }

        private double Product()
        {
            double v = Power();
            while (true)
                if (Eat('*')) v *= Power();
                else if (Eat('/')) v /= Power();
                else return v;
        }

        private double Power()
        {
            double v = Unary();
            if (Eat('^')) v = Math.Pow(v, Power());
            return v;
        }

        private double Unary()
        {
            if (Eat('-')) return -Unary();
            if (Eat('+')) return Unary();
            double v = Atom();
            while (Eat('%')) v /= 100;
            return v;
        }

        private double Atom()
        {
            Skip();
            if (Eat('(')) { double v = Sum(); if (!Eat(')')) throw new FormatException(); return v; }
            int start = _i;
            if (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.'))
            {
                while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++;
                if (_i < _s.Length && _s[_i] == 'e' && _i + 1 < _s.Length && (char.IsDigit(_s[_i + 1]) || _s[_i + 1] is '-' or '+'))
                {
                    _i += 2;
                    while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
                }
                return double.Parse(_s[start.._i], Inv);
            }
            while (_i < _s.Length && char.IsLetter(_s[_i])) _i++;
            string name = _s[start.._i];
            switch (name)
            {
                case "pi": return Math.PI;
                case "e": return Math.E;
            }
            if (!Eat('(')) throw new FormatException();
            double x = Sum();
            if (!Eat(')')) throw new FormatException();
            return name switch
            {
                "sqrt" => Math.Sqrt(x), "abs" => Math.Abs(x), "round" => Math.Round(x), "floor" => Math.Floor(x), "ceil" => Math.Ceiling(x),
                "sin" => Math.Sin(x * Math.PI / 180), "cos" => Math.Cos(x * Math.PI / 180), "tan" => Math.Tan(x * Math.PI / 180),
                "log" => Math.Log10(x), "ln" => Math.Log(x), "exp" => Math.Exp(x),
                _ => throw new FormatException(),
            };
        }
    }

    // ---------- units ----------

    private static readonly (string kind, string unit, string label, double factor, string[] names)[] Units =
    {
        ("length", "m", "m", 1, new[] { "m", "meter", "metre" }),
        ("length", "km", "km", 1000, new[] { "km", "kilometer", "kilometre" }),
        ("length", "cm", "cm", 0.01, new[] { "cm", "centimeter", "centimetre" }),
        ("length", "mm", "mm", 0.001, new[] { "mm", "millimeter", "millimetre" }),
        ("length", "mi", "mi", 1609.344, new[] { "mi", "mile" }),
        ("length", "yd", "yd", 0.9144, new[] { "yd", "yard" }),
        ("length", "ft", "ft", 0.3048, new[] { "ft", "foot", "feet", "'" }),
        ("length", "in", "in", 0.0254, new[] { "in", "inch", "inches", "\"" }),
        ("length", "nmi", "nmi", 1852, new[] { "nmi", "nauticalmile" }),
        ("mass", "kg", "kg", 1, new[] { "kg", "kilogram", "kilo" }),
        ("mass", "g", "g", 0.001, new[] { "g", "gram", "gramme" }),
        ("mass", "mg", "mg", 1e-6, new[] { "mg", "milligram" }),
        ("mass", "lb", "lb", 0.45359237, new[] { "lb", "lbs", "pound" }),
        ("mass", "oz", "oz", 0.028349523125, new[] { "oz", "ounce" }),
        ("mass", "t", "t", 1000, new[] { "t", "tonne", "ton", "metricton" }),
        ("mass", "st", "st", 6.35029318, new[] { "st", "stone" }),
        ("volume", "l", "L", 1, new[] { "l", "liter", "litre", "ltr" }),
        ("volume", "ml", "ml", 0.001, new[] { "ml", "milliliter", "millilitre" }),
        ("volume", "gal", "gal", 3.785411784, new[] { "gal", "gallon" }),
        ("volume", "qt", "qt", 0.946352946, new[] { "qt", "quart" }),
        ("volume", "pt", "pt", 0.473176473, new[] { "pt", "pint" }),
        ("volume", "cup", "cups", 0.2365882365, new[] { "cup" }),
        ("volume", "floz", "fl oz", 0.0295735295625, new[] { "floz", "fluidounce" }),
        ("volume", "tbsp", "tbsp", 0.01478676478125, new[] { "tbsp", "tablespoon" }),
        ("volume", "tsp", "tsp", 0.00492892159375, new[] { "tsp", "teaspoon" }),
        ("volume", "m3", "m³", 1000, new[] { "m3", "m³", "cubicmeter" }),
        ("speed", "m/s", "m/s", 1, new[] { "m/s", "mps" }),
        ("speed", "km/h", "km/h", 1 / 3.6, new[] { "km/h", "kmh", "kph", "kmph" }),
        ("speed", "mph", "mph", 0.44704, new[] { "mph", "mi/h" }),
        ("speed", "knot", "knots", 0.514444, new[] { "knot", "kn", "kt" }),
        ("area", "m2", "m²", 1, new[] { "m2", "m²", "sqm", "squaremeter" }),
        ("area", "km2", "km²", 1e6, new[] { "km2", "km²", "sqkm", "squarekilometer" }),
        ("area", "ft2", "ft²", 0.09290304, new[] { "ft2", "ft²", "sqft", "squarefoot", "squarefeet" }),
        ("area", "acre", "acres", 4046.8564224, new[] { "acre", "ac" }),
        ("area", "ha", "ha", 10000, new[] { "ha", "hectare" }),
        ("area", "mi2", "mi²", 2589988.110336, new[] { "mi2", "mi²", "sqmi", "squaremile" }),
        ("data", "b", "bytes", 1, new[] { "b", "byte" }),
        ("data", "kb", "KB", 1000, new[] { "kb", "kilobyte" }),
        ("data", "mb", "MB", 1e6, new[] { "mb", "megabyte" }),
        ("data", "gb", "GB", 1e9, new[] { "gb", "gigabyte" }),
        ("data", "tb", "TB", 1e12, new[] { "tb", "terabyte" }),
        ("data", "kib", "KiB", 1024, new[] { "kib" }),
        ("data", "mib", "MiB", 1048576, new[] { "mib" }),
        ("data", "gib", "GiB", 1073741824, new[] { "gib" }),
        ("time", "s", "s", 1, new[] { "s", "sec", "second" }),
        ("time", "min", "min", 60, new[] { "min", "minute" }),
        ("time", "h", "h", 3600, new[] { "h", "hr", "hour" }),
        ("time", "day", "days", 86400, new[] { "day", "d" }),
        ("time", "week", "weeks", 604800, new[] { "week", "wk" }),
        ("time", "year", "years", 31557600, new[] { "year", "yr" }),
        ("temp", "c", "°C", 1, new[] { "c", "°c", "celsius", "centigrade" }),
        ("temp", "f", "°F", 1, new[] { "f", "°f", "fahrenheit" }),
        ("temp", "k", "K", 1, new[] { "k", "kelvin" }),
    };

    private static int FindUnit(string name)
    {
        string n = Regex.Replace(name.Trim().ToLowerInvariant(), @"[\s.]", "").Replace("degrees", "").Replace("degree", "");
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < Units.Length; i++)
                if (Units[i].names.Contains(n)) return i;
            if (n.EndsWith("es") && pass == 0) n = n[..^2];
            else if (n.EndsWith('s') && n.Length > 2) n = n[..^1];
        }
        return -1;
    }

    private static double ToC(double v, string u) => u == "f" ? (v - 32) * 5 / 9 : u == "k" ? v - 273.15 : v;
    private static double FromC(double c, string u) => u == "f" ? c * 9 / 5 + 32 : u == "k" ? c + 273.15 : c;

    private static (JsonObject, ChatCard?) ConvertUnits(double value, string from, string to)
    {
        int a = FindUnit(from), b = FindUnit(to);
        if (double.IsNaN(value) || a < 0 || b < 0) return (Error($"don't know how to convert {from} to {to}"), null);
        var ua = Units[a];
        var ub = Units[b];
        if (ua.kind != ub.kind) return (Error($"{from} and {to} measure different things"), null);
        double Conv(int target)
        {
            var ut = Units[target];
            return ua.kind == "temp" ? FromC(ToC(value, ua.unit), ut.unit) : value * ua.factor / ut.factor;
        }
        double r = Conv(b);
        // A few other units of the same kind under it.
        var others = Enumerable.Range(0, Units.Length).Where(i => Units[i].kind == ua.kind && i != a && i != b).Take(3)
            .Select(i => new CardRow(Units[i].label, $"{Fmt(Conv(i))} {Units[i].label}")).ToList();
        var card = new ChatCard
        {
            Type = "stat", Icon = "scale", Title = $"{ua.label} → {ub.label}",
            Value = $"{Fmt(r)} {ub.label}", Unit = $"for {Fmt(value)} {ua.label}", Rows = others,
        };
        return (new JsonObject { ["result"] = r, ["shown"] = card.Value }, card);
    }

    // ---------- world clocks ----------

    private static async Task<(string name, TimeZoneInfo zone)?> Zone(string place, CancellationToken ct)
    {
        var g = (await Get($"https://geocoding-api.open-meteo.com/v1/search?count=1&name={Uri.EscapeDataString(place)}", ct))?["results"]?.AsArray().FirstOrDefault();
        string? tz = g?["timezone"]?.GetValue<string>();
        if (tz == null) return null;
        TimeZoneInfo? zone = null;
        try { zone = TimeZoneInfo.FindSystemTimeZoneById(tz); }
        catch { if (TimeZoneInfo.TryConvertIanaIdToWindowsId(tz, out var win)) try { zone = TimeZoneInfo.FindSystemTimeZoneById(win); } catch { } }
        return zone == null ? null : (g!["name"]?.GetValue<string>() ?? place, zone);
    }

    private static async Task<(JsonObject, ChatCard?)> WorldTime(JsonArray? places, string time, string fromPlace, CancellationToken ct)
    {
        var names = places?.Select(p => p?.ToString().Trim() ?? "").Where(p => p.Length > 0).Take(4).ToList() ?? new();
        if (names.Count == 0) return (Error("which places?"), null);
        DateTime utc = DateTime.UtcNow;
        string? fromName = null;
        if (TimeSpan.TryParse(time, Inv, out var at))
        {
            TimeZoneInfo fz = TimeZoneInfo.Local;
            fromName = "You";
            if (fromPlace.Length > 0 && await Zone(fromPlace, ct) is { } f) { fz = f.zone; fromName = f.name; }
            var localNow = TimeZoneInfo.ConvertTimeFromUtc(utc, fz);
            utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localNow.Date + at, DateTimeKind.Unspecified), fz);
        }
        var found = await Task.WhenAll(names.Select(n => Zone(n, ct)));
        var list = new List<(string, TimeZoneInfo)>();
        if (fromName != null)
            list.Add(fromPlace.Length > 0 && await Zone(fromPlace, ct) is { } f2 ? (f2.name, f2.zone) : ("You", TimeZoneInfo.Local));
        foreach (var z in found) if (z is { } ok && list.All(l => l.Item1 != ok.name)) list.Add((ok.name, ok.zone));
        if (list.Count == 0) return (Error("couldn't find those places"), null);
        var mine = TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.Local);
        var items = new List<CardItem>();
        var result = new JsonObject();
        foreach (var (name, zone) in list.Take(4))
        {
            var t = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
            int days = (t.Date - mine.Date).Days;
            var off = zone.GetUtcOffset(utc) - TimeZoneInfo.Local.GetUtcOffset(utc);
            string offset = off == TimeSpan.Zero ? "your time" : $"{(off < TimeSpan.Zero ? "−" : "+")}{Math.Abs(off.Hours)}{(off.Minutes != 0 ? $":{Math.Abs(off.Minutes):00}" : "")}h";
            string day = days == 0 ? "Today" : days == 1 ? "Tomorrow" : days == -1 ? "Yesterday" : t.ToString("ddd", Inv);
            items.Add(new CardItem(name, t.ToString("h:mm tt", Inv), $"{day} · {offset}", Value: t.ToString("HH:mm", Inv)));
            result[name] = $"{t:dddd h:mm tt}";
        }
        var card = new ChatCard { Type = "clocks", Icon = "clock", Title = fromName != null ? $"{TimeZoneInfo.ConvertTimeFromUtc(utc, list[0].Item2):h:mm tt} in {list[0].Item1}" : "World clock", Items = items };
        return (result, card);
    }

    // ---------- countdowns ----------

    private static async Task<(JsonObject, ChatCard?)> Countdown(string ev, string date, CancellationToken ct)
    {
        if (!DateTime.TryParseExact(date, "yyyy-MM-dd", Inv, DateTimeStyles.None, out var d)) return (Error("date must be YYYY-MM-DD"), null);
        int days = (d.Date - DateTime.Today).Days;
        string? pic = null;
        try { pic = (await WikiFind(ev, ct))?.pic; } catch { }
        var card = new ChatCard
        {
            Type = "countdown", Icon = "hourglass", Title = ev, Value = Math.Abs(days).ToString("N0", Inv),
            Unit = days == 0 ? "Today!" : days > 0 ? (days == 1 ? "day to go" : "days to go") : (days == -1 ? "day ago" : "days ago"),
            Date = d.ToString("dddd, d MMMM yyyy", Inv), Image = pic,
        };
        return (new JsonObject { ["event"] = ev, ["date"] = card.Date, ["days_from_today"] = days }, card);
    }

    // ---------- recipes ----------

    private static async Task<(JsonObject, ChatCard?)> Recipe(string dish, CancellationToken ct)
    {
        // The whole name first, then its words from the end ("chicken biryani": then "biryani", then "chicken").
        JsonNode? m = null;
        var tries = new List<string> { dish };
        tries.AddRange(dish.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 3 && w.ToLowerInvariant() is not ("recipe" or "easy" or "homemade" or "best")).Reverse());
        foreach (var q in tries.Distinct(StringComparer.OrdinalIgnoreCase).Take(3))
        {
            var meals = (await Get($"https://www.themealdb.com/api/json/v1/1/search.php?s={Uri.EscapeDataString(q)}", ct))?["meals"] as JsonArray;
            m = meals?.FirstOrDefault(x => x?["strMeal"]?.GetValue<string>()?.Contains(dish, StringComparison.OrdinalIgnoreCase) == true) ?? meals?.FirstOrDefault();
            if (m != null) break;
        }
        if (m == null) return (Error($"no recipe found for {dish}; write the steps yourself as a numbered list CARD (\"numbered\": true) after your line"), null);
        string S(string k) => m[k]?.GetValue<string>()?.Trim() ?? "";
        var rows = new List<CardRow>();
        for (int i = 1; i <= 20; i++)
            if (S($"strIngredient{i}") is { Length: > 0 } ing) rows.Add(new CardRow(ing, S($"strMeasure{i}")));
        // The method: its own lines without "STEP 1" headings, or sentences grouped into a few steps.
        var lines = S("strInstructions").Replace("\r", "").Split('\n').Select(l => Regex.Replace(l.Trim(), @"^(step\s*\d+[:.]?|\d+[.)])\s*", "", RegexOptions.IgnoreCase))
            .Where(l => l.Length > 3).ToList();
        if (lines.Count <= 2)
        {
            var sentences = Regex.Split(string.Join(" ", lines), @"(?<=[.!?])\s+").Where(x => x.Length > 2).ToList();
            int per = Math.Max(1, (int)Math.Ceiling(sentences.Count / 6.0));
            lines = sentences.Chunk(per).Select(c => string.Join(" ", c)).ToList();
        }
        var steps = lines.Take(8).Select(l => new CardItem(l)).ToList();
        string link = S("strSource") is { Length: > 0 } src ? src : S("strYoutube") is { Length: > 0 } yt ? yt : $"https://www.themealdb.com/meal/{S("idMeal")}";
        var card = new ChatCard
        {
            Type = "recipe", Icon = "leaf", Title = S("strMeal"), Unit = string.Join(" · ", new[] { S("strArea"), S("strCategory") }.Where(x => x.Length > 0)),
            Image = S("strMealThumb") is { Length: > 0 } th ? th : null, Rows = rows, Items = steps, Source = "TheMealDB", Link = link,
        };
        return (new JsonObject { ["dish"] = card.Title, ["ingredients"] = rows.Count, ["steps"] = steps.Count, ["note"] = "the card shows the full recipe; don't list it again" }, card);
    }

    /// <summary>The recipe card for a dish, or null.</summary>
    public static async Task<ChatCard?> RecipeCard(string dish, CancellationToken ct)
    {
        if (dish.Length < 3) return null;
        try { return (await Recipe(dish, ct)).Item2; } catch { return null; }
    }

    // ---------- cacad's own features ----------

    private static (JsonObject, ChatCard?) Remind(string text, double minutes, string at)
    {
        var w = IslandWindow.Instance;
        if (w?.Features is not { } f) return (Error("not available"), null);
        TimeSpan len;
        if (!double.IsNaN(minutes) && minutes > 0) len = TimeSpan.FromMinutes(minutes);
        else if (TimeSpan.TryParse(at, Inv, out var t))
        {
            var when = DateTime.Today + t;
            if (when <= DateTime.Now) when = when.AddDays(1);
            len = when - DateTime.Now;
        }
        else return (Error("when? give minutes or a time"), null);
        if (len > TimeSpan.FromHours(24)) return (Error("reminders can be up to 24 hours away"), null);
        string label = text.Length > 0 ? (text.Length > 28 ? text[..27] + "…" : char.ToUpperInvariant(text[0]) + text[1..]) : "Reminder";
        f.StartTimer(len, label);
        var due = DateTime.Now + len;
        var card = Done("timer", "Reminder set", $"{label} · {due.ToString("h:mm tt", Inv)}{(due.Date > DateTime.Today ? " tomorrow" : "")}");
        return (new JsonObject { ["ok"] = true, ["due"] = due.ToString("h:mm tt", Inv) }, card);
    }

    private static (JsonObject, ChatCard?) AddNote(string text)
    {
        text = text.Replace('\n', ' ').Trim();
        if (text.Length == 0) return (Error("nothing to add"), null);
        try { File.AppendAllText(Path.Combine(SettingsStore.DataDir, "notes.md"), (File.Exists(Path.Combine(SettingsStore.DataDir, "notes.md")) ? Environment.NewLine : "") + "- [ ] " + text); }
        catch { return (Error("couldn't write the note"), null); }
        return (new JsonObject { ["ok"] = true }, Done("square-pen", "Added to your notes", text));
    }

    private static (JsonObject, ChatCard?) Focus(double minutes)
    {
        var w = IslandWindow.Instance;
        if (w?.Features is not { } f) return (Error("not available"), null);
        int? m = double.IsNaN(minutes) || minutes <= 0 ? null : (int)Math.Round(Math.Min(minutes, 240));
        f.StartFocus(m);
        int len = m ?? w.Settings.FocusMinutes;
        return (new JsonObject { ["ok"] = true, ["minutes"] = len }, Done("leaf", "Focus started", $"{len} minutes · ends {DateTime.Now.AddMinutes(len).ToString("h:mm tt", Inv)}"));
    }

    private static (JsonObject, ChatCard?) Music(string action)
    {
        var w = IslandWindow.Instance;
        if (w == null || !w.Media.HasSession) return (Error("no music app is open"), null);
        action = action.ToLowerInvariant();
        string done;
        switch (action)
        {
            case "next" or "skip": w.Media.Next(); done = "Next song"; break;
            case "previous" or "back" or "prev": w.Media.Previous(); done = "Previous song"; break;
            case "pause" or "stop": if (w.Media.IsPlaying) w.Media.TogglePlay(); done = "Paused"; break;
            default: if (!w.Media.IsPlaying) w.Media.TogglePlay(); done = "Playing"; break;
        }
        return (new JsonObject { ["ok"] = true, ["done"] = done }, Done("music", done, w.Media.Title is { Length: > 0 } t ? t : "Your music"));
    }
}
