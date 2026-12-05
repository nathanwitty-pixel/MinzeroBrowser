using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Minzero;

public partial class MainWindow
{
    /// One page's web view, wired to its tab.
    async Task Configure(TabItem tab, WebView2 view)
    {
        var core = view.CoreWebView2;
        var st = core.Settings;
        st.AreDefaultContextMenusEnabled = true;
        st.AreDevToolsEnabled = true;
        st.IsStatusBarEnabled = true;
        st.IsZoomControlEnabled = true;
        st.AreBrowserAcceleratorKeysEnabled = true;
        st.IsPasswordAutosaveEnabled = S.SavePasswords && !tab.Private;
        st.IsGeneralAutofillEnabled = S.Autofill && !tab.Private;
        st.IsSwipeNavigationEnabled = true;
        st.IsPinchZoomEnabled = true;
        st.IsReputationCheckingRequired = true; // Microsoft Defender SmartScreen: phishing and malware sites and downloads

        var profile = core.Profile;
        if (!tab.Private) Profile ??= profile;
        profile.PreferredTrackingPreventionLevel = S.StrictTracking ? CoreWebView2TrackingPreventionLevel.Strict : CoreWebView2TrackingPreventionLevel.Balanced;
        profile.PreferredColorScheme = S.Theme switch
        {
            "Dark" => CoreWebView2PreferredColorScheme.Dark,
            "Light" => CoreWebView2PreferredColorScheme.Light,
            _ => CoreWebView2PreferredColorScheme.Auto,
        };

        tab.StartScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(PageScripts.Start(S));

        var navHost = tab.Host;
        Shield.Attach(core, () => S.ShieldOn && !IsPaused(navHost), () => navHost);

        core.NavigationStarting += (_, e) =>
        {
            // HTTPS-only: an http:// address is tried as https:// first.
            if (S.HttpsOnly && e.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                var h = Web.HostOf(e.Uri);
                if (!Web.IsLocal(h) && tab.HttpOnce != h && !S.HttpAllowed.Contains(Web.Registrable(h)))
                {
                    e.Cancel = true;
                    tab.UpgradedFrom = e.Uri;
                    core.Navigate("https://" + e.Uri[7..]);
                    return;
                }
            }
            if (Web.IsWeb(e.Uri)) navHost = Web.HostOf(e.Uri);
            tab.IsLoading = true;
            tab.ReaderOn = false;
            if (tab == Selected) UpdateChrome();
        };
        core.SourceChanged += (_, _) =>
        {
            tab.Url = core.Source;
            if (tab.IsSelected) UpdateChrome();
            QueueSave();
        };
        core.DocumentTitleChanged += (_, _) =>
        {
            tab.Title = core.DocumentTitle;
            RecordTitle(tab);
            if (tab.IsSelected) UpdateChrome();
            QueueSave();
        };
        core.NavigationCompleted += (_, e) =>
        {
            tab.IsLoading = false;
            if (tab.UpgradedFrom != null)
            {
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                {
                    core.NavigateToString(NoHttpsPage(tab.UpgradedFrom)); // asks; UpgradedFrom is kept for the answer
                    return;
                }
                if (e.IsSuccess && Web.IsWeb(core.Source)) tab.UpgradedFrom = null;
            }
            else if (e.IsSuccess) tab.HttpOnce = null;
            if (e.IsSuccess) Record(tab);
            if (tab.IsSelected) UpdateChrome();
        };
        core.HistoryChanged += (_, _) => { if (tab == Selected) UpdateChrome(); };
        core.FaviconChanged += async (_, _) =>
        {
            try
            {
                using var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (stream == null) return;
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                var icon = Favicons.Save(Web.HostOf(core.Source), ms.ToArray());
                if (icon != null) tab.Icon = icon;
            }
            catch { }
        };
        core.NewWindowRequested += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            try
            {
                e.Handled = true;
                var t = new TabItem { Url = e.Uri, SpaceId = tab.Essential ? Current.Id : tab.SpaceId, Private = tab.Private, NoInitialNav = true, Asleep = false };
                justAdded = t;
                var at = tab.Pinned || tab.Essential ? -1 : Tabs.IndexOf(tab) + 1;
                if (at <= 0) Tabs.Add(t); else Tabs.Insert(at, t);
                Refresh();
                Select(t);
                await EnsureView(t);
                if (t.View?.CoreWebView2 != null) e.NewWindow = t.View.CoreWebView2;
            }
            catch (Exception ex) { Log(ex); }
            finally { deferral.Complete(); }
        };
        core.WindowCloseRequested += (_, _) => CloseTab(tab, force: true);
        core.WebMessageReceived += (_, e) => OnPageMessage(tab, e);
        core.IsDocumentPlayingAudioChanged += (_, _) => tab.PlayingAudio = core.IsDocumentPlayingAudio;
        core.IsMutedChanged += (_, _) => tab.Muted = core.IsMuted;
        core.ContainsFullScreenElementChanged += (_, _) => SetFullScreen(core.ContainsFullScreenElement);
        core.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited ||
                e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                Dispatcher.BeginInvoke(() => { try { core.Reload(); } catch { } });
            else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                Dispatcher.BeginInvoke(() => { Unload(tab); if (tab.IsSelected) Select(tab); });
        };
        view.GotFocus += (_, _) =>
        {
            // In a split, the pane last clicked is the one page commands go to.
            if (tab != Selected && tab == Partner(Selected)) { Selected = tab; tab.Touch(); UpdateChrome(); }
        };
    }

    void OnPageMessage(TabItem tab, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var m = doc.RootElement;
            if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("type", out var type)) return;
            // Any page can send these messages, so what a message may do is
            // decided by where it really came from, never by what it says.
            var sender = Web.HostOf(e.Source).ToLowerInvariant();
            switch (type.GetString())
            {
                case "zap":
                    // A page can only hide things on its own site.
                    var host = sender.StartsWith("www.") ? sender[4..] : sender;
                    var sel = m.GetProperty("selector").GetString();
                    if (host.Length == 0 || string.IsNullOrWhiteSpace(sel) || sel.Length > 500 || sel.IndexOfAny(new[] { '{', '}', '<' }) >= 0) return;
                    if (!S.Hidden.TryGetValue(host, out var list)) S.Hidden[host] = list = new List<string>();
                    if (!list.Contains(sel)) list.Add(sel);
                    SaveSettings();
                    _ = RefreshPageScripts();
                    break;
                case "http-continue":
                case "http-always":
                    // Only from the "no secure version" page we put up, while it is up.
                    if (sender.Length != 0 || tab.UpgradedFrom == null) return;
                    var plain = tab.UpgradedFrom;
                    var site = Web.HostOf(plain);
                    if (type.GetString() == "http-always") { S.HttpAllowed.Add(Web.Registrable(site)); SaveSettings(); }
                    tab.HttpOnce = site;
                    tab.UpgradedFrom = null;
                    Go(tab, plain);
                    break;
                case "http-back":
                    if (sender.Length != 0) return;
                    tab.UpgradedFrom = null;
                    if (tab.View?.CoreWebView2?.CanGoBack == true) tab.View.CoreWebView2.GoBack(); else CloseTab(tab);
                    break;
                case "reader-exit":
                    ToggleReader(tab);
                    break;
                case "glance":
                    var link = m.GetProperty("url").GetString();
                    if (S.GlanceOn && Web.IsWeb(link)) GlanceWindow.Open(this, tab, link!);
                    break;
                case "ext-install":
                    // Only the two stores' own pages may ask, and you always say yes first.
                    var fromChrome = sender == "chromewebstore.google.com";
                    var fromEdge = sender == "microsoftedge.microsoft.com";
                    if (!fromChrome && !fromEdge) return;
                    var id = Extensions.IdFrom(m.GetProperty("id").GetString() ?? "");
                    if (id == null || !e.Source.Contains(id)) return; // the extension on the page you're looking at
                    var answer = MessageBox.Show(this,
                        $"Add \"{tab.Title}\" to Minzero?\n\nExtensions can read and change the pages you visit, as in Chrome. Only add ones you trust.",
                        "Add extension", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                    if (answer == MessageBoxResult.OK) InstallExtension(id, fromEdge, tab);
                    else tab.View?.CoreWebView2?.ExecuteScriptAsync("(() => { const b = document.getElementById('__minzero_add'); if (b) b.textContent = 'Add to Minzero'; })()");
                    break;
            }
        }
        catch { }
    }

    /// Shown when a site has no https version: say so plainly, and let you choose.
    static string NoHttpsPage(string url)
    {
        var host = System.Net.WebUtility.HtmlEncode(Web.HostOf(url));
        return $$"""
            <!doctype html><html><head><meta charset="utf-8"><title>Not secure: {{host}}</title><style>
            :root { color-scheme: light dark; }
            body { font: 15px/1.5 "Segoe UI", sans-serif; max-width: 560px; margin: 12vh auto; padding: 0 24px; }
            h1 { font-size: 24px; margin: 0 0 12px; } p { opacity: .8; }
            button { font: 600 14px "Segoe UI", sans-serif; padding: 10px 16px; border-radius: 10px; border: 0; margin: 6px 8px 0 0; cursor: pointer; }
            .main { background: #7c5cff; color: #fff; } .other { background: rgba(127,127,127,.18); color: inherit; }
            </style></head><body>
            <h1>{{host}} doesn't offer a secure connection</h1>
            <p>Minzero tried the secure (https) version of this site and it didn't work. If you continue, what you send and see on this site
            could be read or changed by others on your network. Don't enter passwords or card details.</p>
            <button class="main" onclick="window.chrome.webview.postMessage({type:'http-back'})">Go back</button>
            <button class="other" onclick="window.chrome.webview.postMessage({type:'http-continue'})">Continue to the site</button>
            <button class="other" onclick="window.chrome.webview.postMessage({type:'http-always'})">Always allow this site</button>
            </body></html>
            """;
    }

    // ================= extensions =================

    readonly Dictionary<string, int> numericIds = new();

    /// Extensions number their tabs; each of ours gets a number that stays put.
    public int NumericId(TabItem? t)
    {
        if (t == null) return 1;
        if (!numericIds.TryGetValue(t.Id, out var n)) numericIds[t.Id] = n = numericIds.Count + 2;
        return n;
    }

    public async void InstallExtension(string id, bool edge, TabItem? from = null)
    {
        Flash("Adding the extension...");
        try
        {
            var folder = await Extensions.DownloadFromStore(id, edge);
            var ext = await Extensions.Load(await GetProfile(), folder);
            await LoadExtensions();
            Flash($"Added {ext.Name}. It's under the puzzle button.");
            from?.View?.CoreWebView2?.ExecuteScriptAsync("(() => { const b = document.getElementById('__minzero_add'); if (b) b.textContent = 'Added to Minzero'; })()");
        }
        catch (Exception ex)
        {
            Log(ex);
            Flash("Couldn't add it: " + ex.Message);
            from?.View?.CoreWebView2?.ExecuteScriptAsync("(() => { const b = document.getElementById('__minzero_add'); if (b) b.textContent = 'Add to Minzero'; })()");
        }
    }

    /// Weekly: newer versions of store extensions are fetched, then put in
    /// place at the next start (their saved data stays).
    async Task CheckExtensionUpdates(bool force = false)
    {
        if (!force && (DateTime.Now - S.LastExtensionUpdateCheck).TotalDays < 7) return;
        S.LastExtensionUpdateCheck = DateTime.Now;
        SaveSettings();
        var waiting = await Extensions.CheckUpdates();
        if (waiting > 0) Flash($"{waiting} extension update{(waiting == 1 ? "" : "s")} will be put in next time Minzero starts.");
    }

    /// The start-of-page script again in every open page, after what it
    /// holds has changed (something hidden, Shield on or off for a site).
    public async Task RefreshPageScripts()
    {
        var script = PageScripts.Start(S);
        foreach (var t in Tabs.ToList())
        {
            var core = t.View?.CoreWebView2;
            if (core == null) continue;
            try
            {
                if (t.StartScriptId != null) core.RemoveScriptToExecuteOnDocumentCreated(t.StartScriptId);
                t.StartScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            }
            catch { }
        }
    }

    public void ApplyPageSettings()
    {
        foreach (var t in Tabs)
        {
            var core = t.View?.CoreWebView2;
            if (core == null) continue;
            try
            {
                core.Settings.IsPasswordAutosaveEnabled = S.SavePasswords && !t.Private;
                core.Settings.IsGeneralAutofillEnabled = S.Autofill && !t.Private;
                core.Profile.PreferredTrackingPreventionLevel = S.StrictTracking ? CoreWebView2TrackingPreventionLevel.Strict : CoreWebView2TrackingPreventionLevel.Balanced;
            }
            catch { }
        }
        _ = RefreshPageScripts();
        UpdateChrome();
    }

    // ================= page commands =================

    CoreWebView2? Page => Selected?.View?.CoreWebView2;

    public async void ToggleReader(TabItem? tab = null)
    {
        tab ??= Selected;
        var core = tab?.View?.CoreWebView2;
        if (tab == null || core == null) return;
        if (tab.ReaderOn)
        {
            tab.ReaderOn = false;
            core.Reload();
        }
        else
        {
            var result = await core.ExecuteScriptAsync(PageScripts.Reader());
            if (result == "true") tab.ReaderOn = true;
            else Flash("There's no article on this page to read.");
        }
        UpdateChrome();
    }

    public async void StartZap()
    {
        if (Page == null) return;
        Page.Settings.AreDefaultContextMenusEnabled = true;
        await Page.ExecuteScriptAsync(PageScripts.Resource("zap.js"));
        Selected?.View?.Focus();
    }

    public async void PictureInPicture()
    {
        if (Page == null) return;
        var r = await Page.ExecuteScriptAsync(PageScripts.PictureInPicture);
        if (r.Contains("none")) Flash("There's no video on this page.");
    }

    public void ToggleShieldHere()
    {
        var host = Selected?.Host ?? "";
        if (host.Length == 0) return;
        var site = Web.Registrable(host);
        if (IsPaused(host)) S.ShieldPaused.RemoveAll(p => host.Equals(p, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + p, StringComparison.OrdinalIgnoreCase));
        else S.ShieldPaused.Add(site);
        SaveSettings();
        _ = RefreshPageScripts().ContinueWith(_ => Dispatcher.BeginInvoke(() => Page?.Reload()));
        UpdateChrome();
    }

    /// A short note where the page title goes, then the title again.
    void Flash(string text)
    {
        PageTitle.Text = text;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) => { timer.Stop(); UpdateChrome(); };
        timer.Start();
    }

    public async Task ClearBrowsingData()
    {
        var profile = await GetProfile();
        await profile.ClearBrowsingDataAsync();
        History.Clear();
        SaveHistory();
    }

    /// Icons for imported tabs, from where Zen had them (each site's own icon
    /// address, or the picture itself), so the sidebar isn't a row of letters.
    async Task FetchIcons(IEnumerable<TabItem> tabs)
    {
        using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var done = new HashSet<string>();
        foreach (var t in tabs.ToList())
        {
            var host = t.Host;
            var src = t.ImportedIcon;
            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(src)) continue;
            if (Favicons.Load(host) is { } have) { t.Icon = have; continue; }
            if (!done.Add(host)) { await Task.Delay(1); t.Icon = Favicons.Load(host); continue; }
            try
            {
                byte[] bytes;
                if (src.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) && src.Contains(";base64,"))
                    bytes = Convert.FromBase64String(src[(src.IndexOf(";base64,") + 8)..]);
                else if (Web.IsWeb(src))
                    bytes = await http.GetByteArrayAsync(src);
                else continue;
                if (src.Contains("svg", StringComparison.OrdinalIgnoreCase)) continue; // not drawable here
                var icon = Favicons.Save(host, bytes);
                if (icon != null)
                    foreach (var same in Tabs.Where(x => x.Host == host && x.Icon == null)) same.Icon = icon;
            }
            catch { }
        }
    }
}
