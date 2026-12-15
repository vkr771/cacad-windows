using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cacad;

/// <summary>Opening things on the PC for you: an app, a folder, a website, a web search (in the browser you name) or a
/// page of Windows Settings. It only ever opens things; it never types, clicks, deletes or runs commands.</summary>
internal static partial class ChatTools
{
    /// <summary>The tools that do something (rather than look something up).</summary>
    public static readonly string[] Actions =
        { "open_app", "open_folder", "play_video", "web_search", "open_website", "open_settings", "set_reminder", "add_note", "start_focus", "music" };

    private static JsonArray PcDeclarations()
    {
        static JsonObject Str(string d) => new() { ["type"] = "STRING", ["description"] = d };
        static JsonObject Fn(string name, string desc, JsonObject props, params string[] required) => new()
        {
            ["name"] = name,
            ["description"] = desc,
            ["parameters"] = new JsonObject { ["type"] = "OBJECT", ["properties"] = props, ["required"] = new JsonArray(required.Select(r => (JsonNode)r!).ToArray()) },
        };
        return new JsonArray
        {
            Fn("open_app", "Opens an app on the user's PC (File Explorer, Edge, Chrome, Notepad, Calculator, Spotify, Word, VS Code, Task Manager… any installed app).",
                new JsonObject { ["name"] = Str("the app, e.g. 'file explorer', 'edge', 'spotify'") }, "name"),
            Fn("open_folder", "Opens a folder in File Explorer: Downloads, Documents, Desktop, Pictures, Music, Videos, This PC, Recycle Bin, or a full path.",
                new JsonObject { ["folder"] = Str("e.g. 'downloads' or 'C:\\\\Projects'") }, "folder"),
            Fn("web_search", "Searches the web in the user's browser: Google by default, or a site (youtube, amazon, flipkart, maps, wikipedia, images, news, github, reddit, bing).",
                new JsonObject
                {
                    ["query"] = Str("what to search for, e.g. 'ear pods'"),
                    ["site"] = Str("optional: where to search; empty for Google"),
                    ["browser"] = Str("optional: edge, chrome, firefox, brave or opera; empty for the default browser"),
                }, "query"),
            Fn("play_video", "Plays a song or video on YouTube: opens the best match straight away, so it starts playing. Use it for 'play …' and for 'play it' after a YouTube search (same query and browser).",
                new JsonObject
                {
                    ["query"] = Str("the song or video, e.g. 'kanye west flashing lights'"),
                    ["browser"] = Str("optional: edge, chrome, firefox, brave or opera; empty for the default browser"),
                }, "query"),
            Fn("open_website", "Opens a website in the user's browser.",
                new JsonObject
                {
                    ["url"] = Str("the address, e.g. youtube.com or https://github.com"),
                    ["browser"] = Str("optional: edge, chrome, firefox, brave or opera; empty for the default browser"),
                }, "url"),
            Fn("open_settings", "Opens a page of Windows Settings.",
                new JsonObject { ["page"] = Str("wifi, bluetooth, display, sound, battery, wallpaper, themes, apps, storage, updates, notifications, mouse, keyboard, privacy, network, or empty for the home page") }),
        };
    }

    // ---------- starting things ----------

