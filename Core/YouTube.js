// Observe the site's own ad indicator, without inspecting video or changing
// the playback position. Only click a visible, enabled, native Skip button.
(() => {
  'use strict';
  if (!/(^|\.)youtube(?:-nocookie)?\.com$/i.test(location.hostname)) return;
  const key = Symbol.for('sift.youtube.ads.v2');
  if (window[key]) { window[key].scan(); return; }
  const css = document.createElement('style');
  css.textContent = [
    'ytd-ad-slot-renderer','ytd-promoted-sparkles-web-renderer','ytd-in-feed-ad-layout-renderer',
    'ytd-display-ad-renderer','ytd-video-masthead-ad-v3-renderer','ytd-promoted-video-renderer',
    'ytd-banner-promo-renderer','ytd-action-companion-ad-renderer','ytm-promoted-sparkles-web-renderer',
    'ytm-ad-slot-renderer','ytm-promoted-video-renderer','ytm-companion-ad-renderer',
    'ytd-rich-item-renderer:has(ytd-ad-slot-renderer)','ytd-rich-section-renderer:has(ytd-ad-slot-renderer)',
    '#player-ads','#masthead-ad','#panels ytd-ads-engagement-panel-content-renderer',
    'ytd-companion-slot-renderer','.ytp-ad-overlay-container','.ytp-ad-image-overlay'
  ].join(',') + '{display:none!important}';
  (document.head || document.documentElement)?.appendChild(css);
  let altered = null, pending = false, lastClick = -Infinity, clicked = null;
  function restore() {
    if (altered?.muted) altered.muted = false;
    altered = null;
    clicked = null;
  }
  function scan() {
    pending = false;
    const player = document.querySelector('#movie_player, .html5-video-player');
    if (!player || !player.classList.contains('ad-showing')) { restore(); return; }
    const video = player.querySelector('video.html5-main-video, video');
    if (altered && altered !== video) restore();
    if (video && !video.muted) { altered = video; video.muted = true; }
    const skip = player.querySelector('button.ytp-skip-ad-button, button.ytp-ad-skip-button, button.ytp-ad-skip-button-modern');
    if (!skip || skip.disabled || skip.hidden || skip.getAttribute('aria-disabled') === 'true') return;
    const style = getComputedStyle(skip);
    if (!skip.getClientRects().length || style.display === 'none' || style.visibility !== 'visible' ||
        Number(style.opacity) === 0 || style.pointerEvents === 'none') return;
    const now = performance.now();
    if (clicked === skip && now - lastClick < 1500) return;
    clicked = skip;
    lastClick = now;
    skip.click();
  }
  const watcher = new MutationObserver(() => {
    if (!pending) { pending = true; queueMicrotask(scan); }
  });
  watcher.observe(document.documentElement, { childList: true, subtree: true, attributes: true,
    attributeFilter: ['class','disabled','aria-disabled','hidden'] });
  const tick = setInterval(scan, 450);
  window[key] = {
    scan, stop() {
      clearInterval(tick); watcher.disconnect(); css.remove(); restore(); delete window[key];
    }
  };
  window.addEventListener('pagehide', restore);
  scan();
})();
