/**
 * System spoiler tag helpers — match by systemKey, never by display name alone.
 */
(function (global) {
  var SPOILER_KEY = 'spoiler';

  function metaForName(name) {
    if (!name || !global.S || !global.S.tagmeta) return null;
    return global.S.tagmeta[name] || null;
  }

  function isSpoilerMeta(meta) {
    return !!(meta && meta.systemKey === SPOILER_KEY);
  }

  function spoilerTagName() {
    var tm = global.S && global.S.tagmeta;
    if (!tm) return null;
    for (var k in tm) {
      if (Object.prototype.hasOwnProperty.call(tm, k) && isSpoilerMeta(tm[k])) return k;
    }
    return null;
  }

  function spoilerDisplayName(meta) {
    return isSpoilerMeta(meta) ? (global.t ? global.t('system.spoiler') : 'Спойлер') : (meta && meta.name);
  }

  function artHasSpoiler(art) {
    if (!art || !art.tags || !art.tags.length) return false;
    for (var i = 0; i < art.tags.length; i++) {
      if (isSpoilerMeta(metaForName(art.tags[i]))) return true;
    }
    return false;
  }

  function revealLabel() {
    return global.t ? global.t('spoiler.reveal') : 'Открыть спойлер';
  }

  /** EyeOff only — no visible text. Hit target is the button. */
  function spoilerOverlayHtml() {
    var tip = revealLabel();
    return '<div class="spoiler-overlay">' +
      '<button type="button" class="spoiler-reveal-btn" title="' + tip.replace(/"/g, '&quot;') + '" aria-label="' + tip.replace(/"/g, '&quot;') + '">' +
      '<svg class="spoiler-eyeoff" viewBox="0 0 24 24" fill="none" aria-hidden="true">' +
      '<path d="M3 3l18 18M10.5 10.5a2.5 2.5 0 003.5 3.5M9.9 5.1A10.4 10.4 0 0112 5c6.5 0 10 7 10 7a17.6 17.6 0 01-3.2 3.8M6.1 6.1C3.9 7.7 2 12 2 12s3.5 7 10 7c1.3 0 2.5-.2 3.6-.6" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/>' +
      '</svg></button></div>';
  }

  function applySpoilerCardClass(rootEl, art) {
    if (!rootEl) return;
    rootEl.classList.toggle('aitem-spoiler', artHasSpoiler(art));
  }

  global.ArtVaultSpoiler = {
    KEY: SPOILER_KEY,
    isSpoilerMeta: isSpoilerMeta,
    spoilerTagName: spoilerTagName,
    spoilerDisplayName: spoilerDisplayName,
    artHasSpoiler: artHasSpoiler,
    spoilerOverlayHtml: spoilerOverlayHtml,
    applySpoilerCardClass: applySpoilerCardClass,
    revealLabel: revealLabel
  };
})(window);
