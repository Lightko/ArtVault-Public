/**
 * Hybrid profile switch UI + theme branding + bounded package export/import.
 */
(function () {
  var META = {
    profileId: null,
    generation: 1,
    theme: 'classic',
    colorTheme: 'profile',
    exportPrefix: 'artvault',
    switchEnabled: false
  };

  function post(type, extra) {
    try {
      if (window.chrome && chrome.webview && chrome.webview.postMessage) {
        var msg = { type: type };
        if (extra) for (var k in extra) if (Object.prototype.hasOwnProperty.call(extra, k)) msg[k] = extra[k];
        chrome.webview.postMessage(msg);
      }
    } catch (_) { /* ignore */ }
  }

  function isHybridDesktop() {
    try {
      return !!(window.chrome && chrome.webview && chrome.webview.postMessage);
    } catch (_) {
      return false;
    }
  }

  function applyTheme(theme) {
    var body = document.body;
    if (!body) return;
    body.classList.remove('theme-classic', 'theme-mode16', 'theme-mode18');
    var t = theme === 'mode16' ? 'theme-mode16' : theme === 'mode18' ? 'theme-mode18' : 'theme-classic';
    body.classList.add(t);
    body.dataset.colorTheme = META.colorTheme;

    var logo = document.getElementById('logo');
    if (!logo) return;
    var mark = logo.querySelector('.logo-mark');
    if (theme === 'mode16') {
      document.title = 'ARTVAULT ◈';
      if (!mark) {
        mark = document.createElement('span');
        mark.className = 'logo-mark';
        logo.appendChild(mark);
      }
      mark.textContent = '◈';
    } else if (theme === 'mode18') {
      document.title = 'ARTVAULT ✦';
      if (!mark) {
        mark = document.createElement('span');
        mark.className = 'logo-mark';
        logo.appendChild(mark);
      }
      mark.textContent = '✦';
    } else {
      document.title = 'ARTVAULT';
      if (mark) mark.remove();
    }
  }

  function profileSlot(profileId) {
    if (profileId === 'artvault.16') return 1;
    if (profileId === 'artvault.18') return 2;
    return 0;
  }

  function setIndicatorSlot(profileId) {
    var wrap = document.getElementById('profile-switch');
    if (!wrap) return;
    wrap.setAttribute('data-slot', String(profileSlot(profileId)));
  }

  function setSwitchUi(cfg) {
    var wrap = document.getElementById('profile-switch');
    if (!wrap) return;
    if (cfg.switchEnabled) {
      document.body.classList.add('hybrid-switch-enabled');
    } else {
      document.body.classList.remove('hybrid-switch-enabled');
    }
    var buttons = wrap.querySelectorAll('button[data-profile]');
    for (var i = 0; i < buttons.length; i++) {
      var b = buttons[i];
      var on = b.getAttribute('data-profile') === cfg.profileId;
      b.classList.toggle('on', on);
      b.setAttribute('aria-selected', on ? 'true' : 'false');
      b.setAttribute('aria-pressed', on ? 'true' : 'false');
      b.disabled = !!window.__hybridSwitchLock;
    }
    // Indicator follows pending target while a switch is in flight; otherwise active profile.
    setIndicatorSlot(pendingProfileId || cfg.profileId);
  }

  function requestSwitch(profileId) {
    if (window.__hybridSwitchLock) return;
    if (!META.switchEnabled) return;
    if (profileId === META.profileId) return;
    try { if (typeof closeLB === 'function') closeLB(); } catch (_) {}
    pendingProfileId = profileId;
    pendingCorrelationId = correlationId();
    setIndicatorSlot(profileId);
    onPrepare();
    post('profile.switch.request', { profileId: profileId, correlationId: pendingCorrelationId, generation: META.generation });
  }

  var skeletonTimer = 0;
  var pendingCorrelationId = null;
  var pendingProfileId = null;

  function correlationId() {
    try {
      if (window.crypto && crypto.randomUUID) return crypto.randomUUID();
    } catch (_) {}
    return 'switch-' + Date.now() + '-' + Math.random().toString(16).slice(2);
  }

  function onPrepare() {
    window.__hybridSwitchLock = true;
    document.body.classList.add('profile-switching');
    setSwitchUi(META);
    var content = document.getElementById('content');
    if (content) content.innerHTML = '';
    clearTimeout(skeletonTimer);
    skeletonTimer = setTimeout(function () {
      if (window.__hybridSwitchLock && content) content.innerHTML = '<div class="content-skeleton" aria-hidden="true"></div>';
    }, 180);
  }

  function resetViewToHome() {
    if (typeof window.__artvaultResetProfileNavigation === 'function') window.__artvaultResetProfileNavigation();
  }

  async function softSwitch(cfg) {
    cfg = cfg || META;
    clearTimeout(skeletonTimer);
    // Timeout only for user-initiated switches (pending target). Cold bootstrap must not trip it.
    var switchTimeout = 0;
    if (pendingProfileId) {
      switchTimeout = setTimeout(function () {
        onFailed(new Error(window.t ? window.t('profile.switchTimeout') : 'Profile switch timed out'), pendingProfileId);
        pendingCorrelationId = null;
        pendingProfileId = null;
      }, 12000);
    }
    META.profileId = cfg.profileId || META.profileId;
    META.generation = cfg.generation || META.generation;
    META.theme = cfg.theme || META.theme;
    META.colorTheme = cfg.colorTheme || META.colorTheme;
    META.exportPrefix = cfg.exportPrefix || META.exportPrefix;
    META.switchEnabled = cfg.switchEnabled != null ? !!cfg.switchEnabled : META.switchEnabled;
    window.__artvaultProfile = META;
    if (window.__setArtVaultProfileMeta) window.__setArtVaultProfileMeta(META);
    applyTheme(META.theme);
    setSwitchUi(META);
    resetViewToHome();
    // Reveal spoilers is session-only and must not carry across profiles.
    if (typeof window.__artvaultResetRevealSpoilers === 'function') window.__artvaultResetRevealSpoilers();
    else if (window.S) window.S.revealSpoilers = false;
    try {
      if (typeof window.__artvaultApplyProfileData === 'function' && cfg.type !== 'app.bootstrap') {
        await window.__artvaultApplyProfileData();
      }
      var content = document.getElementById('content');
      if (content && !document.body.classList.contains('reduced-motion')) {
        content.classList.remove('content-crossfade');
        void content.offsetWidth;
        content.classList.add('content-crossfade');
      }
    } catch (err) {
      if (switchTimeout) clearTimeout(switchTimeout);
      throw err;
    }
    if (switchTimeout) clearTimeout(switchTimeout);
    window.__hybridSwitchLock = false;
    document.body.classList.remove('profile-switching');
    setSwitchUi(META);
  }

  function onFailed(err, retryProfileId) {
    clearTimeout(skeletonTimer);
    window.__hybridSwitchLock = false;
    document.body.classList.remove('profile-switching');
    pendingProfileId = null;
    setSwitchUi(META);
    if (typeof window.toast === 'function') window.toast(window.t('profile.switchFailed') + (err && err.message ? ': ' + err.message : ''), 'err');
    if (retryProfileId) {
      var content = document.getElementById('content');
      if (content) {
        var retry = document.createElement('button');
        retry.type = 'button';
        retry.className = 'btn bp';
        retry.textContent = window.t ? window.t('common.retry') : 'Retry';
        retry.addEventListener('click', function () {
          if (retryProfileId !== META.profileId) {
            requestSwitch(retryProfileId);
            return;
          }
          onPrepare();
          softSwitch(META).catch(function (error) { onFailed(error, retryProfileId); });
        });
        content.replaceChildren(retry);
      }
    }
  }

  async function bootProfile() {
    try {
      var r = await fetch('/api/config', { cache: 'no-store' });
      if (!r.ok) return;
      var j = await r.json();
      if (j.generation < META.generation) return;
      META.profileId = j.profileId || null;
      META.generation = j.generation || 1;
      META.theme = j.theme || 'classic';
      META.colorTheme = j.colorTheme || 'profile';
      META.exportPrefix = j.exportPrefix || 'artvault';
      META.switchEnabled = !!j.switchEnabled;
      window.__artvaultProfile = META;
      if (window.__setArtVaultProfileMeta) window.__setArtVaultProfileMeta(META);
      if (window.ArtVaultI18n) {
        if (j.language) window.ArtVaultI18n.setLanguage(j.language);
        if (j.reducedMotion != null) window.ArtVaultI18n.setReducedMotion(!!j.reducedMotion);
      }
      applyTheme(META.theme);
      setSwitchUi(META);
      window.__hybridSwitchLock = false;
      document.body.classList.remove('profile-switching');
    } catch (_) { /* ignore */ }
  }

  function fmtBytes(n) {
    if (!n || n < 0) return '';
    if (n < 1024) return n + ' B';
    if (n < 1024 * 1024) return (n / 1024).toFixed(0) + ' KB';
    return (n / (1024 * 1024)).toFixed(1) + ' MB';
  }

  function onPackageMessage(data) {
    if (!data || !data.type) return;
    if (data.type === 'app.update') {
      if (typeof window.toast === 'function')
        window.toast(window.t('update.available', { version: data.version }), 'ok');
      return;
    }
    if (data.type === 'app.bootstrap') {
      softSwitch(data).catch(function (err) { onFailed(err, null); });
      return;
    }
    if (data.type === 'profile.switch.ready' || data.type === 'profile.switched') {
      if (data.correlationId && pendingCorrelationId && data.correlationId !== pendingCorrelationId) return;
      // Ignore duplicate delivery of the same correlation (ready + legacy switched).
      if (data.correlationId && data.correlationId === window.__artvaultLastSwitchCorrelation) return;
      if (data.correlationId) window.__artvaultLastSwitchCorrelation = data.correlationId;
      var corr = data.correlationId || pendingCorrelationId;
      Promise.resolve(softSwitch(data)).then(function () {
        post('profile.switch.rendered', {
          correlationId: corr,
          generation: data.generation,
          profileId: data.profileId
        });
        pendingCorrelationId = null;
        pendingProfileId = null;
      }).catch(function (err) {
        onFailed(err, pendingProfileId || data.profileId);
        pendingCorrelationId = null;
        pendingProfileId = null;
      });
      return;
    }
    if (data.type === 'profile.switch.failed') {
      if (data.correlationId && pendingCorrelationId && data.correlationId !== pendingCorrelationId) return;
      onFailed(new Error(data.message || ''), pendingProfileId);
      pendingCorrelationId = null;
      return;
    }
    if (data.type === 'app.settings') {
      META.colorTheme = data.colorTheme || META.colorTheme;
      applyTheme(META.theme);
      if (data.language && window.ArtVaultI18n) window.ArtVaultI18n.setLanguage(data.language);
      if (data.reducedMotion != null && window.ArtVaultI18n) window.ArtVaultI18n.setReducedMotion(data.reducedMotion);
      try {
        if (typeof window.render === 'function') window.render();
        if (typeof window.updNav === 'function') window.updNav();
      } catch (_) { /* ignore */ }
      return;
    }
    var toast = window.toast;
    var ld = window.ld;
    if (data.type === 'package.progress') {
      var msg = (data.phase || '…') + ' ' + (data.filesDone || 0) + '/' + (data.filesTotal || 0);
      if (data.bytesTotal) msg += ' · ' + fmtBytes(data.bytesDone) + '/' + fmtBytes(data.bytesTotal);
      if (typeof toast === 'function') toast(msg, '');
      return;
    }
    if (data.type === 'package.error') {
      if (typeof ld === 'function') ld(false);
      if (typeof toast === 'function') toast(data.message || window.t('toast.packageError'), 'err');
      return;
    }
    if (data.type === 'package.result') {
      if (typeof ld === 'function') ld(false);
      if (data.cancelled) {
        if (typeof toast === 'function') toast(window.t('toast.cancelled'), '');
        return;
      }
      if (data.op === 'export' && data.ok) {
        if (typeof toast === 'function') toast(window.t('export.ready', { size: fmtBytes(data.bytes) }), 'ok');
        return;
      }
      if (data.op === 'import' && data.ok) {
        if (typeof toast === 'function') toast(window.t('toast.imported', { count: data.imported || 0 }) + (data.failed ? window.t('count.failed', { count: data.failed }) : ''), 'ok');
        try {
          if (typeof window.reloadData === 'function') window.reloadData().then(function () {
            if (typeof window.render === 'function') window.render();
          });
        } catch (_) { /* ignore */ }
      }
    }
  }

  function patchPackageIo() {
    if (!isHybridDesktop()) return;

    window.addEventListener('artvault:hostmessage', function (ev) {
      try { onPackageMessage(ev && ev.detail); } catch (_) { /* ignore */ }
    });

    var tries = 0;
    var t = setInterval(function () {
      tries++;
      if (typeof window.exportData === 'function' && !window.exportData.__hybridPackage) {
        window.exportData = async function () {
          var ld = window.ld, toast = window.toast;
          if (typeof ld === 'function') ld(true);
          if (typeof toast === 'function') toast(window.t('toast.exportReady'), '');
          post('package.export');
        };
        window.exportData.__hybridPackage = true;
        window.exportData.__hybridPatched = true;
      }

      // Intercept settings "Импорт" file picker: open native dialog instead
      var importInput = document.getElementById('import-file');
      if (importInput && !importInput.__hybridPackage) {
        importInput.__hybridPackage = true;
        importInput.addEventListener('click', function (ev) {
          if (window.__artvaultLegacyJsonPicker) {
            window.__artvaultLegacyJsonPicker = false;
            return;
          }
          ev.preventDefault();
          ev.stopPropagation();
          var ld = window.ld, toast = window.toast;
          if (typeof ld === 'function') ld(true);
          if (typeof toast === 'function') toast(window.t('toast.importReady'), '');
          post('package.import');
          return false;
        }, true);
      }

      if (tries > 50) clearInterval(t);
      if (window.exportData && window.exportData.__hybridPackage && importInput && importInput.__hybridPackage)
        clearInterval(t);
    }, 100);
  }

  window.addEventListener('DOMContentLoaded', function () {
    var classicBtn = document.getElementById('ps-classic');
    var mode16Btn = document.getElementById('ps-mode16');
    var mode18Btn = document.getElementById('ps-mode18');
    if (classicBtn) classicBtn.addEventListener('click', function () { requestSwitch('artvault.classic'); });
    if (mode16Btn) mode16Btn.addEventListener('click', function () { requestSwitch('artvault.16'); });
    if (mode18Btn) mode18Btn.addEventListener('click', function () { requestSwitch('artvault.18'); });
    if (window.__artvaultBootstrap) onPackageMessage(window.__artvaultBootstrap);
    else bootProfile();
    patchPackageIo();
  });
  window.ArtVaultProfileSwitch = { onPrepare: onPrepare, onFailed: onFailed, softSwitch: softSwitch };
})();
