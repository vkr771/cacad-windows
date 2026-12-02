using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cacad;

/// <summary>A phone (or PC) on the same network running LocalSend (localsend.org).</summary>
public sealed record LocalSendDevice(string Alias, string Ip, int Port, bool Https, string Model, string Type, string Fingerprint);

/// <summary>Sends files to phones nearby with LocalSend's open protocol (v2), so dropping a file on the island can
/// send it straight to your phone, the way AirDrop does. Nothing goes through the internet: devices are found on the
/// local network (a multicast hello, LocalSend's own favourites, then a quick look round the local subnet), and files
/// go straight to the phone, which asks you to accept them (unless you've set it to accept automatically).
///
/// LocalSend's HTTPS uses self-signed certificates whose SHA-256 is the device's fingerprint; cacad checks the
/// certificate it is given matches the fingerprint the device announced.</summary>
public sealed class LocalSend
{
    public static LocalSend Instance { get; } = new();

    private const int Port = 53317;
    private static readonly IPAddress Group = IPAddress.Parse("224.0.0.167");

    // cacad's own certificate: newer LocalSend versions ask the sender for one (TLS "certificate required") and know
    // it by its SHA-256, which is the fingerprint cacad announces. Made once and kept, so phones see the same sender.
    private readonly X509Certificate2? _cert = OwnCertificate();
    private readonly string _fingerprint;
    private readonly Dictionary<string, LocalSendDevice> _found = new();
    private readonly Dictionary<string, string> _seenCerts = new();       // host -> SHA-256 of the certificate it showed
    private readonly Dictionary<string, string> _expectCerts = new();     // host -> fingerprint it must show
    private readonly HttpClient _http;
    private DateTime _searchedAt = DateTime.MinValue;
    private Task? _search;

    public event Action? Changed;
    public bool Searching => _search is { IsCompleted: false };
    public IReadOnlyList<LocalSendDevice> Devices { get { lock (_found) return _found.Values.OrderBy(d => d.Alias).ToList(); } }

    private static bool IncludeSelf => Environment.GetEnvironmentVariable("CACAD_LOCALSEND_SELF") != null;

