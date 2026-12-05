using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Minzero;

/// Checks run from the command line against a throwaway profile
/// (set MINZERO_HOME first). Each writes what it found to a file and exits.
public static class SelfTest
{
    public static bool Run(string[] args, Application app)
    {
        if (args.Length == 2 && args[0] == "--selftest-import") { Import(args[1]); app.Shutdown(); return true; }
        // Release signing, used by build.bat: the key never leaves this PC.
        if (args.Length == 2 && args[0] == "--make-release-key")
        {
            try { File.WriteAllText(args[1], ReleaseSigning.MakeKey()); }
            catch (Exception ex) { File.WriteAllText(args[1], "ERROR " + ex.Message); }
            app.Shutdown();
            return true;
        }
        if (args.Length == 3 && args[0] == "--verify-release")
        {
            var ok = ReleaseSigning.Verify(File.ReadAllBytes(args[1]), File.ReadAllText(args[2]));
            app.Shutdown(ok ? 0 : 3);
            return true;
        }
        if (args.Length == 2 && args[0] == "--selftest-synccrypto")
        {
            var data = Encoding.UTF8.GetBytes("{\"hello\":\"sync\"}");
            var locked = SyncCrypto.Lock(data, "correct horse battery");
            var lines = new List<string>
            {
                "readable as text: " + Encoding.UTF8.GetString(locked).Contains("hello"),
                "right passphrase opens it: " + (SyncCrypto.Unlock(locked, "correct horse battery") is { } d && d.SequenceEqual(data)),
                "wrong passphrase opens it: " + (SyncCrypto.Unlock(locked, "wrong passphrase!") != null),
            };
            locked[^1] ^= 1; // one bit changed on the way
            lines.Add("changed file opens: " + (SyncCrypto.Unlock(locked, "correct horse battery") != null));
            var stored = LocalSecret.Protect("correct horse battery");
            lines.Add("stored passphrase readable: " + stored.Contains("horse") + ", comes back: " + (LocalSecret.Unprotect(stored) == "correct horse battery"));
            File.WriteAllLines(args[1], lines);
            app.Shutdown();
            return true;
        }
        if (args.Length == 3 && args[0] == "--protect-secret")
        {
            File.WriteAllText(args[2], LocalSecret.Protect(args[1]));
            app.Shutdown();
            return true;
        }
        if (args.Length == 2 && args[0] == "--sign-release")
        {
            try
            {
                ReleaseSigning.Sign(args[1]);
                var ok = ReleaseSigning.Verify(File.ReadAllBytes(args[1]), File.ReadAllText(args[1] + ".sig"));
                if (!ok) { File.Delete(args[1] + ".sig"); app.Shutdown(2); return true; }
                app.Shutdown(0);
            }
            catch { app.Shutdown(1); }
            return true;
        }
        if (args.Length == 2 && args[0] == "--selftest-firefox")
        {
            var lines = new List<string>();
            foreach (var (browser, name, folder) in ZenImport.AllMozillaProfiles())
            {
                var devices = ZenImport.ReadSyncedTabs(folder, browser);
                var places = ZenImport.ReadPlacesOnly(folder);
                lines.Add($"{browser} / {name}: bookmarks={places.Bookmarks.Count} history={places.History.Count} devices={devices.Count} " +
                          string.Join("; ", devices.Select(d => $"{d.Name} ({d.Tabs.Count} tabs)")));
            }
            File.WriteAllLines(args[1], lines);
            app.Shutdown();
            return true;
        }
        if (args.Length >= 2 && args[0] == "--selftest-ext") { _ = Ext(args[1], args.Skip(2).ToArray(), app); return true; }
        return false;
    }

    static void Import(string outFile)
    {
        var lines = new List<string>();
        foreach (var (name, folder) in ZenImport.Profiles())
        {
            var r = ZenImport.Read(folder);
            lines.Add($"{name}: spaces={r.Spaces.Count} essentials={r.Tabs.Count(t => t.Essential)} pinned={r.Tabs.Count(t => t.Pinned)} " +
                      $"open={r.Tabs.Count(t => !t.Pinned && !t.Essential)} bookmarks={r.Bookmarks.Count} history={r.History.Count}");
        }
        File.WriteAllLines(outFile, lines);
    }

