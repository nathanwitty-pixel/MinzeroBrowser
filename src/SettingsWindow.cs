using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Minzero;

public class SettingsWindow : Window
{
    readonly MainWindow main;
    readonly Settings S;
    readonly StackPanel nav = new() { Margin = new Thickness(10, 14, 10, 10) };
    readonly ContentControl page = new();
    readonly Dictionary<string, Func<UIElement>> pages = new();
    readonly Dictionary<string, Button> navButtons = new();

    public SettingsWindow(MainWindow main)
    {
        this.main = main;
        S = main.S;
        Title = "Minzero Browser settings";
        Width = 820;
        Height = 620;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = (FontFamily)Application.Current.Resources["UI"];
        FontSize = 13;
        SetResourceReference(BackgroundProperty, "Popup");
        SetResourceReference(ForegroundProperty, "Text");

        pages["General"] = General;
        pages["Privacy"] = Privacy;
        pages["Sync"] = SyncPage;
        pages["Extensions"] = ExtensionsPage;
        pages["Hidden"] = HiddenPage;
        pages["Import"] = ImportPage;
        pages["Updates"] = UpdatesPage;
        pages["Shortcuts"] = ShortcutsPage;
        foreach (var name in pages.Keys)
        {
            var b = new Button
            {
                Content = name == "Hidden" ? "Hidden things" : name == "Privacy" ? "Privacy and ads" : name,
                Style = (Style)Application.Current.Resources["Flat"],
                HorizontalContentAlignment = HorizontalAlignment.Left,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 1, 0, 1),
            };
            var n = name;
            b.Click += (_, _) => Go(n);
            navButtons[name] = b;
            nav.Children.Add(b);
        }
        var side = new Border { Child = nav, Width = 190 };
        side.SetResourceReference(Border.BackgroundProperty, "Side");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(side);
        var scroll = new ScrollViewer { Content = page, Padding = new Thickness(28, 20, 28, 20), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(scroll);
        Content = grid;
        Go("General");
        Closed += (_, _) => { main.SaveSettings(); main.ApplyPageSettings(); };
    }

    public void Go(string name)
    {
        if (!pages.TryGetValue(name, out var make)) return;
        foreach (var (n, b) in navButtons)
            if (n == name) b.SetResourceReference(BackgroundProperty, "Selected");
            else b.Background = Brushes.Transparent;
        page.Content = make();
    }

    // ================= building blocks =================

