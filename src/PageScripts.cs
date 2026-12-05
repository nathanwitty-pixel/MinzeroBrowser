using System.IO;
using System.Reflection;
using System.Text.Json;

namespace Minzero;

/// The scripts the browser puts into pages.
public static class PageScripts
{
    static readonly Dictionary<string, string> Cache = new();

    public static string Resource(string name)
    {
        if (Cache.TryGetValue(name, out var s)) return s;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (stream == null) return "";
        using var reader = new StreamReader(stream);
        return Cache[name] = reader.ReadToEnd();
    }

    /// Runs at document start in every page: the things hidden on this site,
    /// and the ad slots while Shield is on, as one stylesheet, so nothing is
    /// ever seen appearing and vanishing.
    public static string Start(Settings s)
    {
        var data = JsonSerializer.Serialize(new
        {
            hidden = s.Hidden,
            slots = Shield.Slots,
            shield = s.ShieldOn,
            paused = s.ShieldPaused,
            glance = s.GlanceOn,
        });
        return """
        (() => {
          if (window.top !== window) return;
          const d = __DATA__;
          const host = location.hostname;
          const rules = [];
          for (const [site, list] of Object.entries(d.hidden)) {
            if (host === site || host.endsWith('.' + site)) rules.push(...list);
          }
          if (d.shield && !d.paused.some(p => host === p || host.endsWith('.' + p))) rules.push(...d.slots);
          if (d.glance) {
            // Glance: Alt+click a link and it opens over this page, not in a new tab.
            addEventListener('click', e => {
              if (!e.altKey || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey) return;
              const a = e.target && e.target.closest && e.target.closest('a[href]');
              if (!a || !/^https?:/i.test(a.href)) return;
              e.preventDefault();
              e.stopImmediatePropagation();
              window.chrome.webview.postMessage({ type: 'glance', url: a.href });
            }, true);
          }
          if (!rules.length) return;
          const css = rules.map(r => r + '{display:none!important}').join('\n');
          const put = () => {
            const s = document.createElement('style');
            s.id = '__sw_hidden';
            s.textContent = css;
            (document.head || document.documentElement).appendChild(s);
          };
          if (document.documentElement) put();
          else new MutationObserver((_, o) => { if (document.documentElement) { o.disconnect(); put(); } })
                 .observe(document, { childList: true });
        })();
        """.Replace("__DATA__", data) + Environment.NewLine + StoreButton;
    }

    /// Reading mode: Readability finds the article, and the page becomes it.
    /// anime.js, loaded so that a page with its own module loader doesn't
    /// swallow it: afterwards it is window.anime.
    static string Anime() =>
        "(function(define, module, exports){" + Resource("anime.min.js") + "\n}).call(window);";

    public static string Reader()
    {
        var css = JsonSerializer.Serialize(Resource("reader.css"));
        return Resource("readability.js") + "\n" + Anime() + "\n" + """
        (() => {
          try {
            const article = new Readability(document.cloneNode(true)).parse();
            if (!article || !article.content) return false;
            const esc = s => (s || '').replace(/[&<>"]/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
            const by = [article.byline, article.siteName].filter(Boolean).map(esc).join(', ');
            const mins = Math.max(1, Math.round((article.length || 0) / 1200));
            document.documentElement.innerHTML =
              '<head><meta charset="utf-8"><meta name="viewport" content="width=device-width">' +
              '<title>' + esc(article.title) + '</title><style>' + __CSS__ + '</style></head>' +
              '<body><button class="sw-exit" onclick="window.chrome.webview.postMessage({type:\'reader-exit\'})">Leave reading mode</button>' +
              '<article><h1>' + esc(article.title) + '</h1><div class="sw-byline">' + (by ? by + ', ' : '') + mins + ' min read</div>' +
              article.content + '</article></body>';
            window.scrollTo(0, 0);
            // The article arrives line by line: anime.js, easeOutExpo, staggered.
            if (window.anime) {
              const parts = [...document.querySelectorAll('article > h1, .sw-byline, article p, article h2, article h3, article figure, article ul, article ol, article blockquote, article pre')].slice(0, 40);
              parts.forEach(p => p.style.opacity = 0);
              window.anime({ targets: parts, opacity: [0, 1], translateY: [18, 0], delay: window.anime.stagger(35), duration: 800, easing: 'easeOutExpo' });
              window.anime({ targets: '.sw-exit', opacity: [0, 1], translateX: [20, 0], delay: 300, duration: 600, easing: 'easeOutExpo' });
            }
            return true;
          } catch (e) { return false; }
        })();
        """.Replace("__CSS__", css);
    }

    /// The biggest playing video, lifted into a window above everything.
    public const string PictureInPicture = """
        (async () => {
          if (document.pictureInPictureElement) { await document.exitPictureInPicture(); return 'closed'; }
          const vids = [...document.querySelectorAll('video')].filter(v => v.readyState > 0);
          if (!vids.length) return 'none';
          vids.sort((a, b) => (b.clientWidth * b.clientHeight) - (a.clientWidth * a.clientHeight));
          const v = vids.find(v => !v.paused) || vids[0];
          v.removeAttribute('disablepictureinpicture');
          await v.requestPictureInPicture();
          return 'open';
        })();
        """;