    /// Installs Chrome Web Store extensions by id, opens each one's popup, and
    /// reports what loaded and every script error the popup threw.
    static async Task Ext(string outFile, string[] ids, Application app)
    {
        var log = new StringBuilder();
        var w = new Window { Width = 900, Height = 700, Left = -20000, Top = -20000, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        var view = new WebView2();
        w.Content = view;
        w.Show();
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Paths.WebData, new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = true });
            var o = env.CreateCoreWebView2ControllerOptions();
            o.ProfileName = "Default";
            await view.EnsureCoreWebView2Async(env, o);
            var core = view.CoreWebView2;
            var errors = new List<string>();
            var exc = core.GetDevToolsProtocolEventReceiver("Runtime.exceptionThrown");
            exc.DevToolsProtocolEventReceived += (_, e) => errors.Add("exception: " + Trim(e.ParameterObjectAsJson));
            var con = core.GetDevToolsProtocolEventReceiver("Runtime.consoleAPICalled");
            con.DevToolsProtocolEventReceived += (_, e) => { if (e.ParameterObjectAsJson.Contains("\"type\":\"error\"")) errors.Add("console.error: " + Trim(e.ParameterObjectAsJson)); };
            await core.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");

            foreach (var id in ids)
            {
                log.AppendLine($"== {id}");
                string folder;
                try { folder = await Extensions.DownloadFromStore(id); log.AppendLine("download: ok"); }
                catch (Exception ex) { log.AppendLine("download FAILED: " + ex.Message); continue; }
                try
                {
                    var ext = await Extensions.Load(core.Profile, folder);
                    log.AppendLine($"load: ok, name={ext.Name}, runtime id={ext.Id}, store id same={ext.Id == id}");
                }
                catch (Exception ex) { log.AppendLine("load FAILED: " + ex.Message); continue; }
            }
            var all = await Extensions.List(core.Profile);
            foreach (var e in all)
            {
                log.AppendLine($"-- {e.Name}: enabled={e.Enabled} popup={e.Popup ?? "none"} options={e.Options ?? "none"} icon={(e.IconPath != null && File.Exists(e.IconPath))}");
                if (e.Popup == null) continue;
                errors.Clear();
                var done = new TaskCompletionSource<bool>();
                void Completed(object? s, CoreWebView2NavigationCompletedEventArgs a) => done.TrySetResult(a.IsSuccess);
                core.NavigationCompleted += Completed;
                var fake = new TabItem { Url = "https://www.youtube.com/watch?v=test", Title = "A video" };
                var shimId = await core.AddScriptToExecuteOnDocumentCreatedAsync(PageScripts.TabsShim(fake, 7));
                core.Navigate($"chrome-extension://{e.Id}/{e.Popup.TrimStart('/')}");
                var ok = await Task.WhenAny(done.Task, Task.Delay(15000)) == done.Task && done.Task.Result;
                core.NavigationCompleted -= Completed;
                core.RemoveScriptToExecuteOnDocumentCreated(shimId);
                await Task.Delay(4000);
                var text = await core.ExecuteScriptAsync("document.body ? document.body.innerText.slice(0, 200) : ''");
                var tabs = await core.ExecuteScriptAsync(
                    "new Promise(r => { try { chrome.tabs.query({active: true, currentWindow: true}, t => r(JSON.stringify(t && t.map(x => x.url)))); } catch (e) { r('threw: ' + e.message); } })");
                log.AppendLine($"   popup loaded={ok} text={Trim(text)}");
                log.AppendLine($"   chrome.tabs.query(active)={Trim(tabs)}");
                foreach (var err in errors.Take(6)) log.AppendLine("   " + err);
            }
        }
        catch (Exception ex) { log.AppendLine("FAILED: " + ex); }
        File.WriteAllText(outFile, log.ToString());
        app.Shutdown();
    }

    static string Trim(string s) => s.Length > 300 ? s[..300] + "..." : s;
}
