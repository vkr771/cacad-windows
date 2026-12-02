using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;
using Windows.ApplicationModel.Appointments;

namespace Cacad;

/// <summary>One calendar event, in local time.</summary>
public sealed record Meeting(string Title, DateTime Start, DateTime End, bool AllDay, string? Link, string? Place, string Key);

/// <summary>Calendar heads-ups: a few minutes before an event the pill counts down to it (tap to join the Teams, Meet
/// or Zoom link it carries), and when it starts the pill says so.
///
/// Events come from the Windows calendar (the accounts added to Windows' Calendar or Outlook: Outlook.com, Google,
/// iCloud, Exchange), read on this PC, and from any calendar links (.ics addresses, e.g. Google Calendar's "secret
/// address in iCal format") added in Settings, fetched from wherever that link points.</summary>
public sealed class Agenda
{
    private readonly IslandWindow _w;
    private SettingsStore S => _w.Settings;
    private List<Meeting> _events = new();
    private DateTime _nextFetch = DateTime.Now.AddSeconds(8);
    private bool _fetching;
    private readonly HashSet<string> _started = new(), _dismissed = new();
    private Meeting? _shown;

    private static readonly SKColor Blue = new(110, 170, 255);
    private static readonly HttpClient Http = MakeHttp();

    private static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"cacad/{Updater.CurrentText} (calendar)");
        return h;
    }

    public Agenda(IslandWindow w) => _w = w;

    private TimeSpan Lead => TimeSpan.FromMinutes(Math.Clamp(S.CalendarLead, 1, 60));

    /// <summary>The next event that has a time (not all-day) and hasn't started yet, today or tomorrow.</summary>
    public Meeting? Next => _events.Where(e => !e.AllDay && e.Start > DateTime.Now).OrderBy(e => e.Start).FirstOrDefault();

    /// <summary>Dev hook (CACAD_DEMO=meeting): a made-up call starting in a few minutes.</summary>
    public void Demo()
    {
        var start = DateTime.Now.AddMinutes(Math.Min(4, S.CalendarLead)).AddSeconds(20);
        _events.Add(new Meeting("Design review", start, start.AddMinutes(30), false, "https://meet.google.com/abc-defg-hij", null, "demo"));
        _nextFetch = DateTime.MaxValue;
    }

    /// <summary>Dev hook (CACAD_ICS_TEST=file.ics): what the reader makes of a calendar file, written next to it.</summary>
    public static void TestIcs(string path)
    {
        var from = DateTime.Now.AddHours(-2);
        var list = FromIcs(File.ReadAllText(path), from, DateTime.Now.Date.AddDays(14));
        File.WriteAllLines(path + ".out.txt", list.OrderBy(m => m.Start).Select(m => $"{m.Start:ddd yyyy-MM-dd HH:mm} -> {m.End:HH:mm} {(m.AllDay ? "[all day] " : "")}{m.Title} | {m.Link}"));
    }

    /// <summary>Re-read the calendars soon (a setting changed).</summary>
    public void Refresh() => _nextFetch = DateTime.Now;

    /// <summary>Once a second, from the island's housekeeping.</summary>
    public void Poll()
    {
        if (!S.CalendarPeeks) { _events.Clear(); Hide(); return; }
        var now = DateTime.Now;
        if (now >= _nextFetch && !_fetching) _ = Fetch();

        // Starting now: say so (once), with the link to join.
        foreach (var m in _events.Where(e => !e.AllDay && e.Start <= now && now - e.Start < TimeSpan.FromMinutes(2) && !_started.Contains(e.Key)).ToList())
        {
            _started.Add(m.Key);
            if (_dismissed.Contains(m.Key)) continue;
            Hide();
            _w.Toast(m.Link != null ? "video-call" : "calendar", m.Link != null ? $"{m.Title} is starting · tap to join" : $"{m.Title} is starting now",
                Blue, m.Link != null ? () => Shell.Open(m.Link) : null, 9000);
            _w.Companion?.Pulse("meeting");
        }

        // Coming up: the countdown.
        var soon = _events.Where(e => !e.AllDay && e.Start > now && e.Start - now <= Lead && !_dismissed.Contains(e.Key)).OrderBy(e => e.Start).FirstOrDefault();
        if (soon == null) { Hide(); return; }
        if (_shown?.Key == soon.Key && _w.FindActivity("meeting") != null) return;
        _shown = soon;
        Show(soon);
    }

    private void Hide()
    {
        if (_shown == null) return;
        _shown = null;
        _w.EndActivity("meeting");
    }

    private void Show(Meeting m)
    {
        _w.StartActivity(new LiveActivity
        {
            Id = "meeting",
            Priority = 60,
            Icon = m.Link != null ? "video-call" : "calendar",
            Color = Blue,
            Title = () => m.Title,
            Value = () =>
            {
                var left = m.Start - DateTime.Now;
                return left.TotalSeconds <= 0 ? "now" : left.TotalMinutes >= 1 ? $"in {(int)Math.Ceiling(left.TotalMinutes)} min" : $"in {(int)Math.Ceiling(left.TotalSeconds)}s";
            },
            Progress = () => (float)Math.Clamp(1 - (m.Start - DateTime.Now).TotalSeconds / Lead.TotalSeconds, 0, 1),
            Click = m.Link != null ? () => Shell.Open(m.Link) : OpenCalendar,
            Menu = () => m.Link != null
                ? new (string, Action)[] { ("Join " + Service(m.Link), () => Shell.Open(m.Link)), ("Open calendar", OpenCalendar) }
                : new (string, Action)[] { ("Open calendar", OpenCalendar) },
            Stop = ("Dismiss this reminder", () => { _dismissed.Add(m.Key); Hide(); }),
            Interval = 1.0,
            Width = 320,
        });
        _w.Companion?.Pulse("meeting");
    }

    private static string Service(string link) => link switch
    {
        _ when link.Contains("teams.", StringComparison.OrdinalIgnoreCase) => "on Teams",
        _ when link.Contains("meet.google", StringComparison.OrdinalIgnoreCase) => "on Meet",
        _ when link.Contains("zoom.", StringComparison.OrdinalIgnoreCase) => "on Zoom",
        _ when link.Contains("webex", StringComparison.OrdinalIgnoreCase) => "on Webex",
        _ => "meeting",
    };

    public static void OpenCalendar() => Shell.Open("outlookcal:");

    // ---------- reading the calendars ----------

    private async Task Fetch()
    {
        _fetching = true;
        _nextFetch = DateTime.Now.AddMinutes(5);
        var from = DateTime.Now.AddHours(-2);
        var to = DateTime.Now.Date.AddDays(2);
        var all = new List<Meeting>();
        try { all.AddRange(await FromWindows(from, to)); } catch (Exception ex) { Log("windows calendar: " + ex.Message); }
        foreach (var link in S.CalendarLinks.ToList())
        {
            try { all.AddRange(FromIcs(await Http.GetStringAsync(WebCal(link)), from, to)); }
            catch (Exception ex) { Log($"link {Short(link)}: {ex.Message}"); }
        }
        // The same event can come from two places (Windows' Google account and its .ics link): keep one.
        _events = all.Where(e => e.End > from)
            .GroupBy(e => (e.Title.ToLowerInvariant(), e.Start))
            .Select(g => g.OrderByDescending(e => e.Link != null).First())
            .OrderBy(e => e.Start).ToList();
        _fetching = false;
    }

    private static string WebCal(string link) => link.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase) ? "https://" + link[9..] : link;
    private static string Short(string link) { try { return new Uri(WebCal(link)).Host; } catch { return "?"; } }

    private static async Task<List<Meeting>> FromWindows(DateTime from, DateTime to)
    {
        var list = new List<Meeting>();
        var store = await AppointmentManager.RequestStoreAsync(AppointmentStoreAccessType.AllCalendarsReadOnly);
        if (store == null) return list;
        var opts = new FindAppointmentsOptions { MaxCount = 60 };
        foreach (var p in new[] { AppointmentProperties.Subject, AppointmentProperties.Location, AppointmentProperties.StartTime, AppointmentProperties.Duration,
                     AppointmentProperties.AllDay, AppointmentProperties.OnlineMeetingLink, AppointmentProperties.Details, AppointmentProperties.IsCanceledMeeting,
                     AppointmentProperties.Uri })
            opts.FetchProperties.Add(p);
        var found = await store.FindAppointmentsAsync(new DateTimeOffset(from), to - from, opts);
        foreach (var a in found)
        {
            if (a.IsCanceledMeeting) continue;
            var start = a.StartTime.LocalDateTime;
            string? link = Url(a.OnlineMeetingLink) ?? MeetingLink(a.Location) ?? MeetingLink(a.Details);
            string title = string.IsNullOrWhiteSpace(a.Subject) ? "Event" : a.Subject.Trim();
            list.Add(new Meeting(title, start, start + a.Duration, a.AllDay, link, NullIfEmpty(a.Location), $"w|{title}|{start:O}"));
        }
        return list;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string? Url(string? s) => s != null && Uri.TryCreate(s.Trim(), UriKind.Absolute, out var u) && u.Scheme is "https" or "http" ? u.ToString() : null;

    private static readonly Regex Links = new(@"https://[^\s""<>]*(teams\.microsoft\.com/l/meetup-join|teams\.live\.com/meet|meet\.google\.com/[a-z]{3}-|zoom\.us/(j|my|w)/|\.webex\.com/)[^\s""<>]*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A Teams, Meet, Zoom or Webex link in free text.</summary>
    public static string? MeetingLink(string? text) => text != null && Links.Match(text) is { Success: true } m ? m.Value.TrimEnd('.', ',', ')', '>') : null;

    // ---------- .ics ----------

    /// <summary>Events from an iCalendar file that fall between <paramref name="from"/> and <paramref name="to"/>,
    /// with repeating events (RRULE: daily, weekly on given days, monthly, yearly; INTERVAL, COUNT, UNTIL; EXDATE and
    /// moved single instances) expanded.</summary>
    public static List<Meeting> FromIcs(string text, DateTime from, DateTime to)
    {
        var lines = Unfold(text);
        var events = new List<Dictionary<string, List<(Dictionary<string, string> p, string v)>>>();
        Dictionary<string, List<(Dictionary<string, string>, string)>>? cur = null;
        int depth = 0;
        foreach (var line in lines)
        {
            if (line == "BEGIN:VEVENT") { cur = new(StringComparer.OrdinalIgnoreCase); depth = 0; continue; }
            if (line == "END:VEVENT") { if (cur != null) events.Add(cur); cur = null; continue; }
            if (cur == null) continue;
            if (line.StartsWith("BEGIN:")) { depth++; continue; }   // VALARM inside the event
            if (line.StartsWith("END:")) { depth--; continue; }
            if (depth > 0) continue;
            int colon = IndexOfValue(line);
            if (colon < 0) continue;
            var head = line[..colon].Split(';');
            var ps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in head.Skip(1)) { int eq = h.IndexOf('='); if (eq > 0) ps[h[..eq]] = h[(eq + 1)..].Trim('"'); }
            if (!cur.TryGetValue(head[0], out var vals)) cur[head[0]] = vals = new();
            vals.Add((ps, line[(colon + 1)..]));
        }

        var result = new List<Meeting>();
        // Moved or edited single instances of a repeating event: (uid, original start) they replace.
        var moved = new HashSet<(string, DateTime)>();
        foreach (var e in events)
            if (Get(e, "RECURRENCE-ID") is { } rid && ParseTime(rid.p, rid.v) is { } rt)
                moved.Add((Get(e, "UID")?.v ?? "", rt.time));

        foreach (var e in events)
        {
            try
            {
                if (Get(e, "STATUS")?.v.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase) == true) continue;
                if (Get(e, "DTSTART") is not { } ds || ParseTime(ds.p, ds.v) is not { } start) continue;
                TimeSpan length;
                if (Get(e, "DTEND") is { } de && ParseTime(de.p, de.v) is { } end) length = end.time - start.time;
                else if (Get(e, "DURATION") is { } du) length = Duration(du.v);
                else length = start.allDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
                string title = Unescape(Get(e, "SUMMARY")?.v ?? "Event");
                string? place = Get(e, "LOCATION") is { } lo ? Unescape(lo.v) : null;
                string? desc = Get(e, "DESCRIPTION") is { } dd ? Unescape(dd.v) : null;
                string? link = Url(Get(e, "X-GOOGLE-CONFERENCE")?.v) ?? MeetingLink(place) ?? MeetingLink(desc) ?? MeetingLink(Get(e, "URL")?.v);
                string uid = Get(e, "UID")?.v ?? title;
                bool isOverride = Get(e, "RECURRENCE-ID") != null;
                var exdates = new HashSet<DateTime>();
                if (e.TryGetValue("EXDATE", out var exs))
                    foreach (var (p, v) in exs)
                        foreach (var part in v.Split(','))
                            if (ParseTime(p, part) is { } x) exdates.Add(x.time);

                IEnumerable<DateTime> starts = Get(e, "RRULE") is { } rr && !isOverride
                    ? Expand(start.time, rr.v, from - length, to)
                    : new[] { start.time };
                foreach (var s in starts)
                {
                    if (exdates.Contains(s) || (!isOverride && moved.Contains((uid, s)))) continue;
                    if (s + length < from || s > to) continue;
                    result.Add(new Meeting(title, s, s + length, start.allDay, link, place, $"i|{uid}|{s:O}"));
                }
            }
            catch { /* one odd event should not lose the rest */ }
        }
        return result;
    }

    private static (Dictionary<string, string> p, string v)? Get(Dictionary<string, List<(Dictionary<string, string>, string)>> e, string key)
        => e.TryGetValue(key, out var v) && v.Count > 0 ? v[0] : null;

    /// <summary>The colon that ends a property's name and parameters (a quoted parameter may hold a colon).</summary>
    private static int IndexOfValue(string line)
    {
        bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') q = !q;
            else if (line[i] == ':' && !q) return i;
        }
        return -1;
    }

    private static List<string> Unfold(string text)
    {
        var lines = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if ((raw.StartsWith(' ') || raw.StartsWith('\t')) && lines.Count > 0) lines[^1] += raw[1..];
            else if (raw.Length > 0) lines.Add(raw);
        }
        return lines;
    }

    private static string Unescape(string s) => s.Replace("\\n", "\n").Replace("\\N", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\").Trim();

    /// <summary>A DATE or DATE-TIME (UTC "Z", with a TZID, or floating = local), in local time.</summary>
    private static (DateTime time, bool allDay)? ParseTime(Dictionary<string, string> p, string v)
    {
        v = v.Trim();
        if (v.Length == 8 && DateTime.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return (d, true);
        bool utc = v.EndsWith('Z');
        if (!DateTime.TryParseExact(v.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return null;
        if (utc) return (DateTime.SpecifyKind(t, DateTimeKind.Utc).ToLocalTime(), false);
        if (p.TryGetValue("TZID", out var tzid) && Zone(tzid) is { } tz)
        {
            try { return (TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(t, DateTimeKind.Unspecified), tz, TimeZoneInfo.Local), false); } catch { }
        }
        return (t, false);
    }

    private static TimeZoneInfo? Zone(string id)
    {
        id = id.Trim('/');
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { }
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var win)) try { return TimeZoneInfo.FindSystemTimeZoneById(win); } catch { }
        return null;
    }

    private static TimeSpan Duration(string v)
    {
        var m = Regex.Match(v, @"P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?");
        int N(int g) => m.Groups[g].Success ? int.Parse(m.Groups[g].Value) : 0;
        return m.Success ? new TimeSpan(N(1) * 7 + N(2), N(3), N(4), N(5)) : TimeSpan.Zero;
    }

    private static readonly string[] Days = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    /// <summary>The starts of a repeating event up to <paramref name="to"/>.</summary>
    private static IEnumerable<DateTime> Expand(DateTime start, string rule, DateTime from, DateTime to)
    {
        var r = rule.Split(';').Select(x => x.Split('=')).Where(x => x.Length == 2).ToDictionary(x => x[0].ToUpperInvariant(), x => x[1].ToUpperInvariant());
        string freq = r.GetValueOrDefault("FREQ", "DAILY");
        int interval = Math.Max(1, int.TryParse(r.GetValueOrDefault("INTERVAL", "1"), out var iv) ? iv : 1);
        int count = int.TryParse(r.GetValueOrDefault("COUNT", "0"), out var cn) ? cn : 0;
        DateTime until = DateTime.MaxValue;
        if (r.TryGetValue("UNTIL", out var u) && ParseTime(new Dictionary<string, string>(), u) is { } ut) until = ut.allDay ? ut.time.AddDays(1).AddTicks(-1) : ut.time;
        var byDay = r.TryGetValue("BYDAY", out var bd)
            ? bd.Split(',').Select(x => Array.IndexOf(Days, x.Length >= 2 ? x[^2..] : x)).Where(i => i >= 0).ToHashSet()
            : null;

        int n = 0;
        for (int step = 0; step < 4000; step++)
        {
            IEnumerable<DateTime> batch = freq switch
            {
                "WEEKLY" when byDay is { Count: > 0 } => Week(start, step * interval, byDay),
                "WEEKLY" => new[] { start.AddDays(7 * step * interval) },
                "MONTHLY" => new[] { start.AddMonths(step * interval) },
                "YEARLY" => new[] { start.AddYears(step * interval) },
                _ => new[] { start.AddDays(step * interval) },
            };
            foreach (var s in batch)
            {
                if (s < start) continue;
                if (s > until || s > to) yield break;
                n++;
                if (count > 0 && n > count) yield break;
                if (s >= from) yield return s;
            }
        }
    }

    /// <summary>The given weekdays in the week <paramref name="weeks"/> after the start's week (weeks start on Monday).</summary>
    private static IEnumerable<DateTime> Week(DateTime start, int weeks, HashSet<int> days)
    {
        int offset = ((int)start.DayOfWeek + 6) % 7;   // Monday = 0
        var monday = start.Date.AddDays(-offset + 7 * weeks) + start.TimeOfDay;
        for (int i = 0; i < 7; i++)
        {
            var d = monday.AddDays(i);
            if (days.Contains((int)d.DayOfWeek)) yield return d;
        }
    }

    private static void Log(string s)
    {
        try { File.AppendAllText(Path.Combine(SettingsStore.DataDir, "calendar.log"), $"{DateTime.Now:MM-dd HH:mm:ss}  {s}\r\n"); } catch { }
    }
}
