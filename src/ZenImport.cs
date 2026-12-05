using System.IO;
using System.Text.Json;
using K4os.Compression.LZ4;
using Microsoft.Data.Sqlite;

namespace Minzero;

public class ImportResult
{
    public List<Space> Spaces { get; } = new();
    public List<TabItem> Tabs { get; } = new();
    public List<Bookmark> Bookmarks { get; } = new();
    public List<HistoryEntry> History { get; } = new();
    public string Profile { get; set; } = "";
}

/// Zen's sidebar (its workspaces, Essentials, pinned and open tabs), its
/// bookmarks and its history. Zen is Firefox underneath: the sidebar is in
/// zen-sessions.jsonlz4 (Mozilla's LZ4 wrapper), the rest in places.sqlite.
/// Every file is copied first, so a running Zen is never disturbed.
public static class ZenImport
{
    static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "zen");

    public static bool Available => File.Exists(Path.Combine(Root, "profiles.ini"));

    /// The Firefox family on Windows: each keeps its profiles the same way.
    public static readonly (string Browser, string Folder)[] Browsers =
    {
        ("Firefox", @"Mozilla\Firefox"), ("Zen", "zen"), ("Waterfox", "Waterfox"),
        ("LibreWolf", "LibreWolf"), ("Floorp", "Floorp"), ("Mullvad Browser", @"Mullvad\MullvadBrowser"),
    };

    /// Every profile of every Firefox-family browser on this PC.
    public static List<(string Browser, string Name, string Folder)> AllMozillaProfiles()
    {
        var list = new List<(string, string, string)>();
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        foreach (var (browser, sub) in Browsers)
            foreach (var (name, folder) in Profiles(Path.Combine(appData, sub)))
                if (File.Exists(Path.Combine(folder, "places.sqlite")))
                    list.Add((browser, name, folder));
        return list;
    }

    /// Every Zen profile (or another browser's, given its folder), the one it opens first at the top.
    public static List<(string Name, string Folder)> Profiles(string? root = null)
    {
        root ??= Root;
        var list = new List<(string, string)>();
        var ini = Path.Combine(root, "profiles.ini");
        if (!File.Exists(ini)) return list;
        string? installDefault = null, section = null, name = null, path = null;
        bool relative = true, isDefault = false;
        var found = new List<(string Name, string Folder, bool Default)>();
        void Flush()
        {
            if (section != null && section.StartsWith("Profile") && path != null)
                found.Add((name ?? path, relative ? Path.Combine(root, path.Replace('/', '\\')) : path, isDefault));
            name = path = null; relative = true; isDefault = false;
        }
        foreach (var raw in File.ReadAllLines(ini))
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) { Flush(); section = line.Trim('[', ']'); continue; }
            var eq = line.IndexOf('=');
            if (eq < 0) continue;
            var (k, v) = (line[..eq], line[(eq + 1)..]);
            if (section != null && section.StartsWith("Install") && k == "Default") installDefault = Path.Combine(root, v.Replace('/', '\\'));
            else if (k == "Name") name = v;
            else if (k == "Path") path = v;
            else if (k == "IsRelative") relative = v == "1";
            else if (k == "Default") isDefault = v == "1";
        }
        Flush();
        var ordered = found.Where(f => Directory.Exists(f.Folder))
            .OrderByDescending(f => installDefault != null && string.Equals(Path.GetFullPath(f.Folder), Path.GetFullPath(installDefault), StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(f => f.Default);
        foreach (var f in ordered) list.Add((f.Name, f.Folder));
        return list;
    }

    /// Only the bookmarks and history (for keeping a linked profile in step).
    public static ImportResult ReadPlacesOnly(string folder)
    {
        var result = new ImportResult { Profile = Path.GetFileName(folder) };
        var temp = Path.Combine(Path.GetTempPath(), "MinzeroBrowser-link-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try { ReadPlaces(folder, temp, result); }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(temp, true); } catch { }
        }
        return result;
    }

    /// The tabs open on the other devices signed in to the same Firefox
    /// account, as Firefox Sync last brought them to this profile
    /// (synced-tabs.db: one row per device, its tabs as JSON).
    public static List<RemoteDevice> ReadSyncedTabs(string folder, string browser)
    {
        var devices = new List<RemoteDevice>();
        var src = Path.Combine(folder, "synced-tabs.db");
        if (!File.Exists(src)) return devices;
        var temp = Path.Combine(Path.GetTempPath(), "MinzeroBrowser-tabs-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            var copy = Path.Combine(temp, "synced-tabs.db");
            foreach (var ext in new[] { "", "-wal" })
                if (File.Exists(src + ext))
                    using (var from = new FileStream(src + ext, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var to = File.Create(copy + ext))
                        from.CopyTo(to);
            using var db = new SqliteConnection($"Data Source={copy}");
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT record, last_modified FROM tabs";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                try
                {
                    using var doc = JsonDocument.Parse(r.GetString(0));
                    var rec = doc.RootElement;
                    var device = new RemoteDevice
                    {
                        Name = Str(rec, "clientName") ?? "Another device",
                        Source = browser,
                        Updated = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)).LocalDateTime,
                    };
                    if (rec.TryGetProperty("tabs", out var tabs) && tabs.ValueKind == JsonValueKind.Array)
                        foreach (var t in tabs.EnumerateArray())
                        {
                            var url = t.TryGetProperty("urlHistory", out var uh) && uh.ValueKind == JsonValueKind.Array && uh.GetArrayLength() > 0 ? uh[0].GetString() : null;
                            if (!Web.IsWeb(url)) continue;
                            var used = t.TryGetProperty("lastUsed", out var lu) && lu.TryGetInt64(out var secs) ? DateTimeOffset.FromUnixTimeSeconds(secs).LocalDateTime : device.Updated;
                            device.Tabs.Add(new RemoteTab { Title = Str(t, "title") ?? url!, Url = url!, LastUsed = used });
                        }
                    if (device.Tabs.Count > 0) devices.Add(device);
                }
                catch { }
            }
        }
        catch { }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(temp, true); } catch { }
        }
        return devices;
    }

    public static ImportResult Read(string folder)
    {
        var result = new ImportResult { Profile = Path.GetFileName(folder) };
        var temp = Path.Combine(Path.GetTempPath(), "MinzeroBrowser-import-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            ReadSidebar(folder, result);
            ReadPlaces(folder, temp, result);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(temp, true); } catch { }
        }
        return result;
    }

    // ---- the sidebar ----

    static void ReadSidebar(string folder, ImportResult result)
    {
        var candidates = new List<string> { Path.Combine(folder, "zen-sessions.jsonlz4") };
        var backups = Path.Combine(folder, "zen-sessions-backup");
        if (Directory.Exists(backups))
        {
            candidates.Add(Path.Combine(backups, "clean.jsonlz4"));
            candidates.Add(Path.Combine(backups, "recovery.baklz4"));
            candidates.AddRange(Directory.GetFiles(backups, "zen-sessions-*.jsonlz4").OrderByDescending(x => x).Take(5));
        }
        candidates.Add(Path.Combine(folder, "sessionstore-backups", "recovery.jsonlz4"));
        candidates.Add(Path.Combine(folder, "sessionstore.jsonlz4"));
        foreach (var file in candidates)
        {
            var json = MozLz4(file);
            if (json == null) continue;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var top = doc.RootElement;
                // The session store keeps the sidebar inside its first window.
                if (!top.TryGetProperty("spaces", out _) && top.TryGetProperty("windows", out var wins) && wins.GetArrayLength() > 0)
                    top = wins[0];
                if (Parse(top, result)) return;
            }
            catch { }
        }
    }

    static bool Parse(JsonElement top, ImportResult result)
    {
        if (!top.TryGetProperty("tabs", out var tabs) || tabs.ValueKind != JsonValueKind.Array) return false;
        var spaceIds = new Dictionary<string, Space>();
        if (top.TryGetProperty("spaces", out var spaces) && spaces.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in spaces.EnumerateArray())
            {
                var id = Str(s, "uuid") ?? Guid.NewGuid().ToString("N");
                if (spaceIds.ContainsKey(id)) continue;
                var icon = Str(s, "icon") ?? "";
                if (icon.Contains("://") || icon.Length > 4) icon = "";
                var space = new Space { Name = Str(s, "name") ?? "Space", Icon = icon, Color = ColorOf(s) ?? "#7c5cff" };
                spaceIds[id] = space;
                result.Spaces.Add(space);
            }
        }
        if (result.Spaces.Count == 0) result.Spaces.Add(new Space { Name = "Zen" });
        var first = result.Spaces[0];

        foreach (var t in tabs.EnumerateArray())
        {
            if (True(t, "zenIsGlance") || True(t, "zenIsEmpty")) continue;
            if (!t.TryGetProperty("entries", out var entries) || entries.GetArrayLength() == 0) continue;
            var index = t.TryGetProperty("index", out var ix) && ix.TryGetInt32(out var i) ? i : entries.GetArrayLength();
            index = Math.Clamp(index, 1, entries.GetArrayLength());
            var entry = entries[index - 1];
            var url = Str(entry, "url") ?? "";
            if (!Web.IsWeb(url)) continue;
            var essential = True(t, "zenEssential");
            var pinned = True(t, "pinned");
            var ws = Str(t, "zenWorkspace");
            var space = ws != null && spaceIds.TryGetValue(ws, out var sp) ? sp : first;
            var pinnedUrl = url;
            if (t.TryGetProperty("_zenPinnedInitialState", out var init) && init.ValueKind == JsonValueKind.Object &&
                init.TryGetProperty("entry", out var ie) && Str(ie, "url") is string iu && Web.IsWeb(iu))
                pinnedUrl = iu;
            result.Tabs.Add(new TabItem
            {
                Url = url,
                Title = Str(entry, "title") ?? "",
                Essential = essential,
                Pinned = pinned && !essential,
                PinnedUrl = pinned || essential ? pinnedUrl : null,
                SpaceId = space.Id,
                ImportedIcon = Str(t, "image"),
            });
        }
        return result.Tabs.Count > 0;
    }

    static string? ColorOf(JsonElement space)
    {
        if (!space.TryGetProperty("theme", out var th) || th.ValueKind != JsonValueKind.Object) return null;
        if (!th.TryGetProperty("gradientColors", out var g) || g.ValueKind != JsonValueKind.Array || g.GetArrayLength() == 0) return null;
        var primary = g.EnumerateArray().FirstOrDefault(c => True(c, "isPrimary"));
        if (primary.ValueKind != JsonValueKind.Object) primary = g[0];
        if (!primary.TryGetProperty("c", out var c) || c.GetArrayLength() < 3) return null;
        return $"#{c[0].GetInt32():x2}{c[1].GetInt32():x2}{c[2].GetInt32():x2}";
    }

    /// "mozLz40\0", the unpacked size as four bytes, then one raw LZ4 block.
    static string? MozLz4(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            byte[] data;
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                data = new byte[fs.Length];
                fs.ReadExactly(data);
            }
            if (data.Length < 12 || System.Text.Encoding.ASCII.GetString(data, 0, 7) != "mozLz40") return null;
            var size = BitConverter.ToInt32(data, 8);
            if (size <= 0 || size > 200 << 20) return null;
            var output = new byte[size];
            var n = LZ4Codec.Decode(data, 12, data.Length - 12, output, 0, size);
            return n == size ? System.Text.Encoding.UTF8.GetString(output) : null;
        }
        catch { return null; }
    }

    // ---- bookmarks and history ----

    static void ReadPlaces(string folder, string temp, ImportResult result)
    {
        var src = Path.Combine(folder, "places.sqlite");
        if (!File.Exists(src)) return;
        var copy = Path.Combine(temp, "places.sqlite");
        foreach (var ext in new[] { "", "-wal" })
            if (File.Exists(src + ext))
                using (var from = new FileStream(src + ext, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var to = File.Create(copy + ext))
                    from.CopyTo(to);

        using var db = new SqliteConnection($"Data Source={copy}");
        db.Open();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                SELECT p.url, COALESCE(b.title, p.title, ''), COALESCE(f.title, ''), COALESCE(b.dateAdded, 0)
                FROM moz_bookmarks b JOIN moz_places p ON b.fk = p.id
                LEFT JOIN moz_bookmarks f ON b.parent = f.id
                WHERE b.type = 1 AND p.url LIKE 'http%' AND COALESCE(f.parent, 0) <> 4
                ORDER BY b.parent, b.position
                """;
            using var r = cmd.ExecuteReader();
            var seen = new HashSet<string>();
            while (r.Read())
            {
                var url = r.GetString(0);
                if (!seen.Add(url)) continue;
                var folderName = r.GetString(2);
                if (folderName is "toolbar" or "menu" or "unfiled" or "mobile") folderName = folderName switch
                {
                    "toolbar" => "Bookmarks toolbar", "menu" => "Bookmarks menu", "mobile" => "Mobile", _ => "Other",
                };
                result.Bookmarks.Add(new Bookmark { Url = url, Title = r.GetString(1), Folder = folderName, Added = FromMicros(r.GetInt64(3)) });
            }
        }
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                SELECT url, COALESCE(title, ''), visit_count, last_visit_date FROM moz_places
                WHERE last_visit_date IS NOT NULL AND url LIKE 'http%' AND hidden = 0
                ORDER BY last_visit_date DESC LIMIT 20000
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
                result.History.Add(new HistoryEntry { Url = r.GetString(0), Title = r.GetString(1), Visits = Math.Max(1, r.GetInt32(2)), LastVisit = FromMicros(r.GetInt64(3)) });
        }
    }

    static DateTime FromMicros(long us) => us <= 0 ? DateTime.Now : DateTimeOffset.FromUnixTimeMilliseconds(us / 1000).LocalDateTime;

    static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static bool True(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
