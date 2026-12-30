/*!
 * motion.js — OpenDriverUpdater landing page animations
 * Vanilla JS, zero dependencies (fits the "no bloat" promise of the site).
 * Works ON TOP of the existing style.css + script.js (does not replace them).
 *
 * Effects (from the ani_gen plan):
 *   M1  Hero headline line-mask reveal   (A15) — replaces the plain fadeInDown on .hero__title only.
 *                                         Badge/subtitle/buttons/stats keep their existing CSS entrance.
 *   M2  Section title line-mask reveal   (A15)
 *   M3  Glide outline on the feature grid (A3, mouse only)
 *   M4  "How it works" number pop + connector draw
 *   M5  Trust-score verification sequence (signature moment; reads the real score from the HTML)
 *
 * Safety model:
 *   - Hidden "before" states exist ONLY while html.motion-pre / html.motion-ready are set.
 *   - No JS, reduced motion, an exception, or a slow script => content is simply visible.
 *   - Every effect has a flag in CONFIG. Remove the <script> tag to disable everything.
 */
(function () {
  'use strict';

  var CONFIG = {
    hero: true,       // M1
    titles: true,     // M2
    glide: true,      // M3
    steps: true,      // M4
    trustCard: true   // M5
  };

  var root = document.documentElement;
  var systemMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
  function reduce() { return systemMotion.matches || root.hasAttribute('data-reduce-motion'); }
  var finePointer = window.matchMedia('(hover: hover) and (pointer: fine)').matches;

  // Reduced motion / unsupported browser: show everything, do nothing.
  if (reduce() || !('IntersectionObserver' in window) || !Element.prototype.animate) {
    root.classList.remove('motion-pre');
    return;
  }

  // Motion tokens
  var EASE_OUT = 'cubic-bezier(0.22, 1, 0.36, 1)';
  var EASE_MASK = 'cubic-bezier(0.76, 0, 0.24, 1)';
  var EASE_POP = 'cubic-bezier(0.34, 1.56, 0.64, 1)';
  var LINE_UP = [{ transform: 'translateY(112%)' }, { transform: 'translateY(0)' }];
  // Same trigger window script.js uses for .reveal, so M4/M5 start together with the existing fade-in
  var REVEAL_IO = { threshold: 0.12, rootMargin: '0px 0px -40px 0px' };
  var running = new Set();
  function animate(el, frames, options) {
    if (reduce()) return;
    var animation = el.animate(frames, options);
    running.add(animation);
    animation.finished.then(function () { running.delete(animation); }, function () { running.delete(animation); });
  }
  function stopReducedMotion() {
    if (!reduce()) return;
    running.forEach(function (animation) { animation.cancel(); });
  }
  systemMotion.addEventListener('change', stopReducedMotion);
  document.getElementById('reduce-motion').addEventListener('change', stopReducedMotion);

  function q(sel, ctx) { return (ctx || document).querySelector(sel); }
  function qa(sel, ctx) { return Array.prototype.slice.call((ctx || document).querySelectorAll(sel)); }

  // Fire cb(el) once when el enters the viewport.
  function once(els, opts, cb) {
    var io = new IntersectionObserver(function (entries) {
      entries.forEach(function (entry) {
        if (!entry.isIntersecting) return;
        io.unobserve(entry.target);
        if (!reduce()) cb(entry.target);
      });
    }, opts);
    els.forEach(function (el) { io.observe(el); });
  }

  // Splits an element's content into lines at <br>, wraps each in a mask.
  // Child elements (e.g. the gradient <span class="hero__title--accent">) stay intact,
  // so background-clip:text keeps working.
  function splitLines(el) {
    var groups = [[]];
    Array.prototype.slice.call(el.childNodes).forEach(function (node) {
      if (node.nodeName === 'BR') groups.push([]);
      else groups[groups.length - 1].push(node);
    });
    el.textContent = '';

    var inners = [];
    groups.forEach(function (nodes) {
      while (nodes.length && nodes[0].nodeType === 3 && !nodes[0].nodeValue.trim()) nodes.shift();
      while (nodes.length && nodes[nodes.length - 1].nodeType === 3 && !nodes[nodes.length - 1].nodeValue.trim()) nodes.pop();
      if (!nodes.length) return;
      if (nodes[0].nodeType === 3) nodes[0].nodeValue = nodes[0].nodeValue.replace(/^\s+/, '');
      var last = nodes[nodes.length - 1];
      if (last.nodeType === 3) last.nodeValue = last.nodeValue.replace(/\s+$/, '');

      var mask = document.createElement('span');
      mask.className = 'm-line';
      var inner = document.createElement('span');
      inner.className = 'm-line__in';
      nodes.forEach(function (n) { inner.appendChild(n); });
      mask.appendChild(inner);
      el.appendChild(mask);
      inners.push(inner);
    });
    el.classList.add('m-title');
    return inners;
  }

  function revealLines(titleEl, inners, baseDelay) {
    titleEl.classList.add('m-done'); // drops the CSS hidden state; the backwards fill keeps each line hidden until its turn
    inners.forEach(function (inner, i) {
      animate(inner, LINE_UP, { duration: 800, delay: baseDelay + i * 90, easing: EASE_MASK, fill: 'backwards' });
    });
  }

  /* ───────────── M1: hero headline ───────────── */
  function setupHero() {
    var title = q('.hero__title');
    if (!title) return null;
    var lines = splitLines(title);
    return function playHero() { revealLines(title, lines, 100); };
  }

  /* ───────────── M2: section titles ───────────── */
  function setupTitles() {
    var titles = qa('.section__title');
    var store = new WeakMap();
    titles.forEach(function (t) { store.set(t, splitLines(t)); });
    once(titles, { rootMargin: '0px 0px -12% 0px' }, function (t) {
      revealLines(t, store.get(t), 0);
    });
  }

  /* ───────────── M3: glide outline (mouse only) ───────────── */
  function glide(host, itemSel) {
    var hl = document.createElement('div');
    hl.className = 'm-glide';
    hl.setAttribute('aria-hidden', 'true');
    host.classList.add('m-glide-host');
    host.appendChild(hl);
    var shown = false;

    host.addEventListener('pointerover', function (e) {
      if (e.pointerType && e.pointerType !== 'mouse') return;
      var item = e.target.closest ? e.target.closest(itemSel) : null;
      if (!item || !host.contains(item)) return;

      var first = !shown;
      shown = true;
      if (first) hl.classList.add('m-glide--snap'); // appear in place, don't fly in from the corner

      // offset* ignores transforms (.reveal / hover lift), so the outline never drifts
      hl.style.width = item.offsetWidth + 'px';
      hl.style.height = item.offsetHeight + 'px';
      hl.style.transform = 'translate(' + item.offsetLeft + 'px,' + item.offsetTop + 'px)';
      hl.style.borderRadius = window.getComputedStyle(item).borderRadius;

      if (first) { void hl.offsetWidth; hl.classList.remove('m-glide--snap'); }
      hl.classList.add('is-on');
    });

    host.addEventListener('pointerleave', function () {
      hl.classList.remove('is-on');
      shown = false;
    });
  }

  /* ───────────── M4: how-it-works number pop + connector draw ───────────── */
  function setupSteps() {
    var steps = qa('.step');
    steps.forEach(function (s) { s.classList.add('m-step'); });
    once(steps, REVEAL_IO, function (s) {
      s.classList.add('m-done');
      var num = q('.step__number', s);
      var line = q('.step__line', s);
      if (num) animate(num, [{ opacity: 0, scale: '0.82' }, { opacity: 1, scale: '1' }], { duration: 450, easing: EASE_POP, fill: 'backwards' });
      if (line) animate(line, [{ scale: '1 0' }, { scale: '1 1' }], { duration: 700, delay: 250, easing: EASE_OUT, fill: 'backwards' });
    });
  }

  /* ───────────── M5: trust score verification ───────────── */
  function setupTrust() {
    var card = q('.trust-card');
    if (!card) return;

    var scoreEl = q('.trust-card__score', card);
    var textNode = null;
    if (scoreEl) {
      for (var i = 0; i < scoreEl.childNodes.length; i++) {
        var n = scoreEl.childNodes[i];
        if (n.nodeType === 3 && n.nodeValue.trim()) { textNode = n; break; }
      }
    }
    var target = textNode ? parseInt(textNode.nodeValue, 10) : NaN; // real value from the HTML, never hardcoded
    var counting = textNode && !isNaN(target) && target > 0;

    var rows = qa('.trust-card__row', card);
    var level = q('.trust-card__level', card);
    var verified = q('.t-verified', card);
    card.classList.add('m-trust');

    once([card], { threshold: 0.35 }, function () {
      card.classList.add('m-done');

      // 1) rows verify one by one
      rows.forEach(function (row, idx) {
        animate(row,
          [{ opacity: 0, translate: '-10px 0' }, { opacity: 1, translate: '0 0' }],
          { duration: 400, delay: 250 + idx * 170, easing: EASE_OUT, fill: 'backwards' }
        );
      });

      // 2) score counts up while the rows land
      if (counting) {
        var begin = performance.now();
        var DELAY = 150, DURATION = 1100;
        (function tick(now) {
          if (reduce()) { textNode.nodeValue = String(target); return; }
          var t = Math.min(1, Math.max(0, (now - begin - DELAY) / DURATION));
          textNode.nodeValue = String(Math.round(target * (1 - Math.pow(1 - t, 3))));
          if (t < 1) requestAnimationFrame(tick);
        })(begin);
      }

      // 3) level badge pops once the rows have landed
      var badgeAt = 250 + rows.length * 170;
      if (level) {
        animate(level,
          [{ opacity: 0, scale: '0.7' }, { opacity: 1, scale: '1' }],
          { duration: 450, delay: badgeAt, easing: EASE_POP, fill: 'backwards' }
        );
      }

      // 4) final "VERIFIED" gets one soft glow pulse
      if (verified) {
        animate(verified,
          [
            { textShadow: '0 0 0 transparent' },
            { textShadow: '0 0 14px currentColor', offset: 0.4 },
            { textShadow: '0 0 0 transparent' }
          ],
          { duration: 1200, delay: badgeAt + 250, easing: 'ease-in-out' }
        );
      }
    });
  }

  /* ───────────── init ───────────── */
  function init() {
    // If the 3s failsafe already fired (very slow script), skip the headline intro instead of flashing it.
    var introAllowed = root.classList.contains('motion-pre');
    var playHero = CONFIG.hero && introAllowed ? setupHero() : null;

    if (CONFIG.titles) setupTitles();
    if (CONFIG.steps) setupSteps();
    if (CONFIG.trustCard) setupTrust();
    if (CONFIG.glide && finePointer) {
      qa('.features__grid').forEach(function (g) { glide(g, '.feature-card'); });
    }

    // Swap pre-paint hiding for the real hidden states in the same task => no flash.
    root.classList.add('motion-ready');
    root.classList.remove('motion-pre');

    if (playHero) {
      var fonts = document.fonts && document.fonts.ready ? document.fonts.ready : Promise.resolve();
      var cap = new Promise(function (resolve) { setTimeout(resolve, 500); });
      Promise.race([fonts, cap]).then(playHero);
    }
  }

  try {
    init();
  } catch (err) {
    // Any failure => drop every hidden state; the page stays fully usable.
    root.classList.remove('motion-ready', 'motion-pre');
    if (window.console) console.warn('[motion] disabled:', err);
  }
})();
