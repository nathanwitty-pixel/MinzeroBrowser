using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;

namespace Minzero;

public abstract class Notify : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

/// One page. Its web view is made only when the tab is first shown, and
/// thrown away again when the tab has slept long enough.
public class TabItem : Notify
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    string _url = "";
    public string Url { get => _url; set { if (Set(ref _url, value)) Raise(nameof(Host)); } }

    string _title = "";
    public string Title { get => _title; set { if (Set(ref _title, value)) Raise(nameof(Label)); } }

    bool _pinned;
    public bool Pinned { get => _pinned; set => Set(ref _pinned, value); }

    bool _essential;
    public bool Essential { get => _essential; set => Set(ref _essential, value); }

    /// The address a pinned tab goes back to (Zen's "reset pinned tab").
    public string? PinnedUrl { get; set; }

    public string SpaceId { get; set; } = "";

    /// The other half of a split, by tab id.
    public string? SplitWith { get; set; }
    public bool SplitLeft { get; set; }
    public double SplitRatio { get; set; } = 0.5;

    public DateTime LastActive { get; set; } = DateTime.Now;

    // ---- live state, never saved ----

    [JsonIgnore] public bool Private { get; set; }
    [JsonIgnore] public WebView2? View { get; set; }
    [JsonIgnore] public bool ReaderOn { get; set; }
    /// The web view being made, so two callers never make two.
    [JsonIgnore] public Task? Creating { get; set; }
    /// A tab opened by a page (window.open): the page fills it, we don't navigate it.
    [JsonIgnore] public bool NoInitialNav { get; set; }
    [JsonIgnore] public string? StartScriptId { get; set; }
    /// The http:// address this tab was upgraded from, while the https:// try is loading.
    [JsonIgnore] public string? UpgradedFrom { get; set; }
    /// A site you said "load anyway" to, for this one visit.
    [JsonIgnore] public string? HttpOnce { get; set; }
    /// Where the browser it was imported from had its icon.
    [JsonIgnore] public string? ImportedIcon { get; set; }

    bool _selected;
    [JsonIgnore] public bool IsSelected { get => _selected; set => Set(ref _selected, value); }

    bool _loading;
    [JsonIgnore] public bool IsLoading { get => _loading; set => Set(ref _loading, value); }

    bool _audio;
    [JsonIgnore] public bool PlayingAudio { get => _audio; set { if (Set(ref _audio, value)) Raise(nameof(AudioGlyph)); } }

    bool _muted;
    [JsonIgnore] public bool Muted { get => _muted; set { if (Set(ref _muted, value)) Raise(nameof(AudioGlyph)); } }

    [JsonIgnore] public string AudioGlyph => Muted ? "" : PlayingAudio ? "" : "";

    bool _asleep = true;
    [JsonIgnore] public bool Asleep { get => _asleep; set => Set(ref _asleep, value); }

    ImageSource? _icon;
    [JsonIgnore] public ImageSource? Icon { get => _icon; set { if (Set(ref _icon, value)) Raise(nameof(HasIcon)); } }
    [JsonIgnore] public bool HasIcon => _icon != null;

    [JsonIgnore] public string Host => Web.HostOf(Url);
    [JsonIgnore] public string Label => (Private ? "(Private) " : "") +
        (string.IsNullOrWhiteSpace(Title) ? (string.IsNullOrEmpty(Host) ? "New tab" : Host) : Title);
    [JsonIgnore] public string Letter => (Host.Length > 0 ? Host.TrimStart('w', '.').FirstOrDefault('?') : '?').ToString().ToUpperInvariant();

    bool _inSplit;
    [JsonIgnore] public bool InSplit { get => _inSplit; set => Set(ref _inSplit, value); }

    public void Touch() => LastActive = DateTime.Now;
}

public class Space : Notify
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    string _name = "Space";
    public string Name { get => _name; set => Set(ref _name, value); }
    string _icon = "";
    /// An emoji or a letter.
    public string Icon { get => _icon; set { if (Set(ref _icon, value)) Raise(nameof(Badge)); } }
    string _color = "#7c5cff";
    public string Color { get => _color; set { if (Set(ref _color, value)) Raise(nameof(Brush)); } }

    [JsonIgnore] public string Badge => string.IsNullOrWhiteSpace(Icon) ? (Name.FirstOrDefault('?')).ToString().ToUpperInvariant() : Icon;
    [JsonIgnore] public Brush Brush => Theme.BrushOf(Color);

    bool _current;
    [JsonIgnore] public bool IsCurrent { get => _current; set => Set(ref _current, value); }

    public string? SelectedTabId { get; set; }
}

