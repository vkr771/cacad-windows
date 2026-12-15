using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cacad;

public sealed class PinnedApp
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class TodoItem
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    // Appearance
    public string ThemeId { get; set; } = "black";
    public string Shape { get; set; } = "notch";          // "notch" hangs from the edge, "island" floats under it
    public string BarStyle { get; set; } = "";            // "" = the theme's own; wave | pixels | comet | shape | simple | hearts
    public string Visualizer { get; set; } = "pixels";    // pixels | bars
    public bool AlbumBackground { get; set; } = true;
    public string CoverMotion { get; set; } = "alive";
    public string MusicBackground { get; set; } = "flow";  // flow (the cover's colours flowing) | album (its streaks) | plain   // still | alive | beat | vinyl: how the album cover moves
    public string PillClockStyle { get; set; } = "editorial"; // the clock face, shared by the pill and the Clock tab: editorial | flip | words | roll | poster

    // Geometry (DIPs)
    public double PillWidth { get; set; } = 212;
    public double PillHeight { get; set; } = 36;
    public double CardWidth { get; set; } = 400;
    public double CornerFlare { get; set; } = 10;
    public int TopOffset { get; set; } = 6;

    // Behaviour
    public int OpenDelayMs { get; set; } = 150;
    public int CloseDelayMs { get; set; } = 380;
    public int AnimationSpeedPct { get; set; } = 100;
    public bool HideUntilHover { get; set; }
    public bool HideInFullscreen { get; set; } = true;
    public bool ShowClock { get; set; } = true;
    public bool Clock24h { get; set; }
    public bool LaunchAtStartup { get; set; }
    public bool MicMuteHotkey { get; set; } = true;
    public string ToggleKey { get; set; } = "alt-x";           // show or hide the island: alt-x, ctrl-alt-n
    public bool MoreHotkeys { get; set; } = true;             // see IslandWindow.MoreKeys
    public string LastPanel { get; set; } = "music";

    // Live features
    public bool LiveDownloads { get; set; } = true;     // a download in Downloads shows in the pill
    public bool CallTimer { get; set; } = true;         // an app using the mic shows "On a call" with a timer
    public bool GameStrip { get; set; } = true;         // CPU, GPU and memory over a game
    public string GameStripAt { get; set; } = "right";  // left, middle, right
    public bool ChargingAnimation { get; set; } = true;
    public bool SmartPeeks { get; set; } = true;        // codes, colours, addresses, emails in the clipboard
    public bool IdleMode { get; set; } = true;
    public int IdleMinutes { get; set; } = 3;
    public bool Lyrics { get; set; } = true;                  // synced lyrics in the pill (looked up on lrclib.net)
    public string LyricStyle { get; set; } = "classic";      // how the sung line is drawn (LyricsView.Looks)
    public bool RealVisualizer { get; set; } = true;    // the pill's visualizer follows the actual sound
    public int FocusMinutes { get; set; } = 25;
    public bool BatteryPeeks { get; set; } = true;            // on battery, low battery, fully charged
    public bool CalendarPeeks { get; set; } = true;           // a countdown before events, from the Windows calendar and links
    public int CalendarLead { get; set; } = 10;               // minutes before an event the countdown starts
    public List<string> CalendarLinks { get; set; } = new();  // .ics addresses (e.g. Google Calendar's secret iCal address)
    public bool LocalSend { get; set; } = true;               // send files to phones nearby with LocalSend

    // The pixel cat
    public bool Notifications { get; set; } = true;            // mirror Windows notifications on the island
    public bool SystemHud { get; set; } = true;               // volume and brightness bar in the pill
    public bool SettingsNarrow { get; set; }                  // the settings window's sidebar is folded to icons
    public string PowerMode { get; set; } = "";               // CX2's mode: performance | balanced; empty: picked from the PC's memory at first start
    public string CustomImage { get; set; } = "";             // the Custom surface: an image, or a gradient of two colours
    public string CustomColor1 { get; set; } = "#2A1B4D";
    public string CustomColor2 { get; set; } = "#0E3C5C";
    public int CustomDim { get; set; } = 35;
    public int CustomBlur { get; set; }
    public bool Weather { get; set; } = true;                 // weather tab, rain warnings (Open-Meteo)
    public string WeatherCity { get; set; } = "";             // empty: Windows' location
    public bool WeatherFahrenheit { get; set; }
    public bool HideWindowsOsd { get; set; } = true;          // hide Windows 10's own volume pop-up meanwhile
    public bool LockPeeks { get; set; } = true;               // Caps Lock / Num Lock
    public bool NetworkPeeks { get; set; } = true;            // Wi-Fi joined / offline
    public bool DevicePeeks { get; set; } = true;             // Bluetooth devices, USB drives
    public bool ScreenshotPeeks { get; set; } = true;         // a thumbnail after a screenshot
    public bool NotificationsPrivate { get; set; }             // show who, but not the message
    public List<string> NotificationsMuted { get; set; } = new();
    public bool Companion { get; set; } = true;
    public int PetXp { get; set; }                            // the companion game: XP (level), happiness, hat
    public double PetHappy { get; set; } = 70;
    public DateTime PetFedAt { get; set; } = DateTime.Now;
    public string PetDay { get; set; } = "";
    public int PetPetsToday { get; set; }
    public string PetHat { get; set; } = "";
    public string CompanionSpecies { get; set; } = "cat";     // which companion lives on the island
    public string CompanionSkin { get; set; } = "natural";    // its coat
    public string CompanionOutfit { get; set; } = "none";
    public bool CompanionDance { get; set; } = true;
    public bool ChatOn { get; set; } = true;                  // the Chat tab (needs the user's own Gemini key)
    public string ChatKey { get; set; } = "";                 // the Gemini key, encrypted with DPAPI (Secret)
    public string ChatModel { get; set; } = "";               // the Gemini model picked for the key
    public bool ChatContext { get; set; }                     // tell it what kind of app you're in (never titles)
    public string ChatCurrency { get; set; } = "";            // prices in this currency (ISO code); empty: Windows' region
    public string CompanionName { get; set; } = "";          // its name, for its bubbles and level-ups
    public string YourName { get; set; } = "";               // what it calls you
    public string PetSnackDay { get; set; } = "";
    public int PetSnacksToday { get; set; }
    public int PetPlayToday { get; set; }
    public string ChatUsageDay { get; set; } = "";           // Gemini use today (Google's day: Pacific time)
    public int ChatRequestsToday { get; set; }
    public long ChatTokensToday { get; set; }
    public bool ChatLimitHit { get; set; }                    // Google said "too many" today
    public bool CompanionOnBar { get; set; }                  // it jumped down to the taskbar (3 quick clicks), see BarPet
    public string CursorSkin { get; set; } = "";              // "" (Windows' own) | soft | sharp | neon | sword, see CursorSkins
    public int CursorSize { get; set; } = 100;                // percent of the normal pointer size
    public string SeenNotes { get; set; } = "";                // the "what's new" notes last shown, see WhatsNewForm
    // Taskbar studio (see TaskbarStyler)
    public string TaskbarStyle { get; set; } = "default";     // default | clear | blur | acrylic | color | frosted | liquid | prism
    public string TaskbarColor { get; set; } = "custom";      // custom | theme | album | aurora
    public string TaskbarTint { get; set; } = "#7C5CFF";
    public int TaskbarTintPct { get; set; } = 35;
    public bool TaskbarPulse { get; set; }
    public bool TaskbarSolidMaximized { get; set; } = true;
    public string TaskbarShape { get; set; } = "full";        // full | rounded | floating | dock | bubbles
    public bool TaskbarCenter { get; set; }
    public string TaskbarEase { get; set; } = "bouncy";      // smooth | snappy | bouncy | elastic
    public List<string> TaskbarHidden { get; set; } = new();
    // cacad's own taskbar (see CacadDock)
    public bool TaskbarDock { get; set; }
    public int DockIconSize { get; set; } = 30;               // DIPs (Windows draws 24)
    public string DockType { get; set; } = "bubbles";         // bubbles | mac | capsule | ghost | side | liquid | arc | orb | command | board | halftone | dotfield | paper | modules
    public string DockHover { get; set; } = "flow";           // flow | jelly
    public bool DockPeek { get; set; }                        // hides itself until the cursor reaches the bottom
    public List<string>? DockPins { get; set; }               // null: take the Windows taskbar's pins the first time
    public int DockPid { get; set; }                          // the cacad that has the Windows taskbar hidden right now
    public int DockSavedState { get; set; } = -1;             // the Windows taskbar's own auto-hide setting, to give back // taskbar pieces Bubbles hid, so they come back even after a crash
    public string CompanionStyle { get; set; } = "pixel";     // its art style: pixel, toon, cute, real, sketch
    public string Updates { get; set; } = "auto";            // auto | notify | off (GitHub Releases)
    public bool CompanionTyping { get; set; } = true;          // count key presses (typing reactions, "meow")
    public List<string> CompanionOff { get; set; } = new();     // reaction groups turned off
    public string Birthday { get; set; } = "";                  // "MM-dd"
    public string FocusDay { get; set; } = "";
    public int FocusToday { get; set; }

    // Content
    public List<string> WorldClocks { get; set; } = new() { "Tokyo Standard Time" };
    public List<TodoItem> Todos { get; set; } = new();          // from before 1.3.5: moved into Notes at start, see IslandWindow
    public bool ScreenTime { get; set; } = true;                // count the time each app is in front, see ScreenTime
    public Dictionary<string, int> AppLimits { get; set; } = new();   // app (its ScreenTime key) → minutes a day
    public List<PinnedApp> LauncherApps { get; set; } = new();
    public List<string> Shelf { get; set; } = new();

    // CACAD_DATA: another folder for everything cacad keeps, so a test never touches the real one.
    private static readonly string? OtherDir = Environment.GetEnvironmentVariable("CACAD_DATA");
    private static string Dir => OtherDir is { Length: > 0 } d ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "cacad");
    public static string DataDir { get { Directory.CreateDirectory(Dir); return Dir; } }
    private static string FilePath => Path.Combine(Dir, "settings.json");

    public static SettingsStore Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<SettingsStore>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { /* corrupt → defaults */ }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOpts));
        }
        catch { /* non-fatal */ }
    }
}
