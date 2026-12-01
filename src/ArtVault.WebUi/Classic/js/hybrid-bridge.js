(function () {
  function post(type, extra) {
    try {
      if (window.chrome && chrome.webview && chrome.webview.postMessage) {
        var msg = { type: type };
        if (extra && typeof extra === "object") {
          for (var k in extra) if (Object.prototype.hasOwnProperty.call(extra, k)) msg[k] = extra[k];
        }
        chrome.webview.postMessage(msg);
      }
    } catch (_) { /* ignore */ }
  }

  function diag(kind, message) {
    try {
      var text = typeof message === "string" ? message : String(message || "");
      if (text.length > 400) text = text.slice(0, 400) + "…";
      if (/base64,/i.test(text)) text = "[redacted-base64]";
      post("diag.client", { kind: kind, message: text });
    } catch (_) { /* ignore */ }
  }

  window.addEventListener("error", function (ev) {
    diag("js-error", (ev && ev.message) || "error");
  });
  window.addEventListener("unhandledrejection", function (ev) {
    var r = ev && ev.reason;
    diag("unhandledrejection", (r && (r.message || (r.toString && r.toString()))) || "rejection");
  });

  function setSettingsOpenUi(open) {
    var btn = document.getElementById("settings-btn");
    if (!btn) return;
    btn.classList.toggle("settings-open", !!open);
    btn.setAttribute("aria-pressed", open ? "true" : "false");
  }

  function applyHostMessage(data) {
    try {
      if (!data || !data.type) return;
      if (data.type === "app.bootstrap") {
        window.__artvaultBootstrap = data;
      }
      if ((data.type === "app.bootstrap" || data.type === "app.settings") && window.ArtVaultI18n) {
        if (data.language) window.ArtVaultI18n.setLanguage(data.language);
        if (data.reducedMotion != null) window.ArtVaultI18n.setReducedMotion(!!data.reducedMotion);
      }
      if (data.type === "settings.opened") setSettingsOpenUi(true);
      if (data.type === "settings.closed") setSettingsOpenUi(false);
      window.dispatchEvent(new CustomEvent("artvault:hostmessage", { detail: data }));
    } catch (_) { /* startup diagnostics must never block readiness */ }
  }

  try {
    if (window.chrome && chrome.webview && chrome.webview.addEventListener) {
      chrome.webview.addEventListener("message", function (ev) { applyHostMessage(ev && ev.data); });
    }
  } catch (_) { /* ignore */ }

  function setMaximizedUi(maximized) {
    var btn = document.getElementById("win-max");
    if (!btn) return;
    if (maximized) {
      btn.setAttribute("data-state", "restore");
      btn.title = window.t ? window.t("window.restore") : "Свернуть в окно";
      btn.setAttribute("aria-label", window.t ? window.t("window.restore") : "Restore");
    } else {
      btn.setAttribute("data-state", "max");
      btn.title = window.t ? window.t("window.max") : "Развернуть";
      btn.setAttribute("aria-label", window.t ? window.t("window.max") : "Maximize");
    }
  }

  function bind(id, type) {
    var el = document.getElementById(id);
    if (!el) return;
    el.addEventListener("click", function (e) {
      e.preventDefault();
      e.stopPropagation();
      post(type);
    });
  }

  function bindTopbarChrome() {
    var topbar = document.getElementById("topbar");
    if (!topbar) return;

    // Fallback if NonClientRegionSupport does not deliver caption dblclick.
    topbar.addEventListener("dblclick", function (e) {
      var t = e.target;
      if (t && t.closest && t.closest("button, input, a, #sw, #win-controls, nav"))
        return;
      e.preventDefault();
      post("window.maximizeToggle");
    });
  }

  function onDomReady() {
    post("client.ready");
    bind("settings-btn", "storage.open");
    bind("win-min", "window.minimize");
    bind("win-max", "window.maximizeToggle");
    bind("win-close", "window.close");
    bindTopbarChrome();
    setMaximizedUi(false);
    setSettingsOpenUi(false);
  }

  document.addEventListener("artvault:hostmessage", function (ev) {
    try {
      var data = ev && ev.detail;
      if (data && data.type === "window.state") setMaximizedUi(!!data.maximized);
    } catch (_) { /* ignore */ }
  });

  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", onDomReady);
  else onDomReady();
})();