    /// For an extension's popup or options page. The engine's extension support
    /// has no tabs of its own, so chrome.tabs comes back empty and a popup can't
    /// tell which page it's for. This answers chrome.tabs (and browser.tabs)
    /// with the tab you're on in Minzero, and sends opening, reloading and
    /// closing back to Minzero.
    public static string TabsShim(TabItem? active, int numericId)
    {
        var tab = JsonSerializer.Serialize(new
        {
            id = numericId,
            url = active?.Url ?? "",
            pendingUrl = active?.Url ?? "",
            title = active?.Title ?? "",
            favIconUrl = Web.IsWeb(active?.Url) ? $"https://{active!.Host}/favicon.ico" : "",
            incognito = active?.Private ?? false,
        });
        return """
        (() => {
          if (!location.protocol.startsWith('chrome-extension')) return;
          const host = window.chrome && window.chrome.webview;
          const post = m => { try { host && host.postMessage(m); } catch (e) {} };
          const tab = Object.assign({ index: 0, windowId: 1, active: true, highlighted: true, selected: true,
                                      pinned: false, audible: false, discarded: false, autoDiscardable: true,
                                      status: 'complete', groupId: -1, mutedInfo: { muted: false } }, __TAB__);
          const answer = (value, cb) => {
            if (typeof cb === 'function') { setTimeout(() => cb(value), 0); return; }
            return Promise.resolve(value);
          };
          const lastFn = args => [...args].reverse().find(a => typeof a === 'function');
          const shim = {
            TAB_ID_NONE: -1,
            query: (q, cb) => answer([tab], cb),
            get: (id, cb) => answer(tab, cb),
            getCurrent: cb => answer(undefined, cb),
            getSelected: (w, cb) => answer(tab, typeof w === 'function' ? w : cb),
            getAllInWindow: (w, cb) => answer([tab], typeof w === 'function' ? w : cb),
            create: function (p, cb) { post({ type: 'ext-tab-create', url: p && p.url }); return answer(Object.assign({}, tab, { id: tab.id + 1, url: p && p.url }), cb); },
            update: function (a, b) {
              const props = typeof a === 'object' ? a : b;
              if (props && props.url) post({ type: 'ext-tab-update', url: props.url });
              return answer(tab, lastFn(arguments));
            },
            reload: function () { post({ type: 'ext-tab-reload' }); return answer(undefined, lastFn(arguments)); },
            remove: function () { post({ type: 'ext-tab-close' }); return answer(undefined, lastFn(arguments)); },
            duplicate: function () { post({ type: 'ext-tab-create', url: tab.url }); return answer(tab, lastFn(arguments)); },
          };
          const wrap = api => {
            if (!api) return;
            let native = {};
            try { native = api.tabs || {}; } catch (e) {}
            const merged = {};
            for (const k in native) { try { merged[k] = typeof native[k] === 'function' ? native[k].bind(native) : native[k]; } catch (e) {} }
            for (const k of ['onUpdated', 'onActivated', 'onRemoved', 'onCreated', 'onReplaced', 'onHighlighted', 'onMoved', 'onZoomChange'])
              if (!merged[k]) merged[k] = { addListener() {}, removeListener() {}, hasListener() { return false; } };
            Object.assign(merged, shim);
            try { Object.defineProperty(api, 'tabs', { value: merged, configurable: true, writable: true }); }
            catch (e) { try { api.tabs = merged; } catch (e2) {} }
          };
          wrap(window.chrome);
          if (window.browser) wrap(window.browser);
          window.close = () => post({ type: 'ext-close' });
        })();
        """.Replace("__TAB__", tab);
    }

    /// On a Chrome Web Store or Edge Add-ons page: an "Add to Minzero" button,
    /// since the store's own button only talks to Chrome or Edge.
    const string StoreButton = """
        (() => {
          if (window.top !== window) return;
          const chromeStore = location.hostname === 'chromewebstore.google.com';
          const edgeStore = location.hostname === 'microsoftedge.microsoft.com';
          if (!chromeStore && !edgeStore) return;
          const find = () => { const m = location.pathname.match(/\/([a-p]{32})(?:[/?#]|$)/); return m && m[1]; };
          const put = () => {
            const id = find();
            let b = document.getElementById('__minzero_add');
            if (!id) { if (b) b.remove(); return; }
            if (!document.body) return;
            if (!b) {
              b = document.createElement('button');
              b.id = '__minzero_add';
              b.textContent = 'Add to Minzero';
              b.style.cssText = 'position:fixed;z-index:2147483647;right:24px;bottom:24px;padding:12px 20px;border:0;border-radius:12px;' +
                'background:#7c5cff;color:#fff;font:600 15px Segoe UI,sans-serif;cursor:pointer;box-shadow:0 8px 24px rgba(0,0,0,.3)';
              b.onclick = () => { b.textContent = 'Adding...'; window.chrome.webview.postMessage({ type: 'ext-install', id: find(), edge: edgeStore }); };
              document.body.appendChild(b);
            }
          };
          setInterval(put, 800); // the store is a single-page app: its address changes without a load
        })();
        """;

    /// Removes what was hidden on this page just now, when a person un-hides it.
    public const string Unhide = "document.getElementById('__sw_hidden')?.remove();";
}
