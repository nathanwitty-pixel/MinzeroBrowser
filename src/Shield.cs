using Microsoft.Web.WebView2.Core;

namespace Minzero;

/// The ad blocker. Third parties whose only job is to watch or to sell are
/// refused before the request leaves; a site's own scripts are the site.
/// Edge's own tracking prevention (set to Strict) catches the long tail.
public static class Shield
{
    public static readonly string[] Unwanted =
    {
        // ad networks and exchanges
        "doubleclick.net", "googlesyndication.com", "googleadservices.com", "googletagservices.com",
        "adservice.google.com", "pagead2.googlesyndication.com", "amazon-adsystem.com", "adnxs.com", "adsrvr.org",
        "criteo.com", "criteo.net", "taboola.com", "outbrain.com", "rubiconproject.com", "pubmatic.com",
        "openx.net", "casalemedia.com", "smartadserver.com", "sharethrough.com", "indexww.com", "bidswitch.net",
        "33across.com", "teads.tv", "moatads.com", "adroll.com", "yieldmo.com", "media.net", "contextweb.com",
        "lijit.com", "sovrn.com", "triplelift.com", "3lift.com", "gumgum.com", "undertone.com", "spotxchange.com",
        "spotx.tv", "springserve.com", "smaato.net", "inmobi.com", "mopub.com", "applovin.com", "unityads.unity3d.com",
        "adcolony.com", "vungle.com", "chartboost.com", "revcontent.com", "mgid.com", "zemanta.com", "propellerads.com",
        "popads.net", "popcash.net", "adsterra.com", "exoclick.com", "juicyads.com", "trafficjunky.net",
        "adform.net", "adition.com", "yieldlab.net", "stickyadstv.com", "serving-sys.com", "flashtalking.com",
        "innovid.com", "eyeota.net", "bluekai.com", "krxd.net", "demdex.net", "everesttech.net", "agkn.com",
        "mathtag.com", "turn.com", "rfihub.com", "tapad.com", "adsymptotic.com", "rlcdn.com", "liadm.com",
        "id5-sync.com", "crwdcntrl.net", "exelator.com", "bounceexchange.com", "pippio.com", "zeotap.com",
        "advertising.com", "adtechus.com", "yahooinc.com", "ads.yahoo.com", "adsafeprotected.com", "doubleverify.com",
        "adlightning.com", "confiant-integrations.net", "ad.gt", "adkernel.com", "admixer.net", "omnitagjs.com",
        "quantcount.com", "imrworldwide.com", "zedo.com", "infolinks.com", "buysellads.com", "carbonads.net",
        "adzerk.net", "ads.linkedin.com", "ads.pinterest.com", "ads.reddit.com", "ads.tiktok.com",
        // analytics and session recording
        "google-analytics.com", "googletagmanager.com", "scorecardresearch.com", "quantserve.com", "chartbeat.com",
        "chartbeat.net", "hotjar.com", "hotjar.io", "mouseflow.com", "fullstory.com", "clarity.ms", "mixpanel.com",
        "amplitude.com", "segment.com", "segment.io", "heap.io", "heapanalytics.com", "crazyegg.com", "luckyorange.com",
        "inspectlet.com", "smartlook.com", "logrocket.com", "newrelic.com", "nr-data.net", "branch.io",
        "appsflyer.com", "adjust.com", "kochava.com", "analytics.tiktok.com", "connect.facebook.net",
        "ads-twitter.com", "analytics.twitter.com", "static.ads-twitter.com", "bat.bing.com", "snap.licdn.com",
        "px.ads.linkedin.com", "ct.pinterest.com", "sc-static.net", "tr.snapchat.com", "omtrdc.net", "2o7.net",
        "parsely.com", "parse.ly", "comscore.com", "statcounter.com", "yandex.ru/metrika", "mc.yandex.ru",
        "matomo.cloud", "kissmetrics.com", "optimizely.com", "cdn.optimizely.com", "pingdom.net",
        "permutive.com", "permutive.app", "tiqcdn.com", "tealiumiq.com", "ensighten.com", "trustarc.com",
    };

    static readonly HashSet<string> Set = new(Unwanted.Where(d => !d.Contains('/')), StringComparer.OrdinalIgnoreCase);

    /// Ad slots that are an advertisement and nothing else. Short on purpose:
    /// a generous cosmetic list is how a blocker starts eating the page.
    public static readonly string[] Slots =
    {
        ".adsbygoogle", "ins.adsbygoogle", "[id^=\"google_ads_\"]", "[id^=\"div-gpt-ad\"]", "[id^=\"taboola-\"]",
        "#taboola-below-article", "iframe[src*=\"doubleclick.net\"]", "iframe[src*=\"googlesyndication\"]",
        "iframe[src*=\"amazon-adsystem\"]", ".ad-slot", ".ad-slot-container", ".top-banner-ad-container",
        ".ad-leaderboard", ".ad-billboard", ".ad-mpu", ".ad-mrec", ".ad-unit", ".adunit", ".adslot", ".dfp-ad",
        ".gpt-ad", ".OUTBRAIN", "shreddit-ad-post", "shreddit-comments-page-ad", "shreddit-sidebar-ad", ".promotedlink",
    };

    public static bool Blocks(string host)
    {
        host = host.ToLowerInvariant();
        while (true)
        {
            if (Set.Contains(host)) return true;
            var dot = host.IndexOf('.');
            if (dot < 0 || host.IndexOf('.', dot + 1) < 0) return false;
            host = host[(dot + 1)..];
        }
    }

    /// Hooks one page: only requests to a listed domain ever reach the handler.
    public static void Attach(CoreWebView2 core, Func<bool> active, Func<string> topHost)
    {
        foreach (var d in Set)
            core.AddWebResourceRequestedFilter("*" + d + "/*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, e) =>
        {
            if (!active()) return;
            var host = Web.HostOf(e.Request.Uri);
            if (host.Length == 0 || !Blocks(host)) return;
            var top = topHost();
            if (top.Length > 0 && Web.Registrable(top) == Web.Registrable(host)) return; // first party
            e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        };
    }
}
