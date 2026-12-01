/**
 * Presentation-only art caption resolver.
 * Never mutates Art.title / filenames / export names.
 */
(function (global) {
  function looksLikeFilename(s) {
    if (!s || typeof s !== 'string') return false;
    var t = s.trim();
    if (!t) return false;
    return /\.(jpe?g|png|webp|gif|bmp|avif|mp4|webm)$/i.test(t) ||
      /^(download|image|img|photo|pic|file|untitled)([_\-\s]?\d*)?\./i.test(t) ||
      /^[a-f0-9]{8,}(\.[a-z0-9]+)?$/i.test(t);
  }

  function safeFilenameFallback(art) {
    if (!art) return '';
    if (art.title && String(art.title).trim()) return String(art.title).trim();
    var ext = (art.mediaExt || '').replace(/^\./, '');
    if (art.id != null) return ext ? ('art-' + art.id + '.' + ext) : ('art-' + art.id);
    return '';
  }

  function charsForArt(art, charsList) {
    var list = charsList || (global.S && global.S.chars) || [];
    var out = [];
    var seen = Object.create(null);
    var ids = [];
    if (art && Array.isArray(art.charIds) && art.charIds.length) {
      for (var i = 0; i < art.charIds.length; i++) ids.push(Number(art.charIds[i]));
    } else if (art && art.charId != null && art.charId !== '') {
      ids.push(Number(art.charId));
    }
    for (var j = 0; j < ids.length; j++) {
      var id = ids[j];
      if (!id || seen[id]) continue;
      seen[id] = true;
      var c = list.find(function (x) { return Number(x.id) === id; });
      if (c) out.push(c);
    }
    // Stable order: sort by name then id
    out.sort(function (a, b) {
      var an = (a.name || '').localeCompare(b.name || '', 'ru');
      if (an !== 0) return an;
      return Number(a.id) - Number(b.id);
    });
    return out;
  }

  function uniqueGamesForChars(chars, art, gamesList) {
    var games = gamesList || (global.S && global.S.games) || [];
    var out = [];
    var seen = Object.create(null);
    function addGameId(gid) {
      if (gid == null || gid === '') return;
      var key = String(gid);
      if (seen[key]) return;
      seen[key] = true;
      var g = games.find(function (x) { return String(x.id) === key; });
      if (g) out.push(g);
    }
    for (var i = 0; i < chars.length; i++) addGameId(chars[i].gameId);
    if (!out.length && art) addGameId(art.gameId);
    out.sort(function (a, b) {
      var an = (a.name || '').localeCompare(b.name || '', 'ru');
      if (an !== 0) return an;
      return String(a.id).localeCompare(String(b.id));
    });
    return out;
  }

  /**
   * @returns {{ line1: string, line2: string|null, mode: string, storedTitle: string|null }}
   */
  function resolveArtCaption(art, opts) {
    opts = opts || {};
    var chars = charsForArt(art, opts.chars);
    var games = uniqueGamesForChars(chars, art, opts.games);
    var stored = art && art.title != null && String(art.title).trim() ? String(art.title).trim() : null;

    if (chars.length) {
      var names = [];
      var nameSeen = Object.create(null);
      for (var i = 0; i < chars.length; i++) {
        var n = (chars[i].name || '').trim();
        if (!n) continue;
        var nk = n.toLowerCase();
        if (nameSeen[nk]) continue;
        nameSeen[nk] = true;
        names.push(n);
      }
      var line1 = names.join(' × ');
      var gameNames = [];
      var gSeen = Object.create(null);
      for (var g = 0; g < games.length; g++) {
        var gn = (games[g].name || '').trim();
        if (!gn) continue;
        var gk = gn.toLowerCase();
        if (gSeen[gk]) continue;
        gSeen[gk] = true;
        gameNames.push(gn);
      }
      return {
        line1: line1,
        line2: gameNames.length ? gameNames.join(' · ') : null,
        mode: 'character',
        storedTitle: stored
      };
    }

    if (art && art.gameId) {
      var onlyGame = games[0] || ((opts.games || (global.S && global.S.games) || []).find(function (x) {
        return String(x.id) === String(art.gameId);
      }));
      var title = stored && !looksLikeFilename(stored) ? stored : (stored || safeFilenameFallback(art));
      if (stored && looksLikeFilename(stored)) title = stored; // game-only: keep Art.Name even if filename-like
      return {
        line1: title || safeFilenameFallback(art),
        line2: onlyGame && onlyGame.name ? onlyGame.name : null,
        mode: 'game',
        storedTitle: stored
      };
    }

    return {
      line1: stored || safeFilenameFallback(art),
      line2: null,
      mode: 'standalone',
      storedTitle: stored
    };
  }

  function captionHtml(art, opts) {
    var cap = resolveArtCaption(art, opts);
    function esc(s) {
      return String(s || '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
    }
    var h = '<div class="aovr-title">' + esc(cap.line1) + '</div>';
    if (cap.line2) h += '<div class="aovr-meta">' + esc(cap.line2) + '</div>';
    return h;
  }

  global.ArtVaultCaptions = {
    resolveArtCaption: resolveArtCaption,
    captionHtml: captionHtml,
    charsForArt: charsForArt,
    looksLikeFilename: looksLikeFilename,
    safeFilenameFallback: safeFilenameFallback
  };
})(window);
