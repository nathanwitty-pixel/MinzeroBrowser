using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace Minzero;

public class ExtensionInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
    public string? Popup { get; set; }
    public string? Options { get; set; }
    public string? IconPath { get; set; }
    public string Folder { get; set; } = "";
}

/// Chrome extensions, on the Edge engine's own extension support. A Chrome Web
/// Store link is fetched from the store's public update address, its CRX
/// header taken off, and the zip unpacked into our folder, then loaded.
public static class Extensions
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };

    public static string? IdFrom(string text)
    {
        var m = Regex.Match(text, @"\b([a-p]{32})\b");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// The engine's real version: the store only sends extensions the browser
    /// asking is new enough for, and an old number gets nothing back.
    static string EngineVersion()
    {
        try
        {
            var v = CoreWebView2Environment.GetAvailableBrowserVersionString();
            var m = Regex.Match(v ?? "", @"\d+(\.\d+){3}");
            if (m.Success) return m.Value;
        }
        catch { }
        return "142.0.0.0";
    }

    /// An Edge Add-ons link ("microsoftedge.microsoft.com/addons/detail/name/id").
    public static bool IsEdgeLink(string text) => text.Contains("microsoftedge.microsoft.com", StringComparison.OrdinalIgnoreCase);

    static string CrxUrl(string id, bool edge) => edge
        ? "https://edge.microsoft.com/extensionwebstorebase/v1/crx?response=redirect&x=id%3D" + id + "%26installsource%3Dondemand%26uc"
        : "https://clients2.google.com/service/update2/crx?response=redirect&prodversion=" + EngineVersion() +
          "&acceptformat=crx2,crx3&x=id%3D" + id + "%26installsource%3Dondemand%26uc";

    public static async Task<string> DownloadFromStore(string storeId, bool edge = false)
    {
        var folder = Path.Combine(Paths.Extensions, storeId);
        await DownloadTo(storeId, edge, folder);
        File.WriteAllText(Path.Combine(folder, ".minzero-source"), edge ? "edge" : "chrome");
        return folder;
    }

    static async Task DownloadTo(string storeId, bool edge, string folder)
    {
        var bytes = await Http.GetByteArrayAsync(CrxUrl(storeId, edge));
        if (bytes.Length < 16 && !edge) bytes = await Http.GetByteArrayAsync(CrxUrl(storeId, true)); // maybe it's Edge-only
        var zip = StripCrx(bytes) ?? throw new InvalidOperationException("The store didn't send an extension for that link.");
        var key = PublicKeyFor(bytes, storeId);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        Unzip(zip, folder);
        // The store's key goes into the manifest, so the extension keeps its own
        // id here: sign-ins, native helpers and sites that know it still work.
        if (key != null) SetManifestKey(folder, key);
    }

    static void Unzip(byte[] zip, string folder)
    {
        using (var ms = new MemoryStream(zip))
        using (var archive = new ZipArchive(ms))
        {
            var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
            foreach (var entry in archive.Entries)
            {
                var dest = Path.GetFullPath(Path.Combine(folder, entry.FullName));
                if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // no escaping the folder
                if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(dest); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, true);
            }
        }
        // Chromium refuses an unpacked extension with the store's signature folder in it.
        var meta = Path.Combine(folder, "_metadata");
        if (Directory.Exists(meta)) Directory.Delete(meta, true);
    }

    // ---- the extension's own id: its public key, from the CRX3 header ----

    /// The public key in a CRX3 header whose id is `storeId`. The header is a
    /// small protobuf: fields 2 and 3 are key proofs, each with the key in field 1.
    static byte[]? PublicKeyFor(byte[] crx, string storeId)
    {
        try
        {
            if (crx.Length < 12 || crx[0] != 'C' || BitConverter.ToUInt32(crx, 4) != 3) return null;
            var len = (int)BitConverter.ToUInt32(crx, 8);
            foreach (var (field, proof) in Fields(crx, 12, 12 + len))
            {
                if (field != 2 && field != 3) continue;
                foreach (var (f, key) in Fields(proof, 0, proof.Length))
                    if (f == 1 && IdOf(key) == storeId) return key;
            }
        }
        catch { }
        return null;
    }

    static IEnumerable<(int Field, byte[] Value)> Fields(byte[] b, int pos, int end)
    {
        while (pos < end)
        {
            var tag = Varint(b, ref pos);
            var field = (int)(tag >> 3);
            switch ((int)(tag & 7))
            {
                case 2:
                    var n = (int)Varint(b, ref pos);
                    yield return (field, b[pos..(pos + n)]);
                    pos += n;
                    break;
                case 0: Varint(b, ref pos); break;
                case 1: pos += 8; break;
                case 5: pos += 4; break;
                default: yield break;
            }
        }
    }

    static ulong Varint(byte[] b, ref int pos)
    {
        ulong v = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            var x = b[pos++];
            v |= (ulong)(x & 0x7f) << shift;
            if ((x & 0x80) == 0) break;
        }
        return v;
    }

    /// Chrome's extension id: the first 16 bytes of the key's SHA-256, each
    /// half-byte written as a letter from a to p.
    public static string IdOf(byte[] publicKey)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(publicKey);
        var sb = new System.Text.StringBuilder(32);
        foreach (var x in hash.Take(16)) { sb.Append((char)('a' + (x >> 4))); sb.Append((char)('a' + (x & 0xf))); }
        return sb.ToString();
    }

    static void SetManifestKey(string folder, byte[] key)
    {
        var path = Path.Combine(folder, "manifest.json");
        if (!File.Exists(path)) return;
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path),
            documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (node is not System.Text.Json.Nodes.JsonObject obj || obj.ContainsKey("key")) return;
        obj["key"] = Convert.ToBase64String(key);
        File.WriteAllText(path, obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    // ---- updates: new files are put in place while nothing runs them ----

    static string Pending => Path.Combine(Paths.Local, "ExtensionUpdates");

    static string? VersionIn(string folder)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
        }
        catch { return null; }
    }

    static bool Newer(string? a, string? b) =>
        Version.TryParse(a, out var va) && Version.TryParse(b, out var vb) ? va > vb : a != null && a != b;

    /// Fetches newer versions of the store extensions into a waiting folder.
    /// Returns how many are waiting for the next start.
    public static async Task<int> CheckUpdates()
    {
        var waiting = 0;
        foreach (var dir in Directory.GetDirectories(Paths.Extensions))
        {
            var id = Path.GetFileName(dir);
            if (IdFrom(id) != id) continue; // only store-installed ones
            var edge = File.Exists(Path.Combine(dir, ".minzero-source")) && File.ReadAllText(Path.Combine(dir, ".minzero-source")).Trim() == "edge";
            var target = Path.Combine(Pending, id);
            try
            {
                await DownloadTo(id, edge, target);
                if (Newer(VersionIn(target), VersionIn(dir))) { File.WriteAllText(Path.Combine(target, ".minzero-source"), edge ? "edge" : "chrome"); waiting++; }
                else Directory.Delete(target, true);
            }
            catch { try { if (Directory.Exists(target)) Directory.Delete(target, true); } catch { } }
        }
        return waiting;
    }

    /// At start, before the engine loads anything: waiting updates swapped in.
    /// The folder (and so the extension's id and its saved data) stays the same.
    public static int ApplyPendingUpdates()
    {
        if (!Directory.Exists(Pending)) return 0;
        var applied = 0;
        foreach (var src in Directory.GetDirectories(Pending))
        {
            var dest = Path.Combine(Paths.Extensions, Path.GetFileName(src));
            try
            {
                if (Directory.Exists(dest)) Directory.Delete(dest, true);
                Directory.Move(src, dest);
                applied++;
            }
            catch { }
        }
        return applied;
    }

    /// The engine's own built-in extensions (PDF viewer, clipboard) aren't ours to show.
    public static bool IsBuiltIn(ExtensionInfo e) => string.IsNullOrEmpty(e.Folder) || !File.Exists(Path.Combine(e.Folder, "manifest.json"));

    /// The zip inside a CRX2 or CRX3 file.
    static byte[]? StripCrx(byte[] b)
    {
        if (b.Length > 4 && b[0] == 'P' && b[1] == 'K') return b; // already a zip
        if (b.Length < 16 || b[0] != 'C' || b[1] != 'r' || b[2] != '2' || b[3] != '4') return null;
        var version = BitConverter.ToUInt32(b, 4);
        int start;
        if (version == 3) start = 12 + (int)BitConverter.ToUInt32(b, 8);
        else if (version == 2) start = 16 + (int)BitConverter.ToUInt32(b, 8) + (int)BitConverter.ToUInt32(b, 12);
        else return null;
        return start < b.Length ? b[start..] : null;
    }

    public static async Task<CoreWebView2BrowserExtension> Load(CoreWebView2Profile profile, string folder) =>
        await profile.AddBrowserExtensionAsync(folder);

    public static async Task<List<ExtensionInfo>> List(CoreWebView2Profile profile)
    {
        var list = new List<ExtensionInfo>();
        foreach (var ext in await profile.GetBrowserExtensionsAsync())
        {
            var info = new ExtensionInfo { Id = ext.Id, Name = ext.Name, Enabled = ext.IsEnabled };
            var folder = FolderFor(ext.Id, ext.Name);
            if (folder == null) continue; // the engine's own (PDF viewer, clipboard)
            ReadManifest(folder, info);
            info.Name = string.IsNullOrWhiteSpace(info.Name) ? ext.Name : info.Name;
            list.Add(info);
        }
        return list.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// The folder we unpacked an extension into: by its id, else by its name.
    static string? FolderFor(string id, string name)
    {
        var byId = Path.Combine(Paths.Extensions, id);
        if (File.Exists(Path.Combine(byId, "manifest.json"))) return byId;
        foreach (var dir in Directory.GetDirectories(Paths.Extensions))
        {
            var probe = new ExtensionInfo();
            ReadManifest(dir, probe);
            if (probe.Name == name) return dir;
        }
        var linked = Path.Combine(Paths.Extensions, "unpacked.txt");
        if (File.Exists(linked))
            foreach (var dir in File.ReadAllLines(linked).Where(Directory.Exists))
            {
                var probe = new ExtensionInfo();
                ReadManifest(dir, probe);
                if (probe.Name == name) return dir;
            }
        return null;
    }

    public static void RememberUnpacked(string folder)
    {
        var linked = Path.Combine(Paths.Extensions, "unpacked.txt");
        var all = File.Exists(linked) ? File.ReadAllLines(linked).ToList() : new List<string>();
        if (!all.Contains(folder, StringComparer.OrdinalIgnoreCase)) all.Add(folder);
        File.WriteAllLines(linked, all);
    }

    static void ReadManifest(string folder, ExtensionInfo info)
    {
        info.Folder = folder;
        try
        {
            var path = Path.Combine(folder, "manifest.json");
            if (!File.Exists(path)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var m = doc.RootElement;
            var name = m.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            if (name.StartsWith("__MSG_")) name = Localised(folder, m, name) ?? name;
            info.Name = name;
            foreach (var key in new[] { "action", "browser_action", "page_action" })
                if (m.TryGetProperty(key, out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("default_popup", out var p))
                { info.Popup = p.GetString(); break; }
            if (m.TryGetProperty("options_ui", out var ou) && ou.TryGetProperty("page", out var op)) info.Options = op.GetString();
            else if (m.TryGetProperty("options_page", out var op2)) info.Options = op2.GetString();
            // The toolbar icon if it has one, else its general icon; the one nearest 32px.
            var sets = new List<JsonElement>();
            foreach (var key in new[] { "action", "browser_action" })
                if (m.TryGetProperty(key, out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("default_icon", out var di)) sets.Add(di);
            if (m.TryGetProperty("icons", out var icons)) sets.Add(icons);
            foreach (var set in sets)
            {
                if (set.ValueKind == JsonValueKind.String) { info.IconPath = Path.Combine(folder, set.GetString()!.TrimStart('/')); break; }
                if (set.ValueKind != JsonValueKind.Object) continue;
                var best = set.EnumerateObject().OrderBy(x => Math.Abs((int.TryParse(x.Name, out var s) ? s : 0) - 32)).FirstOrDefault();
                if (best.Value.ValueKind == JsonValueKind.String) { info.IconPath = Path.Combine(folder, best.Value.GetString()!.TrimStart('/')); break; }
            }
        }
        catch { }
    }

    /// "__MSG_appName__" from _locales/en (or the default locale).
    static string? Localised(string folder, JsonElement manifest, string token)
    {
        var key = token[6..].TrimEnd('_');
        var locale = manifest.TryGetProperty("default_locale", out var dl) ? dl.GetString() ?? "en" : "en";
        foreach (var loc in new[] { "en", "en_US", "en_GB", locale })
        {
            var file = Path.Combine(folder, "_locales", loc, "messages.json");
            if (!File.Exists(file)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase) && p.Value.TryGetProperty("message", out var msg))
                        return msg.GetString();
            }
            catch { }
        }
        return null;
    }
}
