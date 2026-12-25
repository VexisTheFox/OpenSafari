// Pauses, stills or shortens a page's animations. Pages.MotionScript fills in the last line: {reduce, still, except:["host"]}.
// Runs in every frame before the page's own scripts. With reduce and still off it only listens for the messages "opensafari:pause" and "opensafari:play".
// These words are the same everywhere: a secret one could be read by pages and used to recognise the user.
(function (c) {
  'use strict';
  var d = document, E = Element.prototype, site = location.host, up = location.ancestorOrigins;
  try { if (up && up.length) site = new URL(up[up.length - 1]).host; } catch (e) { /* "null" origin: keep our own host */ }
  var exempt = c.except.indexOf(site.replace(/^www\./, '')) >= 0; // written like Pages.Host
  var reduce = c.reduce && !exempt, still = c.still && !exempt, paused = false, guarded = false, id = 0;
  var closed = new WeakMap(), held = new Set(), films = new Set(), drawings = new Set(), covers = new Map();
  var play = Animation.prototype.play;

  function scopes() { // the document and every shadow root in it
    var all = new Set([d]);
    all.forEach(function (s) {
      s.querySelectorAll('*').forEach(function (e) { var r = e.shadowRoot || closed.get(e); if (r) all.add(r); });
    });
    return all;
  }

  // Something that starts now: jump to its end, so faded-in content is visible and "finished" resolves. Endless ones stop.
  function settle(a) {
    if (a.playState !== 'running' || !(a.timeline instanceof DocumentTimeline)) return;
    try { a.finish(); } catch (e) { a.pause(); if (!reduce) held.add(a); }
  }
  function started(e) {
    if (paused || reduce) e.target.getAnimations({ subtree: !!e.pseudoElement }).forEach(settle);
  }
  function filmStarted(e) {
    var v = e.target;
    if (paused && v.muted && !(navigator.userActivation && navigator.userActivation.isActive)) { v.pause(); films.add(v); }
  }
  function loaded(e) {
    if (e.target.tagName !== 'IMG') return;
    uncover(e.target);
    if (paused || still) cover(e.target);
  }
  function watch(s) {
    s.addEventListener('animationstart', started, true);
    s.addEventListener('transitionrun', started, true);
    s.addEventListener('play', filmStarted, true);
    s.addEventListener('load', loaded, true);
  }
  function guard() { // changes the page's own functions, so only once it is needed
    if (guarded) return;
    guarded = true;
    var animate = E.animate, attach = E.attachShadow;
    E.animate = function () { var a = animate.apply(this, arguments); if (paused || reduce) settle(a); return a; };
    Animation.prototype.play = function () { play.call(this); if (paused || reduce) settle(this); };
    E.attachShadow = function () {
      var r = attach.apply(this, arguments);
      closed.set(this, r);
      watch(r);
      if (reduce) Promise.resolve().then(function () { r.adoptedStyleSheets = r.adoptedStyleSheets.concat(calm); });
      return r;
    };
    watch(d);
    d.addEventListener('visibilitychange', function () { // WebKit restarts every SVG when its tab is shown again
      if (!d.hidden && (paused || still)) drawings.forEach(function (v) { v.pauseAnimations(); });
    });
  }

  function animated(img) {
    var u = img.currentSrc || img.src;
    if (/^data:image\/gif|\.gif([?#]|$)/i.test(u)) return Promise.resolve(true);
    // shortcut: WebP and PNG only from the page's own origin, others cannot be read
    if (!/\.(webp|a?png)([?#]|$)/i.test(u) || new URL(u, d.baseURI).origin !== location.origin) return Promise.resolve(false);
    return fetch(u, { cache: 'force-cache' }).then(function (r) { return r.arrayBuffer(); }).then(function (b) {
      return /ANIM|acTL/.test(String.fromCharCode.apply(null, new Uint8Array(b, 0, Math.min(b.byteLength, 4096))));
    }).catch(function () { return false; });
  }
  function cover(img) { // a canvas with the first frame on top; the image stays clickable and readable below it
    animated(img).then(function (yes) {
      if (!yes || !(paused || still) || covers.has(img) || !img.isConnected || img.width < 32 || img.height < 32) return;
      var k = d.createElement('canvas'), s = getComputedStyle(img), n = '--still-' + (++id);
      k.width = img.naturalWidth;
      k.height = img.naturalHeight;
      k.getContext('2d').drawImage(img, 0, 0);
      k.setAttribute('aria-hidden', 'true');
      k.style.cssText = 'all:initial;position:absolute;pointer-events:none;position-anchor:' + n + ';top:anchor(top,0px);left:anchor(left,0px);' +
        'width:anchor-size(width,0px);height:anchor-size(height,0px);object-fit:' + s.objectFit + ';object-position:' + s.objectPosition +
        ';border-radius:' + s.borderRadius + ';z-index:' + s.zIndex + ';opacity:' + s.opacity;
      covers.set(img, { canvas: k, opacity: img.style.getPropertyValue('opacity'), priority: img.style.getPropertyPriority('opacity') });
      img.style.setProperty('anchor-name', n);
      img.style.setProperty('opacity', '0', 'important');
      img.after(k);
      if (!k.offsetWidth) uncover(img); // not placed: better a moving image than none
    });
  }
  function uncover(img) {
    var o = covers.get(img);
    if (!o) return;
    covers.delete(img);
    o.canvas.remove();
    img.style.removeProperty('anchor-name');
    img.style.setProperty('opacity', o.opacity, o.priority); // an empty value removes it
  }
  function freeze(s) { // animated images and SVG: what Safari's own "Pause All Animations" covers
    s.querySelectorAll('img').forEach(function (i) { if (i.complete && i.naturalWidth) cover(i); });
    s.querySelectorAll('svg').forEach(function (v) {
      if (!v.ownerSVGElement && !v.animationsPaused()) { v.pauseAnimations(); drawings.add(v); }
    });
  }

  function pause() {
    if (paused) return;
    paused = true;
    guard();
    scopes().forEach(function (s) {
      watch(s);
      s.getAnimations().forEach(function (a) {
        if (a.playState !== 'running' || !(a.timeline instanceof DocumentTimeline)) return;
        // a frozen view transition would leave a picture of the page over the page
        if (a.effect && /^::view-transition/.test(a.effect.pseudoElement)) settle(a); else { a.pause(); held.add(a); }
      });
      s.querySelectorAll('video').forEach(function (v) { if (!v.paused && v.muted) { v.pause(); films.add(v); } });
      freeze(s);
    });
  }
  function resume() {
    if (!paused) return;
    paused = false;
    held.forEach(function (a) { if (a.playState === 'paused') play.call(a); }); // not the ones the page cancelled
    films.forEach(function (v) { v.play().catch(function () {}); });
    held.clear();
    films.clear();
    if (still) return;
    covers.forEach(function (o, img) { uncover(img); });
    drawings.forEach(function (v) { v.unpauseAnimations(); });
    drawings.clear();
  }

  addEventListener('message', function (e) {
    var m = e.data;
    if (m !== 'opensafari:pause' && m !== 'opensafari:play' && m !== 'opensafari:ask') return;
    e.stopImmediatePropagation();
    if (m === 'opensafari:ask') { if (paused) e.source.postMessage('opensafari:pause', '*'); return; }
    if (m === 'opensafari:pause') pause(); else resume();
    for (var i = 0; i < frames.length; i++) frames[i].postMessage(m, '*');
  }, true);
  if (parent !== window) parent.postMessage('opensafari:ask', '*'); // a frame that loads while the page is paused

  if (reduce) {
    var calm = new CSSStyleSheet();
    calm.replaceSync('*,*::before,*::after{animation-duration:.01ms!important;animation-delay:0s!important;' +
      'animation-iteration-count:1!important;transition-duration:.01ms!important;transition-delay:0s!important;scroll-behavior:auto!important}' +
      '::view-transition-group(*),::view-transition-old(*),::view-transition-new(*){animation:none!important}');
    d.adoptedStyleSheets = d.adoptedStyleSheets.concat(calm);
    [[window, 'scroll', 'scrollTo', 'scrollBy'], [E, 'scroll', 'scrollTo', 'scrollBy', 'scrollIntoView']].forEach(function (l) {
      l.slice(1).forEach(function (n) {
        var f = l[0][n];
        l[0][n] = function (o) {
          return f.apply(this || window, o && o.behavior === 'smooth' ? [Object.assign({}, o, { behavior: 'instant' })] : arguments);
        };
      });
    });
      var ask = window.matchMedia;
    window.matchMedia = function (q) {
      return ask.call(window, String(q).replace(/\(\s*prefers-reduced-motion\s*:\s*no-preference\s*\)/gi, '(width < 0px)')
        .replace(/\(\s*prefers-reduced-motion\s*(:\s*reduce\s*)?\)/gi, '(width >= 0px)'));
    };
  }
  if (reduce || still) guard();
  if (still) d.addEventListener('DOMContentLoaded', function () { scopes().forEach(freeze); });
})(__CFG__);
