using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace Minzero;

public class RemoteTab
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTime LastUsed { get; set; }
}

/// Another computer or phone and the tabs it has open: another PC's Minzero,
/// or a device signed in to the same Firefox account.
public class RemoteDevice
{
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTime Updated { get; set; }
    public List<RemoteTab> Tabs { get; set; } = new();
}

/// One thing that syncs, as last seen: its hash, when it last changed, and
/// whether it has been deleted (so a delete on one PC deletes on the other).
public class SyncRecord
{
    public string Key { get; set; } = "";
    public string Hash { get; set; } = "";
    public DateTime Modified { get; set; }
    public bool Deleted { get; set; }
    public JsonObject? Data { get; set; }
}

public class SyncFile
{
    public int Format { get; set; } = 1;
    public string Device { get; set; } = "";
    public DateTime Written { get; set; }
    public List<SyncRecord> Records { get; set; } = new();
    public List<HistoryEntry> History { get; set; } = new();
    public List<RemoteTab> OpenTabs { get; set; } = new();
}

/// Sync between your PCs through a folder they both see (OneDrive, Google
/// Drive, a network share). Each PC writes only its own file, so the cloud
/// service never has two PCs writing one file; each reads the others' files
/// and takes whatever changed there more recently than here.
///
/// Changes aren't tracked as they happen: each round compares what is here
/// now with what was here last round, and anything different is stamped
/// with the time. That catches every change, from wherever it came.
///
/// Synced: spaces, pinned tabs and Essentials, bookmarks, history, things
/// hidden on sites, sites the ad blocker is off for. Open tabs aren't merged;
/// they're listed under "Tabs from other devices". Passwords stay on each PC.
public static class Sync
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    static DispatcherTimer? timer, debounce;
    static FileSystemWatcher? watcher;
    static string? lastWritten;
    static bool busy;

    /// This PC's name (MINZERO_DEVICE overrides it, for testing two "PCs" on one).
    public static string Device => Environment.GetEnvironmentVariable("MINZERO_DEVICE") ?? Environment.MachineName;

    public static string? Folder(Settings s) =>
        string.IsNullOrWhiteSpace(s.SyncFolder) ? null : Path.Combine(s.SyncFolder, "Minzero Sync");

    public static string Status { get; private set; } = "Off";

    /// Sync files are encrypted (see SyncCrypto); the name says so.
    const string Ext = ".mzsync";

    public static void Start(MainWindow main)
    {
        Stop();
        var folder = Folder(main.S);
        if (folder == null) { Status = "Off"; return; }
        if (LocalSecret.Unprotect(main.S.SyncSecret) == null) { Status = "Waiting for a passphrase"; return; }
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) { Status = "Can't use that folder: " + ex.Message; return; }

        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        timer.Tick += (_, _) => Now(main);
        timer.Start();
        debounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        debounce.Tick += (_, _) => { debounce.Stop(); Now(main); };
        try
        {
            watcher = new FileSystemWatcher(folder, "*" + Ext) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            FileSystemEventHandler changed = (_, e) =>
            {
                if (string.Equals(Path.GetFileNameWithoutExtension(e.Name), Device, StringComparison.OrdinalIgnoreCase)) return;
                main.Dispatcher.BeginInvoke(() => { debounce.Stop(); debounce.Start(); });
            };
            watcher.Changed += changed;
            watcher.Created += changed;
            watcher.Renamed += (s, e) => changed(s, e);
            watcher.EnableRaisingEvents = true;
        }
        catch { }
        main.Dispatcher.BeginInvoke(() => Now(main), DispatcherPriority.Background);
    }

    public static void Stop()
    {
        timer?.Stop();
        debounce?.Stop();
        watcher?.Dispose();
        timer = null; debounce = null; watcher = null;
    }

    // ---- what is here now ----

    static string Hash(params object?[] parts)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\u001f", parts.Select(p => p?.ToString() ?? ""))));
        return Convert.ToHexString(bytes, 0, 12);
    }

    static Dictionary<string, (string Hash, JsonObject Data)> Local(MainWindow main)
    {
        var items = new Dictionary<string, (string, JsonObject)>();
        foreach (var b in main.Bookmarks)
            items["bm|" + b.Url] = (Hash(b.Title, b.Folder), new JsonObject { ["url"] = b.Url, ["title"] = b.Title, ["folder"] = b.Folder, ["added"] = b.Added });
        for (var i = 0; i < main.Spaces.Count; i++)
        {
            var s = main.Spaces[i];
            items["sp|" + s.Id] = (Hash(s.Name, s.Icon, s.Color), new JsonObject { ["id"] = s.Id, ["name"] = s.Name, ["icon"] = s.Icon, ["color"] = s.Color, ["order"] = i });
        }
        var order = 0;
        foreach (var t in main.Tabs.Where(t => (t.Pinned || t.Essential) && !t.Private))
        {
            var home = t.PinnedUrl ?? t.Url;
            items["pin|" + t.Id] = (Hash(home, t.Pinned, t.Essential, t.SpaceId), new JsonObject
            {
                ["id"] = t.Id, ["url"] = home, ["title"] = t.Title, ["pinned"] = t.Pinned, ["essential"] = t.Essential,
                ["space"] = t.SpaceId, ["order"] = order++,
            });
        }
        foreach (var (host, list) in main.S.Hidden)
            foreach (var sel in list)
                items["hide|" + host + "|" + sel] = ("1", new JsonObject { ["host"] = host, ["selector"] = sel });
        foreach (var host in main.S.ShieldPaused)
            items["pause|" + host] = ("1", new JsonObject { ["host"] = host });
        return items;
    }

    // ---- one round ----

    /// A new passphrase: everything is written again, locked with it.
    public static void SetPassphrase(MainWindow main, string passphrase)
    {
        main.S.SyncSecret = LocalSecret.Protect(passphrase);
        main.SaveSettings();
        lastWritten = null;
    }

    public static void Now(MainWindow main, bool writeOnly = false)
    {
        var folder = Folder(main.S);
        var pass = LocalSecret.Unprotect(main.S.SyncSecret);
        if (folder == null || pass == null || busy) return;
        busy = true;
        try
        {
            Directory.CreateDirectory(folder);
            var state = Store.Load<Dictionary<string, SyncRecord>>("sync_state.json");
            var now = DateTime.UtcNow;
            Stamp(state, Local(main), now);

            var changedHere = false;
            if (!writeOnly)
            {
                var devices = new List<RemoteDevice>();
                var locked = new List<string>();
                foreach (var file in Directory.GetFiles(folder, "*" + Ext))
                {
                    var device = Path.GetFileNameWithoutExtension(file);
                    if (string.Equals(device, Device, StringComparison.OrdinalIgnoreCase)) continue;
                    SyncFile? other;
                    try
                    {
                        byte[] raw;
                        using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            raw = new byte[fs.Length];
                            fs.ReadExactly(raw);
                        }
                        var plain = SyncCrypto.Unlock(raw, pass);
                        if (plain == null) { locked.Add(device); continue; } // another passphrase (or tampered with)
                        other = JsonSerializer.Deserialize<SyncFile>(plain);
                    }
                    catch { continue; } // half-written by the cloud service: next round
                    if (other == null) continue;
                    foreach (var r in other.Records)
                    {
                        state.TryGetValue(r.Key, out var mine);
                        var newer = mine == null || r.Modified > mine.Modified;
                        var different = mine == null || mine.Hash != r.Hash || mine.Deleted != r.Deleted;
                        if (!newer || !different) continue;
                        if (Apply(main, r)) changedHere = true;
                        state[r.Key] = new SyncRecord { Key = r.Key, Hash = r.Hash, Modified = r.Modified, Deleted = r.Deleted };
                    }
                    if (MergeHistory(main, other.History)) changedHere = true;
                    devices.Add(new RemoteDevice { Name = other.Device, Source = "Minzero", Updated = other.Written.ToLocalTime(), Tabs = other.OpenTabs });
                }
                main.SetRemoteDevices("Minzero", devices);
                lastLocked = locked;
                if (changedHere)
                {
                    main.AfterSync();
                    // What was just taken in is what's here now: recorded with the other PC's times.
                    var applied = Local(main);
                    foreach (var (key, item) in applied)
                        if (state.TryGetValue(key, out var rec) && !rec.Deleted) rec.Hash = item.Hash;
                }
            }

            Write(main, folder, state, pass);
            Store.Save("sync_state.json", state);
            Status = lastLocked.Count > 0
                ? $"Can't open the file from {string.Join(", ", lastLocked)}: is the passphrase the same on both PCs?"
                : $"On, encrypted: last synced {DateTime.Now:HH:mm}";
        }
        catch (Exception ex)
        {
            Status = "Sync trouble: " + ex.Message;
            MainWindow.Log(ex);
        }
        finally { busy = false; }
    }

    /// Anything new or different since last round gets today's time; anything
    /// gone becomes a deletion.
    static void Stamp(Dictionary<string, SyncRecord> state, Dictionary<string, (string Hash, JsonObject Data)> local, DateTime now)
    {
        foreach (var (key, item) in local)
        {
            if (!state.TryGetValue(key, out var rec)) state[key] = new SyncRecord { Key = key, Hash = item.Hash, Modified = now };
            else if (rec.Deleted || rec.Hash != item.Hash) { rec.Hash = item.Hash; rec.Deleted = false; rec.Modified = now; }
        }
        foreach (var rec in state.Values)
            if (!rec.Deleted && !local.ContainsKey(rec.Key)) { rec.Deleted = true; rec.Modified = now; }
    }

    static List<string> lastLocked = new();

    static void Write(MainWindow main, string folder, Dictionary<string, SyncRecord> state, string pass)
    {
        var local = Local(main);
        var file = new SyncFile
        {
            Device = Device,
            Written = DateTime.UtcNow,
            Records = state.Values
                .Where(r => !r.Deleted || (DateTime.UtcNow - r.Modified).TotalDays < 90) // deletions are kept a while, then forgotten
                .Select(r => new SyncRecord { Key = r.Key, Hash = r.Hash, Modified = r.Modified, Deleted = r.Deleted, Data = r.Deleted ? null : local.GetValueOrDefault(r.Key).Data })
                .ToList(),
            History = main.History.Values.OrderByDescending(h => h.LastVisit).Take(3000).ToList(),
            OpenTabs = main.Tabs.Where(t => !t.Pinned && !t.Essential && !t.Private && Web.IsWeb(t.Url))
                .Select(t => new RemoteTab { Title = t.Label, Url = t.Url, LastUsed = t.LastActive }).ToList(),
        };
        // Written only when it says something new, so the cloud service isn't kept busy.
        var probe = JsonSerializer.Serialize(new { file.Records, file.History, file.OpenTabs }, Json);
        if (probe == lastWritten) return;
        lastWritten = probe;
        var path = Path.Combine(folder, Device + Ext);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, SyncCrypto.Lock(JsonSerializer.SerializeToUtf8Bytes(file, Json), pass));
        File.Move(tmp, path, true);
        try { File.Delete(Path.Combine(folder, Device + ".json")); } catch { } // an unencrypted file from before
    }

    // ---- taking in a change from another PC ----

    static string Str(JsonObject? d, string k) => d?[k]?.GetValue<string>() ?? "";
    static bool Bool(JsonObject? d, string k) => d?[k]?.GetValue<bool>() ?? false;
    static int Int(JsonObject? d, string k) => d?[k]?.GetValue<int>() ?? 0;

    static bool Apply(MainWindow main, SyncRecord r)
    {
        var kind = r.Key[..r.Key.IndexOf('|')];
        var id = r.Key[(r.Key.IndexOf('|') + 1)..];
        var d = r.Data;
        switch (kind)
        {
            case "bm":
                main.Bookmarks.RemoveAll(b => b.Url == id);
                if (!r.Deleted)
                    main.Bookmarks.Insert(0, new Bookmark { Url = id, Title = Str(d, "title"), Folder = Str(d, "folder"), Added = d?["added"]?.GetValue<DateTime>() ?? DateTime.Now });
                return true;

            case "sp":
                var space = main.Spaces.FirstOrDefault(s => s.Id == id);
                if (r.Deleted) { if (space != null && main.Spaces.Count > 1) main.DeleteSpace(space, ask: false); return true; }
                if (space == null)
                {
                    space = new Space { Id = id };
                    main.Spaces.Insert(Math.Clamp(Int(d, "order"), 0, main.Spaces.Count), space);
                }
                space.Name = Str(d, "name");
                space.Icon = Str(d, "icon");
                space.Color = Str(d, "color");
                return true;

            case "pin":
                var tab = main.Tabs.FirstOrDefault(t => t.Id == id);
                if (r.Deleted) { if (tab != null) main.CloseTab(tab, force: true); return true; }
                var spaceId = Str(d, "space");
                if (main.Spaces.All(s => s.Id != spaceId)) spaceId = main.Current.Id;
                if (tab == null)
                {
                    tab = new TabItem { Id = id, Url = Str(d, "url"), Title = Str(d, "title"), Asleep = true };
                    tab.Icon = Favicons.Load(tab.Host);
                    main.Tabs.Add(tab);
                }
                tab.PinnedUrl = Str(d, "url");
                tab.Pinned = Bool(d, "pinned");
                tab.Essential = Bool(d, "essential");
                tab.SpaceId = spaceId;
                if (tab.View == null) tab.Url = tab.PinnedUrl;
                return true;

            case "hide":
                var host = Str(d, "host");
                var sel = Str(d, "selector");
                if (r.Deleted)
                {
                    var bar = id.IndexOf('|');
                    host = id[..bar]; sel = id[(bar + 1)..];
                    if (main.S.Hidden.TryGetValue(host, out var l)) { l.Remove(sel); if (l.Count == 0) main.S.Hidden.Remove(host); }
                }
                else
                {
                    if (!main.S.Hidden.TryGetValue(host, out var l)) main.S.Hidden[host] = l = new List<string>();
                    if (!l.Contains(sel)) l.Add(sel);
                }
                return true;

            case "pause":
                main.S.ShieldPaused.Remove(id);
                if (!r.Deleted) main.S.ShieldPaused.Add(id);
                return true;
        }
        return false;
    }

    static bool MergeHistory(MainWindow main, List<HistoryEntry> theirs)
    {
        var changed = false;
        foreach (var h in theirs)
        {
            if (string.IsNullOrEmpty(h.Url)) continue;
            if (main.History.TryGetValue(h.Url, out var mine))
            {
                if (h.LastVisit > mine.LastVisit) { mine.LastVisit = h.LastVisit; mine.Visits = Math.Max(mine.Visits, h.Visits); if (!string.IsNullOrWhiteSpace(h.Title)) mine.Title = h.Title; changed = true; }
            }
            else { main.History[h.Url] = h; changed = true; }
        }
        return changed;
    }
}
