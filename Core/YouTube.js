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
  const selector = '#movie_player, .html5-video-player';
  let player = null, altered = null, lastClick = -Infinity, clicked = null;
  let tick = null, discovery = null;
  function restore() {
    if (tick !== null) { clearInterval(tick); tick = null; }
    if (altered?.muted) altered.muted = false;
    altered = null;
    clicked = null;
  }
  function scan() {
    if (player && !player.isConnected) return findPlayer();
    if (!player || !player.classList.contains('ad-showing')) { restore(); return; }
    const video = player.querySelector('video.html5-main-video, video');
    if (altered && altered !== video) restore();
    // The native skip control may appear via CSS without another mutation.
    // Poll for it only while the player itself is showing an ad.
    if (tick === null) tick = setInterval(scan, 450);
    if (video && !video.muted) { altered = video; video.muted = true; }
    const skip = player.querySelector('button.ytp-skip-ad-button, button.ytp-ad-skip-button, button.ytp-ad-skip-button-modern');
    if (!skip || skip.disabled || skip.hidden || skip.getAttribute('aria-disabled') === 'true') return;
    const now = performance.now();
    if (clicked === skip && now - lastClick < 1500) return;
    const style = getComputedStyle(skip);
    if (!skip.getClientRects().length || style.display === 'none' || style.visibility !== 'visible' ||
        Number(style.opacity) === 0 || style.pointerEvents === 'none') return;
    clicked = skip;
    lastClick = now;
    skip.click();
  }
  const classes = new MutationObserver(scan);
  const tree = new MutationObserver(() => {
    if (player) {
      if (!player.isConnected) findPlayer();
    } else if (discovery === null) {
      // Coalesce bursts on pages where the player has not appeared yet.
      discovery = setTimeout(findPlayer, 150);
    }
  });
  function unwatch() {
    classes.disconnect();
    tree.disconnect();
    if (discovery !== null) { clearTimeout(discovery); discovery = null; }
  }
  function findPlayer() {
    unwatch();
    const next = document.querySelector(selector);
    if (player !== next) restore();
    player = next;
    if (player) {
      classes.observe(player, { attributes: true, attributeFilter: ['class'] });
      // A route change can replace the player or any containing element.
      // Ignore changes inside comments, feeds, the timeline and captions.
      for (let parent = player.parentNode; parent; parent = parent.parentNode)
        tree.observe(parent, { childList: true });
    } else tree.observe(document.documentElement, { childList: true, subtree: true });
    scan();
  }
  function hide() {
    unwatch();
    restore();
    player = null;
    document.removeEventListener('play', findPlayer, true);
    document.removeEventListener('yt-navigate-finish', findPlayer);
  }
  function show() {
    document.addEventListener('play', findPlayer, true);
    document.addEventListener('yt-navigate-finish', findPlayer);
    findPlayer();
  }
  window[key] = {
    scan: findPlayer, stop() {
      hide();
      window.removeEventListener('pagehide', hide);
      window.removeEventListener('pageshow', show);
      css.remove();
      delete window[key];
    }
  };
  window.addEventListener('pagehide', hide);
  window.addEventListener('pageshow', show);
  show();
})();
