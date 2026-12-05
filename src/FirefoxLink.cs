using System.IO;
using System.Windows.Threading;

namespace Minzero;

/// Keeps Minzero in step with a Firefox-family profile on this PC (Firefox,
/// Zen, Waterfox...). When that profile is signed in to a Firefox account,
/// Firefox Sync has already brought your other devices' data into it, so this
/// is how Minzero gets your Firefox bookmarks, history and the tabs open on
/// your phone and other computers, without your Firefox password.
///
/// It reads, and never writes, the other browser's files: new bookmarks and
/// history come in, and a bookmark you delete here stays deleted.
public static class FirefoxLink
{
    static DispatcherTimer? timer;
    public static string Status { get; private set; } = "Not linked";

    public static (string Browser, string Name, string Folder)? Linked(Settings s) =>
        s.LinkedProfile == null ? null
        : ZenImport.AllMozillaProfiles().Cast<(string, string, string)?>().FirstOrDefault(p => string.Equals(p!.Value.Item3, s.LinkedProfile, StringComparison.OrdinalIgnoreCase));

    public static void Start(MainWindow main)
    {
        timer?.Stop();
        if (main.S.LinkedProfile == null || !Directory.Exists(main.S.LinkedProfile)) { Status = "Not linked"; main.SetRemoteDevices("Firefox", new()); return; }
        timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        timer.Tick += (_, _) => _ = Pull(main);
        timer.Start();
        _ = Pull(main);
    }

    public static async Task<string> Pull(MainWindow main)
    {
        var folder = main.S.LinkedProfile;
        if (folder == null || !Directory.Exists(folder)) return Status = "Not linked";
        var browser = Linked(main.S)?.Browser ?? "Firefox";
        try
        {
            var (places, devices) = await Task.Run(() => (ZenImport.ReadPlacesOnly(folder), ZenImport.ReadSyncedTabs(folder, browser)));
            var seen = Store.Load<HashSet<string>>("firefox_link_seen.json");
            var known = new HashSet<string>(main.Bookmarks.Select(b => b.Url));
            int added = 0;
            foreach (var b in places.Bookmarks)
            {
                if (!seen.Add(b.Url) || !known.Add(b.Url)) continue; // already brought once: a delete here sticks
                main.Bookmarks.Add(b);
                added++;
            }
            int visits = 0;
            foreach (var h in places.History)
            {
                if (main.History.TryGetValue(h.Url, out var mine))
                {
                    if (h.LastVisit > mine.LastVisit) { mine.LastVisit = h.LastVisit; mine.Visits = Math.Max(mine.Visits, h.Visits); visits++; }
                }
                else { main.History[h.Url] = h; visits++; }
            }
            Store.Save("firefox_link_seen.json", seen);
            main.SetRemoteDevices("Firefox", devices);
            if (added > 0 || visits > 0) main.AfterSync();
            return Status = $"Linked to {browser}: {devices.Count} other device{(devices.Count == 1 ? "" : "s")}, last checked {DateTime.Now:HH:mm}" +
                            (added > 0 ? $", {added} new bookmark{(added == 1 ? "" : "s")}" : "");
        }
        catch (Exception ex)
        {
            MainWindow.Log(ex);
            return Status = "Couldn't read it: " + ex.Message;
        }
    }
}
