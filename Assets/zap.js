// Hide anything: point at a thing on the page, click, and it is gone on this
// site for good. Esc stops. Sends the chosen selector to the browser.
(() => {
  if (window.__swZap) return;
  window.__swZap = true;
  const box = document.createElement('div');
  box.style.cssText = 'position:fixed;z-index:2147483647;pointer-events:none;background:rgba(124,92,255,.18);' +
    'outline:2px solid #7c5cff;border-radius:3px;transition:all .05s;display:none';
  const tip = document.createElement('div');
  tip.style.cssText = 'position:fixed;z-index:2147483647;left:50%;top:12px;transform:translateX(-50%);' +
    'background:#1d1d22;color:#fff;font:13px Segoe UI,sans-serif;padding:7px 12px;border-radius:8px;' +
    'pointer-events:none;box-shadow:0 4px 16px rgba(0,0,0,.3)';
  tip.textContent = 'Click what you want gone on this site. Scroll wheel: pick bigger/smaller. Esc to stop.';
  document.documentElement.append(box, tip);
  let target = null, depth = 0, base = null;

  const esc = s => (window.CSS && CSS.escape) ? CSS.escape(s) : s.replace(/[^\w-]/g, '\\$&');
  function selectorFor(el) {
    if (el.id && !/\d{3,}/.test(el.id)) return '#' + esc(el.id);
    const parts = [];
    let node = el;
    while (node && node.nodeType === 1 && node !== document.body && parts.length < 5) {
      let part = node.tagName.toLowerCase();
      if (node.id && !/\d{3,}/.test(node.id)) { parts.unshift('#' + esc(node.id) + ' > ' + part); break; }
      const classes = [...node.classList].filter(c => !/\d{3,}|^(is-|has-|active|hover|open)/.test(c)).slice(0, 2);
      if (classes.length) part += '.' + classes.map(esc).join('.');
      const parent = node.parentElement;
      if (parent) {
        const same = [...parent.children].filter(c => c.tagName === node.tagName);
        if (same.length > 1 && !classes.length) part += ':nth-of-type(' + (same.indexOf(node) + 1) + ')';
      }
      parts.unshift(part);
      node = node.parentElement;
    }
    return parts.join(' > ');
  }
  function show(el) {
    target = el;
    if (!el) { box.style.display = 'none'; return; }
    const r = el.getBoundingClientRect();
    Object.assign(box.style, { display: 'block', left: r.left + 'px', top: r.top + 'px', width: r.width + 'px', height: r.height + 'px' });
  }
  function pick(el) { let n = el; for (let i = 0; i < depth && n && n.parentElement && n.parentElement !== document.body; i++) n = n.parentElement; return n; }
  function move(e) { const el = document.elementFromPoint(e.clientX, e.clientY); if (el && el !== box && el !== tip) { if (el !== base) depth = 0; base = el; show(pick(el)); } }
  function wheel(e) { if (!base) return; e.preventDefault(); depth = Math.max(0, depth + (e.deltaY < 0 ? 1 : -1)); show(pick(base)); }
  function click(e) {
    e.preventDefault(); e.stopPropagation();
    if (!target) return;
    const sel = selectorFor(target);
    target.style.setProperty('display', 'none', 'important');
    window.chrome.webview.postMessage({ type: 'zap', host: location.hostname, selector: sel });
    stop();
  }
  function key(e) { if (e.key === 'Escape') { e.preventDefault(); stop(); } }
  function stop() {
    removeEventListener('mousemove', move, true); removeEventListener('click', click, true);
    removeEventListener('keydown', key, true); removeEventListener('wheel', wheel, { capture: true });
    box.remove(); tip.remove(); window.__swZap = false;
  }
  addEventListener('mousemove', move, true); addEventListener('click', click, true);
  addEventListener('keydown', key, true); addEventListener('wheel', wheel, { capture: true, passive: false });
})();
