using System.Diagnostics;
using Microsoft.Win32;

namespace Minzero;

/// Tells Windows this is a browser, for this user only, so it can be chosen
/// in Settings › Default apps. Windows doesn't let an app make itself the
/// default; the person picks it there.
public static class Registration
{
    const string Name = "MinzeroBrowser";

    public static void Register()
    {
        var exe = Environment.ProcessPath!;
        var cmd = $"\"{exe}\" \"%1\"";
        using (var root = Registry.CurrentUser.CreateSubKey($@"Software\Clients\StartMenuInternet\{Name}"))
        {
            root.SetValue("", "Minzero Browser");
            root.CreateSubKey("DefaultIcon").SetValue("", $"\"{exe}\",0");
            root.CreateSubKey(@"shell\open\command").SetValue("", $"\"{exe}\"");
            var cap = root.CreateSubKey("Capabilities");
            cap.SetValue("ApplicationName", "Minzero Browser");
            cap.SetValue("ApplicationDescription", "A small, quiet browser");
            cap.SetValue("ApplicationIcon", $"\"{exe}\",0");
            var urls = cap.CreateSubKey("URLAssociations");
            foreach (var scheme in new[] { "http", "https" }) urls.SetValue(scheme, Name + "URL");
            var files = cap.CreateSubKey("FileAssociations");
            foreach (var ext in new[] { ".htm", ".html", ".shtml", ".xhtml", ".svg", ".pdf", ".webp" }) files.SetValue(ext, Name + "HTML");
            cap.CreateSubKey("StartMenu").SetValue("StartMenuInternet", Name);
        }
        foreach (var progId in new[] { Name + "URL", Name + "HTML" })
        {
            using var k = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}");
            k.SetValue("", progId.EndsWith("URL") ? "Minzero Browser URL" : "Minzero Browser Document");
            if (progId.EndsWith("URL")) k.SetValue("URL Protocol", "");
            k.CreateSubKey("DefaultIcon").SetValue("", $"\"{exe}\",0");
            k.CreateSubKey(@"shell\open\command").SetValue("", cmd);
        }
        using (var reg = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            reg.SetValue(Name, $@"Software\Clients\StartMenuInternet\{Name}\Capabilities");
    }

    public static void OpenDefaultAppsPage()
    {
        try { Process.Start(new ProcessStartInfo($"ms-settings:defaultapps?registeredAppUser={Name}") { UseShellExecute = true }); }
        catch { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); }
    }

    public static bool IsRegistered()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications");
        return k?.GetValue(Name) != null;
    }
}
