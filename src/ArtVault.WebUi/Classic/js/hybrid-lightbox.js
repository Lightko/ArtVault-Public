/**
 * Stage 3.7.1 — Classic Hybrid lightbox UX (backdrop close + art-anchored arrows).
 * Overlay only: does not replace Classic lightbox logic in app.js.
 */
(function () {
  var MOVE_PX = 8;
  var ARROW_GAP = 16;
  var ARROW_INSET = 10;
  var BTN_W = 44;
  var BTN_H = 60;
  var EDGE = 8;

  var closeGesture = null;
  var suppressCloseUntil = 0;
  var panWatch = null;
  var didPan = false;
  var posTimer = 0;

  function $(id) { return document.getElementById(id); }

  function isOpen() {
    var lb = $('lb');
    return !!(lb && lb.classList.contains('open'));
  }

  /** Layout box of #lbi without CSS transform (zoom/pan). */
  function lbiLayoutBox() {
    var lbi = $('lbi');
    var vp = $('lbvp');
    if (!lbi || !vp) return null;
    var vr = vp.getBoundingClientRect();
    var w = lbi.offsetWidth;
    var h = lbi.offsetHeight;
    return {
      left: vr.left + (vr.width - w) / 2,
      top: vr.top + (vr.height - h) / 2,
      width: w,
      height: h
    };
  }

  /** Unzoomed contained image rect (same math as Classic lbDisplayRect). */
  function currentDisplayRect() {
    var box = lbiLayoutBox();
    if (!box) return null;
    var iwih = 1 / (Number($('lbi').dataset.aspect) || 1.4);
    var w, h;
    if (iwih > box.width / Math.max(1, box.height)) {
      w = box.width;
      h = box.width / iwih;
    } else {
      h = box.height;
      w = box.height * iwih;
    }
    var left = box.left + (box.width - w) / 2;
    var top = box.top + (box.height - h) / 2;
    return { left: left, top: top, width: w, height: h, right: left + w, bottom: top + h };
  }

  function pointInRect(x, y, r) {
    return !!r && x >= r.left && x <= r.right && y >= r.top && y <= r.bottom;
  }

  function controlsHit(x, y, target) {
    if (target && target.closest && target.closest('#lbclose,#lbcopy,#lbprev,#lbnext')) return true;
    var ids = ['lbclose', 'lbcopy', 'lbprev', 'lbnext', 'lbinfo', 'lbhint'];
    for (var i = 0; i < ids.length; i++) {
      var el = $(ids[i]);
      if (!el) continue;
      if (el.style.display === 'none') continue;
      var r = el.getBoundingClientRect();
      if (pointInRect(x, y, r)) return true;
    }
    return false;
  }

  function inArtNoCloseZone(x, y) {
    var lbi = $('lbi');
    if (lbi && lbi.classList.contains('zd')) {
      // While zoomed/panned, use transformed media box so visible pixels don't close.
      return pointInRect(x, y, lbi.getBoundingClientRect());
    }
    return pointInRect(x, y, currentDisplayRect());
  }

  function suppressClose(ms) {
    suppressCloseUntil = Date.now() + (ms || 400);
    closeGesture = null;
  }

  function tryCloseFromGesture(e) {
    if (!closeGesture || e.pointerId !== closeGesture.pointerId) return;
    var g = closeGesture;
    closeGesture = null;
    if (!isOpen()) return;
    if (Date.now() < suppressCloseUntil) return;
    if (g.moved || didPan) return;
    if (controlsHit(e.clientX, e.clientY, e.target)) return;
    if (inArtNoCloseZone(e.clientX, e.clientY)) return;
    // Still on backdrop (not image / controls)
    if (typeof window.closeLB === 'function') window.closeLB();
  }

  function positionArrows() {
    if (!isOpen()) return;
    var prev = $('lbprev');
    var next = $('lbnext');
    if (!prev || !next) return;
    if (prev.style.display === 'none' && next.style.display === 'none') return;

    var r = currentDisplayRect();
    if (!r) return;

    var info = $('lbinfo');
    var infoTop = info ? info.getBoundingClientRect().top : window.innerHeight;
    var maxBottom = Math.min(window.innerHeight - EDGE, infoTop - EDGE);

    var bw = Math.max(BTN_W, prev.getBoundingClientRect().width || BTN_W);
    var bh = Math.max(BTN_H, prev.getBoundingClientRect().height || BTN_H);

    var leftX = r.left - ARROW_GAP - bw;
    var rightX = r.right + ARROW_GAP;
    if (leftX < EDGE) leftX = Math.min(r.left + ARROW_INSET, window.innerWidth - bw - EDGE);
    if (rightX + bw > window.innerWidth - EDGE) {
      rightX = Math.max(EDGE, r.right - ARROW_INSET - bw);
    }
    leftX = Math.max(EDGE, Math.min(leftX, window.innerWidth - bw - EDGE));
    rightX = Math.max(EDGE, Math.min(rightX, window.innerWidth - bw - EDGE));

    var cy = r.top + r.height / 2;
    var top = cy - bh / 2;
    if (top + bh > maxBottom) top = maxBottom - bh;
    if (top < EDGE) top = EDGE;

    prev.style.left = leftX + 'px';
    prev.style.top = top + 'px';
    prev.style.right = 'auto';
    prev.style.bottom = 'auto';
    prev.style.transform = 'none';

    next.style.left = rightX + 'px';
    next.style.top = top + 'px';
    next.style.right = 'auto';
    next.style.bottom = 'auto';
    next.style.transform = 'none';
  }

  function schedulePosition() {
    if (posTimer) cancelAnimationFrame(posTimer);
    posTimer = requestAnimationFrame(function () {
      posTimer = 0;
      if (!isOpen()) return;
      positionArrows();
    });
  }

  function onReady() {
    var lb = $('lb');
    var lbvp = $('lbvp');
    var lbi = $('lbi');
    if (!lb || !lbvp || !lbi) return;

    lb.classList.add('hybrid-lb-ux');

    lb.addEventListener('pointerdown', function (e) {
      if (!isOpen() || e.button !== 0) return;
      if (controlsHit(e.clientX, e.clientY, e.target)) {
        closeGesture = null;
        return;
      }
      if (inArtNoCloseZone(e.clientX, e.clientY)) {
        closeGesture = null;
        return;
      }
      closeGesture = {
        pointerId: e.pointerId,
        x: e.clientX,
        y: e.clientY,
        moved: false
      };
    }, true);

    window.addEventListener('pointermove', function (e) {
      if (!closeGesture || e.pointerId !== closeGesture.pointerId) return;
      if (Math.hypot(e.clientX - closeGesture.x, e.clientY - closeGesture.y) > MOVE_PX) {
        closeGesture.moved = true;
      }
      if (panWatch && Math.hypot(e.clientX - panWatch.x, e.clientY - panWatch.y) > MOVE_PX) {
        didPan = true;
      }
    }, true);

    window.addEventListener('pointerup', function (e) {
      tryCloseFromGesture(e);
      if (didPan) suppressClose(350);
      panWatch = null;
      didPan = false;
    }, true);

    window.addEventListener('pointercancel', function () {
      closeGesture = null;
      panWatch = null;
      didPan = false;
    }, true);

    lbvp.addEventListener('mousedown', function (e) {
      if (!isOpen()) return;
      if (lbvp.classList.contains('zd') || lbi.classList.contains('zd')) {
        panWatch = { x: e.clientX, y: e.clientY };
        didPan = false;
      }
    }, true);

    lb.addEventListener('wheel', function () {
      if (isOpen()) suppressClose(450);
    }, { capture: true, passive: true });

    lb.addEventListener('dblclick', function () {
      if (isOpen()) suppressClose(450);
    }, true);

    window.addEventListener('resize', schedulePosition);

    new MutationObserver(schedulePosition).observe(lb, { attributes: true, attributeFilter: ['class'] });
    new MutationObserver(schedulePosition).observe(lbi, { attributes: true, attributeFilter: ['style', 'class'] });
    new MutationObserver(schedulePosition).observe(lbvp, { attributes: true, attributeFilter: ['class'] });

    schedulePosition();
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', onReady);
  } else {
    onReady();
  }
})();