public class SessionData
{
    public List<Space> Spaces { get; set; } = new();
    public List<TabItem> Tabs { get; set; } = new();
    public string? CurrentSpaceId { get; set; }
    public double SidebarWidth { get; set; } = 260;
    public bool SidebarHidden { get; set; }
    public double[]? WindowBounds { get; set; }
    public bool Maximized { get; set; }
}

public class Settings
{
    public string SearchEngine { get; set; } = "Google";
    public string Theme { get; set; } = "System"; // System, Light, Dark
    public bool ShieldOn { get; set; } = true;
    public List<string> ShieldPaused { get; set; } = new();
    public bool StrictTracking { get; set; } = true;
    public int SleepAfterMinutes { get; set; } = 30;
    public bool CheckUpdates { get; set; } = true;
    public string UpdateRepo { get; set; } = "nathanwitty-pixel/MinzeroBrowser";
    public DateTime LastUpdateCheck { get; set; }
    public bool ZenImported { get; set; }
    public bool SavePasswords { get; set; } = true;
    /// Alt+click a link to see it over the page (Zen's Glance).
    public bool GlanceOn { get; set; } = true;
    /// A folder both PCs see (OneDrive, Google Drive...): each writes its own file there.
    public string? SyncFolder { get; set; }
    /// The sync passphrase, locked to this Windows account (see LocalSecret).
    public string? SyncSecret { get; set; }
    /// http:// addresses are tried as https:// first; a site without it asks before loading.
    public bool HttpsOnly { get; set; } = true;
    /// Sites you said yes to loading without https.
    public List<string> HttpAllowed { get; set; } = new();
    /// The encrypted DNS provider last chosen (Windows does the encrypting; see SecureDns).
    public string SecureDnsProvider { get; set; } = "Cloudflare";
    /// A Firefox-family profile (Firefox, Zen, Waterfox...) kept linked: its
    /// bookmarks, history and other devices' tabs come in as they change.
    public string? LinkedProfile { get; set; }
    public DateTime LastExtensionUpdateCheck { get; set; }
    public bool Autofill { get; set; } = true;
    /// Selectors hidden for good, per site (Hide anything, Ctrl+Shift+H).
    public Dictionary<string, List<string>> Hidden { get; set; } = new();
    public List<string> PinnedExtensions { get; set; } = new();
}

public class HistoryEntry
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime LastVisit { get; set; }
    public int Visits { get; set; }
}

public class Bookmark
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Folder { get; set; } = "";
    public DateTime Added { get; set; } = DateTime.Now;
}

public static class Paths
{
    // MINZERO_HOME puts everything in one folder of its own (for testing).
    static readonly string? Home = Environment.GetEnvironmentVariable("MINZERO_HOME");
    public static readonly string Data = Dir(Home != null ? Path.Combine(Home, "Data") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MinzeroBrowser"));
    public static readonly string Local = Dir(Home != null ? Path.Combine(Home, "Local") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MinzeroBrowser"));
    public static readonly string WebData = Dir(Path.Combine(Local, "WebView"));
    public static readonly string Favicons = Dir(Path.Combine(Local, "Favicons"));
    public static readonly string Extensions = Dir(Path.Combine(Data, "Extensions"));
    public static readonly string Updates = Path.Combine(Local, "Update");

    static string Dir(string p) { Directory.CreateDirectory(p); return p; }
    public static string File(string name) => Path.Combine(Data, name);
}

/// Small JSON files, written whole and atomically.
public static class Store
{
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static T Load<T>(string name) where T : new()
    {
        var path = Paths.File(name);
        foreach (var p in new[] { path, path + ".bak" })
        {
            try
            {
                if (File.Exists(p)) return JsonSerializer.Deserialize<T>(File.ReadAllText(p), Options) ?? new T();
            }
            catch { /* torn file: try the backup */ }
        }
        return new T();
    }

    public static void Save<T>(string name, T value)
    {
        var path = Paths.File(name);
        var tmp = path + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
            if (File.Exists(path)) File.Copy(path, path + ".bak", true);
            File.Move(tmp, path, true);
        }
        catch { }
    }
}
