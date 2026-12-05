using System.Net;

namespace Minzero;

public static class Web
{
    public static readonly Dictionary<string, string> Engines = new()
    {
        ["Google"] = "https://www.google.com/search?q={0}",
        ["DuckDuckGo"] = "https://duckduckgo.com/?q={0}",
        ["Bing"] = "https://www.bing.com/search?q={0}",
        ["Brave"] = "https://search.brave.com/search?q={0}",
        ["Startpage"] = "https://www.startpage.com/do/search?q={0}",
        ["Ecosia"] = "https://www.ecosia.org/search?q={0}",
    };

    /// Addresses on this PC or this network, which have no https to upgrade to.
    public static bool IsLocal(string host)
    {
        if (string.IsNullOrEmpty(host) || host == "localhost" || !host.Contains('.') || host.EndsWith(".local") || host.EndsWith(".lan") || host.EndsWith(".home.arpa"))
            return true;
        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip))
        {
            if (IPAddress.IsLoopback(ip)) return true;
            var b = ip.GetAddressBytes();
            if (b.Length == 4)
                return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal;
        }
        return false;
    }

    public static string HostOf(string? url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        return Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "";
    }

    static readonly HashSet<string> TwoPart = new(StringComparer.OrdinalIgnoreCase)
    {
        "co.uk","org.uk","ac.uk","gov.uk","co.ke","or.ke","ac.ke","go.ke","co.tz","or.tz","go.tz","co.ug","or.ug",
        "co.za","org.za","com.au","net.au","org.au","co.nz","co.jp","ne.jp","or.jp","com.br","com.cn","com.mx",
        "co.in","co.kr","com.tr","com.sg","com.hk","com.ng","com.gh","co.il","github.io","pages.dev","vercel.app",
        "netlify.app","herokuapp.com","blogspot.com","appspot.com","azurewebsites.net","cloudfront.net",
    };

    /// The part of a host a person registers: news.bbc.co.uk → bbc.co.uk.
    public static string Registrable(string host)
    {
        if (string.IsNullOrEmpty(host) || IPAddress.TryParse(host, out _)) return host;
        var parts = host.ToLowerInvariant().Split('.');
        if (parts.Length <= 2) return host.ToLowerInvariant();
        var lastTwo = parts[^2] + "." + parts[^1];
        if (TwoPart.Contains(lastTwo) && parts.Length >= 3) return parts[^3] + "." + lastTwo;
        return lastTwo;
    }

    /// What was typed, as an address: an address goes there, anything else is searched.
    public static string ToUrl(string input, string engine)
    {
        var text = input.Trim();
        if (text.Length == 0) return "";
        if (Uri.TryCreate(text, UriKind.Absolute, out var abs) &&
            (abs.Scheme is "http" or "https" or "file" or "edge" or "chrome-extension" or "about" or "data" or "view-source"))
            return text;
        if (text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || System.Text.RegularExpressions.Regex.IsMatch(text, @"^\d{1,3}(\.\d{1,3}){3}(:\d+)?(/.*)?$"))
            return "http://" + text;
        if (!text.Contains(' ') && text.Contains('.') && !text.EndsWith('.') &&
            System.Text.RegularExpressions.Regex.IsMatch(text, @"^[^\s/]+\.[a-zA-Z]{2,}(:\d+)?(/.*)?$"))
            return "https://" + text;
        var pattern = Engines.TryGetValue(engine, out var p) ? p : Engines["Google"];
        return string.Format(pattern, Uri.EscapeDataString(text));
    }

    public static bool IsWeb(string? url) =>
        url != null && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    /// An address with the scheme and "www." taken off, for showing.
    public static string Pretty(string url)
    {
        var s = url;
        foreach (var pre in new[] { "https://", "http://" })
            if (s.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) { s = s[pre.Length..]; break; }
        if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = s[4..];
        return s.TrimEnd('/');
    }
}