    /// <summary>Starts a program or opens a document, folder or link through the shell, without waiting for it.</summary>
    private static bool Launch(string file, string? args = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo(file) { Arguments = args ?? "", UseShellExecute = true })?.Dispose();
            return true;
        }
        catch { return false; }
    }

    // ---------- apps ----------

    /// <summary>Apps people ask for by everyday names, and what starts them.</summary>
    private static readonly (string[] Names, string Title, string File, string? Args)[] KnownApps =
    {
        (new[] { "file explorer", "explorer", "files", "file manager", "my computer", "this pc" }, "File Explorer", "explorer.exe", null),
        (new[] { "edge", "microsoft edge", "browser" }, "Microsoft Edge", "msedge", null),
        (new[] { "chrome", "google chrome" }, "Google Chrome", "chrome", null),
        (new[] { "firefox", "mozilla firefox" }, "Firefox", "firefox", null),
        (new[] { "brave" }, "Brave", "brave", null),
        (new[] { "notepad" }, "Notepad", "notepad.exe", null),
        (new[] { "calculator", "calc" }, "Calculator", "calc.exe", null),
        (new[] { "paint", "ms paint" }, "Paint", "mspaint.exe", null),
        (new[] { "task manager", "taskmgr" }, "Task Manager", "taskmgr.exe", null),
        (new[] { "command prompt", "cmd" }, "Command Prompt", "cmd.exe", null),
        (new[] { "powershell" }, "PowerShell", "powershell.exe", null),
        (new[] { "terminal", "windows terminal" }, "Terminal", "wt.exe", null),
        (new[] { "control panel" }, "Control Panel", "control.exe", null),
        (new[] { "snipping tool", "snip", "screenshot tool" }, "Snipping Tool", "ms-screenclip:", null),
        (new[] { "settings", "windows settings" }, "Settings", "ms-settings:", null),
        (new[] { "camera" }, "Camera", "microsoft.windows.camera:", null),
        (new[] { "store", "microsoft store" }, "Microsoft Store", "ms-windows-store:", null),
        (new[] { "mail", "outlook mail" }, "Mail", "outlookmail:", null),
        (new[] { "calendar" }, "Calendar", "outlookcal:", null),
        (new[] { "clock", "alarms" }, "Clock", "ms-clock:", null),
        (new[] { "photos" }, "Photos", "ms-photos:", null),
        (new[] { "spotify" }, "Spotify", "spotify:", null),
        (new[] { "whatsapp" }, "WhatsApp", "whatsapp:", null),
        (new[] { "word", "ms word", "microsoft word" }, "Word", "winword", null),
        (new[] { "excel", "microsoft excel" }, "Excel", "excel", null),
        (new[] { "powerpoint", "ppt" }, "PowerPoint", "powerpnt", null),
        (new[] { "vs code", "vscode", "visual studio code", "code" }, "VS Code", "code", null),
    };

    private static (JsonObject, ChatCard?) OpenApp(string name)
    {
        string want = Regex.Replace(name.Trim().ToLowerInvariant(), @"^(the|my)\s+|\s+(app|application)$", "");
        if (want.Length == 0) return (Error("which app?"), null);

        foreach (var k in KnownApps)
            if (k.Names.Contains(want))
            {
                // Known by name; if it isn't on the PC (Word, Spotify…) fall through to the Start menu search.
                if (Launch(k.File, k.Args)) return Opened("layout-grid", k.Title);
                break;
            }

        // Anything installed: the Start menu's shortcuts, best match first.
        if (StartMenuApp(want) is { } hit && Launch(hit.Path)) return Opened("layout-grid", hit.Title);
        // Store apps (Spotify, WhatsApp, Netflix…) live only in the Apps folder.
        if (StoreApp(want) is { } app && Launch("explorer.exe", $"\"shell:AppsFolder\\{app.Id}\"")) return Opened("layout-grid", app.Title);
        return (Error($"couldn't find an app called '{name}' on this PC"), null);
    }

    /// <summary>The Start menu shortcut whose name fits best: the exact name, then one starting with it, then one
    /// containing it (the shortest such name, so "word" finds "Word", not "WordPad Help").</summary>
    private static (string Title, string Path)? StartMenuApp(string want)
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        };
        var all = new List<(string Title, string Path)>();
        foreach (var r in roots)
        {
            if (!Directory.Exists(r)) continue;
            try
            {
                foreach (var f in Directory.EnumerateFiles(r, "*.*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext is ".lnk" or ".url" or ".appref-ms") all.Add((Path.GetFileNameWithoutExtension(f), f));
                }
            }
            catch { }
        }
        // Leave out uninstallers, help files and readmes.
        all.RemoveAll(a => Regex.IsMatch(a.Title, @"uninstall|readme|help|documentation|release notes|website", RegexOptions.IgnoreCase));
        string L(string s) => s.ToLowerInvariant();
        var pick = all.Where(a => L(a.Title) == want)
            .Concat(all.Where(a => Regex.IsMatch(L(a.Title), $@"^{Regex.Escape(want)}\b")).OrderBy(a => a.Title.Length))
            .Concat(all.Where(a => Regex.IsMatch(L(a.Title), $@"\b{Regex.Escape(want)}\b")).OrderBy(a => a.Title.Length))
            .FirstOrDefault();
        return pick.Path == null ? null : pick;
    }

    /// <summary>An app in Windows' Apps folder (every installed app, Store ones included) whose name starts with or
    /// has the words asked for: its name and app id.</summary>
    private static (string Title, string Id)? StoreApp(string want)
    {
        var list = new List<(string Title, string Id)>();
        var t = new Thread(() =>
        {
            try
            {
                var type = Type.GetTypeFromProgID("Shell.Application");
                if (type == null) return;
                dynamic shell = Activator.CreateInstance(type)!;
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic item in folder.Items())
                {
                    string n = item.Name, id = item.Path;
                    if (!string.IsNullOrEmpty(n) && !string.IsNullOrEmpty(id)) list.Add((n, id));
                }
            }
            catch { }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        t.Join(4000);
        list.RemoveAll(a => Regex.IsMatch(a.Title, @"uninstall|readme|help|documentation", RegexOptions.IgnoreCase));
        string L(string s) => s.ToLowerInvariant();
        var pick = list.Where(a => L(a.Title) == want)
            .Concat(list.Where(a => Regex.IsMatch(L(a.Title), $@"^{Regex.Escape(want)}\b")).OrderBy(a => a.Title.Length))
            .Concat(list.Where(a => Regex.IsMatch(L(a.Title), $@"\b{Regex.Escape(want)}\b")).OrderBy(a => a.Title.Length))
            .FirstOrDefault();
        return pick.Id == null ? null : pick;
    }

    // ---------- folders ----------

    private static (JsonObject, ChatCard?) OpenFolder(string folder)
    {
        string f = folder.Trim().Trim('"');
        string key = Regex.Replace(f.ToLowerInvariant(), @"^(the|my)\s+|\s+folder$", "");
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        (string Title, string Target)? place = key switch
        {
            "downloads" or "download" => ("Downloads", Path.Combine(user, "Downloads")),
            "documents" or "docs" or "my documents" => ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            "desktop" => ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            "pictures" or "photos" or "images" => ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
            "screenshots" => ("Screenshots", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots")),
            "music" => ("Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)),
            "videos" => ("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
            "home" or "user" => ("Your folder", user),
            "this pc" or "my computer" or "computer" or "drives" => ("This PC", "shell:MyComputerFolder"),
            "recycle bin" or "bin" or "trash" => ("Recycle Bin", "shell:RecycleBinFolder"),
            "apps" or "programs" => ("Apps", "shell:AppsFolder"),
            _ => null,
        };
        if (place is { } p)
        {
            if (!p.Target.StartsWith("shell:") && !Directory.Exists(p.Target)) return (Error($"there's no {p.Title} folder"), null);
            return Launch("explorer.exe", $"\"{p.Target}\"") ? Opened("folder-open", p.Title) : (Error("couldn't open it"), null);
        }
        // A drive ("D drive", "D:") or a full path that exists.
        if (Regex.Match(f, @"^([a-z])(:|\s*drive)?\\?$", RegexOptions.IgnoreCase) is { Success: true } d) f = d.Groups[1].Value.ToUpperInvariant() + ":\\";
        f = Environment.ExpandEnvironmentVariables(f);
        if (Path.IsPathFullyQualified(f) && Directory.Exists(f))
            return Launch("explorer.exe", $"\"{f}\"") ? Opened("folder-open", f) : (Error("couldn't open it"), null);
        return (Error($"couldn't find the folder '{folder}'"), null);
    }

    // ---------- the web ----------

    private static string? BrowserExe(string browser) => browser.Trim().ToLowerInvariant() switch
    {
        "" or "default" or "my browser" => null,
        var b when b.Contains("edge") => "msedge",
        var b when b.Contains("chrome") => "chrome",
        var b when b.Contains("firefox") => "firefox",
        var b when b.Contains("brave") => "brave",
        var b when b.Contains("opera") => "opera",
        _ => null,
    };

    /// <summary>Opens a web address in the browser asked for (or the default one); only http and https.</summary>
    private static bool OpenUrl(string url, string browser)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return false;
        var exe = BrowserExe(browser);
        if (exe != null && Launch(exe, $"\"{u.AbsoluteUri}\"")) return true;
        return Launch(u.AbsoluteUri);
    }

    private static string BrowserName(string browser) => BrowserExe(browser) switch
    {
        "msedge" => "Edge",
        "chrome" => "Chrome",
        "firefox" => "Firefox",
        "brave" => "Brave",
        "opera" => "Opera",
        _ => DefaultBrowser() ?? "your browser",
    };

    private static (JsonObject, ChatCard?) WebSearch(string query, string site, string browser)
    {
        query = query.Trim();
        if (query.Length == 0) return (Error("search for what?"), null);
        string q = Uri.EscapeDataString(query);
        var (where, url) = site.Trim().ToLowerInvariant() switch
        {
            var s when s.Contains("youtube") => ("YouTube", $"https://www.youtube.com/results?search_query={q}"),
            var s when s.Contains("amazon") => ("Amazon", $"https://www.amazon.{AmazonDomain()}/s?k={q}"),
            var s when s.Contains("flipkart") => ("Flipkart", $"https://www.flipkart.com/search?q={q}"),
            var s when s.Contains("map") => ("Google Maps", $"https://www.google.com/maps/search/{q}"),
            var s when s.Contains("wiki") => ("Wikipedia", $"https://en.wikipedia.org/w/index.php?search={q}"),
            var s when s.Contains("image") || s.Contains("picture") => ("Google Images", $"https://www.google.com/search?tbm=isch&q={q}"),
            var s when s.Contains("news") => ("Google News", $"https://news.google.com/search?q={q}"),
            var s when s.Contains("github") => ("GitHub", $"https://github.com/search?q={q}"),
            var s when s.Contains("reddit") => ("Reddit", $"https://www.reddit.com/search/?q={q}"),
            var s when s.Contains("bing") => ("Bing", $"https://www.bing.com/search?q={q}"),
            var s when s.Contains("shop") => ("Google Shopping", $"https://www.google.com/search?tbm=shop&q={q}"),
            _ => ("Google", $"https://www.google.com/search?q={q}"),
        };
        if (!OpenUrl(url, browser)) return (Error("couldn't open the browser"), null);
        return (new JsonObject { ["ok"] = true, ["opened"] = $"{where} in {BrowserName(browser)}" },
            new ChatCard
            {
                Type = "search", Icon = "search", Source = where, Title = query, Note = BrowserName(browser), Link = url,
                Image = SiteLogo(new Uri(url).Host), Logo = true,
            });
    }

    /// <summary>The top YouTube result for a search, opened on its own page so it plays.</summary>
    private static async Task<(JsonObject, ChatCard?)> PlayVideo(string query, string browser, CancellationToken ct)
    {
        query = query.Trim();
        if (query.Length == 0) return (Error("play what?"), null);
        string? id = null, title = null, channel = null, length = null, views = null;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.youtube.com/results?search_query={Uri.EscapeDataString(query)}");
            req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
            req.Headers.TryAddWithoutValidation("Accept-Language", "en");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));
            using var res = await Http.SendAsync(req, cts.Token);
            string html = await res.Content.ReadAsStringAsync(cts.Token);
            // The first real video (not a channel or a playlist): its id, and its title nearby.
            var m = Regex.Match(html, @"""videoRenderer"":\{""videoId"":""([A-Za-z0-9_-]{11})"".{0,1500}?""title"":\{""runs"":\[\{""text"":""((?:[^""\\]|\\.)*)""", RegexOptions.Singleline);
            if (m.Success)
            {
                id = m.Groups[1].Value;
                title = Regex.Unescape(m.Groups[2].Value);
                // Its channel, length and views, from the same entry.
                string near = html.Substring(m.Index, Math.Min(9000, html.Length - m.Index));
                int next = near.IndexOf("\"videoRenderer\"", 20, StringComparison.Ordinal);
                if (next > 0) near = near[..next];
                string? Find(string pattern) => Regex.Match(near, pattern) is { Success: true } x ? Regex.Unescape(x.Groups[1].Value) : null;
                channel = Find(@"""ownerText"":\{""runs"":\[\{""text"":""((?:[^""\\]|\\.)*)""");
                length = Find(@"""lengthText"":\{.*?""simpleText"":""([0-9:]+)""");
                views = Find(@"""viewCountText"":\{""simpleText"":""((?:[^""\\]|\\.)*)""");
            }
            else if (Regex.Match(html, @"""videoId"":""([A-Za-z0-9_-]{11})""") is { Success: true } m2) id = m2.Groups[1].Value;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { }
        if (id == null)
        {
            // Couldn't read the results: the search page, then.
            OpenUrl($"https://www.youtube.com/results?search_query={Uri.EscapeDataString(query)}", browser);
            return (new JsonObject { ["ok"] = true, ["opened"] = "YouTube search results; the user picks the video" }, Done("search", "Searching YouTube", $"“{query}” · {BrowserName(browser)}"));
        }
        if (!OpenUrl($"https://www.youtube.com/watch?v={id}", browser)) return (Error("couldn't open the browser"), null);
        string watch = $"https://www.youtube.com/watch?v={id}";
        return (new JsonObject { ["ok"] = true, ["playing"] = title ?? query, ["channel"] = channel },
            new ChatCard
            {
                Type = "video", Icon = "play", Source = "YouTube", Title = title ?? query, Unit = channel,
                Value = length, Text = ShortViews(views), Note = BrowserName(browser), Link = watch,
                Image = $"https://i.ytimg.com/vi/{id}/maxresdefault.jpg|https://i.ytimg.com/vi/{id}/mqdefault.jpg",
            });
    }

    /// <summary>"1,234,567 views" → "1.2M views".</summary>
    private static string? ShortViews(string? views)
    {
        if (views == null) return null;
        var digits = Regex.Replace(views, @"[^0-9]", "");
        if (!long.TryParse(digits, out long n) || digits.Length == 0) return views;
        string s = n >= 1_000_000_000 ? $"{n / 1e9:0.#}B" : n >= 1_000_000 ? $"{n / 1e6:0.#}M" : n >= 1_000 ? $"{n / 1e3:0.#}K" : n.ToString();
        return s + " views";
    }

    /// <summary>Amazon's site for the user's country (amazon.in in India, .co.uk in Britain…), else .com.</summary>
    private static string AmazonDomain() => Country switch
    {
        "IN" => "in", "GB" => "co.uk", "DE" => "de", "FR" => "fr", "IT" => "it", "ES" => "es", "JP" => "co.jp",
        "CA" => "ca", "AU" => "com.au", "MX" => "com.mx", "BR" => "com.br", "NL" => "nl", "AE" => "ae", "SG" => "sg",
        _ => "com",
    };

    private static (JsonObject, ChatCard?) OpenWebsite(string url, string browser)
    {
        url = url.Trim();
        if (url.Length == 0) return (Error("which website?"), null);
        if (!Regex.IsMatch(url, @"^https?://", RegexOptions.IgnoreCase))
        {
            // "youtube" → youtube.com
            if (!url.Contains('.')) url += ".com";
            url = "https://" + url;
        }
        if (!OpenUrl(url, browser)) return (Error("that isn't a web address I can open"), null);
        var host = new Uri(url).Host.Replace("www.", "");
        return (new JsonObject { ["ok"] = true, ["opened"] = host },
            new ChatCard
            {
                Type = "search", Icon = "globe", Source = "Website", Title = host, Note = BrowserName(browser), Link = url,
                Image = SiteLogo(host), Logo = true,
            });
    }

    /// <summary>A site's own icon, big (Google's favicon service; no key).</summary>
    private static string SiteLogo(string host) =>
        $"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(host)}&sz=128";

    /// <summary>The PC's default browser, by name ("Edge", "Chrome"…), or null.</summary>
    private static string? DefaultBrowser()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            string id = (k?.GetValue("ProgId") as string ?? "").ToLowerInvariant();
            return id switch
            {
                var s when s.Contains("msedge") => "Edge",
                var s when s.Contains("chrome") => "Chrome",
                var s when s.Contains("firefox") => "Firefox",
                var s when s.Contains("brave") => "Brave",
                var s when s.Contains("opera") => "Opera",
                _ => null,
            };
        }
        catch { return null; }
    }

    /// <summary>Several things done for one message: one card that lists them all.</summary>
    public static ChatCard Together(IReadOnlyList<ChatCard> done) => new()
    {
        Type = "tasks", Icon = "circle-check", Title = "Done for you",
        Items = done.Select(d => d.Type switch
        {
            "video" => new CardItem(d.Title, $"Playing on YouTube · {d.Note}", "play", Image: d.Image, Link: d.Link),
            "search" when d.Source == "Website" => new CardItem($"Opened {d.Title}", $"In {d.Note}", "globe", Image: d.Image, Link: d.Link),
            "search" => new CardItem($"“{d.Title}”", $"Searched {d.Source} · {d.Note}", "search", Image: d.Image, Link: d.Link),
            _ => new CardItem(d.Title, d.Text, d.Icon),
        }).ToList(),
    };

    // ---------- Windows Settings ----------

    private static (JsonObject, ChatCard?) OpenSettings(string page)
    {
        var (title, uri) = page.Trim().ToLowerInvariant() switch
        {
            var p when p.Contains("wi-fi") || p.Contains("wifi") => ("Wi-Fi", "ms-settings:network-wifi"),
            var p when p.Contains("bluetooth") => ("Bluetooth", "ms-settings:bluetooth"),
            var p when p.Contains("display") || p.Contains("screen") || p.Contains("brightness") => ("Display", "ms-settings:display"),
            var p when p.Contains("sound") || p.Contains("audio") => ("Sound", "ms-settings:sound"),
            var p when p.Contains("battery") || p.Contains("power") => ("Power & battery", "ms-settings:batterysaver"),
            var p when p.Contains("wallpaper") || p.Contains("background") => ("Background", "ms-settings:personalization-background"),
            var p when p.Contains("theme") || p.Contains("dark") || p.Contains("color") => ("Colours", "ms-settings:personalization-colors"),
            var p when p.Contains("storage") || p.Contains("disk") => ("Storage", "ms-settings:storagesense"),
            var p when p.Contains("update") => ("Windows Update", "ms-settings:windowsupdate"),
            var p when p.Contains("notification") => ("Notifications", "ms-settings:notifications"),
            var p when p.Contains("mouse") => ("Mouse", "ms-settings:mousetouchpad"),
            var p when p.Contains("touchpad") => ("Touchpad", "ms-settings:devices-touchpad"),
            var p when p.Contains("keyboard") || p.Contains("typing") => ("Typing", "ms-settings:typing"),
            var p when p.Contains("privacy") => ("Privacy", "ms-settings:privacy"),
            var p when p.Contains("network") || p.Contains("internet") => ("Network", "ms-settings:network"),
            var p when p.Contains("app") => ("Apps", "ms-settings:appsfeatures"),
            var p when p.Contains("startup") => ("Startup apps", "ms-settings:startupapps"),
            var p when p.Contains("default") => ("Default apps", "ms-settings:defaultapps"),
            var p when p.Contains("printer") => ("Printers", "ms-settings:printers"),
            var p when p.Contains("language") => ("Language", "ms-settings:regionlanguage"),
            var p when p.Contains("time") || p.Contains("date") => ("Date & time", "ms-settings:dateandtime"),
            var p when p.Contains("account") => ("Accounts", "ms-settings:yourinfo"),
            var p when p.Contains("about") || p.Contains("system info") => ("About", "ms-settings:about"),
            _ => ("Settings", "ms-settings:"),
        };
        return Launch(uri) ? Opened("settings", title == "Settings" ? "Settings" : $"{title} settings") : (Error("couldn't open Settings"), null);
    }

    /// <summary>Whether a card is for something done (rather than something looked up).</summary>
    public static bool IsDone(ChatCard k) => k.Type is "done" or "video" or "search";

    private static (JsonObject, ChatCard?) Opened(string icon, string what) =>
        (new JsonObject { ["ok"] = true, ["opened"] = what }, Done(icon, $"Opened {what}", "On your PC"));
}
