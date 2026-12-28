// Local display rules only. Sift filters requests in the WebView2 host.
(() => {
  if (!/^https?:$/.test(location.protocol)) return;
  const mode = __SIFT_COVER__;
  const detected = __SIFT_DETECTED__;
  const radius = __SIFT_RADIUS__;
  const id = 'sift-local-media-cover-v1';
  const key = Symbol.for(id);
  const previous = document[key];
  if (previous) {
    previous.remove();
    delete document[key];
  }
  if (!mode && !detected) return;
  const still = 'transition:none!important;animation:none!important;';
  const blur = 'filter:blur(' + radius + 'px) grayscale(1)!important;';
  const blackout = 'filter:brightness(0)!important;background:#000!important;opacity:1!important;';
  // Important declarations in a layer take precedence over HaramBlur's
  // unlayered hover-to-reveal rule regardless of stylesheet insertion order.
  let rules = '';
  if (mode) {
    const selectors = 'img,video,canvas,input[type="image"],svg image,object[type^="image/"]';
    const rule = mode === 3 ? blackout : mode === 2 ? 'opacity:0!important;' : blur;
    rules += selectors + '{' + still + rule + '}' +
        '[style*="background-image"]{background-image:none!important}';
  }
  // Never weaken a blanket Hide or Block setting. If the extension marks
  // media as pending, keep it covered until the extension removes the marker.
  if (detected && mode < 2) {
    const pending = detected === 2 ? 'img.hb-blur-temp,video.hb-blur-temp,' : '';
    rules += pending + 'img.hb-blur,video.hb-blur{' + still + (detected === 2 ? blackout : blur) + '}';
  }
  const css = '@layer siftMedia{' + rules + '}';
  // A document stylesheet stays active across head replacement and avoids
  // adding an inline style element to sites that only accept linked styles.
  // Preserve stylesheets belonging to the page and remove only our own.
  if (typeof CSSStyleSheet === 'function' && 'adoptedStyleSheets' in document) {
    try {
      const sheet = new CSSStyleSheet();
      sheet.replaceSync(css);
      document.adoptedStyleSheets = [...document.adoptedStyleSheets, sheet];
      document[key] = {remove() {
        document.adoptedStyleSheets = document.adoptedStyleSheets.filter(item => item !== sheet);
      }};
      return;
    } catch { /* Use the traditional style node on older runtimes. */ }
  }
  const style = document.createElement('style');
  style.id = id;
  style.textContent = css;

  // Install before the first render and recover if an SPA replaces its head.
  // Observe direct children only. CSS handles changes inside the page body.
  function apply() {
    const root = document.documentElement;
    const host = document.head || root;
    if (!root || style.parentNode === host) return;
    observer.disconnect();
    host.appendChild(style);
    observer.observe(document, {childList:true});
    observer.observe(root, {childList:true});
    if (host !== root) observer.observe(host, {childList:true});
  }
  const observer = new MutationObserver(apply);
  document[key] = {remove() { observer.disconnect(); style.remove(); }};
  observer.observe(document, {childList:true});
  apply();
})();
