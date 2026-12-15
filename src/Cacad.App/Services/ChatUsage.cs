using System.Text.Json.Nodes;

namespace Cacad;

/// <summary>How much of the Gemini key's free allowance has gone today. Google doesn't say how much is left, so
/// cacad counts what it sends: every request (a looked-up answer takes two or three), the tokens Google reports
/// back, and the requests in the last minute. Google's day ends at midnight Pacific time, so this one does too.
/// The free tier's limits are roughly 15 requests a minute and 1,000 a day for Flash-Lite; Google can change them,
/// so they're shown as "about".</summary>
internal static class ChatUsage
{
    public const int PerDay = 1000, PerMinute = 15;
    private static readonly Queue<DateTime> Recent = new();

    private static TimeZoneInfo Pacific
    {
        get
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time"); } catch { return TimeZoneInfo.Utc; }
        }
    }

    private static string Day => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Pacific).ToString("yyyy-MM-dd");

    private static SettingsStore? S => IslandWindow.Instance?.Settings;

    private static void Roll(SettingsStore s)
    {
        if (s.ChatUsageDay == Day) return;
        s.ChatUsageDay = Day;
        s.ChatRequestsToday = 0;
        s.ChatTokensToday = 0;
        s.ChatLimitHit = false;
    }

    public static void Count(string json, bool limited)
    {
        lock (Recent)
        {
            Recent.Enqueue(DateTime.UtcNow);
            while (Recent.Count > 0 && DateTime.UtcNow - Recent.Peek() > TimeSpan.FromMinutes(1)) Recent.Dequeue();
        }
        var s = S;
        if (s == null) return;
        long tokens = 0;
        try { tokens = JsonNode.Parse(json)?["usageMetadata"]?["totalTokenCount"]?.GetValue<long>() ?? 0; } catch { }
        void Apply()
        {
            Roll(s);
            s.ChatRequestsToday++;
            s.ChatTokensToday += tokens;
            if (limited) s.ChatLimitHit = true;
            s.Save();
        }
        var w = IslandWindow.Instance;
        if (w is { IsHandleCreated: true, InvokeRequired: true }) w.BeginInvoke(Apply); else Apply();
    }

    public static (int requests, long tokens, int minute, bool limited) Today()
    {
        int minute;
        lock (Recent)
        {
            while (Recent.Count > 0 && DateTime.UtcNow - Recent.Peek() > TimeSpan.FromMinutes(1)) Recent.Dequeue();
            minute = Recent.Count;
        }
        var s = S;
        if (s == null || s.ChatUsageDay != Day) return (0, 0, minute, false);
        return (s.ChatRequestsToday, s.ChatTokensToday, minute, s.ChatLimitHit);
    }

    /// <summary>Until the allowance starts again (midnight Pacific time).</summary>
    public static TimeSpan ResetsIn()
    {
        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Pacific);
        return now.Date.AddDays(1) - now;
    }
}