    static TextBlock H(string text) => new() { Text = text, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) };

    static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };

    static TextBlock Note(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    static Button Btn(string text, Action click, bool primary = false)
    {
        var b = new Button
        {
            Content = text,
            Style = (Style)Application.Current.Resources[primary ? "Primary" : "Flat"],
            Margin = new Thickness(0, 4, 8, 4),
            Padding = new Thickness(14, 7, 14, 7),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        if (!primary) b.SetResourceReference(BackgroundProperty, "Field");
        b.Click += (_, _) => click();
        return b;
    }

    static CheckBox Check(string text, bool value, Action<bool> changed)
    {
        var c = new CheckBox { Content = text, IsChecked = value };
        c.SetResourceReference(ForegroundProperty, "Text");
        c.Checked += (_, _) => changed(true);
        c.Unchecked += (_, _) => changed(false);
        return c;
    }

    /// A row of choices, one of them chosen.
    static WrapPanel Choice(IEnumerable<string> options, string current, Action<string> chosen)
    {
        var panel = new WrapPanel();
        var buttons = new List<Button>();
        foreach (var o in options)
        {
            var b = new Button
            {
                Content = o,
                Style = (Style)Application.Current.Resources["Flat"],
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(12, 6, 12, 6),
            };
            buttons.Add(b);
            var value = o;
            void Paint()
            {
                foreach (var x in buttons)
                {
                    var on = (string)x.Content == current;
                    if (on) { x.SetResourceReference(BackgroundProperty, "Accent"); x.Foreground = Brushes.White; }
                    else { x.SetResourceReference(BackgroundProperty, "Field"); x.SetResourceReference(ForegroundProperty, "Text"); }
                }
            }
            b.Click += (_, _) => { current = value; Paint(); chosen(value); };
            b.Loaded += (_, _) => Paint();
            panel.Children.Add(b);
        }
        return panel;
    }

    static StackPanel Row(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    static Border Card(UIElement child)
    {
        var b = new Border { Child = child, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 3, 0, 3) };
        b.SetResourceReference(Border.BackgroundProperty, "Field");
        return b;
    }

    // ================= pages =================

    UIElement General()
    {
        var p = new StackPanel();
        p.Children.Add(H("General"));
        p.Children.Add(Label("Search with"));
        p.Children.Add(Choice(Web.Engines.Keys, S.SearchEngine, v => S.SearchEngine = v));
        p.Children.Add(Label("Look"));
        p.Children.Add(Choice(new[] { "System", "Light", "Dark" }, S.Theme, v => { S.Theme = v; main.ApplyTheme(); }));
        p.Children.Add(Label("Put tabs to sleep when unused for"));
        var sleeps = new Dictionary<string, int> { ["10 minutes"] = 10, ["30 minutes"] = 30, ["1 hour"] = 60, ["3 hours"] = 180, ["Never"] = 0 };
        p.Children.Add(Choice(sleeps.Keys, sleeps.FirstOrDefault(x => x.Value == S.SleepAfterMinutes).Key ?? "30 minutes", v => S.SleepAfterMinutes = sleeps[v]));
        p.Children.Add(Note("A sleeping tab keeps its place and wakes when you click it. Tabs playing sound never sleep."));
        p.Children.Add(Label("Glance"));
        p.Children.Add(Check("Alt+click a link to see it over the page, without opening a tab", S.GlanceOn, v => S.GlanceOn = v));

        p.Children.Add(Label("Default browser"));
        var status = Note(Registration.IsRegistered() ? "Minzero Browser is registered with Windows. Choose it in Default apps to make it your browser." : "Let Windows know Minzero Browser is a browser, then choose it in Default apps.");
        p.Children.Add(status);
        p.Children.Add(Btn("Make Minzero Browser my default browser", () =>
        {
            try
            {
                Registration.Register();
                Registration.OpenDefaultAppsPage();
                status.Text = "Registered. In the Windows page that opened, click \"Set default\".";
            }
            catch (Exception ex) { status.Text = "Couldn't register: " + ex.Message; }
        }, primary: true));
        return p;
    }

    UIElement Privacy()
    {
        var p = new StackPanel();
        p.Children.Add(H("Privacy and ads"));
        p.Children.Add(Check("Block ads and trackers", S.ShieldOn, v => S.ShieldOn = v));
        p.Children.Add(Note("Ad networks and trackers are refused before the request is made, and the empty boxes they leave are hidden. Off for a site with the shield in the address field."));
        p.Children.Add(Check("Strict tracking prevention (Edge's own list)", S.StrictTracking, v => S.StrictTracking = v));
        p.Children.Add(Note("Catches trackers the built-in list doesn't. If a site's sign-in breaks, turn this off."));
        p.Children.Add(Check("Offer to save passwords", S.SavePasswords, v => S.SavePasswords = v));
        p.Children.Add(Check("Fill in addresses and forms", S.Autofill, v => S.Autofill = v));
        p.Children.Add(Note("Passwords are kept by the Edge engine on this PC, encrypted with your Windows account. For passwords across devices, add Bitwarden or 1Password under Extensions."));

        p.Children.Add(Label("Secure connections only (HTTPS-only)"));
        p.Children.Add(Check("Use https:// for every site, and ask before loading one that doesn't have it", S.HttpsOnly, v => S.HttpsOnly = v));
        p.Children.Add(Note("Addresses on your own network (your router, 192.168.x.x, localhost) are left alone." +
                            (S.HttpAllowed.Count > 0 ? " Allowed without https: " + string.Join(", ", S.HttpAllowed) + "." : "")));
        if (S.HttpAllowed.Count > 0) p.Children.Add(Btn("Forget the sites allowed without https", () => { S.HttpAllowed.Clear(); main.SaveSettings(); Go("Privacy"); }));

        p.Children.Add(Label("Encrypted DNS"));
        p.Children.Add(Note("When you visit a site, your PC first asks where it is (DNS). Normally that question goes to your router in plain text, so your network " +
                            "or internet provider can see, and change, which sites you look up. Encrypted DNS sends it over HTTPS instead. Windows does this for " +
                            "every app on the PC, so Minzero asks Windows to turn it on (you'll see Windows' administrator prompt)."));
        var dnsStatus = Note("Checking...");
        p.Children.Add(dnsStatus);
        void ShowDns()
        {
            var cur = SecureDns.Current();
            dnsStatus.Text = cur == null ? "Off: lookups go to your router unencrypted." : $"On: every lookup on this PC goes encrypted to {cur}.";
        }
        Dispatcher.BeginInvoke(ShowDns, System.Windows.Threading.DispatcherPriority.Background);
        p.Children.Add(Choice(SecureDns.Providers.Keys, S.SecureDnsProvider, v => S.SecureDnsProvider = v));
        p.Children.Add(Row(
            Btn("Turn on encrypted DNS", () =>
            {
                dnsStatus.Text = SecureDns.TurnOn(S.SecureDnsProvider) ? "Done." : "Not changed (the Windows prompt was declined, or it failed).";
                ShowDns();
            }, primary: true),
            Btn("Undo (back to the router)", () =>
            {
                dnsStatus.Text = SecureDns.Undo() ? "Done." : "Not changed.";
                ShowDns();
            }),
            Btn("Check it works", () => { main.AddTab("https://one.one.one.one/help/"); Close(); })));
        p.Children.Add(Note("If a hotel or airport Wi-Fi login page won't open, press Undo, sign in to the Wi-Fi, then turn it back on."));

        p.Children.Add(Label("Sites the ad blocker is off for"));
        var list = new StackPanel();
        void Fill()
        {
            list.Children.Clear();
            if (S.ShieldPaused.Count == 0) list.Children.Add(Note("None."));
            foreach (var site in S.ShieldPaused.ToList())
            {
                var g = new DockPanel();
                var remove = Btn("Turn back on", () => { S.ShieldPaused.Remove(site); Fill(); });
                DockPanel.SetDock(remove, Dock.Right);
                g.Children.Add(remove);
                g.Children.Add(new TextBlock { Text = site, VerticalAlignment = VerticalAlignment.Center });
                list.Children.Add(Card(g));
            }
        }
        Fill();
        p.Children.Add(list);

        p.Children.Add(Label("Clear browsing data"));
        p.Children.Add(Note("History, cookies, cache and saved site data. Bookmarks, tabs and passwords stay unless you clear them with the engine's own page (edge://settings/clearBrowserData opens in a tab)."));
        var cleared = Note("");
        p.Children.Add(Row(
            Btn("Clear everything now", async () =>
            {
                if (MessageBox.Show(this, "Clear history, cookies and site data? You'll be signed out of sites.", "Clear browsing data", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                await main.ClearBrowsingData();
                cleared.Text = "Cleared.";
            }),
            Btn("Clear only history", () => { main.History.Clear(); main.SaveHistory(); cleared.Text = "History cleared."; })));
        p.Children.Add(cleared);
        return p;
    }

    UIElement ExtensionsPage()
    {
        var p = new StackPanel();
        p.Children.Add(H("Extensions"));
        p.Children.Add(Note("Chrome extensions run on the Edge engine's own extension support. Paste a Chrome Web Store link (or an extension's id) and press Add. " +
                            "Most extensions work, including password managers and uBlock Origin Lite; ones that need Chrome's toolbar in odd ways may not."));
        var field = Floating.MakeField(13);
        field.Margin = new Thickness(0, 6, 0, 6);
        var status = Note("");
        var list = new StackPanel();

        async void Refresh()
        {
            await main.LoadExtensions();
            list.Children.Clear();
            if (main.AllExtensions.Count == 0) list.Children.Add(Note("None yet."));
            foreach (var ext in main.AllExtensions)
            {
                var row = new DockPanel();
                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                var e = ext;
                var pinned = S.PinnedExtensions.Contains(e.Id);
                buttons.Children.Add(Btn(pinned ? "Unpin" : "Pin to toolbar", () =>
                {
                    if (pinned) S.PinnedExtensions.Remove(e.Id); else S.PinnedExtensions.Add(e.Id);
                    main.SaveSettings();
                    Refresh();
                }));
                if (e.Options != null) buttons.Children.Add(Btn("Options", () => { main.AddTab($"chrome-extension://{e.Id}/{e.Options.TrimStart('/')}"); Close(); }));
                buttons.Children.Add(Btn(e.Enabled ? "Turn off" : "Turn on", async () =>
                {
                    var found = (await (await main.GetProfile()).GetBrowserExtensionsAsync()).FirstOrDefault(x => x.Id == e.Id);
                    if (found != null) await found.EnableAsync(!e.Enabled);
                    Refresh();
                }));
                buttons.Children.Add(Btn("Remove", async () =>
                {
                    if (MessageBox.Show(this, $"Remove {e.Name}?", "Extensions", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                    var found = (await (await main.GetProfile()).GetBrowserExtensionsAsync()).FirstOrDefault(x => x.Id == e.Id);
                    if (found != null) await found.RemoveAsync();
                    S.PinnedExtensions.Remove(e.Id);
                    try { if (e.Folder.StartsWith(Paths.Extensions, StringComparison.OrdinalIgnoreCase)) System.IO.Directory.Delete(e.Folder, true); } catch { }
                    Refresh();
                }));
                DockPanel.SetDock(buttons, Dock.Right);
                row.Children.Add(buttons);
                var name = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var icon = Favicons.FromFile(e.IconPath);
                if (icon != null) name.Children.Add(new Image { Source = icon, Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0) });
                name.Children.Add(new TextBlock { Text = e.Name + (e.Enabled ? "" : "  (off)"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                row.Children.Add(name);
                list.Children.Add(Card(row));
            }
        }

        p.Children.Add(field);
        p.Children.Add(Row(
            Btn("Add from the link", async () =>
            {
                var id = Extensions.IdFrom(field.Text);
                if (id == null) { status.Text = "That doesn't look like a Chrome Web Store or Edge Add-ons link. It should end in a 32-letter id."; return; }
                status.Text = "Downloading...";
                try
                {
                    var folder = await Extensions.DownloadFromStore(id, Extensions.IsEdgeLink(field.Text));
                    var ext = await Extensions.Load(await main.GetProfile(), folder);
                    status.Text = $"Added {ext.Name}.";
                    field.Text = "";
                    Refresh();
                }
                catch (Exception ex) { status.Text = "Couldn't add it: " + ex.Message; }
            }, primary: true),
            Btn("Open Chrome Web Store", () => { main.AddTab("https://chromewebstore.google.com/"); Close(); }),
            Btn("Load unpacked folder", async () =>
            {
                var dlg = new OpenFolderDialog { Title = "The extension's folder (the one with manifest.json)" };
                if (dlg.ShowDialog(this) != true) return;
                try
                {
                    var ext = await Extensions.Load(await main.GetProfile(), dlg.FolderName);
                    Extensions.RememberUnpacked(dlg.FolderName);
                    status.Text = $"Loaded {ext.Name}.";
                    Refresh();
                }
                catch (Exception ex) { status.Text = "Couldn't load it: " + ex.Message; }
            })));
        p.Children.Add(status);
        p.Children.Add(Note("Easier: open an extension's page in the Chrome Web Store or Edge Add-ons in Minzero and press the purple \"Add to Minzero\" button."));
        p.Children.Add(Label("Installed"));
        p.Children.Add(list);
        var updates = Note("Store extensions are checked for updates once a week; a new version is put in the next time Minzero starts, and keeps its saved data.");
        p.Children.Add(Label("Updates"));
        p.Children.Add(updates);
        p.Children.Add(Btn("Check for extension updates now", async () =>
        {
            updates.Text = "Checking...";
            var n = await Extensions.CheckUpdates();
            S.LastExtensionUpdateCheck = DateTime.Now;
            updates.Text = n == 0 ? "Everything is up to date." : $"{n} update{(n == 1 ? "" : "s")} ready: restart Minzero to put {(n == 1 ? "it" : "them")} in.";
        }));
        p.Children.Add(Note("Popups that act on the page you're on (like uBlock's per-site switch) are told which tab that is. Password managers fill in from the box they put in the sign-in field; filling from inside their popup may not work."));
        Refresh();
        return p;
    }

    UIElement SyncPage()
    {
        var p = new StackPanel();
        p.Children.Add(H("Sync"));

        // ---- between your PCs ----
        p.Children.Add(Label("Between your PCs"));
        p.Children.Add(Note("Pick a folder both PCs can see, like OneDrive. Each PC keeps its own file there, and takes in the other's changes within about a minute: " +
                            "spaces, pinned tabs and Essentials, bookmarks, history, things you've hidden, and sites the ad blocker is off for. " +
                            "Open tabs aren't merged; the other PC's are listed under \"Tabs from other devices\" (Ctrl+Shift+Y). " +
                            "Do the same on the other PC, choosing the same folder and passphrase. " +
                            "The files are encrypted (AES-256) with your passphrase, so OneDrive only ever holds scrambled data. The passphrase stays on this PC, locked to your Windows account."));
        var syncStatus = Note(S.SyncFolder == null ? "Off." : $"Using {S.SyncFolder}. {Sync.Status}.");
        p.Children.Add(syncStatus);
        bool AskPassphrase()
        {
            var first = InputWindow.Ask(this, "Sync passphrase",
                "Your sync files are encrypted with this before they reach the folder. Use the same passphrase on your other PC. At least 8 characters.", "", secret: true);
            if (first == null) return false;
            if (first.Length < 8) { MessageBox.Show(this, "Please use at least 8 characters.", "Sync passphrase"); return false; }
            var again = InputWindow.Ask(this, "Sync passphrase", "Type it again to be sure.", "", secret: true);
            if (again != first) { MessageBox.Show(this, "The two didn't match. Nothing was changed.", "Sync passphrase"); return false; }
            Sync.SetPassphrase(main, first);
            return true;
        }
        void Use(string? folder)
        {
            if (folder != null && LocalSecret.Unprotect(S.SyncSecret) == null && !AskPassphrase()) return;
            S.SyncFolder = folder;
            main.SaveSettings();
            Sync.Start(main);
            syncStatus.Text = folder == null ? "Off." : $"Using {folder}. This PC is \"{Sync.Device}\".";
        }
        var row = new WrapPanel();
        var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrEmpty(oneDrive) && System.IO.Directory.Exists(oneDrive))
            row.Children.Add(Btn("Use OneDrive", () => Use(oneDrive), primary: true));
        foreach (var g in new[] { @"G:\My Drive", System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Google Drive"),
                                  System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Dropbox") })
            if (System.IO.Directory.Exists(g)) { var f = g; row.Children.Add(Btn("Use " + System.IO.Path.GetFileName(f.TrimEnd('\\')), () => Use(f))); }
        row.Children.Add(Btn("Choose a folder", () =>
        {
            var dlg = new OpenFolderDialog { Title = "A folder both PCs can see" };
            if (dlg.ShowDialog(this) == true) Use(dlg.FolderName);
        }));
        row.Children.Add(Btn("Sync now", () => { Sync.Now(main); syncStatus.Text = S.SyncFolder == null ? "Off." : $"Using {S.SyncFolder}. {Sync.Status}."; }));
        row.Children.Add(Btn("Change passphrase", () => { if (AskPassphrase()) { Sync.Start(main); syncStatus.Text = "Passphrase changed. Change it on your other PC too."; } }));
        row.Children.Add(Btn("Turn off", () => { Sync.Stop(); Use(null); }));
        p.Children.Add(row);
        p.Children.Add(Note("Passwords don't sync this way. For passwords on both PCs and your phone, add Bitwarden under Extensions."));

        // ---- Firefox ----
        p.Children.Add(Label("With Firefox (and Zen, Waterfox and the rest)"));
        p.Children.Add(Note("Link a Firefox-family profile on this PC. If it's signed in to a Firefox account, Firefox Sync has already brought in your other devices' data, " +
                            "so Minzero gets your Firefox bookmarks, history, and the tabs open on your phone and other computers. It checks every 5 minutes. " +
                            "It only reads that browser's files, never changes them, and a bookmark you delete in Minzero stays deleted."));
        var linkStatus = Note(FirefoxLink.Status);
        p.Children.Add(linkStatus);
        var profiles = new StackPanel();
        void Fill()
        {
            profiles.Children.Clear();
            var all = ZenImport.AllMozillaProfiles();
            if (all.Count == 0) profiles.Children.Add(Note("No Firefox-family browser found on this PC."));
            foreach (var (browser, name, folder) in all)
            {
                var linked = string.Equals(S.LinkedProfile, folder, StringComparison.OrdinalIgnoreCase);
                var signedIn = System.IO.File.Exists(System.IO.Path.Combine(folder, "signedInUser.json"));
                var g = new DockPanel();
                var f = folder;
                var b = linked
                    ? Btn("Unlink", () => { S.LinkedProfile = null; main.SaveSettings(); FirefoxLink.Start(main); linkStatus.Text = FirefoxLink.Status; Fill(); })
                    : Btn("Link", async () => { S.LinkedProfile = f; main.SaveSettings(); FirefoxLink.Start(main); linkStatus.Text = "Reading..."; linkStatus.Text = await FirefoxLink.Pull(main); Fill(); });
                DockPanel.SetDock(b, Dock.Right);
                g.Children.Add(b);
                g.Children.Add(new TextBlock
                {
                    Text = $"{browser}: {name}" + (signedIn ? "  (signed in to a Firefox account)" : "") + (linked ? "  - linked" : ""),
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    FontWeight = linked ? FontWeights.SemiBold : FontWeights.Normal,
                });
                profiles.Children.Add(Card(g));
            }
        }
        Fill();
        p.Children.Add(profiles);
        p.Children.Add(Btn("Show tabs from other devices", () => { Close(); main.ShowRemoteTabs(); }));
        return p;
    }

    UIElement HiddenPage()
    {
        var p = new StackPanel();
        p.Children.Add(H("Hidden things"));
        p.Children.Add(Note("Things you hid with Ctrl+Shift+H (the eye button above the page). They stay gone on that site, before the page draws."));
        var list = new StackPanel();
        void Fill()
        {
            list.Children.Clear();
            if (S.Hidden.Count == 0) list.Children.Add(Note("Nothing hidden yet."));
            foreach (var (site, selectors) in S.Hidden.OrderBy(x => x.Key).ToList())
            {
                list.Children.Add(Label(site));
                foreach (var sel in selectors.ToList())
                {
                    var g = new DockPanel();
                    var remove = Btn("Show again", () =>
                    {
                        selectors.Remove(sel);
                        if (selectors.Count == 0) S.Hidden.Remove(site);
                        Fill();
                    });
                    DockPanel.SetDock(remove, Dock.Right);
                    g.Children.Add(remove);
                    g.Children.Add(new TextBlock { Text = sel, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Consolas"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
                    list.Children.Add(Card(g));
                }
            }
        }
        Fill();
        p.Children.Add(list);
        return p;
    }

    UIElement ImportPage()
    {
        var p = new StackPanel();
        p.Children.Add(H("Import from Zen"));
        p.Children.Add(Note("Brings over Zen's workspaces (as spaces, with their colours), Essentials, pinned and open tabs, bookmarks and history. " +
                            "Zen isn't changed, and it's fine if it's running. Running it twice doesn't make duplicates."));
        p.Children.Add(Note("Passwords can't be read from Zen directly: in Zen, open about:logins, choose \"Export passwords\", then in Minzero Browser open edge://settings/passwords in a tab and import the file."));
        var status = Note("");
        if (!ZenImport.Available) { p.Children.Add(Note("Zen wasn't found on this PC.")); return p; }
        p.Children.Add(Label("Profile"));
        foreach (var (name, folder) in ZenImport.Profiles())
        {
            var f = folder;
            p.Children.Add(Btn($"Import \"{name}\"", () =>
            {
                status.Text = "Reading Zen...";
                Dispatcher.BeginInvoke(() => status.Text = main.ImportZen(f), System.Windows.Threading.DispatcherPriority.Background);
            }));
        }
        p.Children.Add(status);
        p.Children.Add(Label("Passwords"));
        p.Children.Add(Btn("Open the passwords page", () => { main.AddTab("edge://settings/passwords"); Close(); }));
        return p;
    }

    UIElement UpdatesPage()
    {
        var p = new StackPanel();
        p.Children.Add(H("Updates"));
        p.Children.Add(Note($"Minzero Browser {Updater.Current.ToString(3)}."));
        p.Children.Add(Note("The page engine (Microsoft Edge WebView2) is updated by Windows on its own, so security fixes arrive like they do for Edge. " +
                            "Minzero Browser itself checks once a day for a newer release on GitHub, downloads it, and swaps it in for the next start. Nothing restarts on its own."));
        p.Children.Add(Check("Check for updates", S.CheckUpdates, v => S.CheckUpdates = v));
        p.Children.Add(Note("Every release is signed with a key that stays on the PC that builds it. Minzero only installs an update carrying that signature, " +
                            "so even someone who got into the GitHub account couldn't push a fake one."));
        p.Children.Add(Label("Releases from (GitHub owner/repo)"));
        var repo = Floating.MakeField(13);
        repo.Text = S.UpdateRepo;
        repo.TextChanged += (_, _) => S.UpdateRepo = repo.Text.Trim();
        p.Children.Add(repo);
        var status = Note("");
        p.Children.Add(Btn("Check now", async () =>
        {
            status.Text = "Checking...";
            var v = await Updater.Check(S, force: true);
            main.SaveSettings();
            if (v != null) { status.Text = $"Version {v} is ready. Restart Minzero Browser to use it."; main.ShowUpdateReady(v); }
            else status.Text = Updater.LastProblem ?? $"No newer release found on {S.UpdateRepo} (or it isn't published yet).";
        }, primary: true));
        p.Children.Add(status);
        p.Children.Add(Label("Engine"));
        p.Children.Add(Note("WebView2 " + SafeEngineVersion()));
        return p;
    }

    static string SafeEngineVersion()
    {
        try { return Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch { return "not found"; }
    }

    UIElement ShortcutsPage()
    {
        var p = new StackPanel();
        p.Children.Add(H("Shortcuts"));
        var rows = new (string, string)[]
        {
            ("Ctrl+T", "New tab"), ("Ctrl+L", "Go somewhere in this tab"), ("Ctrl+K", "Switch to a tab by name"),
            ("Ctrl+W", "Close tab (a pinned tab goes to sleep)"), ("Ctrl+Shift+T", "Reopen closed tab"), ("Ctrl+Shift+N", "New private tab"),
            ("Ctrl+Tab / Ctrl+Shift+Tab", "Next / previous tab"), ("Ctrl+1 to 8, Ctrl+9", "Tab by place, last tab"),
            ("Ctrl+Alt+1 to 9", "Space by place"), ("Ctrl+S", "Hide or show the sidebar"),
            ("Ctrl+Alt+N", "Split view with a new page / unsplit"), ("Ctrl+Alt+Left/Right", "Other page of a split"),
            ("Ctrl+D", "Bookmark this page"), ("Ctrl+Shift+O", "Bookmarks"), ("Ctrl+H", "History"), ("Ctrl+J", "Downloads"),
            ("Ctrl+Shift+R", "Reading mode"), ("Ctrl+Shift+H", "Hide something on this site"), ("Ctrl+Shift+P", "Float the video"),
            ("Ctrl+Shift+C", "Copy address"), ("Ctrl+Shift+V", "Paste and go"), ("Ctrl+F", "Find on page"), ("Ctrl+R / F5", "Reload"),
            ("Alt+Left/Right", "Back / forward"), ("Alt+Home", "Pinned tab back to its page"), ("F11", "Full screen"), ("Ctrl+,", "Settings"),
            ("Middle click a tab", "Close it"), ("Drag a tab", "Reorder; drop on the space name to pin, on the line to unpin"),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = rows[i].Item1, FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 4, 0, 4) };
            var d = new TextBlock { Text = rows[i].Item2, Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(k, i); Grid.SetRow(d, i); Grid.SetColumn(d, 1);
            grid.Children.Add(k); grid.Children.Add(d);
        }
        p.Children.Add(grid);
        return p;
    }
}
