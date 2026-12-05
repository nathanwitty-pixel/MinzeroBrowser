using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace Minzero;

public partial class MainWindow : Window
{
    public Settings S = Store.Load<Settings>("settings.json");
    readonly SessionData session = Store.Load<SessionData>("session.json");

    /// Every tab, in sidebar order.
    public readonly List<TabItem> Tabs = new();
    public readonly ObservableCollection<Space> Spaces = new();
    public Space Current = null!;
    public TabItem? Selected;

    public readonly Dictionary<string, HistoryEntry> History = new();
    public List<Bookmark> Bookmarks;
    readonly Stack<TabItem> closed = new();

    public CoreWebView2Environment? Env;
    readonly TaskCompletionSource envReady = new();
    public CoreWebView2Profile? Profile;
    WebView2? serviceView;

    readonly ObservableCollection<TabItem> essentials = new(), pinned = new(), open = new();
    public readonly ObservableCollection<ExtensionInfo> PinnedExtensions = new();
    public List<ExtensionInfo> AllExtensions = new();

    readonly DispatcherTimer saveTimer, sleepTimer;
    bool historyDirty;
    readonly string[] startArgs;
    TabItem? leftTab, rightTab;

    // ---- motion ----
    bool staggerAll = true;
    TabItem? justAdded;
    DispatcherTimer? staggerTimer;

    /// The next lists drawn come in one after another, as on a space switch.
    void Stagger()
    {
        staggerAll = true;
        staggerTimer?.Stop();
        staggerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        staggerTimer.Tick += (_, _) => { staggerTimer!.Stop(); staggerAll = false; };
        staggerTimer.Start();
    }

