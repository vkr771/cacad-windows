using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;
using FormsData = System.Windows.Forms.IDataObject;

namespace Cacad;

/// <summary>What's being dragged onto the island, and taking it in: text goes to the clipboard, pictures are saved to
/// Downloads (for the shelf), files are kept where they are. A picture dragged from a browser brings its own bytes;
/// if it doesn't, it's downloaded from the address it carries. Either way the full-size original is looked for first
/// (<see cref="BiggerPicture"/>).</summary>
internal static class DropIn
{
    public enum Kind { None, Files, Picture, Text, Link }

    private const long MaxBytes = 80L << 20;
    private const int MaxPictures = 50;
    private static readonly string[] PictureTypes = { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".avif", ".heic", ".svg", ".ico", ".jfif" };
    private static readonly HttpClient Http = MakeClient();

    private static HttpClient MakeClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) cacad/1");
        return h;
    }

    private static bool IsPicture(string name) => PictureTypes.Contains(Path.GetExtension(name).ToLowerInvariant());

    // ---------- what is it ----------

    public static Kind Look(FormsData? d)
    {
        if (d == null) return Kind.None;
        try
        {
            if (d.GetDataPresent(DataFormats.FileDrop)) return Kind.Files;
            if (Promised(d).Any(f => IsPicture(f.name))) return Kind.Picture;
            string? html = Html(d), text = PlainText(d);
            if (html != null && PictureIn(html) != null && Words(html).Length == 0) return Kind.Picture;
            if (string.IsNullOrWhiteSpace(text) && html != null) text = Words(html);
            if (!string.IsNullOrWhiteSpace(text))
            {
                if (!IsLink(text)) return Kind.Text;
                // Only an address, and it's a picture's: the picture is what was dragged.
                return html == null && PictureAddress(text) ? Kind.Picture : Kind.Link;
            }
            return d.GetDataPresent(DataFormats.Bitmap) ? Kind.Picture : Kind.None;
        }
        catch { return Kind.None; }
    }

    private static bool IsLink(string s) =>
        Uri.TryCreate(s.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && !s.Trim().Any(char.IsWhiteSpace);

    internal static bool PictureAddress(string s) =>
        Uri.TryCreate(s.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && IsPicture(u.AbsolutePath);

    private static string? PlainText(FormsData d) =>
        d.GetData(DataFormats.UnicodeText) as string ?? d.GetData(DataFormats.Text) as string;

    /// <summary>The dragged piece of a web page, without the header and the page round it.</summary>
    private static string? Html(FormsData d)
    {
        if (d.GetData(DataFormats.Html) is not string s) return null;
        int a = s.IndexOf("<!--StartFragment", StringComparison.OrdinalIgnoreCase), b = s.IndexOf("<!--EndFragment", StringComparison.OrdinalIgnoreCase);
        if (a >= 0 && b > a) { a = s.IndexOf('>', a) + 1; return s[a..b]; }
        a = s.IndexOf('<');
        return a < 0 ? null : s[a..];
    }

    /// <summary>The page the drag came from, when the browser says.</summary>
    private static string? PageOf(FormsData d) =>
        d.GetData(DataFormats.Html) is string s && Regex.Match(s, @"^SourceURL:(\S+)", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value : null;

    private static string Words(string html)
    {
        html = Regex.Replace(html, @"<(style|script|title)\b.*?</\1>|<!--.*?-->", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<br\b[^>]*>|</(p|div|li|tr|h\d)>", "\n", RegexOptions.IgnoreCase);
        return WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", "")).Trim();
    }

    private static string? PictureIn(string html)
    {
        var m = Regex.Match(html, @"<img\b[^>]*?\ssrc\s*=\s*(?:""([^""]+)""|'([^']+)')", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!m.Success) return null;
        string src = WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim();
        if (src.StartsWith("//")) src = "https:" + src;
        return src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || src.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) ? src : null;
    }

    // ---------- text ----------

    /// <summary>Copies the dragged text, with its formatting when it has some. Null if the clipboard is busy.</summary>
    public static string? CopyText(FormsData d)
    {
        var copy = TextToCopy(d, out string text);
        if (copy == null) return null;
        try { Clipboard.SetDataObject(copy, true, 6, 60); return text; }
        catch { return null; }
    }

    internal static DataObject? TextToCopy(FormsData d, out string text)
    {
        text = PlainText(d) ?? "";
        if (string.IsNullOrWhiteSpace(text) && Html(d) is { } h) text = Words(h);
        if (string.IsNullOrWhiteSpace(text)) return null;
        var copy = new DataObject();
        copy.SetData(DataFormats.UnicodeText, text);
        if (!IsLink(text))
            foreach (string f in new[] { DataFormats.Html, DataFormats.Rtf })
                try { if (d.GetData(f) is string rich) copy.SetData(f, rich); } catch { }
        return copy;
    }

    // ---------- pictures ----------

    /// <summary>A picture taken from the drag: its bytes, or the address to get it from, and where a bigger copy may be.</summary>
    public sealed record Taken(string Name, byte[]? Data, string? Url, List<string>? Bigger = null);

    /// <summary>A saved picture and its size in pixels (0 when it can't be told).</summary>
    public sealed record Saved(string Path, int W, int H);

    /// <summary>Reads the pictures out of the drag. This has to happen during the drop: afterwards the other app takes
    /// its data back.</summary>
    public static List<Taken> TakePictures(FormsData d)
    {
        var got = new List<Taken>();
        string? html = null;
        try { html = Html(d); } catch { }
        string? url = html != null ? PictureIn(html) : null;
        try
        {
            if (url == null && PlainText(d) is { } t && PictureAddress(t)) url = t.Trim();
        }
        catch { }

        var bigger = new List<string>();
        try
        {
            string? link = PlainText(d) is { } l && IsLink(l) ? l.Trim() : null;
            if (url != null || link != null) bigger = BiggerPicture.Places(url, html, link, PageOf(d));
        }
        catch { }

        var promised = Promised(d);
        for (int i = 0; i < promised.Count && got.Count < MaxPictures; i++)
            if (IsPicture(promised[i].name) && Contents(d, i, promised[i].size) is { Length: > 0 } data && TypeOf(data) != null)
                got.Add(new Taken(promised[i].name, data, null));
        if (got.Count == 1) got[0] = got[0] with { Bigger = bigger };
        if (got.Count > 0) return got;

        if (url != null) { got.Add(new Taken(NameFrom(url), null, url, bigger)); return got; }
        try
        {
            if (d.GetData(DataFormats.Bitmap, true) is Bitmap img)
                using (img)
                using (var bmp = ClipboardService.ToSkia(img))
                using (var png = bmp.Encode(SKEncodedImageFormat.Png, 100))
                    got.Add(new Taken("", png.ToArray(), null));
        }
        catch { }
        return got;
    }

    /// <summary>Saves a picture into <paramref name="folder"/>, downloading it first if need be. Null if it can't be had or isn't a picture.</summary>
    public static async Task<Saved?> Save(Taken pic, string folder)
    {
        try
        {
            byte[]? data = pic.Data;
            if (data == null) try { data = await Fetch(pic.Url!); } catch { }
            if (pic.Bigger is { Count: > 0 } places)
            {
                // Bytes that can't be read here (AVIF) can't be compared: the page's copy is asked for in a plain format.
                if (data != null && BiggerPicture.Size(data).w == 0 && pic.Url == null && places.Count > 0) data = await BiggerPicture.Find(null, places) ?? data;
                else data = await BiggerPicture.Find(data, places) ?? data;
            }
            // Named after what it really is, whatever the page called it.
            if (data == null || TypeOf(data) is not { } ext) return null;
            Directory.CreateDirectory(folder);
            string name = CleanName(pic.Name);
            for (int n = 1; n < 1000; n++)
            {
                string path = Path.Combine(folder, (n == 1 ? name : $"{name} ({n})") + ext);
                try
                {
                    await using var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                    await f.WriteAsync(data);
                    var (w, h) = BiggerPicture.Size(data);
                    return new Saved(path, w, h);
                }
                catch (IOException) when (File.Exists(path)) { }
            }
        }
        catch { }
        return null;
    }

    /// <summary>Pictures that came as files in the temp folder are about to vanish: those are copied to
    /// <paramref name="folder"/>; everything else stays where it is.</summary>
    public static async Task<string[]> Settle(string[] files, string folder)
    {
        string temp = Path.GetFullPath(Path.GetTempPath());
        var kept = new List<string>();
        foreach (string f in files)
        {
            string? at = null;
            try
            {
                if (IsPicture(f) && Path.GetFullPath(f).StartsWith(temp, StringComparison.OrdinalIgnoreCase) && new FileInfo(f).Length <= MaxBytes)
                    at = (await Save(new Taken(Path.GetFileName(f), await File.ReadAllBytesAsync(f), null), folder))?.Path;
            }
            catch { }
            kept.Add(at ?? f);
        }
        return kept.ToArray();
    }

    public static bool Fleeting(string[] files)
    {
        try { string temp = Path.GetFullPath(Path.GetTempPath()); return files.Any(f => IsPicture(f) && Path.GetFullPath(f).StartsWith(temp, StringComparison.OrdinalIgnoreCase)); }
        catch { return false; }
    }

    internal static async Task<byte[]?> Fetch(string url, CancellationToken stop = default)
    {
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int comma = url.IndexOf(',');
            if (comma < 0 || url.Length > MaxBytes * 4 / 3) return null;
            string body = Uri.UnescapeDataString(url[(comma + 1)..]);
            return url[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase) ? Convert.FromBase64String(body) : Encoding.UTF8.GetBytes(body);
        }
        // A site that says "too many at once" is given the pause it asks for, twice at most.
        for (int again = 0; ; again++)
        {
            var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop);
            using (r)
            {
                if (r.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable) || again == 2) return await Body(r, stop);
                var wait = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1.5 * (again + 1));
                if (wait > TimeSpan.FromSeconds(8)) return null;
                if (wait < TimeSpan.FromSeconds(1)) wait = TimeSpan.FromSeconds(1);
                await Task.Delay(wait, stop);
            }
        }
    }

    private static async Task<byte[]?> Body(HttpResponseMessage r, CancellationToken stop)
    {
        if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > MaxBytes) return null;
        await using var s = await r.Content.ReadAsStreamAsync(stop);
        using var m = new MemoryStream();
        var buf = new byte[81920];
        using var late = CancellationTokenSource.CreateLinkedTokenSource(stop);
        late.CancelAfter(TimeSpan.FromSeconds(90));
        for (int n; (n = await s.ReadAsync(buf, late.Token)) > 0;)
        {
            if (m.Length + n > MaxBytes) return null;
            m.Write(buf, 0, n);
        }
        return m.ToArray();
    }

    /// <summary>The right extension for a picture's bytes, or null if they aren't one.</summary>
    internal static string? TypeOf(byte[] data)
    {
        if (data.Length < 12) return null;
        if (Encoding.ASCII.GetString(data, 4, 4) == "ftyp")
            return Encoding.ASCII.GetString(data, 8, 4) switch { "avif" or "avis" => ".avif", "heic" or "heix" or "mif1" or "heif" => ".heic", _ => null };
        using (var codec = SKCodec.Create(new SKMemoryStream(data)))
            if (codec != null)
                return codec.EncodedFormat switch
                {
                    SKEncodedImageFormat.Png => ".png", SKEncodedImageFormat.Jpeg => ".jpg", SKEncodedImageFormat.Gif => ".gif",
                    SKEncodedImageFormat.Webp => ".webp", SKEncodedImageFormat.Bmp => ".bmp", SKEncodedImageFormat.Ico => ".ico", _ => null,
                };
        string head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 2048)).TrimStart('﻿', ' ', '\r', '\n', '\t');
        return Regex.IsMatch(head, @"^(<\?xml.*?\?>|<!--.*?-->|<!DOCTYPE svg.*?>|\s)*<svg\b", RegexOptions.Singleline | RegexOptions.IgnoreCase) ? ".svg" : null;
    }

    private static string NameFrom(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return "";
        return Uri.UnescapeDataString(u.Segments.LastOrDefault() ?? "").Trim('/');
    }

    internal static string CleanName(string name)
    {
        name = Path.GetFileName(name.Replace('/', '\\'));
        if (IsPicture(name)) name = Path.GetFileNameWithoutExtension(name);
        name = string.Concat(name.Select(ch => char.IsControl(ch) || Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim(' ', '.', '_');
        if (name.Length > 80) name = name[..80].TrimEnd(' ', '.');
        bool reserved = Regex.IsMatch(name, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase);
        return name.Length == 0 || reserved ? $"Picture {DateTime.Now:yyyy-MM-dd HH.mm.ss}" : name;
    }

    // ---------- files another app promises (a browser's picture, photos on a phone) ----------

    private const string Descriptor = "FileGroupDescriptorW";

    /// <summary>The names (and sizes, when given) of the files the other app offers to write out.</summary>
    private static List<(string name, long size)> Promised(FormsData d)
    {
        var list = new List<(string, long)>();
        try
        {
            if (!d.GetDataPresent(Descriptor) || d.GetData(Descriptor) is not MemoryStream ms) return list;
            byte[] b = ms.ToArray();
            if (b.Length < 4) return list;
            const int one = 592, nameAt = 72, nameLen = 520;
            uint count = BitConverter.ToUInt32(b, 0);
            for (int i = 0; i < count && 4 + (i + 1) * one <= b.Length; i++)
            {
                int at = 4 + i * one;
                bool sized = (BitConverter.ToUInt32(b, at) & 0x40) != 0;
                long size = sized ? (long)BitConverter.ToUInt32(b, at + 64) << 32 | BitConverter.ToUInt32(b, at + 68) : -1;
                string name = Encoding.Unicode.GetString(b, at + nameAt, nameLen);
                int end = name.IndexOf('\0');
                list.Add((end >= 0 ? name[..end] : name, size));
            }
        }
        catch { }
        return list;
    }

    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM m);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr h);

    private static byte[]? Contents(FormsData d, int index, long size)
    {
        if (size > MaxBytes || d is not ComData com) return null;
        var f = new FORMATETC
        {
            cfFormat = (short)DataFormats.GetFormat("FileContents").Id, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = index,
            ptd = IntPtr.Zero, tymed = TYMED.TYMED_ISTREAM | TYMED.TYMED_HGLOBAL,
        };
        STGMEDIUM m = default;
        try
        {
            com.GetData(ref f, out m);
            if (m.tymed == TYMED.TYMED_HGLOBAL)
            {
                long n = (long)GlobalSize(m.unionmember);
                if (size >= 0) n = Math.Min(n, size);
                if (n <= 0 || n > MaxBytes) return null;
                IntPtr p = GlobalLock(m.unionmember);
                if (p == IntPtr.Zero) return null;
                try { var data = new byte[n]; Marshal.Copy(p, data, 0, (int)n); return data; }
                finally { GlobalUnlock(m.unionmember); }
            }
            if (m.tymed == TYMED.TYMED_ISTREAM)
            {
                var s = (IStream)Marshal.GetObjectForIUnknown(m.unionmember);
                IntPtr read = Marshal.AllocHGlobal(4);
                try
                {
                    // Some apps hand the stream over already wound to its end.
                    try { s.Seek(0, 0, IntPtr.Zero); } catch { }
                    using var all = new MemoryStream();
                    var buf = new byte[81920];
                    while (true)
                    {
                        Marshal.WriteInt32(read, 0);
                        s.Read(buf, buf.Length, read);
                        int n = Marshal.ReadInt32(read);
                        if (n <= 0) break;
                        if (all.Length + n > MaxBytes) return null;
                        all.Write(buf, 0, n);
                    }
                    return all.ToArray();
                }
                finally { Marshal.FreeHGlobal(read); if (Marshal.IsComObject(s)) Marshal.ReleaseComObject(s); }
            }
        }
        catch { }
        finally { if (m.tymed != TYMED.TYMED_NULL) ReleaseStgMedium(ref m); }
        return null;
    }
}
