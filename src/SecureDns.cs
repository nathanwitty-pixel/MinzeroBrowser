using System.Diagnostics;
using System.Text;

namespace Minzero;

/// Encrypted DNS, done by Windows itself. The page engine doesn't take a DNS
/// setting of its own (tested: it ignores every switch for it), but Windows 11
/// can send every lookup, from every app, over HTTPS to a known provider.
/// Turning it on points the network adapters at the provider and tells
/// Windows to use only the encrypted way; Undo gives DNS back to the router.
/// Both need Windows' "Yes" (an administrator prompt).
public static class SecureDns
{
    public static readonly Dictionary<string, string[]> Providers = new()
    {
        ["Cloudflare"] = new[] { "1.1.1.1", "1.0.0.1" },
        ["Google"] = new[] { "8.8.8.8", "8.8.4.4" },
        ["Quad9"] = new[] { "9.9.9.9", "149.112.112.112" },
    };

    /// Which provider Windows is using encrypted-only right now, or null.
    public static string? Current()
    {
        var output = Run(false, """
            $up = Get-NetAdapter | Where-Object { $_.Status -eq 'Up' } | Select-Object -ExpandProperty ifIndex
            $servers = Get-DnsClientServerAddress -AddressFamily IPv4 | Where-Object { $up -contains $_.InterfaceIndex } | ForEach-Object { $_.ServerAddresses }
            $doh = Get-DnsClientDohServerAddress | Where-Object { $_.AutoUpgrade -and -not $_.AllowFallbackToUdp } | ForEach-Object { $_.ServerAddress }
            "SERVERS=" + ($servers -join ',')
            "DOH=" + ($doh -join ',')
            """) ?? "";
        var servers = Line(output, "SERVERS=");
        var doh = Line(output, "DOH=");
        if (servers.Length == 0) return null;
        foreach (var (name, ips) in Providers)
            if (servers.All(ips.Contains) && servers.All(doh.Contains)) return name;
        return null;
    }

    static string[] Line(string output, string prefix) =>
        output.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(prefix))?[prefix.Length..]
            .Split(',', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();

    public static bool TurnOn(string provider)
    {
        var ips = Providers[provider];
        var list = string.Join(",", ips.Select(i => $"'{i}'"));
        return Run(true, $$"""
            $ErrorActionPreference = 'Stop'
            foreach ($ip in @({{list}})) { Set-DnsClientDohServerAddress -ServerAddress $ip -AutoUpgrade $true -AllowFallbackToUdp $false }
            Get-NetAdapter | Where-Object { $_.Status -eq 'Up' } | ForEach-Object { Set-DnsClientServerAddress -InterfaceIndex $_.ifIndex -ServerAddresses @({{list}}) }
            Clear-DnsClientCache
            """) != null;
    }

    public static bool Undo() => Run(true, """
        Get-NetAdapter | Where-Object { $_.Status -eq 'Up' } | ForEach-Object { Set-DnsClientServerAddress -InterfaceIndex $_.ifIndex -ResetServerAddresses }
        Clear-DnsClientCache
        """) != null;

    /// Runs a PowerShell script, as administrator when asked (Windows shows
    /// its prompt). Returns what it printed (empty when elevated), or null if
    /// it was refused or failed.
    static string? Run(bool admin, string script)
    {
        try
        {
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}")
            {
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            if (admin) { psi.UseShellExecute = true; psi.Verb = "runas"; }
            else { psi.UseShellExecute = false; psi.RedirectStandardOutput = true; }
            using var p = Process.Start(psi);
            if (p == null) return null;
            var output = admin ? "" : p.StandardOutput.ReadToEnd();
            p.WaitForExit(60000);
            return p.ExitCode == 0 ? output : null;
        }
        catch { return null; } // "No" on the Windows prompt lands here
    }
}
