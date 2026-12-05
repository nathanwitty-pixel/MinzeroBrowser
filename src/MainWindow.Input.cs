using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Minzero;

public partial class MainWindow
{
    // ================= keyboard =================

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var m = Keyboard.Modifiers;
        bool ctrl = m.HasFlag(ModifierKeys.Control), shift = m.HasFlag(ModifierKeys.Shift), alt = m.HasFlag(ModifierKeys.Alt);
        var handled = true;

        if (ctrl && alt && key >= Key.D1 && key <= Key.D9)
        {
            var i = key - Key.D1;
            if (i < Spaces.Count) SwitchSpace(Spaces[i]);
        }
        else if (ctrl && !alt && !shift && key >= Key.D1 && key <= Key.D9)
        {
            var list = VisibleOrder();
            if (list.Count > 0) Select(key == Key.D9 ? list[^1] : list.ElementAtOrDefault(key - Key.D1) ?? list[^1]);
        }
        else if (ctrl && key == Key.Tab)
        {
            var list = VisibleOrder();
            if (list.Count > 0)
            {
                var i = Selected == null ? -1 : list.IndexOf(Selected);
                Select(list[((i + (shift ? -1 : 1)) % list.Count + list.Count) % list.Count]);
            }
        }
        else if (ctrl && alt && key == Key.Right) Neighbour(1);
        else if (ctrl && alt && key == Key.Left) Neighbour(-1);
        else if (ctrl && alt && key == Key.N) SplitCommand();
        else if (ctrl && shift && key == Key.T) Reopen();
        else if (ctrl && shift && key == Key.N) OpenPalette(PaletteMode.Private);
        else if (ctrl && shift && key == Key.R) ToggleReader();
        else if (ctrl && shift && key == Key.H) StartZap();
        else if (ctrl && shift && key == Key.P) PictureInPicture();
        else if (ctrl && shift && key == Key.O) ShowBookmarks();
        else if (ctrl && shift && key == Key.Y) ShowRemoteTabs();
        else if (ctrl && shift && key == Key.C) { if (Selected != null) Clipboard.SetText(Selected.Url); Flash("Address copied"); }
        else if (ctrl && shift && key == Key.V) { var text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; if (text.Trim().Length > 0) AddTab(Web.ToUrl(text, S.SearchEngine)); }
        else if (ctrl && shift && key == Key.J) Page?.OpenDefaultDownloadDialog();
        else if (ctrl && !shift && key == Key.T) OpenPalette(PaletteMode.NewTab);
        else if (ctrl && !shift && key == Key.L) OpenPalette(PaletteMode.Current);
        else if (ctrl && !shift && key == Key.K) OpenPalette(PaletteMode.Switch);
        else if (ctrl && !shift && key == Key.W) { if (Selected != null) CloseTab(Selected); }
        else if (ctrl && !shift && key == Key.S) SetSidebar(!sidebarShown);
        else if (ctrl && !shift && key == Key.D) ToggleBookmark();
        else if (ctrl && !shift && (key == Key.H || key == Key.Y)) ShowHistory();
        else if (ctrl && !shift && key == Key.J) Page?.OpenDefaultDownloadDialog();
        else if (ctrl && !shift && key == Key.OemComma) ShowSettings();
        else if ((ctrl && !shift && key == Key.R) || key == Key.F5) Page?.Reload();
        else if (key == Key.F11) SetFullScreen(!fullScreen);
        else if (key == Key.Escape && fullScreen && Page?.ContainsFullScreenElement != true) SetFullScreen(false);
        else if (alt && !ctrl && key == Key.Left) { if (Page?.CanGoBack == true) Page.GoBack(); }
        else if (alt && !ctrl && key == Key.Right) { if (Page?.CanGoForward == true) Page.GoForward(); }
        else if (alt && !ctrl && key == Key.Home) { if (Selected?.PinnedUrl != null) Go(Selected, Selected.PinnedUrl); }
        else handled = false;

