using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace Minzero;

/// Once a day: is there a newer release on GitHub? If so it is downloaded and
/// swapped in for the next launch. Nothing restarts on its own.
///
/// The page engine itself (Edge WebView2) is kept up to date by Windows, the
/// way Zen's Firefox engine is kept up to date by Zen.
public static class Updater
{
    public static Version Current => Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 1, 0);

    static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MinzeroBrowser.exe");

    /// Why the last newer release wasn't taken, if it wasn't.
    public static string? LastProblem { get; private set; }

    /// Tidies away the exe the last update replaced.
    public static void CleanUp()
    {
        try { File.Delete(ExePath + ".old"); } catch { }
    }

    /// The new version's number when one is waiting for the next launch, else null.
    public static async Task<string?> Check(Settings s, bool force = false)
    {
        if (!force && (!s.CheckUpdates || (DateTime.Now - s.LastUpdateCheck).TotalHours < 20)) return null;
        if (string.IsNullOrWhiteSpace(s.UpdateRepo)) return null;
        s.LastUpdateCheck = DateTime.Now;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("MinzeroBrowser-Updater");
            var json = await http.GetStringAsync($"https://api.github.com/repos/{s.UpdateRepo}/releases/latest");
            using var doc = JsonDocument.Parse(json);
            var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest) || latest <= Current) return null;
            string? asset = null, sigAsset = null;
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                if (name.Equals("MinzeroBrowser.zip", StringComparison.OrdinalIgnoreCase))
                    asset = a.GetProperty("browser_download_url").GetString();
                if (name.Equals("MinzeroBrowser.zip.sig", StringComparison.OrdinalIgnoreCase))
                    sigAsset = a.GetProperty("browser_download_url").GetString();
            }
            if (asset == null) return null;
            if (sigAsset == null) { LastProblem = $"Release {tag} isn't signed, so it wasn't installed."; return null; }

            // Signed by the release key, or not installed: a release someone
            // else put up (a stolen GitHub login, say) can't become your browser.
            var zip = await http.GetByteArrayAsync(asset);
            var sig = await http.GetStringAsync(sigAsset);
            if (!ReleaseSigning.Verify(zip, sig)) { LastProblem = $"Release {tag}'s signature doesn't match, so it wasn't installed."; return null; }

            Directory.CreateDirectory(Paths.Updates);
            var zipPath = Path.Combine(Paths.Updates, "MinzeroBrowser.zip");
            await File.WriteAllBytesAsync(zipPath, zip);
            var unpack = Path.Combine(Paths.Updates, "unpacked");
            if (Directory.Exists(unpack)) Directory.Delete(unpack, true);
            ZipFile.ExtractToDirectory(zipPath, unpack);
            var newExe = Directory.GetFiles(unpack, "MinzeroBrowser.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (newExe == null) return null;
            var info = FileVersionInfo.GetVersionInfo(newExe);
            if (info.ProductName != "Minzero Browser") return null; // not ours

            // A running exe can be renamed on Windows, though not overwritten.
            var exe = ExePath;
            File.Delete(exe + ".old");
            File.Move(exe, exe + ".old");
            File.Copy(newExe, exe, true);
            return latest.ToString();
        }
        catch { return null; }
    }

    public static void Restart()
    {
        Process.Start(new ProcessStartInfo(ExePath) { UseShellExecute = true });
        System.Windows.Application.Current.Shutdown();
    }
}