    private LocalSend()
    {
        _fingerprint = _cert != null ? Convert.ToHexString(SHA256.HashData(_cert.RawData)) : Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(2) };
        if (_cert != null)
        {
            handler.SslOptions.ClientCertificates = new X509CertificateCollection { _cert };
            handler.SslOptions.LocalCertificateSelectionCallback = (_, _, _, _, _) => _cert;
        }
        handler.SslOptions.RemoteCertificateValidationCallback = (sender, cert, _, _) =>
        {
            if (cert == null) return false;
            string host = sender is System.Net.Security.SslStream s ? s.TargetHostName : "";
            string hash = Convert.ToHexString(SHA256.HashData(cert.GetRawCertData()));
            lock (_seenCerts)
            {
                if (host.Length > 0) _seenCerts[host] = hash;
                // Sending: the certificate must be the one the device announced.
                if (_expectCerts.TryGetValue(host, out var want) && want.Length == 64) return want.Equals(hash, StringComparison.OrdinalIgnoreCase);
            }
            return true;   // looking around: checked against the fingerprint in its reply (see Info)
        };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>A self-signed certificate for LocalSend, kept in %AppData%\cacad\localsend.pfx (it only identifies this
    /// PC to your own devices).</summary>
    private static X509Certificate2? OwnCertificate()
    {
        try
        {
            string path = Path.Combine(SettingsStore.DataDir, "localsend.pfx");
            if (!File.Exists(path))
            {
                using var rsa = RSA.Create(2048);
                var req = new CertificateRequest("CN=cacad", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var made = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(10));
                File.WriteAllBytes(path, made.Export(X509ContentType.Pfx));
            }
            // Loaded from the file (not the in-memory one) so Windows' TLS can use its private key.
            return new X509Certificate2(File.ReadAllBytes(path), (string?)null, X509KeyStorageFlags.UserKeySet);
        }
        catch { return null; }
    }

    private static string Alias
    {
        get
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LocalSend", "settings.json");
                if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path))?["flutter.ls_alias"]?.GetValue<string>() is { Length: > 0 } a) return a;
            }
            catch { }
            return "cacad";
        }
    }

    private JsonObject Me(bool announce) => new()
    {
        ["alias"] = Alias,
        ["version"] = "2.1",
        ["deviceModel"] = "cacad",
        ["deviceType"] = "desktop",
        ["fingerprint"] = _fingerprint,
        ["port"] = Port,
        ["protocol"] = "https",
        ["download"] = false,
        ["announce"] = announce,
        ["announcement"] = announce,
    };

    // ---------- finding devices ----------

    /// <summary>Look for devices (again, if the last look is more than 20 seconds old). Returns when done.</summary>
    public Task Discover(bool force = false)
    {
        if (Searching) return _search!;
        if (!force && (DateTime.Now - _searchedAt).TotalSeconds < 20) return Task.CompletedTask;
        _searchedAt = DateTime.Now;
        _search = Task.Run(Search);
        return _search;
    }

    private async Task Search()
    {
        lock (_found) _found.Clear();
        Changed?.Invoke();
        var mine = OwnAddresses();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var listen = Multicast(mine, cts.Token);
        var favourites = Favourites(mine);
        await Task.WhenAll(favourites, Task.Delay(1600));
        // Nobody answered the hello: knock on each address in the local subnet (what LocalSend itself does).
        if (Devices.Count == 0) await Sweep(mine);
        try { await listen; } catch { }
        _searchedAt = DateTime.Now;
        Changed?.Invoke();
    }

    private void Add(LocalSendDevice d, HashSet<string> mine)
    {
        if (d.Fingerprint == _fingerprint) return;
        if (!IncludeSelf && mine.Contains(d.Ip)) return;
        bool added;
        lock (_found)
        {
            added = !_found.ContainsKey(d.Fingerprint);
            _found[d.Fingerprint] = d;
        }
        if (added) Changed?.Invoke();
    }

    private static HashSet<string> OwnAddresses()
    {
        var set = new HashSet<string>();
        foreach (var ni in Lan())
            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                if (ua.Address.AddressFamily == AddressFamily.InterNetwork) set.Add(ua.Address.ToString());
        return set;
    }

    private static IEnumerable<NetworkInterface> Lan() => NetworkInterface.GetAllNetworkInterfaces().Where(n =>
        n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
        && !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) && !n.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase));

    /// <summary>Say hello on LocalSend's multicast group and listen for devices saying who they are.</summary>
    private async Task Multicast(HashSet<string> mine, CancellationToken ct)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
        foreach (var ip in mine)
            try { udp.JoinMulticastGroup(Group, IPAddress.Parse(ip)); } catch { }
        byte[] hello = Encoding.UTF8.GetBytes(Me(true).ToJsonString());
        foreach (var ip in mine)
        {
            try
            {
                using var tx = new UdpClient(new IPEndPoint(IPAddress.Parse(ip), 0));
                tx.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
                await tx.SendAsync(hello, hello.Length, new IPEndPoint(Group, Port));
            }
            catch { }
        }
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try { r = await udp.ReceiveAsync(ct); } catch { break; }
            try
            {
                var j = JsonNode.Parse(r.Buffer)!.AsObject();
                string fp = j["fingerprint"]?.GetValue<string>() ?? "";
                if (fp.Length == 0 || fp == _fingerprint) continue;
                string ipText = r.RemoteEndPoint.Address.ToString();
                int port = j["port"]?.GetValue<int>() ?? Port;
                bool https = (j["protocol"]?.GetValue<string>() ?? "https") != "http";
                Add(new LocalSendDevice(j["alias"]?.GetValue<string>() ?? ipText, ipText, port, https,
                    j["deviceModel"]?.GetValue<string>() ?? "", j["deviceType"]?.GetValue<string>() ?? "mobile", fp), mine);
            }
            catch { }
        }
    }

    /// <summary>LocalSend's own favourites on this PC (its settings file), asked whether they're around.</summary>
    private async Task Favourites(HashSet<string> mine)
    {
        var ips = new List<(string ip, int port)>();
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LocalSend", "settings.json");
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path))?["flutter.ls_favorites"] is JsonArray favs)
                foreach (var f in favs)
                {
                    var o = f is JsonValue v && v.TryGetValue<string>(out var s) ? JsonNode.Parse(s) : f;
                    if (o?["ip"]?.GetValue<string>() is { } ip) ips.Add((ip, o["port"]?.GetValue<int>() ?? Port));
                }
        }
        catch { }
        // On a phone's hotspot the phone is the gateway: ask it too.
        foreach (var ni in Lan())
            foreach (var gw in ni.GetIPProperties().GatewayAddresses)
                if (gw.Address.AddressFamily == AddressFamily.InterNetwork) ips.Add((gw.Address.ToString(), Port));
        await Task.WhenAll(ips.Distinct().Select(x => Probe(x.ip, x.port, mine, 4000)));
    }

    /// <summary>Ask every address in each local /24 network (home networks) for its LocalSend info.</summary>
    private async Task Sweep(HashSet<string> mine)
    {
        var targets = new HashSet<string>();
        foreach (var ip in mine)
        {
            var b = IPAddress.Parse(ip).GetAddressBytes();
            bool home = b[0] == 192 && b[1] == 168 || b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31;
            if (!home) continue;
            for (int i = 1; i < 255; i++) targets.Add($"{b[0]}.{b[1]}.{b[2]}.{i}");
        }
        if (IncludeSelf) targets.UnionWith(mine);
        else targets.ExceptWith(mine);
        using var gate = new SemaphoreSlim(48);
        await Task.WhenAll(targets.Select(async ip =>
        {
            await gate.WaitAsync();
            try { await Probe(ip, Port, mine, 2500); } finally { gate.Release(); }
        }));
    }

    private async Task Probe(string ip, int port, HashSet<string> mine, int ms)
    {
        foreach (bool https in new[] { true, false })
        {
            try
            {
                using var cts = new CancellationTokenSource(ms);
                string url = $"{(https ? "https" : "http")}://{ip}:{port}/api/localsend/v2/info?fingerprint={_fingerprint}";
                using var res = await _http.GetAsync(url, cts.Token);
                if (!res.IsSuccessStatusCode) continue;
                var j = JsonNode.Parse(await res.Content.ReadAsStringAsync(cts.Token))!.AsObject();
                string fp = j["fingerprint"]?.GetValue<string>() ?? "";
                if (https)
                {
                    // The certificate it showed must be the one its fingerprint names.
                    string? seen;
                    lock (_seenCerts) _seenCerts.TryGetValue(ip, out seen);
                    if (seen == null || !seen.Equals(fp, StringComparison.OrdinalIgnoreCase)) { if (Debug) Log($"probe {ip}: certificate {seen} does not match fingerprint {fp}"); return; }
                }
                Add(new LocalSendDevice(j["alias"]?.GetValue<string>() ?? ip, ip, port, https,
                    j["deviceModel"]?.GetValue<string>() ?? "", j["deviceType"]?.GetValue<string>() ?? "mobile", fp), mine);
                return;
            }
            catch (Exception ex) { if (Debug) Log($"probe {ip} {(https ? "https" : "http")}: {ex.GetType().Name} {ex.Message} {ex.InnerException?.Message}"); }
        }
    }

    private static bool Debug => Environment.GetEnvironmentVariable("CACAD_LOCALSEND_DEBUG") != null;
    private static void Log(string s) { try { File.AppendAllText(Path.Combine(SettingsStore.DataDir, "localsend.log"), $"{DateTime.Now:HH:mm:ss.fff} {s}\r\n"); } catch { } }

    // ---------- sending ----------

    public enum Stage { Asking, Sending, Done, Declined, Busy, Failed, Cancelled }

    /// <summary>Send files (folders are sent with what's inside them). <paramref name="progress"/> gets the stage
    /// and the bytes sent so far of the total.</summary>
    public async Task<Stage> Send(LocalSendDevice to, IReadOnlyList<string> paths, Action<Stage, long, long> progress, CancellationToken ct)
    {
        var files = Expand(paths);
        Log($"send to {to.Ip}:{to.Port} {(to.Https ? "https" : "http")}: {files.Count} file(s) from {paths.Count} path(s)");
        if (files.Count == 0) return Stage.Failed;
        long total = files.Sum(f => f.size);
        lock (_seenCerts) _expectCerts[to.Ip] = to.Https ? to.Fingerprint : "";
        string root = $"{(to.Https ? "https" : "http")}://{to.Ip}:{to.Port}/api/localsend/v2";
        try
        {
            var meta = new JsonObject();
            for (int i = 0; i < files.Count; i++)
                meta[$"f{i}"] = new JsonObject
                {
                    ["id"] = $"f{i}",
                    ["fileName"] = files[i].name,
                    ["size"] = files[i].size,
                    ["fileType"] = Mime(files[i].path),
                };
            var body = new JsonObject { ["info"] = Me(false), ["files"] = meta };
            body["info"]!.AsObject().Remove("announce");
            body["info"]!.AsObject().Remove("announcement");
            progress(Stage.Asking, 0, total);
            // The phone shows "accept?" and the request waits for the answer.
            using var ask = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, ask.Token);
            using var res = await _http.PostAsync(root + "/prepare-upload", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), both.Token);
            if (res.StatusCode == HttpStatusCode.NoContent) { progress(Stage.Done, total, total); return Stage.Done; }
            if (res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) return Stage.Declined;
            if (res.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.TooManyRequests) return Stage.Busy;
            if (!res.IsSuccessStatusCode) { Log($"prepare-upload: {(int)res.StatusCode} {await res.Content.ReadAsStringAsync(ct)}"); return Stage.Failed; }
            var reply = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!.AsObject();
            string session = reply["sessionId"]?.GetValue<string>() ?? "";
            var tokens = reply["files"]?.AsObject();
            if (tokens == null) return Stage.Failed;

            long sent = 0;
            for (int i = 0; i < files.Count; i++)
            {
                string id = $"f{i}";
                if (tokens[id]?.GetValue<string>() is not { } token) { sent += files[i].size; continue; }   // the phone already has it
                await using var fs = File.OpenRead(files[i].path);
                long before = sent;
                var content = new ProgressContent(fs, files[i].size, n => progress(Stage.Sending, before + n, total));
                string url = $"{root}/upload?sessionId={Uri.EscapeDataString(session)}&fileId={id}&token={Uri.EscapeDataString(token)}";
                using var up = await _http.PostAsync(url, content, ct);
                if (!up.IsSuccessStatusCode) Log($"upload {id}: {(int)up.StatusCode} {await up.Content.ReadAsStringAsync(ct)}");
                if (!up.IsSuccessStatusCode) return up.StatusCode is HttpStatusCode.Forbidden ? Stage.Declined : Stage.Failed;
                sent += files[i].size;
            }
            progress(Stage.Done, total, total);
            return Stage.Done;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Stage.Cancelled;
        }
        catch (Exception ex) { Log($"send failed: {ex.GetType().Name} {ex.Message} {ex.InnerException?.Message}"); return Stage.Failed; }
    }

    private static List<(string path, string name, long size)> Expand(IReadOnlyList<string> paths)
    {
        var list = new List<(string, string, long)>();
        foreach (var p in paths)
        {
            try
            {
                if (File.Exists(p)) list.Add((p, Path.GetFileName(p), new FileInfo(p).Length));
                else if (Directory.Exists(p))
                {
                    string parent = Path.GetDirectoryName(p.TrimEnd('\\')) ?? p;
                    foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Take(500))
                        list.Add((f, Path.GetRelativePath(parent, f).Replace('\\', '/'), new FileInfo(f).Length));
                }
            }
            catch (Exception ex) { Log($"expand: {ex.GetType().Name} {ex.Message}"); }
            if (Debug || list.Count == 0) Log($"expand: \"{p}\" file={File.Exists(p)} dir={Directory.Exists(p)}");
        }
        return list;
    }

    private static string Mime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        ".mp4" => "video/mp4",
        ".mov" => "video/quicktime",
        ".mkv" => "video/x-matroska",
        ".mp3" => "audio/mpeg",
        ".m4a" => "audio/mp4",
        ".wav" => "audio/wav",
        ".pdf" => "application/pdf",
        ".txt" => "text/plain",
        ".zip" => "application/zip",
        ".apk" => "application/vnd.android.package-archive",
        _ => "application/octet-stream",
    };

    /// <summary>A file streamed as the request body, reporting how much has gone.</summary>
    private sealed class ProgressContent : HttpContent
    {
        private readonly Stream _src;
        private readonly long _size;
        private readonly Action<long> _report;

        public ProgressContent(Stream src, long size, Action<long> report)
        {
            _src = src;
            _size = size;
            _report = report;
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var buf = new byte[1 << 16];
            long done = 0;
            int n;
            var last = DateTime.MinValue;
            while ((n = await _src.ReadAsync(buf)) > 0)
            {
                await stream.WriteAsync(buf.AsMemory(0, n));
                done += n;
                if ((DateTime.UtcNow - last).TotalMilliseconds > 100) { last = DateTime.UtcNow; _report(done); }
            }
            _report(done);
        }

        protected override bool TryComputeLength(out long length) { length = _size; return true; }
    }
}