        if (handled) e.Handled = true;
    }

    void OnMouseButtons(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1) { if (Page?.CanGoBack == true) Page.GoBack(); e.Handled = true; }
        if (e.ChangedButton == MouseButton.XButton2) { if (Page?.CanGoForward == true) Page.GoForward(); e.Handled = true; }
    }

    /// In a split, the other page.
    void Neighbour(int direction)
    {
        var p = Partner(Selected);
        if (p == null) return;
        Selected = p;
        p.View?.Focus();
        UpdateChrome();
    }

    public void SplitCommand()
    {
        if (Selected == null) return;
        if (Partner(Selected) != null) Unsplit(Selected);
        else OpenPalette(PaletteMode.Split);
    }

    // ================= the palette (one field for everything) =================

    public void OpenPalette(PaletteMode mode)
    {
        var initial = mode == PaletteMode.Current && Selected != null ? Selected.Url : "";
        PaletteWindow.Open(this, mode, initial, item =>
        {
            if (item.Tab != null) { Select(item.Tab); return; }
            if (string.IsNullOrEmpty(item.Url)) return;
            switch (mode)
            {
                case PaletteMode.Current when Selected != null:
                    Go(Selected, item.Url);
                    Selected.View?.Focus();
                    break;
                case PaletteMode.Split when Selected != null:
                    var left = Selected;
                    var right = new TabItem { Url = item.Url, SpaceId = left.Essential ? Current.Id : left.SpaceId, Private = left.Private };
                    Tabs.Insert(Tabs.IndexOf(left) + 1, right);
                    SplitWith(left, right);
                    break;
                case PaletteMode.Private:
                    AddTab(item.Url, isPrivate: true);
                    break;
                default:
                    AddTab(item.Url);
                    break;
            }
        });
    }

    void Address_Click(object sender, MouseButtonEventArgs e) => OpenPalette(Selected == null ? PaletteMode.NewTab : PaletteMode.Current);

    // ================= buttons =================

    void ToggleSidebar_Click(object sender, RoutedEventArgs e) => SetSidebar(!sidebarShown);
    void Back_Click(object sender, RoutedEventArgs e) { if (Page?.CanGoBack == true) Page.GoBack(); }
    void Forward_Click(object sender, RoutedEventArgs e) { if (Page?.CanGoForward == true) Page.GoForward(); }
    void Reload_Click(object sender, RoutedEventArgs e) { if (Page != null) Page.Reload(); else if (Selected != null) Select(Selected); }
    void Shield_Click(object sender, RoutedEventArgs e) { e.Handled = true; ToggleShieldHere(); }
    void Reader_Click(object sender, RoutedEventArgs e) => ToggleReader();
    void Zap_Click(object sender, RoutedEventArgs e) => StartZap();
    void Pip_Click(object sender, RoutedEventArgs e) => PictureInPicture();
    void Star_Click(object sender, RoutedEventArgs e) => ToggleBookmark();
    void Split_Click(object sender, RoutedEventArgs e) => SplitCommand();
    void NewTab_Click(object sender, RoutedEventArgs e) => OpenPalette(PaletteMode.NewTab);
    void Settings_Click(object sender, RoutedEventArgs e) => ShowSettings();
    void History_Click(object sender, RoutedEventArgs e) => ShowHistory();
    void Bookmarks_Click(object sender, RoutedEventArgs e) => ShowBookmarks();
    void Downloads_Click(object sender, RoutedEventArgs e)
    {
        if (Page != null) Page.OpenDefaultDownloadDialog();
        else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads") { UseShellExecute = true });
    }
    void NewSpace_Click(object sender, RoutedEventArgs e) => NewSpace();
    void RemoteTabs_Click(object sender, RoutedEventArgs e) => ShowRemoteTabs();
    void Space_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.Tag is Space s) SwitchSpace(s); }
    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();
    void Update_Click(object sender, RoutedEventArgs e) { SaveAll(); Updater.Restart(); }

    void Mute_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is TabItem t && t.View?.CoreWebView2 is { } core) core.IsMuted = !core.IsMuted;
    }

    void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is TabItem t) CloseTab(t);
    }

    void Extensions_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ExtensionsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var ext in AllExtensions.Where(x => x.Enabled))
        {
            var item = new MenuItem { Header = ext.Name };
            var captured = ext;
            item.Click += (_, _) => OpenExtension(captured);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No extensions yet", IsEnabled = false });
        menu.Items.Add(new Separator());
        var manage = new MenuItem { Header = "Add or manage extensions" };
        manage.Click += (_, _) => ShowSettings("Extensions");
        menu.Items.Add(manage);
        menu.IsOpen = true;
    }

    void ExtensionButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ExtensionInfo ext) OpenExtension(ext);
    }

    // ================= panels =================

    public void ShowSettings(string? page = null)
    {
        var w = new SettingsWindow(this) { Owner = this };
        if (page != null) w.Go(page);
        w.ShowDialog();
    }

    public void ShowHistory() => ListWindow.Open(this, "History",
        q => History.Values
            .Where(h => Matches(h.Title + " " + h.Url, q))
            .OrderByDescending(h => h.LastVisit).Take(300)
            .Select(h => new PaletteItem { Title = string.IsNullOrWhiteSpace(h.Title) ? Web.Pretty(h.Url) : h.Title, Detail = Web.Pretty(h.Url), Hint = When(h.LastVisit), Url = h.Url, Glyph = "" }),
        item => AddTab(item.Url!),
        item => { History.Remove(item.Url!); historyDirty = true; });

    public void ShowBookmarks() => ListWindow.Open(this, "Bookmarks",
        q => Bookmarks
            .Where(b => Matches(b.Title + " " + b.Url + " " + b.Folder, q))
            .Take(500)
            .Select(b => new PaletteItem { Title = string.IsNullOrWhiteSpace(b.Title) ? Web.Pretty(b.Url) : b.Title, Detail = Web.Pretty(b.Url), Hint = b.Folder, Url = b.Url, Glyph = "" }),
        item => AddTab(item.Url!),
        item => { Bookmarks.RemoveAll(b => b.Url == item.Url); Store.Save("bookmarks.json", Bookmarks); UpdateChrome(); });

    public static bool Matches(string text, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }

    static string When(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min ago";
        if (t.Date == DateTime.Today) return t.ToString("HH:mm");
        if (t.Date == DateTime.Today.AddDays(-1)) return "Yesterday";
        return t.ToString(t.Year == DateTime.Now.Year ? "d MMM" : "d MMM yyyy");
    }

    // ================= tabs: click, drag, menu =================

    Point dragStart;
    TabItem? pressed;
    bool dragging;

    void Tab_MouseDown(object sender, MouseButtonEventArgs e)
    {
        pressed = (sender as FrameworkElement)?.Tag as TabItem;
        dragStart = e.GetPosition(this);
        dragging = false;
    }

    void Tab_MouseMove(object sender, MouseEventArgs e)
    {
        if (pressed == null || e.LeftButton != MouseButtonState.Pressed || dragging) return;
        var d = e.GetPosition(this) - dragStart;
        if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        dragging = true;
        var tab = pressed;
        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(TabItem), tab), DragDropEffects.Move);
        pressed = null;
        dragging = false;
    }

    void Tab_MouseUp(object sender, MouseButtonEventArgs e)
    {
        var t = (sender as FrameworkElement)?.Tag as TabItem;
        if (t == null) return;
        if (e.ChangedButton == MouseButton.Middle) { CloseTab(t, force: !t.Pinned && !t.Essential); e.Handled = true; return; }
        if (e.ChangedButton == MouseButton.Left && pressed == t && !dragging)
        {
            if (t.IsSelected && t.View == null) Select(t);
            else if (t != Selected) Select(t);
        }
        pressed = null;
    }

    void Tab_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(TabItem)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    void Tab_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(TabItem)) is not TabItem moved) return;
        if ((sender as FrameworkElement)?.Tag is not TabItem target || target == moved) return;
        moved.Essential = target.Essential;
        moved.Pinned = target.Pinned;
        if (!moved.Essential) moved.SpaceId = target.SpaceId;
        if ((moved.Pinned || moved.Essential) && moved.PinnedUrl == null) moved.PinnedUrl = moved.Url;
        Tabs.Remove(moved);
        var below = e.GetPosition((IInputElement)sender).Y > ((FrameworkElement)sender).ActualHeight / 2 && !target.Essential;
        Tabs.Insert(Tabs.IndexOf(target) + (below ? 1 : 0), moved);
        Refresh();
        QueueSave();
        e.Handled = true;
    }

    void PinnedHeader_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(TabItem)) is not TabItem t) return;
        SetPinned(t, true);
        e.Handled = true;
    }

    void Divider_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(TabItem)) is not TabItem t) return;
        t.Essential = false;
        t.Pinned = false;
        t.SpaceId = Current.Id;
        Tabs.Remove(t);
        var firstOpen = open.FirstOrDefault(x => x != t);
        Tabs.Insert(firstOpen == null ? Tabs.Count : Tabs.IndexOf(firstOpen), t);
        Refresh();
        QueueSave();
        e.Handled = true;
    }

    public void SetPinned(TabItem t, bool on)
    {
        t.Essential = false;
        t.Pinned = on;
        if (on) { t.PinnedUrl = t.Url; t.SpaceId = Current.Id; }
        Tabs.Remove(t);
        var group = Tabs.Where(x => !x.Essential && x.Pinned == on && x.SpaceId == t.SpaceId).ToList();
        Tabs.Insert(group.Count == 0 ? Tabs.Count : Tabs.IndexOf(group[^1]) + 1, t);
        Refresh();
        QueueSave();
    }

    public void SetEssential(TabItem t, bool on)
    {
        t.Essential = on;
        t.Pinned = false;
        if (on) t.PinnedUrl = t.Url;
        if (!on) t.SpaceId = Current.Id;
        Refresh();
        QueueSave();
    }

    void Tab_ContextMenu(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not TabItem t || el.ContextMenu is not ContextMenu menu) return;
        menu.Items.Clear();
        void Add(string header, Action act, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }
        if (!t.Essential) Add(t.Pinned ? "Unpin tab" : "Pin tab", () => SetPinned(t, !t.Pinned));
        Add(t.Essential ? "Remove from Essentials" : "Add to Essentials", () => SetEssential(t, !t.Essential));
        if ((t.Pinned || t.Essential) && t.PinnedUrl != null)
        {
            Add("Go back to pinned page", () => { Select(t); Go(t, t.PinnedUrl!); }, t.Url != t.PinnedUrl);
            Add("Make this the pinned page", () => { t.PinnedUrl = t.Url; QueueSave(); }, t.Url != t.PinnedUrl);
        }
        if (!t.Essential && Spaces.Count > 1)
        {
            var move = new MenuItem { Header = "Move to space" };
            foreach (var s in Spaces.Where(s => s.Id != t.SpaceId))
            {
                var mi = new MenuItem { Header = (string.IsNullOrEmpty(s.Icon) ? "" : s.Icon + "  ") + s.Name };
                var target = s;
                mi.Click += (_, _) => MoveToSpace(t, target);
                move.Items.Add(mi);
            }
            menu.Items.Add(move);
        }
        menu.Items.Add(new Separator());
        if (Partner(t) != null) Add("Unsplit", () => Unsplit(t));
        else if (Selected != null && Selected != t) Add("Split with current tab", () => SplitWith(Selected!, t));
        Add("Duplicate", () => Duplicate(t));
        Add("Copy link", () => Clipboard.SetText(t.Url));
        Add("Reload", () => { if (t.View?.CoreWebView2 != null) t.View.CoreWebView2.Reload(); else Select(t); });
        if (t.View?.CoreWebView2 is { } core) Add(core.IsMuted ? "Unmute" : "Mute", () => core.IsMuted = !core.IsMuted);
        if (t.View != null && !t.IsSelected) Add("Put to sleep", () => Unload(t));
        menu.Items.Add(new Separator());
        Add("Close tab", () => CloseTab(t, force: true));
        if (!t.Pinned && !t.Essential)
            Add("Close tabs below", () => { foreach (var x in open.SkipWhile(x => x != t).Skip(1).ToList()) CloseTab(x, true); });
    }

    void Space_ContextMenu(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not Space s || el.ContextMenu is not ContextMenu menu) return;
        menu.Items.Clear();
        void Add(ItemsControl parent, string header, Action act)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => act();
            parent.Items.Add(mi);
        }
        Add(menu, "Rename", () => { var n = InputWindow.Ask(this, "Rename space", "Name", s.Name); if (!string.IsNullOrWhiteSpace(n)) { s.Name = n.Trim(); Refresh(); QueueSave(); } });
        Add(menu, "Change icon (an emoji)", () => { var n = InputWindow.Ask(this, "Space icon", "An emoji or a letter, or leave empty", s.Icon); if (n != null) { s.Icon = n.Trim(); Refresh(); QueueSave(); } });
        var colours = new MenuItem { Header = "Colour" };
        foreach (var c in Palette)
        {
            var mi = new MenuItem { Header = new System.Windows.Shapes.Rectangle { Width = 60, Height = 12, RadiusX = 3, RadiusY = 3, Fill = Theme.BrushOf(c) } };
            var hex = c;
            mi.Click += (_, _) => { s.Color = hex; if (s == Current) ApplyTheme(); QueueSave(); };
            colours.Items.Add(mi);
        }
        menu.Items.Add(colours);
        var index = Spaces.IndexOf(s);
        if (index > 0) Add(menu, "Move left", () => { Spaces.Move(index, index - 1); QueueSave(); });
        if (index < Spaces.Count - 1) Add(menu, "Move right", () => { Spaces.Move(index, index + 1); QueueSave(); });
        if (Spaces.Count > 1) { menu.Items.Add(new Separator()); Add(menu, "Delete space", () => DeleteSpace(s)); }
    }
}
