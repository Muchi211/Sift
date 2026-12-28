// Sift's general media cover. No network or image analysis.
(() => {
  if (!/^https?:$/.test(location.protocol)) return;
  const mode = __SIFT_COVER__;
  const id = 'sift-local-media-cover-v1';
  function apply() {
    if (!document.documentElement) return false;
    const old = document.getElementById(id);
    if (old && old.localName === 'style') old.remove();
    if (!mode) return true;
    const style = document.createElement('style');
    style.id = id;
    const selectors = 'img,video,canvas,input[type="image"],svg image,object[type^="image/"]';
    const rule = mode === 2 ? 'opacity:0!important' : 'filter:blur(26px) grayscale(1)!important';
    style.textContent = selectors + '{' + rule + ';transition:none!important}' +
        '[style*="background-image"]{background-image:none!important}';
    (document.head || document.documentElement).appendChild(style);
    return true;
  }
  if (!apply()) {
    const observer = new MutationObserver(() => { if (apply()) observer.disconnect(); });
    observer.observe(document, {childList:true});
  }
})();