    void Row_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not TabItem t) return;
        if (staggerAll) Motion.In(el, -18, 0, Math.Min(VisibleOrder().IndexOf(t), 24) * 26);
        else if (t == justAdded) { Motion.In(el, -18, 0); justAdded = null; }
    }

    void Tile_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not TabItem t) return;
        if (staggerAll) Motion.Pop(el, essentials.IndexOf(t) * 30, from: 0.7);
        else if (t == justAdded) { Motion.Pop(el, 0, from: 0.7); justAdded = null; }
    }

    void Spinner_Loaded(object sender, RoutedEventArgs e) => Motion.Spin((UIElement)sender);

    public MainWindow(string[] args)
    {
        InitializeComponent();
        startArgs = args;

        foreach (var h in Store.Load<List<HistoryEntry>>("history.json"))
            if (!string.IsNullOrEmpty(h.Url)) History[h.Url] = h;
        Bookmarks = Store.Load<List<Bookmark>>("bookmarks.json");

        foreach (var s in session.Spaces) Spaces.Add(s);
        if (Spaces.Count == 0) Spaces.Add(new Space { Name = "Home", Color = "#7c5cff" });
        foreach (var t in session.Tabs)
        {
            if (!t.Essential && Spaces.All(s => s.Id != t.SpaceId)) t.SpaceId = Spaces[0].Id;
            t.Asleep = true;
            t.Icon = Favicons.Load(t.Host);
            Tabs.Add(t);
        }
        foreach (var t in Tabs)
            if (t.SplitWith != null && Partner(t) == null) t.SplitWith = null;
        Current = Spaces.FirstOrDefault(s => s.Id == session.CurrentSpaceId) ?? Spaces[0];

        SpaceList.ItemsSource = Spaces;
        EssentialList.ItemsSource = essentials;
        PinnedList.ItemsSource = pinned;
        TabList.ItemsSource = open;
        PinnedExtensionList.ItemsSource = PinnedExtensions;

        SideColumn.Width = new GridLength(Math.Clamp(session.SidebarWidth, 180, 480));
        if (session.SidebarHidden) SetSidebar(false);
        RestoreWindowBounds();
        ApplyTheme();
        Refresh();
        UpdateChrome();

        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); SaveAll(); };
        sleepTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        sleepTimer.Tick += (_, _) => SleepIdleTabs();
        sleepTimer.Start();

        Loaded += OnLoaded;
        Stagger();
        Closing += (_, _) => { SaveAll(); Sync.Now(this, writeOnly: true); };
        StateChanged += (_, _) => OnStateChanged();
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (S.Theme == "System") ApplyTheme(); });
        SourceInitialized += (_, _) => Native.KeepOffTaskbar(this);
        PreviewKeyDown += OnKey;
        PreviewMouseDown += OnMouseButtons;
    }

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            Extensions.ApplyPendingUpdates(); // before the engine has loaded any of them
            var options = new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = true };
            Env = await CoreWebView2Environment.CreateAsync(null, Paths.WebData, options);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, "Minzero Browser needs the Microsoft Edge WebView2 Runtime, which comes with Windows 11. " +
                "Install it from https://developer.microsoft.com/microsoft-edge/webview2/ and start Minzero Browser again.", "Minzero Browser");
            Close();
            return;
        }
        envReady.SetResult();

        var urls = UrlsFrom(startArgs);
        if (urls.Count > 0)
        {
            foreach (var u in urls) AddTab(u, select: u == urls[^1]);
        }
        else
        {
            var first = Tabs.FirstOrDefault(t => t.Id == Current.SelectedTabId) ?? open.FirstOrDefault() ?? pinned.FirstOrDefault();
            Select(first);
        }

        _ = LoadExtensions();

        if (!S.ZenImported && ZenImport.Available && Tabs.Count == 0 && Bookmarks.Count == 0)
        {
            S.ZenImported = true;
            SaveSettings();
            var answer = MessageBox.Show(this, "Bring your workspaces, Essentials, pinned and open tabs, bookmarks and history over from Zen?\n\n" +
                "Zen is left as it is. You can also do this later in Settings.", "Import from Zen", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes) ImportZen(ZenImport.Profiles().FirstOrDefault().Folder);
        }

        Sync.Start(this);
        FirefoxLink.Start(this);
        _ = CheckExtensionUpdates();

        var ready = await Updater.Check(S);
        SaveSettings();
        if (ready != null) ShowUpdateReady(ready);
    }

    public void ShowUpdateReady(string version)
    {
        UpdateButton.Content = $"Update {version} ready, restart";
        UpdateButton.Visibility = Visibility.Visible;
    }

    // ================= the sidebar's lists =================

    /// The lists, rebuilt from the one ordered list of tabs.
    public void Refresh()
    {
        Fill(essentials, Tabs.Where(t => t.Essential));
        Fill(pinned, Tabs.Where(t => !t.Essential && t.Pinned && t.SpaceId == Current.Id));
        Fill(open, Tabs.Where(t => !t.Essential && !t.Pinned && t.SpaceId == Current.Id));
        foreach (var s in Spaces) s.IsCurrent = s == Current;
        SpaceName.Text = Current.Name;
        SpaceIcon.Text = Current.Icon;
        SpaceIcon.Visibility = string.IsNullOrEmpty(Current.Icon) ? Visibility.Collapsed : Visibility.Visible;
        EssentialList.Visibility = essentials.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    static void Fill(ObservableCollection<TabItem> target, IEnumerable<TabItem> items)
    {
        var list = items.ToList();
        if (list.SequenceEqual(target)) return;
        target.Clear();
        foreach (var t in list) target.Add(t);
    }

    /// What Ctrl+Tab and Ctrl+1–9 walk through, top to bottom.
    List<TabItem> VisibleOrder() => essentials.Concat(pinned).Concat(open).ToList();

    // ================= choosing a tab =================

    public TabItem? Partner(TabItem? t) =>
        t?.SplitWith == null ? null : Tabs.FirstOrDefault(x => x.Id == t.SplitWith && x.SplitWith == t.Id);

    public void Select(TabItem? tab, bool focus = true)
    {
        if (tab != null && !tab.Essential && tab.SpaceId != Current.Id)
        {
            var space = Spaces.FirstOrDefault(s => s.Id == tab.SpaceId);
            if (space != null) { Current = space; ApplyTheme(); Refresh(); }
        }
        var partner = Partner(tab);
        foreach (var t in Tabs)
        {
            var shown = t == tab || t == partner;
            t.IsSelected = shown;
            t.InSplit = shown && partner != null;
            if (!shown) Hide(t);
        }
        Selected = tab;
        Layout(tab, partner);
        if (tab == null)
        {
            if (EmptyState.Visibility != Visibility.Visible) Motion.In(EmptyState, 0, 20, 100, 800);
            EmptyState.Visibility = Visibility.Visible;
            UpdateChrome();
            return;
        }
        EmptyState.Visibility = Visibility.Collapsed;
        tab.Touch();
        Current.SelectedTabId = tab.Id;
        _ = Show(tab, focus);
        if (partner != null) { partner.Touch(); _ = Show(partner, false); }
        UpdateChrome();
        QueueSave();
    }

    void Layout(TabItem? tab, TabItem? partner)
    {
        if (tab != null && partner != null)
        {
            leftTab = tab.SplitLeft ? tab : partner;
            rightTab = leftTab == tab ? partner : tab;
            var r = Math.Clamp(leftTab.SplitRatio, 0.15, 0.85);
            LeftPane.Width = new GridLength(r, GridUnitType.Star);
            RightPane.Width = new GridLength(1 - r, GridUnitType.Star);
            PaneGap.Width = new GridLength(8);
            PaneSplitter.Visibility = Visibility.Visible;
        }
        else
        {
            leftTab = tab;
            rightTab = null;
            LeftPane.Width = new GridLength(1, GridUnitType.Star);
            RightPane.Width = new GridLength(0);
            PaneGap.Width = new GridLength(0);
            PaneSplitter.Visibility = Visibility.Collapsed;
        }
    }

    async Task Show(TabItem tab, bool focus)
    {
        await EnsureView(tab);
        var v = tab.View;
        if (v == null) return;
        if (tab != Selected && tab != Partner(Selected)) { v.Visibility = Visibility.Collapsed; return; }
        Grid.SetColumn(v, tab == rightTab ? 2 : 0);
        v.Visibility = Visibility.Visible;
        try { if (v.CoreWebView2 != null) v.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; } catch { }
        if (focus) v.Focus();
        if (tab == Selected) UpdateChrome();
    }

    void Hide(TabItem t)
    {
        if (t.View == null) return;
        t.View.Visibility = Visibility.Collapsed;
        try { if (t.View.CoreWebView2 != null) t.View.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low; } catch { }
    }

    public Task EnsureView(TabItem tab) => tab.Creating ??= CreateView(tab);

    async Task CreateView(TabItem tab)
    {
        await envReady.Task;
        var view = new WebView2
        {
            Visibility = Visibility.Hidden,
            DefaultBackgroundColor = Theme.Dark ? System.Drawing.Color.FromArgb(255, 28, 28, 32) : System.Drawing.Color.White,
        };
        tab.View = view;
        tab.Asleep = false;
        PageHost.Children.Add(view);
        Grid.SetColumn(view, tab == rightTab ? 2 : 0);
        var o = Env!.CreateCoreWebView2ControllerOptions();
        o.ProfileName = tab.Private ? "Private" : "Default";
        o.IsInPrivateModeEnabled = tab.Private;
        try { await view.EnsureCoreWebView2Async(Env, o); }
        catch (Exception ex) { Log(ex); return; }
        if (tab.View != view) return; // closed while it was being made
        await Configure(tab, view);
        if (!tab.NoInitialNav && !string.IsNullOrEmpty(tab.Url)) Go(tab, tab.Url);
        tab.NoInitialNav = false;
    }

    public void Go(TabItem tab, string url)
    {
        tab.Url = url;
        var core = tab.View?.CoreWebView2;
        if (core == null) { _ = EnsureView(tab); return; }
        try { core.Navigate(url); }
        catch { try { core.Navigate(Web.ToUrl(url, S.SearchEngine)); } catch { } }
    }

    /// A tab's web view thrown away; the tab keeps its address and wakes on click.
    void Unload(TabItem t)
    {
        var v = t.View;
        t.View = null;
        t.Creating = null;
        t.Asleep = true;
        t.IsLoading = false;
        t.PlayingAudio = false;
        t.ReaderOn = false;
        if (v != null)
        {
            PageHost.Children.Remove(v);
            try { v.Dispose(); } catch { }
        }
    }

    void SleepIdleTabs()
    {
        if (S.SleepAfterMinutes <= 0) return;
        var cutoff = DateTime.Now.AddMinutes(-S.SleepAfterMinutes);
        foreach (var t in Tabs.ToList())
            if (t.View != null && !t.IsSelected && !t.PlayingAudio && t.LastActive < cutoff)
                Unload(t);
        if (historyDirty) SaveHistory();
    }

    // ================= opening and closing =================

    // ================= other devices, sync =================

    readonly Dictionary<string, List<RemoteDevice>> remote = new();

    /// Tabs open elsewhere: other PCs' Minzero, and devices on your Firefox account.
    public IEnumerable<RemoteDevice> RemoteDevices => remote.Values.SelectMany(x => x);

    public void SetRemoteDevices(string source, List<RemoteDevice> devices) => remote[source] = devices;

    /// After another PC's or Firefox's changes came in: lists, pages and files brought up to date.
    public void AfterSync()
    {
        foreach (var t in Tabs) if (!t.Essential && Spaces.All(s => s.Id != t.SpaceId)) t.SpaceId = Current.Id;
        // A new PC's empty starting space beside one of the same name from the other PC: only one is kept.
        foreach (var empty in Spaces.Where(s => Tabs.All(t => t.SpaceId != s.Id || t.Essential) &&
                                                Spaces.Any(o => o != s && o.Name == s.Name)).ToList())
            if (Spaces.Count > 1 && Spaces.Count(o => o.Name == empty.Name) > 1) Spaces.Remove(empty);
        if (!Spaces.Contains(Current)) Current = Spaces[0];
        Refresh();
        UpdateChrome();
        Store.Save("bookmarks.json", Bookmarks);
        historyDirty = true;
        SaveAll();
        _ = RefreshPageScripts();
    }

    public void ShowRemoteTabs() => ListWindow.Open(this, "Tabs from other devices",
        q => RemoteDevices.OrderByDescending(d => d.Updated)
            .SelectMany(d => d.Tabs.OrderByDescending(t => t.LastUsed).Select(t => (d, t)))
            .Where(x => Matches(x.t.Title + " " + x.t.Url + " " + x.d.Name, q))
            .Take(400)
            .Select(x => new PaletteItem { Title = x.t.Title, Detail = Web.Pretty(x.t.Url), Hint = x.d.Name, Url = x.t.Url, Glyph = x.d.Source == "Minzero" ? "" : "", Icon = Favicons.Load(Web.HostOf(x.t.Url)) }),
        item => AddTab(item.Url!),
        _ => { },
        empty: S.SyncFolder == null && S.LinkedProfile == null
            ? "Nothing here yet. Turn on sync between your PCs, or link your Firefox account's profile, in Settings > Sync."
            : "No tabs open on your other devices right now.");

    public Task EnsureEnvironment() => envReady.Task;

    /// Where the page is drawn, on screen, in WPF's units.
    public Rect PageArea()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var p = PageBorder.PointToScreen(new Point(0, 0));
        return new Rect(p.X / dpi.DpiScaleX, p.Y / dpi.DpiScaleY, PageBorder.ActualWidth, PageBorder.ActualHeight);
    }

    public TabItem AddTab(string url, bool select = true, TabItem? opener = null, bool isPrivate = false)
    {
        var t = new TabItem { Url = url, SpaceId = Current.Id, Private = isPrivate, Asleep = true };
        justAdded = t;
        var at = -1;
        if (opener != null && !opener.Pinned && !opener.Essential) at = Tabs.IndexOf(opener) + 1;
        if (at <= 0) Tabs.Add(t); else Tabs.Insert(at, t);
        Refresh();
        if (select) Select(t);
        else _ = EnsureView(t);
        QueueSave();
        return t;
    }

    public void CloseTab(TabItem tab, bool force = false)
    {
        var wasShown = tab == Selected || tab == Partner(Selected);
        var partner = Partner(tab);
        if ((tab.Pinned || tab.Essential) && !force)
        {
            // A pinned tab is put to sleep rather than closed, back on its own page.
            Unload(tab);
            if (!string.IsNullOrEmpty(tab.PinnedUrl)) tab.Url = tab.PinnedUrl;
            if (partner != null) { partner.SplitWith = null; tab.SplitWith = null; }
            if (wasShown) Select(partner ?? open.LastOrDefault());
            QueueSave();
            return;
        }
        var list = VisibleOrder();
        var index = list.IndexOf(tab);
        if (partner != null) { partner.SplitWith = null; tab.SplitWith = null; }
        Unload(tab);
        Tabs.Remove(tab);
        if (!tab.Private && Web.IsWeb(tab.Url)) closed.Push(tab);
        Refresh();
        if (wasShown)
        {
            if (partner != null) Select(partner);
            else
            {
                var rest = open.ToList();
                var openIndex = list.Where(x => !x.Pinned && !x.Essential).ToList().IndexOf(tab);
                TabItem? next = rest.Count == 0 ? null : rest[Math.Clamp(openIndex, 0, rest.Count - 1)];
                Select(next ?? pinned.LastOrDefault());
            }
        }
        QueueSave();
    }

    void Reopen()
    {
        if (closed.Count == 0) return;
        var t = closed.Pop();
        var space = Spaces.FirstOrDefault(s => s.Id == t.SpaceId);
        if (space != null && space != Current) SwitchSpace(space);
        AddTab(t.Url);
    }

    public void Duplicate(TabItem t) => AddTab(t.Url, true, t, t.Private);

    // ================= split view =================

    public void SplitWith(TabItem left, TabItem right)
    {
        foreach (var t in new[] { left, right })
        {
            var p = Partner(t);
            if (p != null) p.SplitWith = null;
        }
        left.SplitWith = right.Id; left.SplitLeft = true; left.SplitRatio = 0.5;
        right.SplitWith = left.Id; right.SplitLeft = false;
        if (!right.Pinned && !right.Essential && !left.Pinned && !left.Essential)
        {
            right.SpaceId = left.SpaceId;
            Tabs.Remove(right);
            Tabs.Insert(Tabs.IndexOf(left) + 1, right);
        }
        Refresh();
        Select(right);
    }

    public void Unsplit(TabItem t)
    {
        var p = Partner(t);
        t.SplitWith = null;
        if (p != null) p.SplitWith = null;
        Select(t);
    }

    void PaneSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (leftTab == null) return;
        var total = LeftPane.ActualWidth + RightPane.ActualWidth;
        if (total > 0) leftTab.SplitRatio = LeftPane.ActualWidth / total;
        QueueSave();
    }

    // ================= spaces =================

    public void SwitchSpace(Space space)
    {
        if (space == Current) return;
        SideScroll.ScrollToTop();
        var forward = Spaces.IndexOf(space) > Spaces.IndexOf(Current);
        Stagger();
        Current = space;
        ApplyTheme();
        Refresh();
        var t = Tabs.FirstOrDefault(x => x.Id == space.SelectedTabId && (x.SpaceId == space.Id || x.Essential))
                ?? open.FirstOrDefault() ?? pinned.FirstOrDefault();
        Select(t);
        Motion.In(SpaceHeader, forward ? 30 : -30, 0);
    }

    static readonly string[] Palette = { "#7c5cff", "#ff6b6b", "#22b8cf", "#51cf66", "#fcc419", "#ff922b", "#f06595", "#5c7cfa", "#868e96" };

    public void NewSpace()
    {
        var name = InputWindow.Ask(this, "New space", "Name", "Space " + (Spaces.Count + 1));
        if (string.IsNullOrWhiteSpace(name)) return;
        var space = new Space { Name = name.Trim(), Color = Palette[Spaces.Count % Palette.Length] };
        Spaces.Add(space);
        SwitchSpace(space);
        QueueSave();
    }

    public void DeleteSpace(Space space, bool ask = true)
    {
        if (Spaces.Count <= 1) return;
        var count = Tabs.Count(t => t.SpaceId == space.Id && !t.Essential);
        if (ask && count > 0 && MessageBox.Show(this, $"Delete \"{space.Name}\" and close its {count} tabs?", "Delete space",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        foreach (var t in Tabs.Where(t => t.SpaceId == space.Id && !t.Essential).ToList()) { Unload(t); Tabs.Remove(t); }
        var index = Spaces.IndexOf(space);
        Spaces.Remove(space);
        if (Current == space) { Current = Spaces[Math.Min(index, Spaces.Count - 1)]; Current.SelectedTabId ??= null; Refresh(); SwitchSpaceForce(); }
        Refresh();
        QueueSave();
    }

    void SwitchSpaceForce()
    {
        Stagger();
        ApplyTheme();
        Refresh();
        Select(Tabs.FirstOrDefault(x => x.Id == Current.SelectedTabId) ?? open.FirstOrDefault() ?? pinned.FirstOrDefault());
    }

    public void MoveToSpace(TabItem t, Space space)
    {
        var p = Partner(t);
        if (p != null) { p.SplitWith = null; t.SplitWith = null; }
        t.SpaceId = space.Id;
        var wasSelected = t == Selected;
        Refresh();
        if (wasSelected) Select(open.FirstOrDefault() ?? pinned.FirstOrDefault());
        QueueSave();
    }

    // ================= the frame =================

    public void ApplyTheme()
    {
        Theme.Apply(S.Theme, Current.Color);
        var scheme = S.Theme switch
        {
            "Dark" => CoreWebView2PreferredColorScheme.Dark,
            "Light" => CoreWebView2PreferredColorScheme.Light,
            _ => CoreWebView2PreferredColorScheme.Auto,
        };
        foreach (var t in Tabs)
            try { if (t.View?.CoreWebView2 != null) t.View.CoreWebView2.Profile.PreferredColorScheme = scheme; } catch { }
    }

    public void UpdateChrome()
    {
        var t = Selected;
        var core = t?.View?.CoreWebView2;
        if (t == null)
        {
            AddressText.Text = "Search or type an address";
            AddressText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            LockGlyph.Visibility = Visibility.Collapsed;
            PageTitle.Text = "";
            Title = "Minzero Browser";
        }
        else
        {
            AddressText.Text = Web.IsWeb(t.Url) ? Web.Pretty(t.Url) : t.Url;
            AddressText.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            LockGlyph.Visibility = Web.IsWeb(t.Url) ? Visibility.Visible : Visibility.Collapsed;
            var secure = t.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            LockGlyph.Text = secure ? "" : "";
            LockGlyph.ToolTip = secure ? "Secure connection" : "Not secure";
            PageTitle.Text = t.Label;
            Title = t.Label + " - Minzero Browser";
        }
        BackButton.IsEnabled = core?.CanGoBack == true;
        ForwardButton.IsEnabled = core?.CanGoForward == true;
        var host = t?.Host ?? "";
        var paused = IsPaused(host);
        ShieldButton.Opacity = !S.ShieldOn || paused ? 0.35 : 1;
        ShieldButton.ToolTip = !S.ShieldOn ? "Ad blocker is off (Settings)" : paused ? $"Ad blocker is off for {Web.Registrable(host)}. Click to turn it back on" : $"Ad blocker is on. Click to turn it off for {Web.Registrable(host)}";
        var marked = t != null && Bookmarks.Any(b => b.Url == t.Url);
        StarButton.Content = marked ? "" : "";
        if (t?.ReaderOn == true) ReaderButton.SetResourceReference(ForegroundProperty, "Accent");
        else ReaderButton.SetResourceReference(ForegroundProperty, "Text");
        if (Partner(t) != null) SplitButton.SetResourceReference(ForegroundProperty, "Accent");
        else SplitButton.SetResourceReference(ForegroundProperty, "Text");
        SplitButton.ToolTip = Partner(t) != null ? "Unsplit (Ctrl+Alt+N)" : "Split view (Ctrl+Alt+N)";
    }

    public bool IsPaused(string host) =>
        host.Length > 0 && S.ShieldPaused.Any(p => host.Equals(p, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + p, StringComparison.OrdinalIgnoreCase));

    bool sidebarShown = true;
    double sidebarWidth = 260;

    public void SetSidebar(bool show)
    {
        if (!show && sidebarShown) sidebarWidth = SideColumn.ActualWidth > 0 ? SideColumn.ActualWidth : SideColumn.Width.Value;
        sidebarShown = show;
        Sidebar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SideSplitter.Visibility = Sidebar.Visibility;
        SideColumn.Width = new GridLength(show ? sidebarWidth : 0);
        SplitterColumn.Width = new GridLength(show ? 4 : 0);
        ShowSidebarButton.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        PageBorder.Margin = new Thickness(show ? 0 : 8, 0, 8, 8);
        session.SidebarHidden = !show;
        QueueSave();
    }

    void SideSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        sidebarWidth = SideColumn.ActualWidth;
        QueueSave();
    }

    void OnStateChanged()
    {
        Root.Margin = new Thickness(0);
        MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
    }

    void RestoreWindowBounds()
    {
        var b = session.WindowBounds;
        if (b is { Length: 4 } && b[2] > 300 && b[3] > 200 &&
            b[0] < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 &&
            b[1] < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100 &&
            b[0] + b[2] > SystemParameters.VirtualScreenLeft + 100 && b[1] > SystemParameters.VirtualScreenTop - 20)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = b[0]; Top = b[1]; Width = b[2]; Height = b[3];
        }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (session.Maximized) WindowState = WindowState.Maximized;
        sidebarWidth = SideColumn.Width.Value;
    }

    // ---- full screen: a video, or F11 ----

    bool fullScreen;
    WindowState stateBefore;
    Rect boundsBefore;

    public void SetFullScreen(bool on)
    {
        if (on == fullScreen) return;
        fullScreen = on;
        if (on)
        {
            stateBefore = WindowState;
            boundsBefore = new Rect(Left, Top, Width, Height);
            WindowState = WindowState.Normal;
            var area = Native.MonitorBounds(this);
            Left = area.Left; Top = area.Top; Width = area.Width; Height = area.Height;
            Root.Margin = new Thickness(0);
            SideColumn.Width = new GridLength(0);
            SplitterColumn.Width = new GridLength(0);
            Sidebar.Visibility = Visibility.Collapsed;
            TopBar.Visibility = Visibility.Collapsed;
            PageBorder.Margin = new Thickness(0);
            PageBorder.CornerRadius = new CornerRadius(0);
            Topmost = true;
        }
        else
        {
            Topmost = false;
            Left = boundsBefore.Left; Top = boundsBefore.Top; Width = boundsBefore.Width; Height = boundsBefore.Height;
            WindowState = stateBefore;
            TopBar.Visibility = Visibility.Visible;
            PageBorder.CornerRadius = new CornerRadius(10);
            SetSidebar(sidebarShown);
            OnStateChanged();
        }
    }

    // ================= links from outside =================

    static List<string> UrlsFrom(string[] args)
    {
        var list = new List<string>();
        foreach (var a in args)
        {
            if (string.IsNullOrWhiteSpace(a) || a.StartsWith('-')) continue;
            if (File.Exists(a)) list.Add(new Uri(Path.GetFullPath(a)).AbsoluteUri);
            else list.Add(a);
        }
        return list;
    }

    public void Received(string[] args)
    {
        var urls = UrlsFrom(args);
        foreach (var u in urls) AddTab(u, select: u == urls[^1]);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true; Topmost = fullScreen;
        Focus();
    }

    // ================= history and bookmarks =================

    void Record(TabItem tab)
    {
        if (tab.Private || !Web.IsWeb(tab.Url)) return;
        if (!History.TryGetValue(tab.Url, out var h)) History[tab.Url] = h = new HistoryEntry { Url = tab.Url };
        h.Visits++;
        h.LastVisit = DateTime.Now;
        if (!string.IsNullOrWhiteSpace(tab.Title)) h.Title = tab.Title;
        historyDirty = true;
    }

    void RecordTitle(TabItem tab)
    {
        if (tab.Private || string.IsNullOrWhiteSpace(tab.Title)) return;
        if (History.TryGetValue(tab.Url, out var h)) { h.Title = tab.Title; historyDirty = true; }
    }

    public void ToggleBookmark()
    {
        var t = Selected;
        if (t == null || string.IsNullOrEmpty(t.Url)) return;
        var found = Bookmarks.FirstOrDefault(b => b.Url == t.Url);
        if (found != null) Bookmarks.Remove(found);
        else Bookmarks.Insert(0, new Bookmark { Url = t.Url, Title = t.Label, Folder = "" });
        Store.Save("bookmarks.json", Bookmarks);
        UpdateChrome();
    }

    // ================= import =================

    public string ImportZen(string? folder)
    {
        if (folder == null) return "Zen wasn't found on this PC.";
        ImportResult r;
        try { r = ZenImport.Read(folder); }
        catch (Exception ex) { Log(ex); return "Couldn't read Zen's files: " + ex.Message; }

        var map = new Dictionary<string, Space>();
        var emptyHome = Spaces.Count == 1 && Tabs.All(t => t.Essential || t.SpaceId != Spaces[0].Id);
        foreach (var s in r.Spaces)
        {
            var existing = Spaces.FirstOrDefault(x => x.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase));
            if (existing == null) { Spaces.Add(s); existing = s; }
            map[s.Id] = existing;
        }
        if (emptyHome && r.Spaces.Count > 0 && !map.Values.Contains(Spaces[0])) Spaces.RemoveAt(0);

        int tabs = 0;
        foreach (var t in r.Tabs)
        {
            if (map.TryGetValue(t.SpaceId, out var s)) t.SpaceId = s.Id;
            else t.SpaceId = Spaces[0].Id;
            var dupe = Tabs.Any(x => x.Url == t.Url && (t.Essential ? x.Essential : x.SpaceId == t.SpaceId && !x.Essential));
            if (dupe) continue;
            t.Icon = Favicons.Load(t.Host);
            Tabs.Add(t);
            tabs++;
        }
        var known = new HashSet<string>(Bookmarks.Select(b => b.Url));
        int marks = 0;
        foreach (var b in r.Bookmarks) if (known.Add(b.Url)) { Bookmarks.Add(b); marks++; }
        foreach (var h in r.History)
        {
            if (History.TryGetValue(h.Url, out var mine))
            {
                mine.Visits = Math.Max(mine.Visits, h.Visits);
                if (h.LastVisit > mine.LastVisit) mine.LastVisit = h.LastVisit;
                if (string.IsNullOrWhiteSpace(mine.Title)) mine.Title = h.Title;
            }
            else History[h.Url] = h;
        }
        S.ZenImported = true;
        if (!Spaces.Contains(Current)) Current = Spaces[0];
        Store.Save("bookmarks.json", Bookmarks);
        SaveHistory();
        SaveAll();
        if (Selected == null || !Tabs.Contains(Selected)) SwitchSpaceForce();
        else Refresh();
        SideScroll.ScrollToTop();
        _ = FetchIcons(r.Tabs);
        return $"Brought over {r.Spaces.Count} spaces, {tabs} tabs, {marks} bookmarks and {r.History.Count} history entries from Zen ({r.Profile}).";
    }

    // ================= extensions =================

    public async Task<CoreWebView2Profile> GetProfile()
    {
        if (Profile != null) return Profile;
        await envReady.Task;
        serviceView ??= new WebView2 { Visibility = Visibility.Hidden, Width = 1, Height = 1 };
        if (!PageHost.Children.Contains(serviceView)) PageHost.Children.Add(serviceView);
        var o = Env!.CreateCoreWebView2ControllerOptions();
        o.ProfileName = "Default";
        await serviceView.EnsureCoreWebView2Async(Env, o);
        Profile ??= serviceView.CoreWebView2.Profile;
        return Profile;
    }

    public async Task LoadExtensions()
    {
        try
        {
            var profile = await GetProfile();
            AllExtensions = await Extensions.List(profile);
            PinnedExtensions.Clear();
            foreach (var e in AllExtensions.Where(e => e.Enabled && S.PinnedExtensions.Contains(e.Id))) PinnedExtensions.Add(e);
        }
        catch (Exception ex) { Log(ex); }
    }

    public void OpenExtension(ExtensionInfo ext)
    {
        if (ext.Popup != null)
        {
            var anchor = ExtensionsButton.PointToScreen(new Point(ExtensionsButton.ActualWidth, ExtensionsButton.ActualHeight + 4));
            ExtensionPopup.Open(this, ext, $"chrome-extension://{ext.Id}/{ext.Popup.TrimStart('/')}", anchor);
        }
        else if (ext.Options != null) AddTab($"chrome-extension://{ext.Id}/{ext.Options.TrimStart('/')}");
        else MessageBox.Show(this, $"{ext.Name} has no button of its own; it works on pages by itself.", "Extensions");
    }

    // ================= saving =================

    public void QueueSave()
    {
        saveTimer.Stop();
        saveTimer.Start();
    }

    public void SaveAll()
    {
        session.Spaces = Spaces.ToList();
        session.Tabs = Tabs.Where(t => !t.Private).ToList();
        session.CurrentSpaceId = Current.Id;
        session.SidebarWidth = sidebarShown && SideColumn.ActualWidth > 0 ? SideColumn.ActualWidth : sidebarWidth;
        if (!fullScreen)
        {
            var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            session.WindowBounds = new[] { r.Left, r.Top, r.Width, r.Height };
            session.Maximized = WindowState == WindowState.Maximized;
        }
        Store.Save("session.json", session);
        SaveSettings();
        if (historyDirty) SaveHistory();
    }

    public void SaveSettings() => Store.Save("settings.json", S);

    public void SaveHistory()
    {
        historyDirty = false;
        var list = History.Values.OrderByDescending(h => h.LastVisit).Take(30000).ToList();
        if (list.Count < History.Count)
        {
            History.Clear();
            foreach (var h in list) History[h.Url] = h;
        }
        Store.Save("history.json", list);
    }

    public static void Log(Exception ex)
    {
        try { File.AppendAllText(Paths.File("errors.log"), $"{DateTime.Now:u} {ex}\n\n"); } catch { }
    }
}
