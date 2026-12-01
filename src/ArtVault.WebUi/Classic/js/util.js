export const TAG_PALETTE = [
  '#c8a96e','#60a080','#60c8c0','#c070d8','#d46060',
  '#e8a060','#80c870','#6090c8','#c8c060','#c07080',
  '#70b8d8','#a8c070','#d09060','#9070c8','#60c890',
];

const tr = (key, params) => window.t ? window.t(key, params) : key;

export function escHtml(s) {
  return String(s ?? '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

export function escAttr(s) {
  return String(s ?? '').replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/'/g, '&#39;');
}

export function escJs(s) {
  return String(s ?? '').replace(/\\/g, '\\\\').replace(/'/g, "\\'");
}

export function normUserTagName(s) {
  return String(s || '').trim().toLowerCase().replace(/,/g, '');
}

export function normTagKey(s) {
  return String(s || '').trim().toLowerCase();
}

export function tagKeysMatch(a, b) {
  return normTagKey(a) === normTagKey(b);
}

export function hexToRgb(hex) {
  const r = parseInt(hex.slice(1, 3), 16), g = parseInt(hex.slice(3, 5), 16), b = parseInt(hex.slice(5, 7), 16);
  if (isNaN(r)) return null;
  return `${r},${g},${b}`;
}

export function empt(t, s) {
  return `<div class="empty"><div class="empty-ico">◻</div><div class="empty-t">${escHtml(t)}</div><div class="empty-s">${escHtml(s)}</div></div>`;
}

export function cm(id, e) {
  if (e && e.target !== e.currentTarget) return;
  if (id === 'mconfirm' && typeof window._confirmDlgResolve === 'function') {
    window._confirmDlgPhrase = null;
    const resolve = window._confirmDlgResolve;
    window._confirmDlgResolve = null;
    if (typeof window._confirmDlgOnKey === 'function') {
      document.removeEventListener('keydown', window._confirmDlgOnKey, true);
      window._confirmDlgOnKey = null;
    }
    document.getElementById(id)?.remove();
    resolve(false);
    return;
  }
  document.getElementById(id)?.remove();
}

export function toast(msg, type = '') {
  const t = document.getElementById('toast');
  t.textContent = msg;
  t.className = 'show ' + (type || '');
  clearTimeout(t._t);
  t._t = setTimeout(() => t.className = '', 2800);
}

export function ld(on) {
  let el = document.getElementById('ldo');
  if (on) {
    if (!el) {
      el = document.createElement('div');
      el.id = 'ldo';
      el.className = 'ldo';
      el.innerHTML = `<div class="spin">◌</div><div>${tr('common.loading')}</div>`;
      document.body.appendChild(el);
    }
  } else el?.remove();
}

export function confirmDlgClose(ok) {
  if (ok && window._confirmDlgPhrase) {
    const input = document.getElementById('mconfirm-phrase');
    if (!input || input.value.trim() !== window._confirmDlgPhrase) return;
  }
  // Must resolve before removing via cm()-style path: cm('mconfirm') treats any
  // open confirm as a backdrop cancel and would force resolve(false).
  detachConfirmEscape();
  const resolve = window._confirmDlgResolve;
  window._confirmDlgResolve = null;
  window._confirmDlgPhrase = null;
  document.getElementById('mconfirm')?.remove();
  resolve?.(!!ok);
}

function detachConfirmEscape() {
  if (typeof window._confirmDlgOnKey === 'function') {
    document.removeEventListener('keydown', window._confirmDlgOnKey, true);
    window._confirmDlgOnKey = null;
  }
}

export function confirmDlg(title, message, {
  okLabel = tr('common.delete'),
  cancelLabel = tr('common.cancel'),
  danger = true,
  confirmPhrase = null,
  confirmPhraseHint = null,
} = {}) {
  return new Promise(resolve => {
    document.getElementById('mconfirm')?.remove();
    detachConfirmEscape();
    // Escape user text then allow intentional line breaks only.
    const msgHtml = String(message ?? '').split('\n').map(escHtml).join('<br>');
    const phrase = confirmPhrase ? String(confirmPhrase) : '';
    const phraseBlock = phrase
      ? `<div class="field" style="margin-bottom:16px"><label>${escHtml(confirmPhraseHint || '')}</label>` +
        `<input id="mconfirm-phrase" type="text" autocomplete="off" spellcheck="false" ` +
        `placeholder="${escAttr(phrase)}"></div>`
      : '';
    const okDisabled = phrase ? ' disabled' : '';
    document.body.insertAdjacentHTML('beforeend', `<div class="mbg" id="mconfirm" onclick="cm('mconfirm',event)">
      <div class="modal" style="max-width:420px"><button class="mc" onclick="confirmDlgClose(false)">×</button>
      <div class="mt">${escHtml(title)}</div>
      <div style="font-size:13px;letter-spacing:1px;color:var(--dim);margin-bottom:20px;line-height:1.65">${msgHtml}</div>
      ${phraseBlock}
      <div class="mact">
        <button class="btn bg" onclick="confirmDlgClose(false)">${escHtml(cancelLabel)}</button>
        <button class="btn ${danger ? 'bd' : 'bp'}" id="mconfirm-ok" onclick="confirmDlgClose(true)"${okDisabled}>${escHtml(okLabel)}</button>
      </div></div></div>`);
    window._confirmDlgResolve = resolve;
    window._confirmDlgPhrase = phrase || null;
    window._confirmDlgOnKey = e => {
      if (e.key !== 'Escape') return;
      e.preventDefault();
      e.stopPropagation();
      confirmDlgClose(false);
    };
    document.addEventListener('keydown', window._confirmDlgOnKey, true);
    if (phrase) {
      const input = document.getElementById('mconfirm-phrase');
      const okBtn = document.getElementById('mconfirm-ok');
      const sync = () => { if (okBtn) okBtn.disabled = input.value.trim() !== phrase; };
      input?.addEventListener('input', sync);
      input?.addEventListener('keydown', e => {
        if (e.key === 'Enter' && okBtn && !okBtn.disabled) confirmDlgClose(true);
      });
      setTimeout(() => input?.focus(), 0);
    }
  });
}

export function showBootError(title, html) {
  document.getElementById('content').innerHTML = `<div class="empty" style="margin-top:60px"><div class="empty-ico">⚠</div><div class="empty-t">${escHtml(title)}</div><div class="empty-s" style="max-width:480px;line-height:1.7">${html}</div></div>`;
}
