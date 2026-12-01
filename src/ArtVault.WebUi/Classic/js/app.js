import {
  TAG_PALETTE, escHtml, escAttr, escJs, normUserTagName, normTagKey, hexToRgb, tagKeysMatch,
  empt, cm, toast, ld, confirmDlg, confirmDlgClose, showBootError,
} from './util.js?v=1.1.0-fix7';
import {
  apiJson, artThumbUrl, artCoverUrl, artFullUrl, dbAll, dbPut, dbDel, uploadArtRecord,
  waitForServer, fetchConfig, setCacheValid, getProfileGeneration,
} from './api.js?v=1.1.0-fix7';
import {
  S,
  loadAll, reloadData,
} from './state.js?v=1.1.0-fix7';
import { initDragSort, isDragSortActive } from './drag-sort.js?v=1.1.0-fix7';
import { layoutGallery, galleryRange } from './gallery-layout.js';

// Non-module scripts (spoiler.js, hybrid-profile.js) read window.S
window.S = S;

let currentArtList = [];
let selIds = new Set();
let bSelMode = false;
let bSelIds = new Set();

const NAV_STORAGE_KEY = 'artvault-nav';
const HIDE_STORAGE_KEY = 'artvault-show-hidden';
const NAV_VIEWS = new Set(['home', 'all', 'games', 'game', 'char', 'cats', 'cat', 'favs', 'tags']);
const tr = (key, params) => window.t ? window.t(key, params) : key;
const tp = (kind, count, params) => window.tp ? window.tp(kind, count, params) : String(count);
const tpl = (kind, count) => window.tpl ? window.tpl(kind, count) : '';

function isHybridDesktop() {
  try { return !!(window.chrome && chrome.webview && chrome.webview.postMessage); } catch { return false; }
}

function postHybrid(type, extra = {}) {
  try {
    if (isHybridDesktop()) chrome.webview.postMessage({ type, ...extra });
  } catch {}
}

function copyArt(id) {
  if (!Number.isSafeInteger(id) || window.__hybridSwitchLock) return;
  postHybrid('clipboard.copyArt', { artId: id, generation: getProfileGeneration() });
}

window.addEventListener('artvault:hostmessage', ({ detail }) => {
  if (detail?.type !== 'clipboard.copyArt.result') return;
  toast(tr(detail.copied ? 'toast.artCopied' : 'toast.artCopyFailed'), detail.copied ? 'ok' : 'err');
});

export function showStartupFailed(stage, detail) {
  try {
    showBootError(
      tr('boot.failed.title'),
      escHtml(tr('boot.failed.detail', { stage: stage || 'unknown', detail: detail || '' })));
  } catch {}
}
window.showStartupFailed = showStartupFailed;

function loadShowHiddenPref() {
  try { S.showHidden = localStorage.getItem(HIDE_STORAGE_KEY) === '1'; } catch { S.showHidden = false; }
}

function syncSpoilerToggleUI() {
  const btn = document.getElementById('spoiler-toggle');
  if (!btn) return;
  const on = !!S.revealSpoilers;
  document.body.classList.toggle('reveal-spoilers', on);
  btn.setAttribute('aria-pressed', on ? 'true' : 'false');
  const tip = on ? tr('spoiler.toggle.on') : tr('spoiler.toggle.off');
  btn.title = tip;
  btn.setAttribute('aria-label', tip);
}

function pulseSpoilerToggle() {
  const btn = document.getElementById('spoiler-toggle');
  if (!btn || document.body.classList.contains('reduced-motion')) return;
  btn.classList.remove('is-pulse');
  void btn.offsetWidth;
  btn.classList.add('is-pulse');
  btn.onanimationend = () => {
    btn.classList.remove('is-pulse');
    btn.onanimationend = null;
  };
}

function syncHiddenToggleUI() {
  const btn = document.getElementById('hidden-toggle');
  if (!btn) return;
  const on = !!S.showHidden;
  btn.setAttribute('aria-pressed', on ? 'true' : 'false');
  const tip = on ? tr('hidden.toggle.on') : tr('hidden.toggle.off');
  btn.title = tip;
  btn.setAttribute('aria-label', tip);
}

function syncVisibilityUI() {
  syncSpoilerToggleUI();
  syncHiddenToggleUI();
}

function setShowHidden(on) {
  S.showHidden = !!on;
  try { localStorage.setItem(HIDE_STORAGE_KEY, S.showHidden ? '1' : '0'); } catch {}
  syncHiddenToggleUI();
  render();
}

function setRevealSpoilers(on) {
  const next = !!on;
  const changed = next !== !!S.revealSpoilers;
  S.revealSpoilers = next;
  syncSpoilerToggleUI();
  if (changed) {
    pulseSpoilerToggle();
    // Swap animated media sources under spoilers without full re-render.
    document.querySelectorAll('.aitem-spoiler').forEach(el => refreshSpoilerMediaSrc(el));
  }
}

/** Session-only; call on profile switch / cold start. */
function resetRevealSpoilers() {
  S.revealSpoilers = false;
  document.querySelectorAll('.spoiler-revealed').forEach(el => el.classList.remove('spoiler-revealed'));
  syncSpoilerToggleUI();
}

function toggleShowHidden() {
  setShowHidden(!S.showHidden);
}

function toggleRevealSpoilers() {
  setRevealSpoilers(!S.revealSpoilers);
}

function isSpoilerVisuallyHidden(el) {
  if (!el) return false;
  if (document.body.classList.contains('reveal-spoilers')) return false;
  if (el.classList.contains('spoiler-revealed')) return false;
  return el.classList.contains('aitem-spoiler') || el.classList.contains('spoiler') || el.dataset.spoiler === '1';
}

function refreshSpoilerMediaSrc(item) {
  if (!item || !item.classList.contains('aitem-spoiler')) return;
  const media = item.querySelector('.art-media');
  if (!media) return;
  const animated = item.dataset.animated === '1';
  const hidden = isSpoilerVisuallyHidden(item);
  // Under spoiler: always still thumb (never animated full GIF/video).
  const src = (hidden || !animated)
    ? (item.dataset.thumb || (animated ? '' : item.dataset.full) || '')
    : (item.dataset.full || item.dataset.thumb || '');
  if (!src) media.removeAttribute('src');
  else if (media.getAttribute('src')!==src) media.src=src;
}

function revealSpoilerLocal(el) {
  const root = el?.closest('.aitem-spoiler, .chcover-wrap.spoiler');
  if (!root) return;
  root.classList.add('spoiler-revealed');
  if (root.classList.contains('aitem-spoiler')) {
    galleryRevealed.add(Number(root.dataset.id));
    refreshSpoilerMediaSrc(root);
  }
}

function bindVisibilityControls() {
  document.addEventListener('touchstart',e=>{
    if(!e.target.closest('.aitem'))
      document.querySelectorAll('.aitem.tact').forEach(tile=>tile.classList.remove('tact'));
  },{passive:true});
  const spo = document.getElementById('spoiler-toggle');
  const hid = document.getElementById('hidden-toggle');
  if (spo) spo.addEventListener('click', e => { e.stopPropagation(); toggleRevealSpoilers(); });
  if (hid) hid.addEventListener('click', e => { e.stopPropagation(); toggleShowHidden(); });
  // Capture: local reveal must win over card/lightbox navigation.
  if (!document.documentElement.dataset.spoilerRevealBound) {
    document.documentElement.dataset.spoilerRevealBound = '1';
    document.addEventListener('click', e => {
      const btn = e.target.closest?.('.spoiler-reveal-btn');
      if (!btn) return;
      e.preventDefault();
      e.stopPropagation();
      revealSpoilerLocal(btn);
    }, true);
  }
}

const TOPBAR_COMPACT_BREAKPOINT = 1168;
function syncTopbarCompactMode() {
  const w = window.innerWidth || document.documentElement.clientWidth || 0;
  document.body.classList.toggle('topbar-compact', w > 0 && w <= TOPBAR_COMPACT_BREAKPOINT);
}
function bindTopbarCompactMode() {
  syncTopbarCompactMode();
  window.addEventListener('resize', syncTopbarCompactMode);
}

window.__artvaultResetRevealSpoilers = resetRevealSpoilers;

function saveNavState() {
  try {
    sessionStorage.setItem(NAV_STORAGE_KEY, JSON.stringify({
      view: S.view,
      gameId: S.gameId,
      charId: S.charId,
      catId: S.catId,
      tagFilter: S.tagFilter,
      sort: S.sort,
      charSort: S.charSort,
      activeTag: S.activeTag,
      activeCatFilter: S.activeCatFilter,
      search: S.search,
    }));
  } catch {}
}

function loadNavState() {
  try {
    const raw = sessionStorage.getItem(NAV_STORAGE_KEY);
    if (!raw) return null;
    const o = JSON.parse(raw);
    if (!NAV_VIEWS.has(o.view)) return null;
    return o;
  } catch {
    return null;
  }
}

function applyNavState(o) {
  S.view = o.view;
  S.gameId = o.gameId ?? null;
  S.charId = o.charId != null ? Number(o.charId) : null;
  S.catId = o.catId != null ? Number(o.catId) : null;
  S.tagFilter = o.tagFilter ?? null;
  S.sort = o.sort || 'date';
  S.charSort = o.charSort || 'name';
  S.activeTag = o.activeTag ?? null;
  S.activeCatFilter = o.activeCatFilter != null ? Number(o.activeCatFilter) : null;
  S.search = typeof o.search === 'string' ? o.search : '';
  S.hist = [];
}

function validateNavState() {
  if (S.view === 'game' && S.gameId && !S.games.some(g => g.id === S.gameId)) {
    S.view = 'games';
    S.gameId = null;
    S.charId = null;
  }
  if (S.view === 'char') {
    const ch = S.chars.find(c => c.id === S.charId);
    if (!ch) {
      S.view = S.gameId ? 'game' : 'games';
      S.charId = null;
    } else {
      S.gameId = ch.gameId;
    }
  }
  if (S.view === 'cat' && S.catId && !S.cats.some(c => c.id === S.catId)) {
    S.view = 'cats';
    S.catId = null;
  }
}

function updateBSelUI() {
  document.querySelectorAll('.aitem[data-id]').forEach(el => {
    const id = Number(el.dataset.id);
    el.classList.toggle('bsel', bSelIds.has(id));
  });
  const bar = document.getElementById('bsel-bar');
  if (bar) {
    bar.classList.toggle('vis', bSelMode);
    const cnt = bar.querySelector('.bsel-count');
    if (cnt) cnt.textContent = tr('common.selected', { count: bSelIds.size });
  }
  document.querySelectorAll('.bsel-toggle').forEach(btn => {
    btn.classList.toggle('on', bSelMode);
    btn.textContent = `☑ ${bSelMode ? tr('common.selection') : tr('common.select')}`;
  });
  const grid = document.getElementById('agrid-main');
  if (grid) grid.classList.toggle('bsel-active', bSelMode);
}

function openRenameModal(title, currentName, onSave) {
  document.getElementById('mrename')?.remove();
  document.body.insertAdjacentHTML('beforeend', `<div class="mbg" id="mrename" onclick="cm('mrename',event)">
    <div class="modal" style="max-width:400px"><button class="mc" onclick="cm('mrename')">×</button>
    <div class="mt">${escHtml(title)}</div>
    <div class="field"><label>${tr('forms.name')}</label>
      <input id="rename-inp" type="text" value="${escAttr(currentName)}" autocomplete="off">
    </div>
    <div class="mact">
      <button class="btn bg" onclick="cm('mrename')">${tr('common.cancel')}</button>
      <button class="btn bp" id="rename-ok">${tr('common.save')}</button>
    </div></div></div>`);
  const inp = document.getElementById('rename-inp');
  const ok = document.getElementById('rename-ok');
  ok.onclick = async () => {
    const n = inp.value.trim();
    if (!n || n === currentName) { cm('mrename'); return; }
    ok.disabled = true;
    try {
      await onSave(n);
      cm('mrename');
    } catch (e) {
      toast(e?.message || tr('toast.saveNameFailed'), 'err');
      ok.disabled = false;
      inp.focus();
    }
  };
  inp.onkeydown = e => { if (e.key === 'Enter') ok.click(); };
  setTimeout(() => { inp.focus(); inp.select(); }, 30);
}

// ══ INIT (api/state from modules)
// ══════════════════════════════════════════
async function init(){
  await fetchConfig();
  loadShowHiddenPref();
  S.revealSpoilers = false;
  bindVisibilityControls();
  bindAllArtsExternalDrop();
  bindTopbarCompactMode();
  syncVisibilityUI();
  if(location.protocol==='file:'){
    showBootError(tr('boot.openServer.title'),tr('boot.openServer.message'));
    return;
  }
  if(!await waitForServer(isHybridDesktop() ? 2500 : 30000)){
    if (isHybridDesktop()) showStartupFailed('health-check', 'The embedded app did not become healthy.');
    else showBootError(tr('boot.serverOffline.title'),tr('boot.serverOffline.message'));
    return;
  }
  try{
    setCacheValid(false);
    await loadAll();
    const saved = loadNavState();
    if (saved) {
      applyNavState(saved);
      validateNavState();
    } else {
      S.hist = [];
      S.view = 'home';
      S.gameId = null;
      S.charId = null;
      S.catId = null;
      S.tagFilter = null;
      S.search = '';
      S.activeTag = null;
      S.activeCatFilter = null;
    }
    const si = document.getElementById('si');
    if (si) si.value = S.search || '';
    updNav();
    syncVisibilityUI();
    render();
    saveNavState();
    postHybrid('app.ready');
  }catch(e){
    console.error(e);
    showBootError(tr('boot.loadError.title'),`${escHtml(e.message||e)}<br><br>${tr('boot.loadError.detail')}`);
  }
}

// ══════════════════════════════════════════
// NAV
// ══════════════════════════════════════════
async function goNav(view,gameId=null,charId=null,catId=null,tagFilter=null){
  S.hist.push({view:S.view,gameId:S.gameId,charId:S.charId,catId:S.catId,tagFilter:S.tagFilter,charSort:S.charSort,search:S.search});
  if(S.hist.length>30)S.hist.shift();
  S.view=view;S.gameId=gameId;S.charId=charId;S.catId=catId;S.tagFilter=tagFilter;
  const clearSearch=new Set(['home','games','cats','tags','favs']);
  if(clearSearch.has(view)){
    S.search='';
    const si0=document.getElementById('si');if(si0)si0.value='';
  }
  S.activeTag=null;S.activeCatFilter=null;
  if(view==='char')S.sort='date';
  selIds.clear();bSelMode=false;
  const si=document.getElementById('si');if(si)si.value='';
  updNav();
  await loadAll();
  render();
  saveNavState();
}

function goBack(){
  if(!S.hist.length)return;
  const p=S.hist.pop();
  Object.assign(S,{view:p.view,gameId:p.gameId,charId:p.charId,catId:p.catId,tagFilter:p.tagFilter,charSort:p.charSort||'name',search:typeof p.search==='string'?p.search:'',activeTag:null,activeCatFilter:null});
  selIds.clear();bSelMode=false;
  const si=document.getElementById('si');if(si)si.value=S.search||'';
  updNav();render();
  saveNavState();
}

function updNav(){
  const v=S.view;
  ['all','games','cats','tags','favs'].forEach(k=>{const el=document.getElementById('n'+k);if(el)el.classList.remove('on');});
  if(v==='all')document.getElementById('nall').classList.add('on');
  else if(['games','game','char'].includes(v))document.getElementById('ngames').classList.add('on');
  else if(['cats','cat'].includes(v))document.getElementById('ncats').classList.add('on');
  else if(v==='tags')document.getElementById('ntags').classList.add('on');
  else if(v==='favs')document.getElementById('nfavs').classList.add('on');
  const back=document.getElementById('bc-back');
  if(back){
    const can=S.hist.length>0;
    back.classList.toggle('vis', can);
    back.disabled=!can;
    back.setAttribute('aria-disabled', can ? 'false' : 'true');
  }
  updateSearchPlaceholder();
  renderBC();
  syncFavsNavHeart();
}

function updateSearchPlaceholder(){
  const si=document.getElementById('si');
  if(!si)return;
  const v=S.view;
  const ph={
    all:tr('search.arts'),
    game:tr('search.character'),
    char:tr('search.arts'),
    games:tr('search.placeholder'),
    cats:tr('search.placeholder'),
    tags:tr('search.placeholder'),
    favs:tr('search.placeholder'),
  };
  si.placeholder=ph[v]||tr('search.placeholder');
}

function renderBC(){
  const path=document.getElementById('bc-path')||document.getElementById('bc');
  if(!path)return;
  const{view:v,gameId,charId,catId,tagFilter}=S;let h='';
  if(v==='home')h=`<span class="bcc">${tr('nav.home')}</span>`;
  else if(v==='all')h=`<span class="bcc">${tr('nav.all')}</span>`;
  else if(v==='favs')h=`<span class="bcc">❤ ${tr('nav.favs')}</span>`;
  else if(v==='games')h=`<span class="bcc">${tr('nav.games')}</span>`;
  else if(v==='cats')h=`<span class="bcc">${tr('nav.folders')}</span>`;
  else if(v==='tags')h=`<span class="bci" onclick="goNav('tags')">${tr('nav.tags')}</span>${tagFilter?'<span class="bcs">›</span><span class="bcc">'+escHtml(tagFilter)+'</span>':''}`;
  else if(v==='game'){const g=S.games.find(x=>x.id===gameId);h=`<span class="bci" onclick="goNav('games')">${tr('nav.games')}</span><span class="bcs">›</span><span class="bcc">${g?escHtml(g.name):escHtml(gameId)}</span>`;}
  else if(v==='char'){const g=S.games.find(x=>x.id===gameId);const c=S.chars.find(x=>x.id===charId);h=`<span class="bci" onclick="goNav('games')">${tr('nav.games')}</span><span class="bcs">›</span><span class="bci" onclick="goNav('game','${escJs(gameId)}')">${g?escHtml(g.name):escHtml(gameId)}</span><span class="bcs">›</span><span class="bcc">${c?escHtml(c.name):'?'}</span>`;}
  else if(v==='cat'){const c=S.cats.find(x=>x.id===catId);h=`<span class="bci" onclick="goNav('cats')">${tr('nav.folders')}</span><span class="bcs">›</span><span class="bcc">${c?escHtml(c.name):'?'}</span>`;}
  path.innerHTML=h;
}

// ══════════════════════════════════════════
// RENDER
// ══════════════════════════════════════════
function render(){
  const m={home:renderHome,all:renderAll,games:renderGames,game:renderGame,char:renderChar,cats:renderCats,cat:renderCat,favs:renderFavs,tags:renderTagsView};
  (m[S.view]||renderHome)();
}

function set(h){
  const el=document.getElementById('content');
  stopGallery();
  el.innerHTML=h;
  initLazyLoad();
  const grid=document.getElementById('agrid-main');
  if(grid)mountGallery(el,grid,currentArtList);
  bindDelegated(el);
  bindDropTargets(el);
  bindSortableGrids(el);
}

// ── LAZY LOAD (IntersectionObserver) ──
let _artObs=null;
function initLazyLoad(){
  if(_artObs){_artObs.disconnect();_artObs=null;}
  _artObs=new IntersectionObserver((entries,observer)=>{
    entries.forEach(entry=>{
      if(!entry.isIntersecting || observer!==_artObs || !entry.target.isConnected)return;
      const item=entry.target;
      if(item.dataset.loaded)return;
      item.dataset.loaded='1';
      loadArtImg(item);
      observer.unobserve(item);
    });
  },{rootMargin:'400px',threshold:0});
}

function loadArtImg(item){
  const animated=item.dataset.animated==='1';
  const spoilerHidden=isSpoilerVisuallyHidden(item);
  // Spoiler-hidden: never load animated full (GIF would "play" under blur).
  const src=(spoilerHidden||!animated)
    ?(item.dataset.thumb||(!animated&&item.dataset.full)||item.dataset.src)
    :(item.dataset.full||item.dataset.thumb||item.dataset.src);
  const wrap=item.querySelector('.lazy-wrap');
  if(!wrap||wrap.dataset.loaded==='1')return;
  const media=new Image();
  media.className='art-media';
  media.alt='';
  media.draggable=false;
  media.decoding='async';
  media.onload=()=>{
    if(!item.isConnected)return;
    wrap.classList.add('loaded');
    wrap.querySelector('.lazy-ph')?.remove();
  };
  media.onerror=()=>{
    wrap.classList.add('loaded');
    wrap.querySelector('.lazy-ph')?.remove();
  };
  wrap.dataset.loaded='1';
  wrap.prepend(media);
  if(src)media.src=src;
  else wrap.classList.add('loaded');
  if(!wrap.querySelector('.art-shield')){
    const shield=document.createElement('div');
    shield.className='art-shield';
    wrap.appendChild(shield);
  }
  if(item.classList.contains('aitem-spoiler')||item.dataset.spoiler==='1'){
    if(!wrap.querySelector('.spoiler-overlay')&&window.ArtVaultSpoiler){
      wrap.insertAdjacentHTML('beforeend',ArtVaultSpoiler.spoilerOverlayHtml());
    }
  }
}

// ── INFINITE SCROLL ──
const galleryRevealed=new Set();
let disposeGallery=null;

function stopGallery(){
  disposeGallery?.();
  disposeGallery=null;
  galleryRevealed.clear();
}

function mountGallery(root,grid,arts){
  const cards=new Map();
  const observer=_artObs;
  let layout, previousWidth, previousColumns, frame=0;

  function draw(){
    frame=0;
    const width=grid.clientWidth;
    const columns=Number(getComputedStyle(grid).getPropertyValue('--art-columns'))||1;
    if(width!==previousWidth || columns!==previousColumns){
      layout=layoutGallery(arts,width,columns);
      previousWidth=width;
      previousColumns=columns;
      grid.style.height=layout.height+'px';
    }
    const top=root.getBoundingClientRect().top-grid.getBoundingClientRect().top;
    const indices=galleryRange(layout,top-640,top+root.clientHeight+640);
    const visible=new Set(indices);
    for(const [index,card] of cards){
      if(visible.has(index))continue;
      observer.unobserve(card);
      card.remove();
      cards.delete(index);
    }
    let next=null;
    for(let i=indices.length-1;i>=0;i--){
      const index=indices[i];
      let card=cards.get(index);
      if(!card){
        const template=document.createElement('template');
        template.innerHTML=ac(arts[index]);
        card=template.content.firstElementChild;
        if(galleryRevealed.has(arts[index].id))card.classList.add('spoiler-revealed');
        grid.insertBefore(card,next);
        cards.set(index,card);
        observer.observe(card);
        bindTileTouch(card);
      }
      const placement=layout.cards[index];
      card.style.top=placement.top+'px';
      card.style.left=placement.left+'px';
      card.style.width=layout.cardWidth+'px';
      card.style.height=placement.height+'px';
      next=card;
    }
  }
  function schedule(){
    if(!frame)frame=requestAnimationFrame(draw);
  }
  root.addEventListener('scroll',schedule,{passive:true});
  window.addEventListener('resize',schedule);
  const resize=new ResizeObserver(schedule);
  resize.observe(root);
  disposeGallery=()=>{
    cancelAnimationFrame(frame);
    resize.disconnect();
    root.removeEventListener('scroll',schedule);
    window.removeEventListener('resize',schedule);
    for(const card of cards.values())observer.unobserve(card);
    cards.clear();
  };
  draw();
}

function uniqueArtsById(arts){
  const out=[];
  const seen=new Set();
  for(const a of arts||[]){
    const id=Number(a?.id);
    if(!id||seen.has(id))continue;
    seen.add(id);
    out.push(a);
  }
  return out;
}

function bindDelegated(root){
  root.removeEventListener('click',_delegateHandler);
  root.addEventListener('click',_delegateHandler);
}

function _delegateHandler(e){
  if(e.target.closest('.spoiler-reveal-btn')){
    e.preventDefault();
    e.stopPropagation();
    revealSpoilerLocal(e.target);
    return;
  }
  const item=e.target.closest('.aitem');
  if(!item)return;
  if(e.target.closest('.favbtn'))return;
  const id=Number(item.dataset.id);
  if(bSelMode)toggleBSel(id,e);
  else openLB(id);
}

function bselBtnHTML(){
  return `<button class="tbtn bsel-toggle${bSelMode?' on':''}" onclick="toggleBSelMode()">☑ ${bSelMode?tr('common.selection'):tr('common.select')}</button>`;
}

function bselBarHTML(){
  const migrate=migrationAvailable()?`<button class="btn bp bsm" onclick="openMigrationModal()">⇄ ${tr('bulk.migrate')}</button>`:'';
  return `<div id="bsel-bar"${bSelMode?' class="vis"':''}><span class="bsel-count">${tr('common.selected',{count:bSelIds.size})}</span>${migrate}<button class="btn bp bsm" onclick="openBulkTagModal()">⊕ ${tr('bulk.tags')}</button><button class="btn bd bsm" onclick="deleteSelectedArts()">✕ ${tr('bulk.delete')}</button><button class="btn bg bsm" onclick="clearBSel()">${tr('common.clearSelection')}</button></div>`;
}

const ART_VAULT_PROFILES=[
  {id:'artvault.classic',label:'Classic'},
  {id:'artvault.16',label:'16+'},
  {id:'artvault.18',label:'18+'},
];

function currentProfileId(){return window.__artvaultProfile?.profileId||null;}
function migrationAvailable(){return ART_VAULT_PROFILES.some(p=>p.id===currentProfileId())&&ART_VAULT_PROFILES.some(p=>p.id!==currentProfileId());}

function openMigrationModal(preselectIds=null){
  const ids=preselectIds?new Set(preselectIds):new Set(bSelIds);
  if(!ids.size){toast(tr('bulk.noArtsSelected'),'err');return;}
  const current=currentProfileId();
  const targets=ART_VAULT_PROFILES.filter(p=>p.id!==current);
  if(!targets.length){toast(tr('bulk.noTarget'),'err');return;}
  document.getElementById('mmigrate')?.remove();
  document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mmigrate" onclick="cm('mmigrate',event)">
    <div class="modal" style="max-width:430px"><button class="mc" onclick="cm('mmigrate')">×</button>
      <div class="mt">${tr('bulk.title')}</div>
      <div style="font-size:13px;color:var(--dim);letter-spacing:1px;margin-bottom:16px">${tr('common.selected',{count:ids.size})} · ${tr('bulk.from',{profile:escHtml(ART_VAULT_PROFILES.find(p=>p.id===current)?.label||current||'')})}</div>
      <div class="field"><label>${tr('forms.target')}</label><select id="migration-target">${targets.map(p=>`<option value="${escAttr(p.id)}">${escHtml(p.label)}</option>`).join('')}</select></div>
      <div class="field"><label>${tr('forms.action')}</label>
        <label class="field-check" style="margin-bottom:10px"><input class="av-check" type="radio" name="migration-mode" value="move" checked><span class="field-check-text"><span class="field-check-title">${tr('common.move')}</span><span class="field-check-hint">${tr('bulk.moveHint')}</span></span></label>
        <label class="field-check"><input class="av-check" type="radio" name="migration-mode" value="copy"><span class="field-check-text"><span class="field-check-title">${tr('common.copy')}</span><span class="field-check-hint">${tr('bulk.copyHint')}</span></span></label>
      </div>
      <div class="mact"><button class="btn bg" onclick="cm('mmigrate')">${tr('common.cancel')}</button><button class="btn bp" onclick="confirmMigration()">${tr('common.continue')}</button></div>
    </div></div>`);
  window._migrationIds=ids;
  if(typeof window._mmigrateEsc==='function')document.removeEventListener('keydown',window._mmigrateEsc,true);
  window._mmigrateEsc=e=>{
    if(e.key!=='Escape')return;
    e.preventDefault();
    document.removeEventListener('keydown',window._mmigrateEsc,true);
    window._mmigrateEsc=null;
    cm('mmigrate');
  };
  document.addEventListener('keydown',window._mmigrateEsc,true);
}

async function confirmMigration(){
  const ids=[...(window._migrationIds||[])].map(Number).filter(id=>id>0);
  const target=document.getElementById('migration-target')?.value;
  const move=document.querySelector('input[name="migration-mode"]:checked')?.value!=='copy';
  if(!ids.length||!target){toast(tr('bulk.targetMissing'),'err');return;}
  const label=ART_VAULT_PROFILES.find(p=>p.id===target)?.label||target;
  ld(true);
  let preview={duplicates:[],newIds:ids};
  let previewOk=false;
  try{
    preview=await apiJson('POST','/api/arts/migrate/preview',{ids,targetProfileId:target});
    previewOk=true;
  }catch(e){
    // Older host builds lack /preview — fall back to plain confirm, no dup detection.
    const msg=String(e.message||e||'');
    if(!/404|Not Found|не найден/i.test(msg)&&!/migrate\/preview/i.test(msg)){
      ld(false);
      toast(tr('copy.failed',{message:msg}),'err');
      return;
    }
  }
  ld(false);

  const dups=previewOk?(preview?.duplicates||[]):[];
  let duplicateActions={};
  if(dups.length){
    const sourceLabel=ART_VAULT_PROFILES.find(p=>p.id===currentProfileId())?.label||currentProfileId()||'';
    const resolved=await openMigrateDuplicateModal(dups,{
      targetLabel:label,
      sourceLabel,
      isSingle:ids.length===1&&dups.length===1
    });
    if(!resolved)return;
    duplicateActions=resolved;
  }else if(!await confirmDlg(
    move?tr('copy.move'):tr('copy.copy'),
    `${tr('count.arts',{count:ids.length})} → ${label}.${move?tr('bulk.moveSourceDelete'):''}`,
    {okLabel:move?tr('common.move'):tr('common.copy')}
  ))return;

  cm('mmigrate');ld(true);
  try{
    const r=await apiJson('POST','/api/arts/migrate',{ids,targetProfileId:target,move,duplicateActions});
    bSelIds.clear();selIds.clear();
    await reloadData();render();
    const parts=[];
    const replaced=r.replaced|0, skipped=r.skipped|0, deleted=r.deletedFromSource|0, failed=r.failed|0;
    // Backend counts replacements inside transferred — show net new vs replaced separately.
    const created=Math.max(0,(r.transferred|0)-replaced);
    if(created)parts.push(move?tr('copy.move.done',{count:created}):tr('copy.copy.done',{count:created}));
    if(replaced)parts.push(tr('bulk.dup.replaced',{count:replaced}));
    if(skipped)parts.push(tr('bulk.dup.skipped',{count:skipped}));
    if(deleted)parts.push(tr('bulk.dup.deleted',{count:deleted}));
    if(failed)parts.push(tr('bulk.failed',{count:failed}));
    if(r.errors?.length)console.warn('migrate errors',r.errors);
    toast(parts.join(' · ')||tr('copy.move.done',{count:0}),failed?'err':'ok');
  }catch(e){toast(tr('copy.failed',{message:e.message||e}),'err');}
  finally{ld(false);window._migrationIds=null;}
}

function migrateDupThumbHtml(duplicates){
  return `<div class="mdup-thumbs" id="mdup-thumbs">${duplicates.map(d=>{
    const sid=Number(d.sourceId);
    const art=S.arts.find(x=>x.id===sid);
    const src=(art&&(art.hasThumb||art.hasFull))?artThumbUrl(sid):'';
    const title=escAttr(d.title||art?.title||tr('common.art',{id:sid}));
    return `<button type="button" class="mdup-thumb" data-sid="${sid}" title="${title}" aria-label="${title}">`+
      (src?`<img src="${src}" alt="">`:`<span class="mdup-thumb-ph">?</span>`)+
      `</button>`;
  }).join('')}</div>`;
}

function openDupArtsLightbox(ids){
  const list=[...new Set((ids||[]).map(Number).filter(id=>id>0&&S.arts.some(a=>a.id===id)))];
  if(!list.length){toast(tr('bulk.dup.viewEmpty'),'err');return;}
  lbList=list;lbIdx=0;showLB(list[0]);
}

/** @returns {Promise<Record<string,string>|null>} sourceId → replace|skip|copy|delete */
function openMigrateDuplicateModal(duplicates,{targetLabel,sourceLabel,isSingle}){
  return new Promise(resolve=>{
    document.getElementById('mdupmigrate')?.remove();
    const srcLabel=sourceLabel||ART_VAULT_PROFILES.find(p=>p.id===currentProfileId())?.label||'';
    const thumbs=migrateDupThumbHtml(duplicates);
    const viewBtn=`<button class="btn bg bsm" type="button" id="mdup-view">${tr('bulk.dup.view')}</button>`;

    const finish=actions=>{
      document.getElementById('mdupmigrate')?.remove();
      if(typeof window._mdupEsc==='function'){
        document.removeEventListener('keydown',window._mdupEsc,true);
        window._mdupEsc=null;
      }
      window.__migrateDupResolve=null;
      resolve(actions);
    };
    window.__migrateDupResolve=finish;
    window._mdupEsc=e=>{
      if(e.key!=='Escape')return;
      e.preventDefault();
      finish(null);
    };
    document.addEventListener('keydown',window._mdupEsc,true);

    const bindThumbs=()=>{
      document.getElementById('mdup-thumbs')?.addEventListener('click',e=>{
        const btn=e.target.closest('.mdup-thumb');
        if(!btn)return;
        const sid=Number(btn.getAttribute('data-sid'));
        if(sid>0)openDupArtsLightbox([sid]);
      });
      document.getElementById('mdup-view')?.addEventListener('click',()=>{
        openDupArtsLightbox(duplicates.map(d=>d.sourceId));
      });
    };

    if(isSingle){
      const d=duplicates[0];
      const sid=Number(d.sourceId);
      document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mdupmigrate" onclick="if(event.target===this)window.__migrateDupResolve&&window.__migrateDupResolve(null)">
        <div class="modal" style="max-width:460px"><button class="mc" onclick="window.__migrateDupResolve&&window.__migrateDupResolve(null)">×</button>
          <div class="mt">${tr('bulk.dup.singleTitle')}</div>
          <div style="font-size:13px;color:var(--dim);letter-spacing:1px;line-height:1.65;margin-bottom:8px">${tr('bulk.dup.singleMessage',{title:escHtml(d.title||tr('common.art',{id:sid})),profile:escHtml(targetLabel)})}</div>
          ${thumbs}
          <div class="mact" style="flex-wrap:wrap;gap:8px;justify-content:flex-start">
            ${viewBtn}
            <button class="btn bg" type="button" data-dup="cancel">${tr('common.cancel')}</button>
            <button class="btn bg" type="button" data-dup="skip">${tr('bulk.dup.leave')}</button>
            <button class="btn bp" type="button" data-dup="copy">${tr('bulk.dup.copyAnyway')}</button>
            <button class="btn bd" type="button" data-dup="replace">${tr('bulk.dup.replace')}</button>
            <button class="btn bd" type="button" data-dup="delete">${tr('bulk.dup.delete')}</button>
          </div>
          <div style="font-size:11px;color:var(--faint);letter-spacing:1px;margin-top:10px;line-height:1.5">${tr('bulk.dup.deleteHint',{profile:escHtml(srcLabel)})}</div>
        </div></div>`);
      document.getElementById('mdupmigrate')?.querySelector('.modal')?.addEventListener('click',e=>{
        const btn=e.target.closest('[data-dup]');
        if(!btn)return;
        const act=btn.getAttribute('data-dup');
        if(act==='cancel')finish(null);
        else finish({[String(sid)]:act});
      });
      bindThumbs();
    }else{
      document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mdupmigrate" onclick="if(event.target===this)window.__migrateDupResolve&&window.__migrateDupResolve(null)">
        <div class="modal" style="max-width:520px"><button class="mc" onclick="window.__migrateDupResolve&&window.__migrateDupResolve(null)">×</button>
          <div class="mt">${tr('bulk.dup.bulkTitle')}</div>
          <div style="font-size:13px;color:var(--dim);letter-spacing:1px;line-height:1.65">${tr('bulk.dup.bulkMessage',{count:duplicates.length,profile:escHtml(targetLabel)})}</div>
          ${thumbs}
          <div style="margin-bottom:12px">${viewBtn}</div>
          <div class="field"><label>${tr('bulk.dup.policy')}</label>
            <label class="field-check" style="margin-bottom:10px"><input class="av-check" type="radio" name="dup-policy" value="replace" checked><span class="field-check-text"><span class="field-check-title">${tr('bulk.dup.replace')}</span><span class="field-check-hint">${tr('bulk.dup.replaceHint')}</span></span></label>
            <label class="field-check" style="margin-bottom:10px"><input class="av-check" type="radio" name="dup-policy" value="copy"><span class="field-check-text"><span class="field-check-title">${tr('bulk.dup.copyAnyway')}</span><span class="field-check-hint">${tr('bulk.dup.copyHint')}</span></span></label>
            <label class="field-check" style="margin-bottom:10px"><input class="av-check" type="radio" name="dup-policy" value="skip"><span class="field-check-text"><span class="field-check-title">${tr('bulk.dup.leave')}</span><span class="field-check-hint">${tr('bulk.dup.leaveHint')}</span></span></label>
            <label class="field-check"><input class="av-check" type="radio" name="dup-policy" value="delete"><span class="field-check-text"><span class="field-check-title">${tr('bulk.dup.delete')}</span><span class="field-check-hint">${tr('bulk.dup.deleteHint',{profile:escHtml(srcLabel)})}</span></span></label>
          </div>
          <div class="mact">
            <button class="btn bg" type="button" onclick="window.__migrateDupResolve&&window.__migrateDupResolve(null)">${tr('common.cancel')}</button>
            <button class="btn bp" type="button" id="mdup-continue">${tr('common.continue')}</button>
          </div>
        </div></div>`);
      document.getElementById('mdup-continue')?.addEventListener('click',()=>{
        const policy=document.querySelector('input[name="dup-policy"]:checked')?.value||'skip';
        const actions={};
        duplicates.forEach(d=>{actions[String(d.sourceId)]=policy;});
        finish(actions);
      });
      bindThumbs();
    }
  });
}

// ── HOME ──
function renderHome(){
  const vis=visibleArts(S.arts);
  const tA=vis.length,tC=S.chars.length,tG=S.games.length,tF=vis.filter(a=>a.fav).length;
  let h=`<div class="stats fade-in">
    <div class="stat"><div class="stat-n">${tA}</div><div class="stat-l">${tpl('art', tA)}</div></div>
    <div class="stat"><div class="stat-n">${tC}</div><div class="stat-l">${tpl('character', tC)}</div></div>
    <div class="stat"><div class="stat-n">${tG}</div><div class="stat-l">${tpl('game', tG)}</div></div>
    <div class="stat" style="cursor:pointer" onclick="goNav('favs')"><div class="stat-n" style="color:var(--heart)">${tF}</div><div class="stat-l">${tr('nav.favs')}</div></div>
  </div>
  <div class="sh fade-in-delay"><div class="sh-t">${tr('nav.collection')}</div><div class="sh-l"></div></div>
  <div class="tiles sortable-grid" data-sort="game">${gameTilesHTML()}</div>`;
  const rec=vis.slice().sort((a,b)=>b.addedAt-a.addedAt).slice(0,12);
  if(rec.length){
    currentArtList=rec;
    h+=`<div class="sh" style="margin-top:36px"><div class="sh-t">${tr('nav.recent')}</div><div class="sh-l"></div><button class="sh-btn" onclick="goNav('all')">${tr('common.all')} →</button></div>`;
    h+=renderArtGrid(rec);
  }
  set(h);
}

// ── ALL ARTS ──
function renderAll(){
  const tags=allTagsForArts(S.arts).sort((a,b)=>a.localeCompare(b,'ru'));
  let arts=filt(S.arts);arts=srt(arts);
  currentArtList=arts;
  let h=`<div class="drop-target drop-fill drop-all-arts" data-drop="all-arts">
  <div class="toolbar">
    <button class="tbtn" onclick="exportData()">⬇ ${tr('common.export')}</button>
    <button class="tbtn" onclick="triggerImportJson()">⬆ ${tr('common.import')}</button>
    <button class="tbtn" onclick="openTrash()">${tr('trash.title')}</button>
    ${bselBtnHTML()}
    <button class="tbtn" style="margin-left:auto;color:var(--red);border-color:var(--red);opacity:.7" onmouseover="this.style.opacity=1;this.style.background='rgba(192,96,96,.12)'" onmouseout="this.style.opacity='.7';this.style.background=''" onclick="deleteAllArts()">✕ ${tr('delete.all')}</button>
  </div>
  ${bselBarHTML()}
  <div class="sh fade-in"><div class="sh-t">${tr('nav.gallery')}</div><div class="sh-c">${tr('count.arts',{count:arts.length})}</div><div class="sh-l"></div></div>
  <div class="sortbar"><span class="slbl">${tr('sort.label')}</span>
    <button class="sbtn${S.sort==='date'?' on':''}" onclick="setSort('date')">${tr('sort.date')}</button>
    <button class="sbtn${S.sort==='game'?' on':''}" onclick="setSort('game')">${tr('sort.game')}</button>
    ${S.cats.map(c=>`<button class="sbtn${S.activeCatFilter===c.id?' on':''}" onclick="toggleCatFilter(${c.id})">${escHtml(c.name)}</button>`).join('')}
  </div>`;
  if(tags.length)h+=tagBarHTML(tags);
  h+=arts.length?renderArtGrid(arts):empt(tr('common.empty'),S.search||S.activeTag||S.activeCatFilter?tr('common.none'):tr('empty.firstArt'));
  h+=`</div>`;
  set(h);
}

// ── GAMES ──
function renderGames(){
  let h=`<div class="sh fade-in"><div class="sh-t">${tr('nav.games')}</div><div class="sh-l"></div></div><div class="tiles sortable-grid" data-sort="game">${gameTilesHTML()}</div>`;
  set(h);
}

// ── GAME PAGE ──
function renderGame(){
  const g=S.games.find(x=>x.id===S.gameId);
  const allChars=S.chars.filter(c=>c.gameId===S.gameId);
  const chars=filterCharsBySearch(sortGameChars(allChars));
  const q=searchQuery();
  const col=g?g.color:'var(--accent)';
  const gameArts=S.arts.filter(a=>a.gameId===S.gameId);
  const tags=allTagsForArts(gameArts).sort((a,b)=>a.localeCompare(b,'ru'));
  let filteredArts=filt(gameArts);filteredArts=srt(filteredArts);
  currentArtList=filteredArts;

  let h=`<div class="sh fade-in">
    <div class="sh-t" style="color:${col};cursor:pointer" ondblclick="openEditGameModal('${escJs(S.gameId)}')" title="${tr('hint.doubleClickEdit')}">${g?escHtml(g.name):''}</div>
    <div class="sh-c">${q?`${chars.length} из ${allChars.length} · `:''}${tr('count.characters',{count:chars.length})} · ${tr('count.arts',{count:gameArts.length})}</div>
    <div class="sh-l"></div>
  </div>`;

  h+=charSortBarHTML();
  h+=`<div class="chgrid-wrap drop-target" data-drop="chars" data-gameid="${S.gameId}">
  <div class="chgrid sortable-grid" data-sort="char">`;
  if(!chars.length&&q){
    h+=`<div class="empty" style="grid-column:1/-1;padding:28px 0"><div class="empty-ico">⌕</div><div class="empty-t">${tr('empty.noOne')}</div><div class="empty-s">${tr('empty.tryAnother')}</div></div>`;
  }
  for(const c of chars){
    const ar=artsForChar(c.id);
    const cv=charCoverArt(c);
    const wantId=c.coverId!=null&&c.coverId!==''?Number(c.coverId):null;
    if(wantId&&cv&&cv.id!==wantId)repairCharCoverIfStale(c);
    const thumbSrc=cv&&cv.id?charCoverImgSrc(cv):'';
    const coverSpoiler=cv&&window.ArtVaultSpoiler&&ArtVaultSpoiler.artHasSpoiler(cv);
    const coverHtml=thumbSrc
      ?`<div class="chcover-wrap${coverSpoiler?' spoiler':''}" data-cover-art="${cv.id}">`+
        `<img class="chcover" src="${thumbSrc}" loading="lazy" decoding="async" draggable="false" `+
        `data-fallback-thumb="${(cv.hasThumb||cv.hasFull)?artThumbUrl(cv.id):''}" `+
        `data-fallback-full="${(cv.hasFull||cv.hasThumb)?artFullUrl(cv.id):''}" `+
        `onload="onCharCoverLoad(this)" onerror="onCharCoverError(this)">`+
        `${coverSpoiler&&window.ArtVaultSpoiler?ArtVaultSpoiler.spoilerOverlayHtml():''}</div>`
      :`<div class="chph" aria-hidden="true"><span class="chph-label">${escHtml(tr('cover.noneShort')||'—')}</span></div>`;
    h+=`<div class="chwrap" data-chid="${c.id}">
      <div class="chcard" onclick="if(window._sortDidDrag)return;goNav('char','${escJs(S.gameId)}',${c.id})">
        ${coverHtml}
        <div class="chacts">
          <div class="aab edit" onclick="event.stopPropagation();openCoverPicker(${c.id})" title="${tr('context.cover')}">⊡</div>
          <div class="aab edit" onclick="event.stopPropagation();renameChar(${c.id})" title="${tr('common.rename')}">✎</div>
          <div class="aab del" onclick="event.stopPropagation();delChar(${c.id})" title="${tr('common.delete')}">✕</div>
        </div>
      </div>
      <div class="chinfo"><div class="chname">${escHtml(c.name)}</div><div class="chcount">${tr('count.arts',{count:ar.length})}</div></div>
    </div>`;
  }
  h+=`<div class="chwrap chadd" onclick="openAddCharModal('${S.gameId}')"><div class="chcard"><div class="chph">+</div></div><div class="chinfo">${tr('character.new')}</div></div>
  </div></div>`;

  h+=`<div class="divider"><div class="divider-line"></div><div class="divider-label">${tr('game.allArts',{count:filteredArts.length})}</div><div class="divider-line"></div></div>`;
  h+=`<div class="toolbar">${bselBtnHTML()}
    <button class="tbtn" onclick="openAddModal()">+ ${tr('art.add')}</button>
    <button class="tbtn" onclick="triggerImportJson({gameId:'${escJs(S.gameId||'')}'})">⬆ ${tr('common.import')}</button>
  </div>`;
  h+=bselBarHTML();
  h+=`<div class="sortbar"><span class="slbl">${tr('sort.label')}</span>
    <button class="sbtn${S.sort==='date'?' on':''}" onclick="setSort('date')">${tr('sort.date')}</button>
    <button class="sbtn${S.sort==='char'?' on':''}" onclick="setSort('char')">${tr('sort.character')}</button>
  </div>`;
  if(tags.length)h+=tagBarHTML(tags);
  h+=`<div class="drop-target${filteredArts.length?'':' drop-fill'}" data-drop="arts" data-gameid="${S.gameId}">`;
  h+=filteredArts.length?renderArtGrid(filteredArts):`<div class="empty empty-drop" onclick="openAddModal()"><div class="empty-ico">⬇</div><div class="empty-t">${tr('empty.noArts')}</div><div class="empty-s">${tr('empty.dropFiles')}</div></div>`;
  h+=`</div>`;
  set(h);
}

// ── CHAR ──
function renderChar(){
  const c=S.chars.find(x=>x.id===S.charId);
  let arts=S.arts.filter(a=>a.charId===S.charId);
  const tags=allTagsForArts(arts).sort((a,b)=>a.localeCompare(b,'ru'));
  arts=filt(arts);arts=srt(arts);
  currentArtList=arts;
  let h=`<div class="sh fade-in">
    <div class="sh-t" style="cursor:pointer" ondblclick="renameChar(${S.charId})" title="${tr('hint.doubleClickEdit')}">${c?escHtml(c.name):'?'}</div>
    <div class="sh-c">${tr('count.arts',{count:arts.length})}</div>
    <div class="sh-l"></div>
  </div>`;
  h+=`<div class="toolbar">${bselBtnHTML()}
    <button class="tbtn" onclick="triggerImportJson({gameId:'${escJs(S.gameId||'')}',charId:${S.charId||'null'}})">⬆ ${tr('common.import')}</button>
    <button class="tbtn" style="margin-left:auto;color:var(--red);border-color:var(--red);opacity:.75" onclick="delChar(${S.charId})">✕ ${tr('context.deleteCharacter')}</button>
  </div>`;
  h+=bselBarHTML();
  h+=`<div class="sortbar"><span class="slbl">${tr('sort.label')}</span>
    <button class="sbtn${S.sort==='date'?' on':''}" onclick="setSort('date')">${tr('sort.date')}</button>
  </div>`;
  if(tags.length)h+=tagBarHTML(tags);
  h+=`<div class="drop-target${arts.length?'':' drop-fill'}" data-drop="arts" data-gameid="${S.gameId||''}" data-charid="${S.charId||''}">`;
  h+=arts.length?renderArtGrid(arts):`<div class="empty empty-drop" onclick="openAddModal()"><div class="empty-ico">⬇</div><div class="empty-t">${tr('common.empty')}</div><div class="empty-s">${tr('empty.dropFilesHere')}</div></div>`;
  h+=`</div>`;
  set(h);
}

// ── CATS ──
function renderCats(){
  let h=`<div class="sh fade-in"><div class="sh-t">${tr('nav.folders')}</div><div class="sh-l"></div></div><div class="tiles">`;
  for(const c of S.cats){
    const cnt=S.arts.filter(a=>(a.cats||[]).includes(c.id)).length;
    h+=`<div class="tile" style="--tc:var(--accent)" data-catid="${c.id}" onclick="goNav('cat',null,null,${c.id})">
      <div class="tile-acts">
        <div class="aab edit" onclick="event.stopPropagation();renameCat(${c.id})" title="${tr('common.rename')}">✎</div>
        <div class="aab del" onclick="event.stopPropagation();delCat(${c.id})" title="${tr('common.delete')}">✕</div>
      </div>
      <div class="tile-code" style="font-size:22px;letter-spacing:2px">📁</div>
      <div class="tile-name">${escHtml(c.name)}</div>
      <div class="tile-stats"><div class="tile-stat"><span>${tr('count.arts',{count:cnt})}</span></div></div>
    </div>`;
  }
  h+=`<div class="tile tile-add" onclick="openAddCatModal()"><span style="font-size:24px">+</span><span>${tr('folder.new')}</span></div></div>`;
  set(h);
}

// ── CAT ──
function renderCat(){
  const cat=S.cats.find(x=>x.id===S.catId);
  let arts=S.arts.filter(a=>(a.cats||[]).includes(S.catId));
  const tags=allTagsForArts(arts);arts=filt(arts);arts=srt(arts);
  currentArtList=arts;
  let h=`<div class="sh fade-in">
    <div class="sh-t" style="cursor:pointer" ondblclick="renameCat(${S.catId})" title="${tr('hint.doubleClickEdit')}">${cat?escHtml(cat.name):'?'}</div>
    <div class="sh-c">${tr('count.arts',{count:arts.length})}</div>
    <div class="sh-l"></div>
  </div>`;
  h+=`<div class="toolbar">${bselBtnHTML()}
    <button class="tbtn" onclick="triggerImportJson({catId:${S.catId||'null'}})">⬆ ${tr('common.import')}</button>
    <button class="tbtn" style="margin-left:auto;color:var(--red);border-color:var(--red);opacity:.75" onclick="delCat(${S.catId})">✕ ${tr('context.deleteFolder')}</button>
  </div>`;
  h+=bselBarHTML();
  if(tags.length)h+=tagBarHTML(tags);
  h+=arts.length?renderArtGrid(arts):empt(tr('common.empty'),tr('empty.addToFolder'));
  set(h);
}

// ── FAVS ──
function renderFavs(){
  let arts=filt(S.arts.filter(a=>a.fav));arts=srt(arts);
  const tags=allTagsForArts(S.arts.filter(a=>a.fav));
  currentArtList=arts;
  let h=`<div class="sh fade-in"><div class="sh-t" style="color:var(--heart)">${tr('nav.favs')}</div><div class="sh-c">${tr('count.arts',{count:arts.length})}</div><div class="sh-l"></div></div>`;
  h+=`<div class="toolbar">${bselBtnHTML()}</div>`;
  h+=bselBarHTML();
  if(tags.length)h+=tagBarHTML(tags);
  h+=arts.length?renderArtGrid(arts):empt(tr('common.empty'),tr('empty.favorite'));
  set(h);
}

// ── TAGS VIEW ──
function renderTagsView(){
  const allT=allTags(S.arts); // includes standalone tags
  if(S.tagFilter){
    let arts=S.arts.filter(a=>(a.tags||[]).some(t=>tagKeysMatch(t,S.tagFilter)));
    arts=filt(arts);arts=srt(arts);
    currentArtList=arts;
    const meta=findTagmeta(S.tagFilter)||{};
    const col=meta.color||'var(--accent)';
    const hideMark=meta.hidden?` <span class="tag-card-hide">${tr('tag.hiding')}</span>`:'';
    let h=`<div class="sh fade-in">
      <div class="sh-t" style="color:${col}">${escHtml(S.tagFilter)}${hideMark}</div>
      <div class="sh-c">${tr('count.arts',{count:arts.length})}</div>
      <div class="sh-l"></div>
    </div>
    <div class="toolbar">${bselBtnHTML()}</div>
    ${bselBarHTML()}`;
    h+=arts.length?renderArtGrid(arts):empt(tr('common.empty'),tr('empty.noArtsWithTag'));
    set(h);
    return;
  }
  // Tag cloud view
  const totalT=allT.length;
  let h=`<div class="sh fade-in"><div class="sh-t">${tr('nav.tags')}</div><div class="sh-c">${tr('count.tag',{count:totalT})}</div><div class="sh-l"></div>
    <button class="sh-btn" onclick="openManageTagsModal()">⊕ ${tr('tag.manage')}</button>
  </div>`;
  if(!totalT){h+=empt(tr('empty.noTags'),tr('empty.createTag'));set(h);return;}
  h+=`<div class="tags-view" data-ctx-tags="1">`;
  allT.sort((a,b)=>a.localeCompare(b)).forEach(t=>{
    const cnt=S.arts.filter(a=>(a.tags||[]).some(x=>tagKeysMatch(x,t))).length;
    const meta=findTagmeta(t)||{};
    const col=meta.color||'var(--accent)';
    const hideCls=meta.hidden?' hide-tag':'';
    const hideMark=meta.hidden?`<span class="tag-card-hide">${tr('tag.hidden')}</span>`:'';
    h+=`<div class="tag-card${hideCls}" data-tag="${escAttr(t)}" onclick="goNav('tags',null,null,null,'${escJs(t)}')" style="border-color:${col}22">
      <div class="tag-card-dot" style="background:${col}"></div>
      <div class="tag-card-name" style="color:${col}">${escHtml(t)}${hideMark}</div>
      <div class="tag-card-count">${tr('count.arts',{count:cnt})}</div>
    </div>`;
  });
  h+=`</div>`;
  set(h);
}

// ── ART GRID BUILDER (with infinite scroll) ──
function renderArtGrid(arts){
  currentArtList=uniqueArtsById(arts);
  return `<div class="agrid${bSelMode?' bsel-active':''}" id="agrid-main"></div>`;
}

// ══ GAME TILES ══
function gameTilesHTML(){
  let h='';
  const sortedGames=S.games.slice().sort((a,b)=>(a.sort??999)-(b.sort??999));
  for(const g of sortedGames){
    const cnt=visibleArts(S.arts.filter(a=>a.gameId===g.id)).length;
    const cc=S.chars.filter(c=>c.gameId===g.id).length;
    const col=g.color||'var(--accent)';
    h+=`<div class="tile" style="--tc:${col}" data-gameid="${g.id}"
         onclick="if(window._sortDidDrag)return;goNav('game','${g.id}')">
      <div class="tile-acts">
        <div class="aab edit" onclick="event.stopPropagation();openEditGameModal('${g.id}')" title="${tr('common.edit')}">✎</div>
        <div class="aab del" onclick="event.stopPropagation();delGame('${g.id}')" title="${tr('common.delete')}">✕</div>
      </div>
      <div class="tile-code">${g.id}</div>
      <div class="tile-name">${escHtml(g.name)}</div>
      <div class="tile-stats"><div class="tile-stat"><span>${tr('count.arts',{count:cnt})}</span></div><div class="tile-stat"><span>${tr('count.chars',{count:cc})}</span></div></div>
    </div>`;
  }
  h+=`<div class="tile tile-add" onclick="openAddGameModal()"><span style="font-size:24px">+</span><span>${tr('game.new')}</span></div>`;
  return h;
}

// ══ ART CARD ══
function ac(a){
  const g=S.games.find(x=>x.id===a.gameId);
  const c=S.chars.find(x=>x.id===a.charId);
  // Build tag chips with color support
  const th=(a.tags||[]).map(t=>{
    const meta=S.tagmeta[t]||{};
    const displayName=window.ArtVaultSpoiler&&ArtVaultSpoiler.isSpoilerMeta(meta)?tr('system.spoiler'):t;
    const col=meta.color;
    if(col){
      const rgb=hexToRgb(col);
      const bg=rgb?`rgba(${rgb},0.18)`:'rgba(255,255,255,.1)';
      return`<span class="atag" style="background:${bg};color:${col}">${escHtml(displayName)}</span>`;
    }
    return`<span class="atag">${escHtml(displayName)}</span>`;
  }).join('');
  const date=a.addedAt?new Date(a.addedAt).toLocaleDateString(document.documentElement.lang==='en'?'en':'ru',{day:'numeric',month:'short',year:'numeric'}):'';
  const thumbSrc=a.hasThumb?artThumbUrl(a.id):'';
  const fullSrc=a.hasFull?artFullUrl(a.id):'';
  const isAnim=!!a.animated;
  const isBSel=bSelIds.has(a.id);
  const spoiler=window.ArtVaultSpoiler&&ArtVaultSpoiler.artHasSpoiler(a);
  const capHtml=window.ArtVaultCaptions
    ?ArtVaultCaptions.captionHtml(a)
    :`<div class="aovr-title">${escHtml(a.title||c?.name||tr('common.art',{id:a.id}))}</div>`+
     `<div class="aovr-meta">${[g?escHtml(g.name):'',c?escHtml(c.name):''].filter(Boolean).join(' · ')}</div>`;
  return`<div class="aitem${a.fav?' fav':''}${isBSel?' bsel':''}${spoiler?' aitem-spoiler':''}" data-id="${a.id}" data-thumb="${thumbSrc}" data-full="${fullSrc}"${isAnim?' data-animated="1"':''}${spoiler?' data-spoiler="1"':''}>
    <div class="bsel-mark" aria-hidden="true">✓</div>
    <div class="favbtn"><button type="button" onclick="event.stopPropagation();toggleFav(${a.id})" title="${tr('nav.favs')}" aria-label="${tr('nav.favs')}" aria-pressed="${a.fav?'true':'false'}">${heartSvgHtml(!!a.fav)}</button></div>
    <div class="lazy-wrap"><div class="lazy-ph">◌</div></div>
    <div class="aovr">
      ${capHtml}
      <div class="aovr-date">${date}</div>
      <div class="aovr-tags">${th}</div>
    </div>
  </div>`;
}

const _favBusy=new Set();
const HEART_PATH='M19 14c1.49-1.46 3-3.21 3-5.5A5.5 5.5 0 0 0 16.5 3c-1.76 0-3 .5-4.5 2-1.5-1.5-2.74-2-4.5-2A5.5 5.5 0 0 0 2 8.5c0 2.3 1.5 4.05 3 5.5l7 7Z';
function heartSvgHtml(filled){
  return `<svg class="av-heart${filled?' is-filled':''}" viewBox="0 0 24 24" width="16" height="16" aria-hidden="true" focusable="false">`+
    `<path class="av-heart-outline" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" d="${HEART_PATH}"/>`+
    `<path class="av-heart-fill" d="${HEART_PATH}"/>`+
    `</svg>`;
}
function playHeartPulse(heart, adding){
  if(!heart||document.body.classList.contains('reduced-motion'))return;
  heart.classList.remove('pulse-in','pulse-out');
  void heart.offsetWidth;
  heart.classList.add(adding?'pulse-in':'pulse-out');
  heart.onanimationend=()=>{
    heart.classList.remove('pulse-in','pulse-out');
    heart.onanimationend=null;
  };
}
function applyFavVisual(el, filled, animate){
  if(!el)return;
  el.classList.toggle('fav', !!filled);
  const btn=el.querySelector('.favbtn button');
  const heart=btn&&btn.querySelector('.av-heart');
  if(btn)btn.setAttribute('aria-pressed', filled?'true':'false');
  if(!heart)return;
  const was=heart.classList.contains('is-filled');
  heart.classList.toggle('is-filled', !!filled);
  if(animate && was!==!!filled) playHeartPulse(heart, !!filled);
}

let _favsNavFilled=false;
function syncFavsNavHeart(){
  const btn=document.getElementById('nfavs');
  if(!btn)return;
  const heart=btn.querySelector('.av-heart');
  if(!heart)return;
  const on=S.view==='favs';
  const was=_favsNavFilled;
  _favsNavFilled=on;
  heart.classList.toggle('is-filled', on);
  if(on && !was) playHeartPulse(heart, true);
}

async function toggleFav(id){
  if(_favBusy.has(id))return;
  const a=S.arts.find(x=>x.id===id);if(!a)return;
  _favBusy.add(id);
  const prev=!!a.fav;
  const next=!prev;
  a.fav=next;
  const el=document.querySelector(`.aitem[data-id="${id}"]`);
  const btn=el&&el.querySelector('.favbtn button');
  if(btn)btn.disabled=true;
  applyFavVisual(el, next, true);
  try{
    await dbPut('arts',a);
  }catch(err){
    a.fav=prev;
    applyFavVisual(document.querySelector(`.aitem[data-id="${id}"]`), prev, true);
    if(typeof toast==='function')toast(tr('toast.error',{message:err?.message||String(err)}),'err');
  }finally{
    if(btn)btn.disabled=false;
    _favBusy.delete(id);
  }
}

// ══ TOUCH ══
function bindTileTouch(tile){
  let timer;
  const cancel=()=>clearTimeout(timer);
  tile.addEventListener('touchstart',()=>{
    cancel();
    timer=setTimeout(()=>tile.classList.add('tact'),380);
  },{passive:true});
  for(const event of ['touchend','touchcancel','touchmove'])
    tile.addEventListener(event,cancel,{passive:true});
}


function artsForChar(charId) {
  return S.arts.filter(a => a.charId === charId);
}

function charArtsByDate(charId) {
  return artsForChar(charId).sort((a, b) => (b.addedAt || 0) - (a.addedAt || 0));
}

function charAddedAt(charId) {
  const arts = artsForChar(charId);
  if (!arts.length) return 0;
  return Math.max(...arts.map(a => a.addedAt || 0));
}

function sortGameChars(chars) {
  const list = [...chars];
  if (S.charSort === 'manual') {
    return list.sort((a, b) => (a.sort ?? 999) - (b.sort ?? 999) || a.id - b.id);
  }
  if (S.charSort === 'date') {
    return list.sort((a, b) => charAddedAt(b.id) - charAddedAt(a.id) || a.id - b.id);
  }
  return list.sort((a, b) => a.name.localeCompare(b.name, 'ru') || a.id - b.id);
}

function charSortBarHTML() {
  return `<div class="sortbar char-sortbar"><span class="slbl">${tr('sort.characters')}</span>
    <button type="button" class="sbtn${S.charSort==='name'?' on':''}" onclick="setCharSort('name')">${tr('sort.alphabetical')}</button>
    <button type="button" class="sbtn${S.charSort==='date'?' on':''}" onclick="setCharSort('date')">${tr('sort.date')}</button>
    <button type="button" class="sbtn${S.charSort==='manual'?' on':''}" onclick="setCharSort('manual')">${tr('sort.manual')}</button>
  </div>`;
}

function setCharSort(mode) {
  S.charSort = mode;
  render();
  saveNavState();
}

/** Server-cropped 2:3 cover for character cards. */
function charCoverImgSrc(art) {
  if (!art?.id) return '';
  if (!(art.hasThumb || art.hasFull)) return '';
  return artCoverUrl(art.id);
}

/** User coverId if valid and has media; otherwise first art with media. Never mutates coverId here. */
function charCoverArt(c) {
  const sorted = charArtsByDate(c.id);
  if (!sorted.length) return null;
  const withMedia = (a) => !!(a && (a.hasThumb || a.hasFull));
  const cid = c.coverId != null && c.coverId !== '' ? Number(c.coverId) : null;
  if (cid) {
    const picked = sorted.find(a => a.id === cid);
    if (picked && withMedia(picked)) return picked;
  }
  return sorted.find(withMedia) || null;
}

window.onCharCoverLoad = function onCharCoverLoad(img) {
  if (!img) return;
  img.dataset.coverOk = '1';
};

window.onCharCoverError = function onCharCoverError(img) {
  if (!img || img.dataset.errStep) {
    // Final failure → placeholder, no retry loop.
    const wrap = img.closest('.chcover-wrap');
    const card = img.closest('.chcard');
    if (wrap) wrap.remove();
    if (card && !card.querySelector('.chph')) {
      const ph = document.createElement('div');
      ph.className = 'chph';
      ph.innerHTML = `<span class="chph-label">${escHtml(tr('cover.noneShort') || '—')}</span>`;
      card.insertBefore(ph, card.firstChild);
    }
    return;
  }
  const thumb = img.dataset.fallbackThumb || '';
  const full = img.dataset.fallbackFull || '';
  if (thumb && img.src.indexOf('/thumb') < 0) {
    img.dataset.errStep = 'thumb';
    img.src = thumb;
    return;
  }
  if (full && img.src.indexOf('/full') < 0) {
    img.dataset.errStep = 'full';
    img.src = full;
    return;
  }
  img.dataset.errStep = 'done';
  onCharCoverError(img);
};

const _coverRepairQueued = new Set();
async function repairCharCoverIfStale(c) {
  const cid = c.coverId != null && c.coverId !== '' ? Number(c.coverId) : null;
  if (!cid || _coverRepairQueued.has(c.id)) return;
  const arts = artsForChar(c.id);
  if (arts.some(a => a.id === cid)) return;
  _coverRepairQueued.add(c.id);
  try {
    await apiJson('PATCH', `/api/chars/${c.id}`, {
      gameId: c.gameId,
      name: c.name,
      sort: c.sort ?? 999,
      coverId: null,
    });
    c.coverId = null;
  } catch (e) {
    console.error(e);
  } finally {
    _coverRepairQueued.delete(c.id);
  }
}

// ══ FILTER / SORT ══
function searchQuery(){
  return S.search.toLowerCase().trim();
}

function charMatchesSearch(c){
  const q=searchQuery();
  if(!q)return true;
  if(c.name.toLowerCase().includes(q))return true;
  const g=S.games.find(x=>x.id===c.gameId);
  if(g&&(g.name.toLowerCase().includes(q)||g.id.toLowerCase().includes(q)))return true;
  return artsForChar(c.id).some(a=>{
    const title=(a.title||'').toLowerCase();
    if(title.includes(q))return true;
    return(a.tags||[]).some(t=>t.toLowerCase().includes(q));
  });
}

function filterCharsBySearch(chars){
  const q=searchQuery();
  if(!q)return chars;
  return chars.filter(charMatchesSearch);
}

function findTagmeta(name){
  if(!name)return null;
  if(S.tagmeta[name])return S.tagmeta[name];
  const k=normTagKey(name);
  for(const [n,m] of Object.entries(S.tagmeta||{})){
    if(normTagKey(n)===k)return m;
  }
  return null;
}

function isHideTag(name){
  return !!findTagmeta(name)?.hidden;
}

function artHasHideTag(a){
  return(a.tags||[]).some(t=>isHideTag(t));
}

function shouldShowArt(a){
  const hidden = artHasHideTag(a);
  const spoiler = !!(window.ArtVaultSpoiler && ArtVaultSpoiler.artHasSpoiler(a));
  // Hidden + spoiler: both visibility permissions required to appear in lists.
  if (hidden && spoiler) return !!(S.showHidden && S.revealSpoilers);
  if (S.showHidden) return true;
  // Страница конкретного тега — показываем все арты с ним (в т.ч. скрывающие)
  if (S.tagFilter) {
    return (a.tags || []).some(t => tagKeysMatch(t, S.tagFilter));
  }
  // Фильтр по скрывающему тегу в галерее — показать его арты
  if (S.activeTag && isHideTag(S.activeTag)) {
    return (a.tags || []).some(t => tagKeysMatch(t, S.activeTag));
  }
  return !hidden;
}

function visibleArts(arts=S.arts){
  return arts.filter(shouldShowArt);
}

function filt(arts){
  let r=arts.filter(shouldShowArt);
  const q=searchQuery();
  if(q)r=r.filter(a=>{
    const g=S.games.find(x=>x.id===a.gameId);const c=S.chars.find(x=>x.id===a.charId);
    return[a.title||'',a.gameId||'',g?g.name:'',c?c.name:'',...(a.tags||[])].join(' ').toLowerCase().includes(q);
  });
  if(S.activeTag)r=r.filter(a=>(a.tags||[]).some(t=>tagKeysMatch(t,S.activeTag)));
  if(S.activeCatFilter)r=r.filter(a=>(a.cats||[]).includes(S.activeCatFilter));
  return r;
}
function srt(arts){
  if(S.sort==='game')return[...arts].sort((a,b)=>(a.gameId||'').localeCompare(b.gameId||''));
  if(S.sort==='char')return[...arts].sort((a,b)=>{
    const ca=S.chars.find(x=>x.id===a.charId);const cb=S.chars.find(x=>x.id===b.charId);
    return(ca?ca.name:tr('common.unknown')).localeCompare(cb?cb.name:tr('common.unknown'));
  });
  return[...arts].sort((a,b)=>b.addedAt-a.addedAt);
}
function setSort(s){S.sort=s;render();saveNavState();}
function onSearch(){S.search=document.getElementById('si').value;render();saveNavState();}
function clearTagFilter(){S.activeTag=null;render();saveNavState();}
function toggleTag(t){
  S.activeTag=S.activeTag&&tagKeysMatch(S.activeTag,t)?null:t;
  render();saveNavState();
}
function toggleCatFilter(id){S.activeCatFilter=S.activeCatFilter===id?null:id;render();saveNavState();}
function allTags(arts){
  const s=new Set();
  arts.forEach(a=>(a.tags||[]).forEach(t=>s.add(t)));
  (S.standaloneTags||new Set()).forEach(t=>s.add(t));
  Object.keys(S.tagmeta||{}).forEach(t=>s.add(t));
  return[...s];
}
function allTagsForArts(arts){
  const map=new Map();
  arts.forEach(a=>(a.tags||[]).forEach(t=>{
    const k=t.toLowerCase();
    if(!map.has(k))map.set(k,t);
    else if(S.tagmeta[t]&&!S.tagmeta[map.get(k)])map.set(k,t);
  }));
  return[...map.values()];
}

function resolveGameTag(g){
  if(!g?.name)return null;
  const target=g.name.toLowerCase();
  for(const name of Object.keys(S.tagmeta||{})){
    if(name.toLowerCase()===target)return name;
  }
  for(const a of S.arts){
    if(g.id&&a.gameId===g.id){
      for(const t of (a.tags||[])){
        if(t.toLowerCase()===target)return t;
      }
    }
  }
  for(const a of S.arts){
    for(const t of (a.tags||[])){
      if(t.toLowerCase()===target)return t;
    }
  }
  for(const t of (S.standaloneTags||[])){
    if(String(t).toLowerCase()===target)return t;
  }
  return g.name;
}

function tagBarHTML(tags){
  const allOn=!S.activeTag;
  let h=`<div class="tagbar"><button type="button" class="tf${allOn?' on':''}" onclick="clearTagFilter()">${tr('common.all')}</button>`;
  h+=tags.map(t=>{
    const meta=findTagmeta(t)||{};
    const displayName=window.ArtVaultSpoiler&&ArtVaultSpoiler.isSpoilerMeta(meta)?tr('system.spoiler'):t;
    const col=meta.color;
    const isOn=!!S.activeTag&&tagKeysMatch(S.activeTag,t);
    const ea=escAttr(t);
    const hideCls=meta.hidden?' hide-tag':'';
    if(col&&col.startsWith('#')){
      const rgb=hexToRgb(col);
      const bg=isOn&&rgb?`rgba(${rgb},0.18)`:'';
      const style=isOn?` style="--tag-tint:${col};border-color:${col};color:${col};background:${bg}"`:' style="--tag-tint:${col}"';
      return`<button type="button" class="tf tf-tinted${hideCls}${isOn?' on':''}" data-tag="${ea}"${style} onclick="toggleTag('${escJs(t)}')">${escHtml(displayName)}</button>`;
    }
    if(col){
      return`<button type="button" class="tf tf-tinted${hideCls}${isOn?' on':''}" data-tag="${ea}" style="--tag-tint:${col}" onclick="toggleTag('${escJs(t)}')">${escHtml(displayName)}</button>`;
    }
    return`<button type="button" class="tf${hideCls}${isOn?' on':''}" data-tag="${ea}" onclick="toggleTag('${escJs(t)}')">${escHtml(displayName)}</button>`;
  }).join('');
  return`${h}</div>`;
}

// ══ TAG EDIT ══

function openTagEditModal(existingTag=null){
  document.getElementById('mtagedit')?.remove();
  const meta=existingTag?(findTagmeta(existingTag)||{}):{};
  const currentColor=meta.color||TAG_PALETTE[0];
  const isHidden=!!meta.hidden;
  const swatches=TAG_PALETTE.map(c=>`<div class="csw${currentColor===c?' on':''}" style="background:${c}" data-color="${c}" onclick="selectTagEditSwatch(this)"></div>`).join('');
  const previewLabel=existingTag||tr('common.preview');
  document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mtagedit" onclick="cm('mtagedit',event)">
    <div class="modal" style="max-width:400px"><button class="mc" onclick="cm('mtagedit')">×</button>
    <div class="mt">${existingTag?tr('tag.edit'):tr('tag.new')}</div>
    <div class="field"><label>${tr('forms.name')}</label>
      <input id="tagedit-name" type="text" value="${existingTag?escAttr(existingTag):''}" placeholder="${tr('tag.namePlaceholder')}" autocomplete="off" oninput="previewTagEditName()">
    </div>
    <div class="field"><label>${tr('forms.palette')}</label><div class="color-swatches">${swatches}</div></div>
    <div class="field"><label>${tr('tag.customColor')}</label>
      <div class="custom-color-row">
        <input type="color" id="tagedit-color" value="${currentColor.startsWith('#')?currentColor:'#c8a96e'}" oninput="previewTagEditColor(this.value)">
        <span id="tagedit-preview" style="font-size:13px;letter-spacing:1px;color:${currentColor}">${escHtml(previewLabel)}</span>
      </div>
    </div>
    <div class="field">
      <label class="field-check">
        <input type="checkbox" class="av-check" id="tagedit-hidden"${isHidden?' checked':''}>
        <span class="field-check-text">
          <span class="field-check-title">${tr('tag.hidingTitle')}</span>
          <span class="field-check-hint">${tr('tag.hidingHint')}</span>
        </span>
      </label>
    </div>
    <div class="mact">
      ${existingTag?`<button class="btn bd" onclick="clearTagEditColor()">${tr('tag.resetColor')}</button>`:''}
      <button class="btn bg" onclick="cm('mtagedit')">${tr('common.cancel')}</button>
      <button class="btn bp" onclick="saveTagEdit()">${tr('common.save')}</button>
    </div></div></div>`);
  window._tagEditOld=existingTag;
  window._tagEditColor=currentColor;
  setTimeout(()=>document.getElementById('tagedit-name')?.focus(),30);
}

function selectTagEditSwatch(el){
  document.querySelectorAll('#mtagedit .csw').forEach(e=>e.classList.remove('on'));
  el.classList.add('on');
  window._tagEditColor=el.dataset.color;
  const ci=document.getElementById('tagedit-color');
  if(ci&&el.dataset.color.startsWith('#'))ci.value=el.dataset.color;
  previewTagEditColor(el.dataset.color);
}

function previewTagEditName(){
  const prev=document.getElementById('tagedit-preview');
  const name=document.getElementById('tagedit-name')?.value.trim()||tr('common.preview');
  if(prev)prev.textContent=name;
}

function previewTagEditColor(color){
  window._tagEditColor=color;
  document.querySelectorAll('#mtagedit .csw').forEach(e=>e.classList.remove('on'));
  const prev=document.getElementById('tagedit-preview');
  const name=document.getElementById('tagedit-name')?.value.trim()||tr('common.preview');
  if(prev){prev.style.color=color;prev.textContent=name;}
}

async function clearTagEditColor(){
  const oldName=window._tagEditOld;
  if(!oldName)return;
  await dbDel('tagmeta',oldName);
  window._tagEditColor=TAG_PALETTE[0];
  previewTagEditColor(TAG_PALETTE[0]);
  toast(tr('tag.colorReset'));
}

function tagKeyExists(name, exclude = null) {
  const k = normTagKey(name);
  return allTags(S.arts).some(t => normTagKey(t) === k && t !== exclude);
}

async function saveTagEdit(){
  const oldName=window._tagEditOld;
  const newName=normUserTagName(document.getElementById('tagedit-name')?.value);
  const color=window._tagEditColor||TAG_PALETTE[0];
  const hidden=!!document.getElementById('tagedit-hidden')?.checked;
  if(!newName){toast(tr('tag.enterName'),'err');return;}
  const oldMeta=oldName?(S.tagmeta[oldName]||null):null;
  if(oldMeta&&window.ArtVaultSpoiler&&ArtVaultSpoiler.isSpoilerMeta(oldMeta)&&oldName!==newName){
    toast(tr('tag.systemRename'),'err');return;
  }
  if(!oldName){
    if(tagKeyExists(newName)){toast(tr('tag.exists'),'err');return;}
    await dbPut('tagmeta',{name:newName,color,hidden});
    await dbPut('tags',{name:newName});
    toast(tr('tag.created',{tag:newName}),'ok');
  }else if(oldName!==newName){
    if(tagKeyExists(newName, oldName)){toast(tr('tag.exists'),'err');return;}
    for(const a of S.arts){
      if((a.tags||[]).some(t=>tagKeysMatch(t,oldName))){
        a.tags=a.tags.map(t=>tagKeysMatch(t,oldName)?newName:t);
        await dbPut('arts',a);
      }
    }
    try{await dbDel('tagmeta',oldName);}catch(e){}
    await dbPut('tagmeta',{name:newName,color,hidden});
    await dbPut('tags',{name:newName});
    try{await dbDel('tags',oldName);}catch(e){}
    if(S.activeTag&&tagKeysMatch(S.activeTag,oldName))S.activeTag=newName;
    if(S.tagFilter&&tagKeysMatch(S.tagFilter,oldName))S.tagFilter=newName;
    toast(tr('tag.updated'),'ok');
  }else{
    await dbPut('tagmeta',{name:newName,color,hidden});
    toast(tr('tag.updated'),'ok');
  }
  cm('mtagedit');
  await reloadData();
  const list=document.getElementById('tagmgr-list');
  if(list)list.innerHTML=_buildTagMgrRows();
  render();
}

function _buildTagMgrRows(){
  const allT=allTags(S.arts).sort((a,b)=>a.localeCompare(b));
  if(!allT.length)return`<div style="color:var(--faint);font-size:13px;letter-spacing:1px;padding:12px 0">${tr('tag.noneYet')}</div>`;
  return allT.map(t=>{
    const meta=findTagmeta(t)||{};
    const col=meta.color||'var(--dim)';
    const cnt=S.arts.filter(a=>(a.tags||[]).some(x=>tagKeysMatch(x,t))).length;
    const hideMark=meta.hidden?` · ${tr('tag.hiding')}`:'';
    return`<div class="tag-mgr-row" data-tag="${escAttr(t)}" style="display:flex;align-items:center;gap:10px;padding:7px 0;border-bottom:1px solid var(--border)">
      <div style="width:12px;height:12px;border-radius:50%;background:${col};flex-shrink:0"></div>
      <span style="flex:1;font-size:14px;letter-spacing:1px;color:${col}">${escHtml(t)}${hideMark?`<span style="color:var(--red);font-size:11px">${hideMark}</span>`:''}</span>
      <span style="font-size:11px;color:var(--faint)">${tr('count.arts',{count:cnt})}</span>
    </div>`;
  }).join('');
}

async function openManageTagsModal(){
  const paletteSwatches=TAG_PALETTE.map(c=>`<div style="width:22px;height:22px;border-radius:50%;background:${c};cursor:pointer;border:2px solid transparent;flex-shrink:0;transition:border .15s" onclick="document.getElementById('newtag-color').value='${c}';document.getElementById('newtag-preview').style.color='${c}';" onmouseover="this.style.borderColor='#fff'" onmouseout="this.style.borderColor='transparent'"></div>`).join('');
  document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mtagmgr" onclick="cm('mtagmgr',event)">
    <div class="modal" style="max-width:460px;display:flex;flex-direction:column;max-height:90vh;">
      <button class="mc" onclick="cm('mtagmgr')">×</button>
      <div class="mt">${tr('tag.manage')}</div>
      <div style="border:1px solid var(--border);padding:14px;margin-bottom:14px;flex-shrink:0;">
        <div style="font-size:11px;letter-spacing:2px;color:var(--dim);margin-bottom:10px;text-transform:uppercase">${tr('tag.new')}</div>
        <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap;">
          <input id="newtag-name" type="text" placeholder="${tr('tag.namePlaceholder')}" style="flex:1;min-width:120px;background:var(--bg3);border:1px solid var(--border);color:var(--text);padding:7px 10px;font-family:Rajdhani,sans-serif;font-size:13px;outline:none;" onkeydown="if(event.key==='Enter')createNewTag()">
          <div style="display:flex;align-items:center;gap:6px;">
            <input type="color" id="newtag-color" value="#c8a96e" style="width:34px;height:34px;border:1px solid var(--border);background:var(--bg3);cursor:pointer;padding:2px;" oninput="document.getElementById('newtag-preview').style.color=this.value">
            <span id="newtag-preview" style="font-size:13px;letter-spacing:1px;color:#c8a96e">${tr('common.preview')}</span>
          </div>
          <button class="btn bp bsm" onclick="createNewTag()">+ ${tr('common.create')}</button>
        </div>
        <div style="display:flex;flex-wrap:wrap;gap:5px;margin-top:10px;">${paletteSwatches}</div>
        <label class="field-check" style="margin-top:12px">
          <input type="checkbox" class="av-check" id="newtag-hidden">
          <span class="field-check-text">
            <span class="field-check-title">${tr('tag.hidingTitle')}</span>
            <span class="field-check-hint">${tr('tag.createHint')}</span>
          </span>
        </label>
      </div>
      <div id="tagmgr-list" style="overflow-y:auto;flex:1;min-height:0;">${_buildTagMgrRows()}</div>
      <div class="mact" style="flex-shrink:0;padding-top:12px;border-top:1px solid var(--border);margin-top:12px">
        <button class="btn bg" onclick="cm('mtagmgr')">${tr('common.close')}</button>
      </div>
    </div></div>`);
}

async function createNewTag(){
  const inp=document.getElementById('newtag-name');
  const colorInp=document.getElementById('newtag-color');
  if(!inp||!colorInp)return;
  const name=normUserTagName(inp.value);
  if(!name){toast(tr('tag.enterName'),'err');return;}
  if(tagKeyExists(name)){toast(tr('tag.exists'),'err');return;}
  const color=colorInp.value;
  const hidden=!!document.getElementById('newtag-hidden')?.checked;
  await dbPut('tagmeta',{name,color,hidden});
  await dbPut('tags',{name});
  inp.value='';
  const hid=document.getElementById('newtag-hidden');
  if(hid)hid.checked=false;
  await reloadData();
  const list=document.getElementById('tagmgr-list');
  if(list)list.innerHTML=_buildTagMgrRows();
  render();
  toast(tr('tag.created',{tag:name}),'ok');
}

async function deleteTag(tagName){
  if(!await confirmDlg(tr('confirm.deleteTag.title'),tr('confirm.deleteTag.message',{tag:tagName})))return;
  for(const a of S.arts){
    if((a.tags||[]).includes(tagName)){
      a.tags=a.tags.filter(t=>t!==tagName);
      await dbPut('arts',a);
    }
  }
  await dbDel('tagmeta',tagName);
  try{await dbDel('tags',tagName);}catch(e){}
  await reloadData();
  const list=document.getElementById('tagmgr-list');
  if(list)list.innerHTML=_buildTagMgrRows();
  render();
  toast(tr('toast.tagDeleted',{tag:tagName}),'ok');
}

function tagCtxHasGalleryFilter(){
  return['all','game','char','cat','favs'].includes(S.view)||(S.view==='tags'&&S.tagFilter);
}

// ══ LIGHTBOX ══
let lbZ=1,lbDr={on:false,sx:0,sy:0},lbTX=0,lbTY=0,lbPinch={on:false,d0:0,z0:1};
let lbList=[],lbIdx=0,lbImageAR=1.4;
let lbHintTimer;

function lbDisplayRect(){
  const lbi=document.getElementById('lbi');
  if(!lbi)return null;
  const r=lbi.getBoundingClientRect();
  const ar=lbImageAR||1.4;
  const iwih=1/ar;
  const boxW=r.width,boxH=r.height;
  let w,h;
  if(iwih>boxW/boxH){w=boxW;h=boxW/iwih;}
  else{h=boxH;w=boxH*iwih;}
  const left=r.left+(boxW-w)/2;
  const top=r.top+(boxH-h)/2;
  return{left,top,width:w,height:h,right:left+w,bottom:top+h};
}

function lbPointInImage(x,y){
  const r=lbDisplayRect();
  if(!r)return false;
  return x>=r.left&&x<=r.right&&y>=r.top&&y<=r.bottom;
}
function dedupeLabels(parts){
  const seen=new Set();
  return parts.filter(p=>{
    const k=String(p).trim().toLowerCase();
    if(!k||seen.has(k))return false;
    seen.add(k);
    return true;
  });
}

function artMetaLabels(a,g,c){
  const skip=new Set();
  if(g){skip.add(g.name.toLowerCase());skip.add(g.id.toLowerCase());}
  const tags=(a.tags||[]).filter(t=>!skip.has(t.toLowerCase()));
  return dedupeLabels([c?c.name:'',g?g.name:'',...tags]);
}
function openLB(id){
  lbList=currentArtList.map(art=>art.id);
  lbIdx=lbList.indexOf(id);if(lbIdx<0){lbList=[id];lbIdx=0;}
  showLB(id);
}
function showLB(id){
  const a=S.arts.find(x=>x.id===id);if(!a)return;
  const g=S.games.find(x=>x.id===a.gameId);const c=S.chars.find(x=>x.id===a.charId);
  const lbi=document.getElementById('lbi');
  const url=a.hasFull?artFullUrl(a.id):a.hasThumb?artThumbUrl(a.id):'';
  lbImageAR=a.aspect||1.4;
  lbi.dataset.aspect = lbImageAR;
  lbi.style.backgroundImage=url?`url("${url}")`:'';
  lbi.style.transform='';
  lbi.classList.remove('zd');
  document.getElementById('lbvp').classList.remove('zd');
  const cap=window.ArtVaultCaptions?ArtVaultCaptions.resolveArtCaption(a):null;
  document.getElementById('lbtitle').textContent=cap?cap.line1:(a.title||c?.name||tr('common.art',{id:a.id}));
  document.getElementById('lbmeta').textContent=cap?(cap.line2||''):artMetaLabels(a,g,c).join('  ·  ');
  document.getElementById('lbctr').textContent=lbList.length>1?`${lbIdx+1} / ${lbList.length}`:'';
  lbZ=1;lbTX=0;lbTY=0;
  document.getElementById('lb').classList.add('open');
  document.getElementById('lbcopy').hidden = !isHybridDesktop() || !a.hasFull;
  document.getElementById('lbprev').style.display=lbList.length>1?'flex':'none';
  document.getElementById('lbnext').style.display=lbList.length>1?'flex':'none';
  const h=document.getElementById('lbhint');
  h.classList.remove('hi');
  clearTimeout(lbHintTimer);
  lbHintTimer=setTimeout(()=>h.classList.add('hi'),2800);
}
function lbStep(d){if(!lbList.length)return;lbIdx=(lbIdx+d+lbList.length)%lbList.length;showLB(lbList[lbIdx]);}
function closeLB(){
  clearTimeout(lbHintTimer);
  lbList=[];lbIdx=0;lbDr.on=false;lbPinch.on=false;lbSwX=null;
  document.getElementById('lb').classList.remove('open');
  document.getElementById('lbi').style.backgroundImage='';
  document.getElementById('lbvp').style.cursor='';
  lbZ=1;lbTX=0;lbTY=0;
}
function lbApply(){const lbi=document.getElementById('lbi');lbi.style.transform=`translate(${lbTX}px,${lbTY}px) scale(${lbZ})`;lbi.classList.toggle('zd',lbZ>1);document.getElementById('lbvp').classList.toggle('zd',lbZ>1);}
function lbClickZoom(e){
  if(!lbPointInImage(e.clientX,e.clientY))return;
  if(lbZ>1){lbZ=1;lbTX=0;lbTY=0;}
  else{const lbi=document.getElementById('lbi');const r=lbi.getBoundingClientRect();const cx=(e.clientX-r.left)/r.width-.5;const cy=(e.clientY-r.top)/r.height-.5;lbZ=2.8;lbTX=-cx*r.width*(lbZ-1);lbTY=-cy*r.height*(lbZ-1);}
  lbApply();
}
document.getElementById('lb').addEventListener('wheel',e=>{if(!document.getElementById('lb').classList.contains('open'))return;if(!lbPointInImage(e.clientX,e.clientY))return;e.preventDefault();lbZ=Math.min(6,Math.max(1,lbZ+(e.deltaY<0?.2:-.2)));if(lbZ===1){lbTX=0;lbTY=0;}lbApply();},{passive:false});
const lbvp=document.getElementById('lbvp');
lbvp.addEventListener('mousemove',e=>{
  if(!document.getElementById('lb').classList.contains('open'))return;
  if(lbZ>1)return;
  lbvp.style.cursor=lbPointInImage(e.clientX,e.clientY)?'zoom-in':'default';
});
lbvp.addEventListener('mousedown',e=>{if(lbZ<=1)return;lbDr={on:true,sx:e.clientX-lbTX,sy:e.clientY-lbTY};lbvp.style.cursor='grabbing';});
window.addEventListener('mousemove',e=>{if(!lbDr.on)return;lbTX=e.clientX-lbDr.sx;lbTY=e.clientY-lbDr.sy;lbApply();});
window.addEventListener('mouseup',()=>{lbDr.on=false;lbvp.style.cursor='';});
lbvp.addEventListener('touchstart',e=>{if(e.touches.length===2){lbPinch={on:true,d0:Math.hypot(e.touches[0].clientX-e.touches[1].clientX,e.touches[0].clientY-e.touches[1].clientY),z0:lbZ};e.preventDefault();}},{passive:false});
lbvp.addEventListener('touchmove',e=>{if(lbPinch.on&&e.touches.length===2){const d=Math.hypot(e.touches[0].clientX-e.touches[1].clientX,e.touches[0].clientY-e.touches[1].clientY);lbZ=Math.min(6,Math.max(1,lbPinch.z0*(d/lbPinch.d0)));lbApply();e.preventDefault();}},{passive:false});
lbvp.addEventListener('touchend',()=>{lbPinch.on=false;});
let lbSwX=null;
document.getElementById('lbcopy').addEventListener('click',()=>copyArt(lbList[lbIdx]));
lbvp.addEventListener('touchstart',e=>{if(e.touches.length===1)lbSwX=e.touches[0].clientX;},{passive:true});
lbvp.addEventListener('touchend',e=>{if(lbSwX!==null&&lbZ<=1&&e.changedTouches.length===1){const dx=e.changedTouches[0].clientX-lbSwX;if(Math.abs(dx)>50)lbStep(dx<0?1:-1);}lbSwX=null;});
document.addEventListener('keydown',e=>{
  const open=document.getElementById('lb').classList.contains('open');
  if(e.key==='Escape')closeLB();
  if(!open && e.altKey && (e.key==='ArrowLeft' || e.code==='ArrowLeft')){
    const t=e.target;
    const tag=(t&&t.tagName||'').toLowerCase();
    if(tag!=='input'&&tag!=='textarea'&&!(t&&t.isContentEditable)){
      e.preventDefault();
      goBack();
    }
  }
  if(!open)return;
  if(e.ctrlKey && !e.altKey && !e.shiftKey && !e.repeat && e.code==='KeyC' &&
     !document.getElementById('lbcopy').hidden && !window.getSelection()?.toString()){
    e.preventDefault();
    copyArt(lbList[lbIdx]);
  }
  if(e.key==='ArrowLeft')lbStep(-1);if(e.key==='ArrowRight')lbStep(1);
  if(e.key==='+'||e.key==='='){lbZ=Math.min(6,lbZ+.3);lbApply();}
  if(e.key==='-'){lbZ=Math.max(1,lbZ-.3);if(lbZ===1){lbTX=0;lbTY=0;}lbApply();}
});

// ══ ADD ART ══
let pFiles=[],tState=[],selCats=[],folderBatches=[];
function openAddModal(){
  if(document.getElementById('madd') || window.__hybridSwitchLock)return;
  pFiles=[];tState=[];selCats=[];folderBatches=[];
  const preGame=S.gameId||'';const preChar=S.charId||'';
  const go=S.games.map(g=>`<option value="${escAttr(g.id)}"${g.id===preGame?' selected':''}>${escHtml(g.id)} — ${escHtml(g.name)}</option>`).join('');
  const preChars=S.chars.filter(c=>c.gameId===preGame);
  const co=preChars.map(c=>`<option value="${c.id}"${c.id==preChar?' selected':''}>${escHtml(c.name)}</option>`).join('');
  const catsChips=S.cats.length?`<div class="field"><label>${tr('nav.folders')}</label><div class="cat-chips" id="cchips">${S.cats.map(c=>`<button class="cat-chip${(S.catId===c.id)?` on`:''}" data-cid="${c.id}" onclick="toggleSelCat(${c.id},this)">${escHtml(c.name)}</button>`).join('')}</div></div>`:'';
  if(S.catId)selCats=[S.catId];
  document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="madd" onclick="closeAddModal(event)">
  <div class="modal"><button class="mc" onclick="closeAddModal()">×</button>
  <div class="mt">${tr('art.add')}</div>
  <div id="dz-folder" ondragover="event.preventDefault();this.classList.add('ov')" ondragleave="this.classList.remove('ov')" ondrop="hdropFolder(event)" onclick="document.getElementById('fi-folder').click()">
    <span style="font-size:18px">📁</span> ${tr('art.dropFolders')}
    <div style="font-size:10px;color:color-mix(in srgb, var(--accent) 50%, transparent);margin-top:4px;letter-spacing:1px">${tr('art.folderCharacter')}</div>
  </div>
  <input type="file" id="fi-folder" webkitdirectory multiple accept="image/*" style="display:none" onchange="hFolderInput(event)">
  <div id="folder-batches"></div>
  <div id="dz" onclick="document.getElementById('fi').click()" ondragover="event.preventDefault();this.classList.add('ov')" ondragleave="this.classList.remove('ov')" ondrop="hdrop(event)">
    <div style="font-size:26px;opacity:.5;margin-bottom:8px">⬇</div>
    <div>${tr('art.dropFiles')}</div>
    <div style="font-size:11px;color:var(--dim);margin-top:4px">JPG · PNG · WEBP · GIF · Ctrl+V</div>
  </div>
  <input type="file" id="fi" multiple accept="image/*" style="display:none" onchange="hfi(event)">
  <div id="pvw"></div>
  <div class="field"><label>${tr('art.url')}</label>
    <div id="urlrow"><input id="urli" type="text" placeholder="https://..."><button id="urlgo" onclick="loadUrl()">${tr('common.loading')}</button></div>
    <div id="urlst"></div>
  </div>
  <div class="frow">
    <div class="field"><label>${tr('forms.game')}</label><select id="ag" onchange="updCS()">${`<option value="">${tr('common.noGame')}</option>`+go}</select></div>
    <div class="field"><label>${tr('forms.character')} <span style="color:var(--faint);font-size:10px">(${tr('common.create')})</span></label>
      <select id="achar" onchange="hcsc()"><option value="">${tr('common.noCharacter')}</option>${co}<option value="__new__">${tr('common.createNew')}</option></select>
      <div class="icr" id="nic"><input id="nin" type="text" placeholder="${tr('forms.placeholderName')}"><button class="btn bp bsm" onclick="createCI()">OK</button><button class="btn bg bsm" onclick="cancelCI()">✕</button></div>
    </div>
  </div>
  ${catsChips}
  <div class="field"><label>${tr('forms.tags')} (Enter)</label>
    <div class="tiw" id="tw" onclick="document.getElementById('ti').focus()"><input class="ti" id="ti" placeholder="${tr('art.tagPlaceholder')}" onkeydown="tkd(event)"></div>
  </div>
  <div class="mact"><button class="btn bg" onclick="closeAddModal()">${tr('common.cancel')}</button><button class="btn bp" onclick="saveArts()">${tr('common.save')}</button></div>
  </div></div>`);
}

function toggleSelCat(id,el){
  if(selCats.includes(id)){selCats=selCats.filter(x=>x!==id);el.classList.remove('on');}
  else{selCats.push(id);el.classList.add('on');}
}
function updCS(){
  const gid=document.getElementById('ag').value;const sel=document.getElementById('achar');if(!sel)return;
  const ch=S.chars.filter(c=>c.gameId===gid);
  sel.innerHTML=`<option value="">${tr('forms.noCharacter')}</option>`+ch.map(c=>`<option value="${c.id}">${escHtml(c.name)}</option>`).join('')+`<option value="__new__">✦ Создать...</option>`;
}
function hcsc(){const v=document.getElementById('achar').value;const ic=document.getElementById('nic');if(ic)ic.classList.toggle('vis',v==='__new__');}
async function createCI(){
  const n=document.getElementById('nin').value.trim();const gid=document.getElementById('ag').value;
  if(!n||!gid){toast(!n?tr('toast.enterName'):tr('toast.selectGame'),'err');return;}
  const existC=S.chars.filter(c=>c.gameId===gid);
  const nid=await dbPut('chars',{gameId:gid,name:n,coverId:null,sort:existC.length});
  await reloadData();updCS();document.getElementById('achar').value=nid;
  document.getElementById('nic').classList.remove('vis');toast(tr('character.created'),'ok');
}
function cancelCI(){document.getElementById('nic').classList.remove('vis');document.getElementById('achar').value='';}

// Tags in add modal
function tkd(e){if(e.key==='Enter'||e.key===','){e.preventDefault();const v=e.target.value.trim().toLowerCase().replace(/,/g,'');if(v&&!tState.includes(v)){tState.push(v);rTags();}e.target.value='';}}
function rTags(){const w=document.getElementById('tw');if(!w)return;w.innerHTML=tState.map((t,i)=>`<span class="tchip">${t}<span class="tdel" onclick="rt(${i})">×</span></span>`).join('')+`<input class="ti" id="ti" placeholder="${tr('forms.tagPlaceholder')}" onkeydown="tkd(event)">`;}
function rt(i){tState.splice(i,1);rTags();}

function hdrop(e){e.preventDefault();document.getElementById('dz').classList.remove('ov');addF([...e.dataTransfer.files].filter(f=>f.type.startsWith('image/')));}
function hfi(e){addF([...e.target.files]);e.target.value='';}
function addF(files){
  for(const file of files)
    pFiles.push({file,name:file.name||tr('art.clipboardName'),preview:URL.createObjectURL(file)});
  updPvw();
}
function updPvw(){const w=document.getElementById('pvw');if(!w)return;w.innerHTML=pFiles.map((f,i)=>`<div class="ptw"><img class="pt" loading="lazy" decoding="async" src="${f.preview}"><div class="pdel" onclick="rp(${i})">×</div></div>`).join('');}
function rp(i){
  const [removed]=pFiles.splice(i,1);
  if(removed) URL.revokeObjectURL(removed.preview);
  updPvw();
}

function closeAddModal(event){
  if(event && event.target!==event.currentTarget) return;
  for(const item of pFiles) URL.revokeObjectURL(item.preview);
  pFiles=[];tState=[];selCats=[];folderBatches=[];
  cm('madd');
}

function importClipboardImages(event){
  const target=event.target;
  if(event.defaultPrevented || window.__hybridSwitchLock || target?.isContentEditable ||
     target?.closest?.('input, textarea, select') || document.querySelector('#lb.open, .mbg:not(#madd)')) return;

  const files=Array.from(event.clipboardData?.files || []).filter(file=>file.type.startsWith('image/'));
  if(!files.length) return;
  event.preventDefault();
  openAddModal();
  addF(files);
}
async function loadUrl(){
  const url=document.getElementById('urli').value.trim();const st=document.getElementById('urlst');if(!url)return;
  const destination=pFiles;
  st.style.color='var(--dim)';st.textContent=tr('art.loadingUrl');
  try{
    const resp=await fetch('/api/proxy-image?url='+encodeURIComponent(url));
    if(!resp.ok){
      const err=await resp.json().catch(()=>({}));
      throw new Error(err.error||('HTTP '+resp.status));
    }
    const blob=await resp.blob();
    if(!blob.type.startsWith('image/'))throw new Error(tr('art.notImage'));
    if(destination!==pFiles)return;
    addF([new File([blob],new URL(url).pathname.split('/').pop()||'image',{type:blob.type})]);
    st.style.color='var(--green)';st.textContent=tr('art.ready');document.getElementById('urli').value='';
  }catch(err){
    if(destination===pFiles){st.style.color='var(--red)';st.textContent='✕ '+err.message;}
  }
}

// ══ FOLDER HANDLING ══
function hdropFolder(e){
  e.preventDefault();document.getElementById('dz-folder').classList.remove('ov');
  const items=[...e.dataTransfer.items];let hadFolder=false;
  items.forEach(item=>{const entry=item.webkitGetAsEntry&&item.webkitGetAsEntry();if(entry&&entry.isDirectory){hadFolder=true;readFolderEntry(entry);}});
  if(!hadFolder){const files=[...e.dataTransfer.files].filter(f=>f.type.startsWith('image/'));if(files.length)addF(files);}
}
function hFolderInput(e){
  const files=[...e.target.files].filter(f=>f.type.startsWith('image/'));if(!files.length)return;
  const groups={};
  files.forEach(f=>{const parts=f.webkitRelativePath?f.webkitRelativePath.split('/'):[f.name];const folder=parts.length>1?parts[0]:tr('folder.unnamed');if(!groups[folder])groups[folder]=[];groups[folder].push(f);});
  Object.entries(groups).forEach(([name,imgs])=>addFolderBatch(name,imgs));e.target.value='';
}
async function readFolderEntry(dirEntry){
  const destination=pFiles;
  const files=await collectFolderFiles(dirEntry);
  if(destination===pFiles && files.length)addFolderBatch(dirEntry.name,files);
}
function addFolderBatch(name,imgs){folderBatches.push({name,imgs,id:Date.now()+Math.random()});renderFolderBatches();}
function removeFolderBatch(id){folderBatches=folderBatches.filter(b=>b.id!==id);renderFolderBatches();}
function renderFolderBatches(){
  const el=document.getElementById('folder-batches');if(!el)return;
  el.innerHTML=folderBatches.map(b=>`<div class="folder-batch"><span style="font-size:16px">📁</span><span class="folder-batch-name">${escHtml(b.name)}</span><span class="folder-batch-count">${b.imgs.length} арт${b.imgs.length===1?'':'ов'}</span><span class="folder-batch-remove" onclick="removeFolderBatch(${b.id})">✕</span></div>`).join('');
}

// ══ SAVE ARTS (with thumbnail generation) ══
function buildAutoTags(gid, charId, extraTags){
  const tags=new Set(extraTags||[]);
  if(gid){
    const g=S.games.find(x=>x.id===gid);
    if(g){const tag=resolveGameTag(g);if(tag)tags.add(tag);}
  }
  return[...tags];
}

function gameTagColor(g){
  const tagName=g?resolveGameTag(g):null;
  if(tagName&&S.tagmeta[tagName]?.color)return S.tagmeta[tagName].color;
  if(g?.color&&String(g.color).startsWith('#'))return g.color;
  return TAG_PALETTE[0];
}

async function syncGameTag(g,generation=getProfileGeneration()){
  if(!g?.name)return;
  const tagName=resolveGameTag(g);
  const color=gameTagColor(g);
  await dbPut('tagmeta',{name:tagName,color},generation);
  try{await dbPut('tags',{name:tagName},generation);}catch(e){}
}

function collectFolderFiles(dirEntry){
  return new Promise(resolve=>{
    const allFiles=[];
    function readDir(entry){
      return new Promise(res=>{
        const reader=entry.createReader();
        const collected=[];
        function readBatch(){
          reader.readEntries(async entries=>{
            if(!entries.length){
              for(const e of collected){
                if(e.isFile){
                  await new Promise(r2=>{e.file(f=>{allFiles.push(f);r2();},()=>r2());});
                }else if(e.isDirectory){
                  await readDir(e);
                }
              }
              res();
              return;
            }
            collected.push(...entries);
            readBatch();
          },()=>res());
        }
        readBatch();
      });
    }
    readDir(dirEntry).then(()=>resolve(allFiles.filter(f=>f.type&&f.type.startsWith('image/'))));
  });
}

async function importFolderBatch(folderName,files,gameId,fixedCharId,generation){
  if(!files.length || generation!==getProfileGeneration())return 0;
  await reloadData();
  if(generation!==getProfileGeneration())return 0;
  let cid=fixedCharId;
  if(gameId&&cid==null){
    let char=S.chars.find(c=>c.gameId===gameId&&c.name.toLowerCase()===folderName.toLowerCase());
    if(!char){
      const existC=S.chars.filter(c=>c.gameId===gameId);
      cid=await dbPut('chars',{gameId,name:folderName,coverId:null,sort:existC.length},generation);
    }else cid=char.id;
  }
  const g=gameId?S.games.find(x=>x.id===gameId):null;
  if(g)await syncGameTag(g,generation);
  let n=0;
  for(const file of files){
    if(generation!==getProfileGeneration())break;
    const tags=buildAutoTags(gameId,cid,[]);
    await uploadArtRecord({file,title:file.name,gameId,charId:cid,tags},generation);
    n++;
  }
  return n;
}

function isSupportedArtFile(f){
  if(!f)return false;
  const t=(f.type||'').toLowerCase();
  if(t==='image/jpeg'||t==='image/jpg'||t==='image/png'||t==='image/webp'||t==='image/gif')return true;
  const n=(f.name||'').toLowerCase();
  return /\.(jpe?g|png|webp|gif)$/.test(n);
}

function dtHasExternalFiles(dt){
  if(!dt||!dt.types)return false;
  return [...dt.types].includes('Files');
}

function showAllDropOverlay(show){
  const ov=document.getElementById('all-drop-overlay');
  if(!ov)return;
  if(show&&S.view==='all'){
    ov.hidden=false;
    ov.setAttribute('aria-hidden','false');
    const label=ov.querySelector('[data-i18n="drop.allArts"]');
    if(label)label.textContent=tr('drop.allArts');
  }else{
    ov.hidden=true;
    ov.setAttribute('aria-hidden','true');
  }
}

function bindAllArtsExternalDrop(){
  let dragDepth=0;
  const shell=document.getElementById('content-shell')||document.getElementById('content');
  if(!shell||shell._allDropBound)return;
  shell._allDropBound=true;
  const onEnter=e=>{
    if(S.view!=='all'||isDragSortActive()||!dtHasExternalFiles(e.dataTransfer))return;
    e.preventDefault();
    dragDepth++;
    showAllDropOverlay(true);
  };
  const onOver=e=>{
    if(S.view!=='all'||isDragSortActive()||!dtHasExternalFiles(e.dataTransfer))return;
    e.preventDefault();
    e.dataTransfer.dropEffect='copy';
    showAllDropOverlay(true);
  };
  const onLeave=e=>{
    if(S.view!=='all')return;
    dragDepth=Math.max(0,dragDepth-1);
    if(dragDepth===0)showAllDropOverlay(false);
  };
  const onDrop=e=>{
    dragDepth=0;
    showAllDropOverlay(false);
    if(S.view!=='all'||isDragSortActive()||!dtHasExternalFiles(e.dataTransfer))return;
    e.preventDefault();
    e.stopPropagation();
    let el=document.querySelector('.drop-all-arts');
    if(!el){
      el=document.createElement('div');
      el.dataset.drop='all-arts';
    }
    handlePageDrop(e,el);
  };
  // Prefer binding on content-shell so topbar is never covered
  shell.addEventListener('dragenter',onEnter);
  shell.addEventListener('dragover',onOver);
  shell.addEventListener('dragleave',onLeave);
  shell.addEventListener('drop',onDrop);
  window.addEventListener('dragend',()=>{dragDepth=0;showAllDropOverlay(false);});
  window.addEventListener('blur',()=>{dragDepth=0;showAllDropOverlay(false);});
}

async function quickImportFiles(files,ctx,generation){
  const gameId=ctx.gameId||null;
  const charId=ctx.charId||null;
  if(!files.length)return {imported:0,skipped:0,errors:0};
  const g=gameId?S.games.find(x=>x.id===gameId):null;
  if(g)await syncGameTag(g,generation);
  let imported=0,skipped=0,errors=0;
  for(const f of files){
    if(generation!==getProfileGeneration())break;
    if(!isSupportedArtFile(f)){skipped++;continue;}
    try{
      const tags=buildAutoTags(gameId,charId,[]);
      await uploadArtRecord({file:f,title:f.name,gameId,charId,tags},generation);
      imported++;
    }catch{
      errors++;
    }
  }
  return {imported,skipped,errors};
}

async function handlePageDrop(e,el){
  if(isDragSortActive())return;
  const generation=getProfileGeneration();
  e.preventDefault();e.stopPropagation();
  showAllDropOverlay(false);
  el.classList.remove('drop-over');
  const kind=el.dataset.drop;
  const gameId=kind==='all-arts'?null:(el.dataset.gameid||S.gameId||null);
  const charId=kind==='all-arts'?null:(el.dataset.charid?Number(el.dataset.charid):S.charId||null);
  const items=[...e.dataTransfer.items];
  const folderEntries=[];
  for(const item of items){
    const entry=item.webkitGetAsEntry?.();
    if(entry?.isDirectory)folderEntries.push(entry);
  }
  const allFiles=[...e.dataTransfer.files];
  let files=allFiles.filter(isSupportedArtFile);
  let skipped=allFiles.length-files.length;
  if(kind==='all-arts'&&folderEntries.length){
    for(const entry of folderEntries){
      const imgFiles=await collectFolderFiles(entry);
      const ok=imgFiles.filter(isSupportedArtFile);
      skipped+=imgFiles.length-ok.length;
      files=files.concat(ok);
    }
  }
  if(generation!==getProfileGeneration())return;
  if(!folderEntries.length&&!files.length&&!skipped)return;
  if(kind==='all-arts'&&!files.length){
    toast(tr('toast.importSummary',{imported:0,skipped,errors:0}),'err');
    return;
  }
  ld(true);
  try{
    let imported=0,errors=0;
    if(kind==='all-arts'){
      const r=await quickImportFiles(files,{gameId:null,charId:null},generation);
      imported=r.imported;skipped+=r.skipped;errors+=r.errors;
    }else if(folderEntries.length){
      let total=0;
      for(const entry of folderEntries){
        if(generation!==getProfileGeneration())return;
        const imgFiles=await collectFolderFiles(entry);
        if(!imgFiles.length)continue;
        if(kind==='arts'&&charId){
          total+=await importFolderBatch(entry.name,imgFiles,gameId,charId,generation);
        }else if(kind==='chars'&&gameId){
          total+=await importFolderBatch(entry.name,imgFiles,gameId,null,generation);
        }else if(kind==='arts'&&gameId){
          total+=await importFolderBatch(entry.name,imgFiles,gameId,null,generation);
        }
      }
      imported=total;
    }else if(kind==='chars'&&gameId){
      for(const f of files){
        const charName=f.name.replace(/\.[^.]+$/,'').trim()||'Без имени';
        imported+=await importFolderBatch(charName,[f],gameId,null,generation);
      }
    }else{
      const r=await quickImportFiles(files,{gameId,charId},generation);
      imported=r.imported;skipped+=r.skipped;errors+=r.errors;
    }
    if(generation!==getProfileGeneration())return;
    await reloadData();render();
    toast(tr('toast.importSummary',{imported,skipped,errors}), errors?'err':(imported?'ok':''));
  }catch(err){
    toast(tr('toast.error',{message:err?.message||String(err)}),'err');
  }finally{ld(false);showAllDropOverlay(false);}
}

function bindDropTargets(root){
  root.querySelectorAll('.drop-target').forEach(el=>{
    if(el._dropBound)return;
    el._dropBound=true;
    el.addEventListener('dragover',e=>{
      if(isDragSortActive()){
        e.preventDefault();
        return;
      }
      if(!dtHasExternalFiles(e.dataTransfer))return;
      e.preventDefault();e.stopPropagation();el.classList.add('drop-over');
      if(el.classList.contains('drop-all-arts'))showAllDropOverlay(true);
    });
    el.addEventListener('dragleave',e=>{
      if(!el.contains(e.relatedTarget)){
        el.classList.remove('drop-over');
        if(el.classList.contains('drop-all-arts'))showAllDropOverlay(false);
      }
    });
    el.addEventListener('drop',e=>{
      if(isDragSortActive())return;
      if(!dtHasExternalFiles(e.dataTransfer))return;
      handlePageDrop(e,el);
    });
  });
}

async function saveArts(){
  if(!pFiles.length&&!folderBatches.length){toast(tr('art.noFile'),'err');return;}
  const gid=document.getElementById('ag').value||null;
  const cr=document.getElementById('achar').value;
  const cid=(cr&&cr!=='__new__')?Number(cr):null;
  const files=pFiles, batches=folderBatches, tags=tState, cats=selCats;
  const generation=getProfileGeneration();
  closeAddModal();ld(true);
  let totalAdded=0;
  try{
    const g=gid?S.games.find(x=>x.id===gid):null;
    if(g)await syncGameTag(g,generation);
    const upload=async (file,title,charId)=>{
      await uploadArtRecord({file,title,gameId:gid,charId,cats,tags:buildAutoTags(gid,charId,tags)},generation);
      totalAdded++;
    };
    for(const item of files) await upload(item.file,item.name,cid);
    for(const batch of batches){
      if(generation!==getProfileGeneration())return;
      const chars=S.chars.filter(c=>c.gameId===gid);
      const existing=chars.find(c=>c.name.toLowerCase()===batch.name.toLowerCase());
      const charId=gid?(existing?.id ?? await dbPut('chars',{gameId:gid,name:batch.name,coverId:null,sort:chars.length},generation)):null;
      if(gid && !existing)await reloadData();
      for(const file of batch.imgs)await upload(file,file.name,charId);
    }
    const charsTxt=batches.length?` · ${tr('count.characters',{count:batches.length})}`:'';
    toast(tr('toast.addedArts',{arts:tp('art',totalAdded)})+charsTxt,'ok');
  }catch(error){
    toast(tr('toast.error',{message:error.message}),'err');
  }finally{
    ld(false);
    if(generation===getProfileGeneration()){
      await reloadData();
      render();
    }
  }
}

// ══ DRAG REORDER (see drag-sort.js) ══
async function persistCharIdsOrder(ids) {
  let changed = false;
  for (let i = 0; i < ids.length; i++) {
    const cid = Number(ids[i]);
    const c = S.chars.find(x => x.id === cid);
    if (c && (c.sort ?? 999) !== i) {
      await apiJson('PATCH', `/api/chars/${c.id}`, { sort: i });
      c.sort = i;
      changed = true;
    }
  }
  if (changed) {
    S.charSort = 'manual';
    saveNavState();
    await reloadData();
  }
}

async function persistGameIdsOrder(ids) {
  let changed = false;
  for (let i = 0; i < ids.length; i++) {
    const g = S.games.find(x => x.id === ids[i]);
    if (g && (g.sort ?? 999) !== i) {
      g.sort = i;
      await dbPut('games', g);
      changed = true;
    }
  }
  if (changed) await reloadData();
}

function bindSortableGrids(root) {
  root.querySelectorAll('.sortable-grid[data-sort="game"]').forEach(grid => {
    if (grid._dgsInit) return;
    grid._dgsInit = true;
    initDragSort(grid, {
      itemSelector: '.tile[data-gameid]',
      onCommit: persistGameIdsOrder,
    });
  });
  root.querySelectorAll('.sortable-grid[data-sort="char"]').forEach(grid => {
    if (grid._dgsInit) return;
    grid._dgsInit = true;
    initDragSort(grid, {
      itemSelector: '.chwrap[data-chid]',
      onCommit: persistCharIdsOrder,
    });
  });
}

function sortDragStart() {}
function sortDragOver() {}
function sortDragDrop() {}
function sortDragEnd() {}
function chDragStart() {}
function chDragOver() {}
function chDragEnd() {}
async function chDrop() {}
function gameDragStart() {}
function gameDragOver() {}
function gameDragEnd() {}
async function gameDrop() {}

// ══ EDIT ART ══
let eTags=[],eSelCats=[];
function editTagChipsHTML(){
  const allT=allTags(S.arts).sort((a,b)=>a.localeCompare(b,'ru'));
  if(!allT.length)return`<span class="cat-chip-empty">${tr('tag.noneInCollection')}</span>`;
  return allT.map(t=>{
    const on=eTags.some(x=>tagKeysMatch(x,t));
    const meta=findTagmeta(t)||{};
    const col=meta.color||'var(--dim)';
    return`<button type="button" class="cat-chip${on?' on':''}" style="border-color:${col}44;color:${col}" data-tag="${escAttr(t)}" onclick="toggleETag('${escJs(t)}',this)">${escHtml(t)}</button>`;
  }).join('');
}
function openEdit(id){
  const a=S.arts.find(x=>x.id===id);if(!a)return;
  eTags=[...(a.tags||[])];eSelCats=[...(a.cats||[])];
  const go=S.games.map(g=>`<option value="${escAttr(g.id)}"${a.gameId===g.id?' selected':''}>${escHtml(g.id)} — ${escHtml(g.name)}</option>`).join('');
  const co=S.chars.filter(c=>c.gameId===a.gameId).map(c=>`<option value="${c.id}"${a.charId===c.id?' selected':''}>${escHtml(c.name)}</option>`).join('');
  const catsChips=S.cats.length?`<div class="field"><label>${tr('nav.folders')}</label><div class="cat-chips">${S.cats.map(c=>`<button class="cat-chip${eSelCats.includes(c.id)?' on':''}" data-cid="${c.id}" onclick="toggleESelCat(${c.id},this)">${escHtml(c.name)}</button>`).join('')}</div></div>`:'';
  const previewSrc=(a.hasThumb||a.hasFull)?artThumbUrl(a.id):'';
  document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="medit" onclick="cm('medit',event)">
  <div class="modal"><button class="mc" onclick="cm('medit')">×</button>
  <div class="mt">${tr('common.edit')}</div>
  <div style="margin-bottom:14px;border:1px solid var(--border);overflow:hidden;max-height:200px;display:flex;align-items:center;justify-content:center;background:var(--bg3)"><img src="${previewSrc}" style="max-width:100%;max-height:200px;object-fit:contain;display:block"></div>
  <div class="field"><label>${tr('art.title')}</label><input id="etitle" type="text" value="${escAttr(a.title||'')}" placeholder="${tr('art.titlePlaceholder')}" autocomplete="off"></div>
  <div class="frow">
    <div class="field"><label>${tr('forms.game')}</label><select id="eg" onchange="updECS(${id})"><option value="">— без игры —</option>${go}</select></div>
    <div class="field"><label>${tr('forms.character')}</label>
      <select id="ec" onchange="hECC()">${`<option value="">${tr('forms.noCharacter')}</option>`+co+`<option value="__new__">✦ Создать...</option>`}</select>
      <div class="icr" id="enic"><input id="enin" type="text" placeholder="${tr('forms.placeholderName')}"><button class="btn bp bsm" onclick="createECI(${id})">OK</button><button class="btn bg bsm" onclick="cancelECI()">${tr('common.cancel')}</button></div>
    </div>
  </div>
  ${catsChips}
  <div class="field"><label>${tr('nav.tags')}</label>
    <div class="cat-chips" id="etw">${editTagChipsHTML()}</div>
    <div style="font-size:11px;color:var(--faint);margin-top:6px;letter-spacing:1px">${tr('art.selectExistingTags')}</div>
  </div>
  <div class="mact"><button class="btn bd" onclick="delArt(${id},true)">${tr('common.delete')}</button><button class="btn bg" onclick="cm('medit')">${tr('common.cancel')}</button><button class="btn bp" onclick="saveEdit(${id})">${tr('common.save')}</button></div>
  </div></div>`);
}
function toggleESelCat(id,el){if(eSelCats.includes(id)){eSelCats=eSelCats.filter(x=>x!==id);el.classList.remove('on');}else{eSelCats.push(id);el.classList.add('on');}}
function toggleETag(tag,el){
  const i=eTags.findIndex(t=>tagKeysMatch(t,tag));
  if(i>=0){eTags.splice(i,1);el?.classList.remove('on');}
  else{eTags.push(tag);el?.classList.add('on');}
}
function updECS(aid){const gid=document.getElementById('eg').value;const sel=document.getElementById('ec');if(!sel)return;const ch=S.chars.filter(c=>c.gameId===gid);sel.innerHTML=`<option value="">${tr('forms.noCharacter')}</option>`+ch.map(c=>`<option value="${c.id}">${escHtml(c.name)}</option>`).join('')+`<option value="__new__">✦ Создать...</option>`;}
function hECC(){const v=document.getElementById('ec').value;const ic=document.getElementById('enic');if(ic)ic.classList.toggle('vis',v==='__new__');}
async function createECI(aid){const n=document.getElementById('enin').value.trim();const gid=document.getElementById('eg').value;if(!n||!gid){toast(!n?tr('toast.enterName'):tr('toast.selectGame'),'err');return;}const existC2=S.chars.filter(c=>c.gameId===gid);const nid=await dbPut('chars',{gameId:gid,name:n,coverId:null,sort:existC2.length});await reloadData();updECS(aid);document.getElementById('ec').value=nid;document.getElementById('enic').classList.remove('vis');toast(tr('character.created'),'ok');}
function cancelECI(){document.getElementById('enic').classList.remove('vis');document.getElementById('ec').value='';}
async function saveEdit(id){
  const a=S.arts.find(x=>x.id===id);if(!a)return;
  const gid=document.getElementById('eg').value||null;const cr=document.getElementById('ec').value;
  a.title=document.getElementById('etitle')?.value.trim()||null;
  a.gameId=gid;a.charId=(cr&&cr!=='__new__')?Number(cr):null;a.tags=eTags.slice();a.cats=[...eSelCats];
  await dbPut('arts',a);cm('medit');await reloadData();render();toast(tr('toast.saved'),'ok');
}

function renameArt(id){
  const a=S.arts.find(x=>x.id===id);if(!a)return;
  openRenameModal(tr('art.rename'),a.title||'',async n=>{
    a.title=n;
    await dbPut('arts',a);
    await reloadData();
    render();
    if(document.getElementById('lb')?.classList.contains('open'))showLB(id);
    toast(tr('art.renamed'),'ok');
  });
}

// ══ DELETE ══
async function openTrash(){
  if(document.getElementById('mtrash') || window.__hybridSwitchLock)return;
  const generation=getProfileGeneration();
  document.body.insertAdjacentHTML('beforeend',`<div id="mtrash" class="mbg" onclick="cm('mtrash',event)">
    <section class="modal trash-modal" role="dialog" aria-modal="true" aria-labelledby="trash-title">
      <button class="mc" type="button" onclick="cm('mtrash')" aria-label="${tr('common.cancel')}">×</button>
      <div id="trash-title" class="mt">${tr('trash.title')}</div>
      <div class="trash-content" aria-live="polite">${tr('common.loading')}</div>
    </section></div>`);
  const modal=document.getElementById('mtrash');
  const content=modal.querySelector('.trash-content');
  const isCurrent=()=>modal.isConnected && generation===getProfileGeneration() && !window.__hybridSwitchLock;
  let page=1, busy=true;

  async function load(requestedPage){
    if(!isCurrent())return;
    let batch=await apiJson('GET',`/api/trash?page=${requestedPage}`,undefined,generation);
    if(!isCurrent())return;
    const pages=Math.max(1,Math.ceil(batch.totalCount/batch.pageSize));
    if(batch.page>pages){
      batch=await apiJson('GET',`/api/trash?page=${pages}`,undefined,generation);
      if(!isCurrent())return;
    }
    page=batch.page;
    const rows=batch.items.map(art=>{
      const title=art.title || tr('common.art',{id:art.id});
      const thumbnail=art.hasThumb && !artHasHideTag(art) && !window.ArtVaultSpoiler?.artHasSpoiler(art);
      return `<li class="trash-row" data-art="${art.id}">
        ${thumbnail?`<img class="trash-thumb" loading="lazy" src="/api/trash/${art.id}/thumb?pv=${generation}" alt="">`:''}
        <div class="trash-details"><div>${escHtml(title)}</div>
          <small>${art.purgePending?tr('trash.pending') : escHtml(new Date(art.deletedAt).toLocaleString())}</small>
        </div>
        ${art.purgePending?'':`<button type="button" class="tbtn" data-trash-action="restore">${tr('trash.restore')}</button>`}
        <button type="button" class="tbtn trash-purge" data-trash-action="purge" data-pending="${art.purgePending?1:0}">${tr(art.purgePending?'trash.retry':'trash.purge')}</button>
      </li>`;
    }).join('');
    const buttons=pages>1?`<div class="mact">
      <button type="button" class="tbtn" data-trash-action="previous"${page<=1?' disabled':''}>${tr('trash.previous')}</button>
      <span>${page} / ${pages}</span>
      <button type="button" class="tbtn" data-trash-action="next"${page>=pages?' disabled':''}>${tr('trash.next')}</button>
    </div>`:'';
    content.innerHTML=rows?`<ul class="trash-list">${rows}</ul>${buttons}`:empt(tr('trash.empty'),tr('trash.emptyHint'));
  }

  modal.addEventListener('click',async event=>{
    const button=event.target.closest('[data-trash-action]');
    const action=button?.dataset.trashAction;
    if(!action || busy || !isCurrent())return;
    busy=true;
    try{
      if(action==='previous' || action==='next'){
        await load(page+(action==='previous'?-1:1));
        return;
      }
      const id=Number(event.target.closest('[data-art]').dataset.art);
      if(action==='purge'){
        if(button.dataset.pending!=='1' && (!await confirmDlg(tr('trash.purgeTitle'),tr('trash.purgeMessage'),
          {okLabel:tr('trash.purge'),danger:true}) || !isCurrent()))return;
        await apiJson('DELETE',`/api/trash/${id}`,undefined,generation);
      }else{
        await apiJson('POST',`/api/trash/${id}/restore`,undefined,generation);
        if(generation===getProfileGeneration()){
          await reloadData();
          render();
        }
      }
      if(isCurrent())toast(tr(action==='purge'?'toast.deleted':'trash.restored'),'ok');
      await load(page);
    }catch(error){
      if(isCurrent()){
        const message=error.message==='media_delete_pending'?tr('trash.fileLocked'):error.message;
        toast(tr('toast.error',{message}),'err');
        if(action==='purge')await load(page).catch(()=>{});
      }
    }finally{busy=false;}
  });

  try{await load(1);}
  catch(error){
    if(isCurrent())content.textContent=tr('toast.error',{message:error.message});
  }finally{busy=false;}
}

async function delArt(id,fromEdit=false){
  if(!await confirmDlg(tr('confirm.deleteArt.title'),tr('confirm.deleteArt.message')))return;
  if(fromEdit)cm('medit');
  await dbDel('arts',id);await reloadData();render();toast(tr('trash.moved'));
}
async function delChar(id){
  const c=S.chars.find(x=>x.id===id);
  const n=S.arts.filter(a=>a.charId===id).length;
  const msg=n
    ?tr('confirm.deleteCharacter.messageArts',{name:c?.name||('#'+id),arts:tp('art',n)})
    :tr('confirm.deleteCharacter.message');
  if(!await confirmDlg(tr('confirm.deleteCharacter.title'),msg,{okLabel:tr('common.delete')}))return;
  ld(true);
  try{
    await dbDel('chars',id);
    if(S.charId===id){S.view='game';S.charId=null;}
    await reloadData();render();toast(tr('toast.deleted'));
  }catch(e){toast(e.message||tr('common.error'),'err');}
  finally{ld(false);}
}
async function delGame(id){
  const ac=S.arts.filter(a=>a.gameId===id).length,cc=S.chars.filter(c=>c.gameId===id).length;
  if(ac>0||cc>0){
    if(!await confirmDlg(tr('confirm.deleteGame.title'),tr('confirm.deleteGame.message',{id,characters:tp('character',cc),arts:tp('art',ac)})))return;
  }else if(!await confirmDlg(tr('confirm.deleteGame.title'),tr('confirm.deleteGame.emptyMessage',{id})))return;
  try{
    await dbDel('games',id);
    if(S.gameId===id){S.view='games';S.gameId=null;S.charId=null;}
    await reloadData();render();toast(tr('game.deleted'));
  }catch(e){toast(e.message||tr('common.error'),'err');}
}
async function delCat(id){
  if(!await confirmDlg(tr('confirm.deleteFolder.title'),tr('confirm.deleteFolder.message'),{okLabel:tr('common.delete')}))return;
  ld(true);
  try{
    await dbDel('cats',id);
    if(S.catId===id){S.view='cats';S.catId=null;}
    await reloadData();render();toast(tr('folder.deleted'));
  }catch(e){toast(e.message||tr('common.error'),'err');}
  finally{ld(false);}
}
async function deleteSelectedArts(){
  const ids=[...bSelIds];
  if(!ids.length){toast(tr('bulk.noArtsSelected'),'err');return;}
  if(!await confirmDlg(
    tr('confirm.deleteSelected.title'),
    tr('confirm.deleteSelected.message',{arts:tp('art',ids.length)}),
    {okLabel:tr('common.delete')}
  ))return;
  ld(true);
  try{
    let ok=0,fail=0;
    for(const id of ids){
      try{await dbDel('arts',id);ok++;}
      catch{fail++;}
    }
    bSelIds.clear();selIds.clear();
    await reloadData();render();
    if(fail)toast(tr('bulk.deletePartial',{ok,fail}),'err');
    else toast(tr('trash.movedCount',{items:tp('art',ok)}));
  }catch(e){toast((e&&e.message)||tr('common.error'),'err');}
  finally{ld(false);}
}

async function deleteAllArts(){
  const n=S.arts.length;if(!n){toast(tr('toast.noArts'),'err');return;}
  if(!await confirmDlg(
    tr('confirm.deleteAll.title'),
    tr('confirm.deleteAll.message',{arts:tp('art',n)}),
    {okLabel:tr('common.continue'),danger:true}
  ))return;
  const phrase=tr('confirm.deleteAll.phrase');
  if(!await confirmDlg(
    tr('confirm.deleteAll.confirmTitle'),
    tr('confirm.deleteAll.confirmMessage',{arts:tp('art',n),phrase}),
    {
      okLabel:tr('common.delete'),
      confirmPhrase:phrase,
      confirmPhraseHint:tr('confirm.deleteAll.phraseHint',{phrase}),
    }
  ))return;
  ld(true);try{await apiJson('DELETE','/api/arts');await reloadData();render();toast(tr('trash.movedCount',{items:tp('art',n)}));}catch(e){toast(tr('toast.error',{message:e.message}),'err');}finally{ld(false);}
}

// ══ RENAME ══
async function renameGameTagSync(g, oldName, newName) {
  const oldTag = resolveGameTag({ ...g, name: oldName });
  const newTag = newName;
  if (oldTag && oldTag !== newTag) {
    for (const a of S.arts) {
      if ((a.tags || []).includes(oldTag)) {
        a.tags = a.tags.map(t => t === oldTag ? newTag : t);
        await dbPut('arts', a);
      }
    }
    const meta = S.tagmeta[oldTag];
    try { await dbDel('tagmeta', oldTag); } catch {}
    try { await dbDel('tags', oldTag); } catch {}
    await dbPut('tagmeta', { name: newTag, color: meta?.color || gameTagColor(g) });
    try { await dbPut('tags', { name: newTag }); } catch {}
    if (S.activeTag === oldTag) S.activeTag = newTag;
    if (S.tagFilter === oldTag) S.tagFilter = newTag;
  } else {
    await syncGameTag({ ...g, name: newName });
  }
}
function renameGame(id){
  openEditGameModal(id);
}
function renameChar(id){
  const c=S.chars.find(x=>x.id===id);if(!c)return;
  openRenameModal(tr('common.rename'), c.name, async (n) => {
    c.name=n; await dbPut('chars', c); await reloadData(); render(); toast(tr('common.renamed'),'ok');
  });
}
function renameCat(id){
  const c=S.cats.find(x=>x.id===id);if(!c)return;
  openRenameModal(tr('common.rename'), c.name, async (n) => {
    c.name=n; await dbPut('cats', c); await reloadData(); render(); toast(tr('common.renamed'),'ok');
  });
}

// ══ ADD GAME / CHAR / CAT ══
function selectGameSwatch(el){
  document.querySelectorAll('#mgame .csw').forEach(e=>e.classList.remove('on'));
  el.classList.add('on');
  window._gamePendingColor=el.dataset.color;
  const ci=document.getElementById('ngcolor');
  if(ci&&el.dataset.color.startsWith('#'))ci.value=el.dataset.color;
  const prev=document.getElementById('ngcolor-preview');
  if(prev)prev.style.color=el.dataset.color;
}

function previewGameColor(color){
  window._gamePendingColor=color;
  document.querySelectorAll('#mgame .csw').forEach(e=>e.classList.remove('on'));
  const prev=document.getElementById('ngcolor-preview');
  if(prev)prev.style.color=color;
}

function openAddGameModal(){
  const color=TAG_PALETTE[0];
  const swatches=TAG_PALETTE.map(c=>`<div class="csw${color===c?' on':''}" style="background:${c}" data-color="${c}" onclick="selectGameSwatch(this)"></div>`).join('');
  document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mgame" onclick="cm('mgame',event)"><div class="modal" style="max-width:400px"><button class="mc" onclick="cm('mgame')">×</button>
    <div class="mt">${tr('game.new')}</div>
    <div class="field"><label>${tr('forms.code')}</label><input id="ngid" type="text" placeholder="KOD" oninput="this.value=this.value.toUpperCase()"></div>
    <div class="field"><label>${tr('forms.fullName')}</label><input id="ngname" type="text" placeholder="Final Fantasy XIV"></div>
    <div class="field"><label>${tr('forms.color')}</label><div class="color-swatches">${swatches}</div>
      <div class="custom-color-row" style="margin-top:10px">
        <input type="color" id="ngcolor" value="${color}" oninput="previewGameColor(this.value)">
        <span id="ngcolor-preview" style="font-size:13px;letter-spacing:1px;color:${color}">${tr('common.preview')}</span>
      </div>
    </div>
    <div class="mact"><button class="btn bg" onclick="cm('mgame')">${tr('common.cancel')}</button><button class="btn bp" onclick="saveGame()">${tr('common.add')}</button></div>
  </div></div>`);
  window._gamePendingColor=color;
}

async function saveGame(){
  const id=document.getElementById('ngid').value.trim().toUpperCase();
  const name=document.getElementById('ngname').value.trim();
  const color=window._gamePendingColor||TAG_PALETTE[0];
  if(!id||!name){toast(tr('game.fieldsRequired'),'err');return;}
  if(S.games.find(g=>g.id===id)){toast(tr('game.codeExists'),'err');return;}
  const game={id,name,color};
  await dbPut('games',game);
  await syncGameTag(game);
  cm('mgame');
  await reloadData();
  render();
  toast(tr('game.added'),'ok');
}

function openEditGameModal(id){
  const g=S.games.find(x=>x.id===id);if(!g)return;
  window._editGameOldId=id;
  const color=g.color&&g.color.startsWith('#')?g.color:TAG_PALETTE[0];
  const swatches=TAG_PALETTE.map(c=>`<div class="csw${color===c?' on':''}" style="background:${c}" data-color="${c}" onclick="selectGameSwatch(this)"></div>`).join('');
  document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mgame" onclick="cm('mgame',event)"><div class="modal" style="max-width:400px"><button class="mc" onclick="cm('mgame')">×</button>
    <div class="mt">Редактировать игру</div>
    <div class="field"><label>${tr('forms.code')}</label><input id="egid" type="text" value="${escHtml(g.id)}" oninput="this.value=this.value.toUpperCase()"></div>
    <div class="field"><label>${tr('forms.fullName')}</label><input id="egname" type="text" value="${escHtml(g.name)}"></div>
    <div class="field"><label>${tr('forms.color')}</label><div class="color-swatches">${swatches}</div>
      <div class="custom-color-row" style="margin-top:10px">
        <input type="color" id="ngcolor" value="${color.startsWith('#')?color:TAG_PALETTE[0]}" oninput="previewGameColor(this.value)">
        <span id="ngcolor-preview" style="font-size:13px;letter-spacing:1px;color:${escHtml(g.color||color)}">${tr('common.preview')}</span>
      </div>
    </div>
    <div class="mact"><button class="btn bg" onclick="cm('mgame')">${tr('common.cancel')}</button><button class="btn bp" onclick="saveEditGame()">${tr('common.save')}</button></div>
  </div></div>`);
  window._gamePendingColor=g.color||color;
}

async function saveEditGame(){
  const oldId=window._editGameOldId;
  const g=S.games.find(x=>x.id===oldId);if(!g)return;
  const newId=document.getElementById('egid').value.trim().toUpperCase();
  const name=document.getElementById('egname').value.trim();
  const color=window._gamePendingColor||g.color||TAG_PALETTE[0];
  if(!newId||!name){toast(tr('game.fieldsRequired'),'err');return;}
  if(newId!==oldId&&S.games.some(x=>x.id===newId)){toast(tr('game.codeExists'),'err');return;}
  const oldName=g.name;
  try{
    const res=await apiJson('PATCH',`/api/games/${encodeURIComponent(oldId)}`,{newId,name,color,sort:g.sort??999});
    const savedId=res?.id||newId;
    if(S.gameId===oldId)S.gameId=savedId;
    await renameGameTagSync({...g,id:savedId,name},oldName,name);
    cm('mgame');
    await reloadData();
    render();
    toast(tr('toast.saved'),'ok');
  }catch(e){
    toast(e.message||tr('common.error'),'err');
  }
}
function openAddCharModal(gid){document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mchar" onclick="cm('mchar',event)"><div class="modal" style="max-width:360px"><button class="mc" onclick="cm('mchar')">×</button><div class="mt">${tr('character.new')}</div><div class="field"><label>${tr('forms.placeholderName')}</label><input id="ncname" type="text" placeholder="${tr('forms.placeholderName')}" autofocus></div><div class="mact"><button class="btn bg" onclick="cm('mchar')">${tr('common.cancel')}</button><button class="btn bp" onclick="saveChar('${gid}')">${tr('common.add')}</button></div></div></div>`);}
async function saveChar(gid){const n=document.getElementById('ncname').value.trim();if(!n){toast(tr('toast.enterName'),'err');return;}const existC=S.chars.filter(c=>c.gameId===gid);await dbPut('chars',{gameId:gid,name:n,coverId:null,sort:existC.length});cm('mchar');await reloadData();render();toast(tr('character.added'),'ok');}
function openAddCatModal(){document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mcat" onclick="cm('mcat',event)"><div class="modal" style="max-width:360px"><button class="mc" onclick="cm('mcat')">×</button><div class="mt">${tr('folder.new')}</div><div class="field"><label>${tr('forms.name')}</label><input id="ncatname" type="text" placeholder="${tr('folder.placeholder')}" autofocus></div><div class="mact"><button class="btn bg" onclick="cm('mcat')">${tr('common.cancel')}</button><button class="btn bp" onclick="saveCat()">${tr('common.create')}</button></div></div></div>`);}
async function saveCat(){
  const n=document.getElementById('ncatname').value.trim();
  if(!n){toast(tr('tag.enterName'),'err');return;}
  try{
    await dbPut('cats',{name:n});
    cm('mcat');await reloadData();render();toast(tr('folder.created'),'ok');
  }catch(e){toast(e?.message||tr('folder.createFailed'),'err');}
}

// ══ COVER PICKER ══
async function openCoverPicker(charId){
  const arts=S.arts.filter(a=>a.charId===charId);
  const c=S.chars.find(x=>x.id===charId);if(!arts.length){toast(tr('toast.noArts'),'err');return;}
  window._cv=c?c.coverId:null;
  const items=arts.map(a=>{
    const sel=window._cv===a.id;
    const src=artThumbUrl(a.id);
    return`<div class="copt${sel?' on':''}" id="co${a.id}" data-src="${src}" onclick="selCov(${a.id})">
      <div class="copt-ph" style="width:100%;padding-top:75%;background:var(--bg3);position:relative;">
        <span style="position:absolute;inset:0;display:flex;align-items:center;justify-content:center;color:var(--faint);font-size:18px;">◌</span>
      </div></div>`;
  }).join('');
  document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mcov" onclick="cm('mcov',event)"><div class="modal" style="max-width:580px;display:flex;flex-direction:column;max-height:88vh;"><button class="mc" onclick="cm('mcov')">×</button><div class="mt" style="flex-shrink:0">${tr('cover.title')}</div><div style="font-size:12px;letter-spacing:2px;color:var(--faint);margin-bottom:12px;flex-shrink:0">${tr('count.arts',{count:arts.length})}</div><div id="cpg" style="overflow-y:auto;flex:1;min-height:0;padding-right:4px">${items}</div><div class="mact" style="flex-shrink:0;padding-top:16px;border-top:1px solid var(--border);margin-top:16px"><button class="btn bg" onclick="cm('mcov')">${tr('common.cancel')}</button><button class="btn bp" onclick="saveCov(${charId})">${tr('common.save')}</button></div></div></div>`);
  const cpg=document.getElementById('cpg');
  const obs=new IntersectionObserver((entries)=>{entries.forEach(entry=>{if(!entry.isIntersecting)return;const el=entry.target;const src=el.dataset.src;if(!src||el.dataset.loaded)return;el.dataset.loaded='1';const img=document.createElement('img');img.src=src;img.style.cssText='width:100%;height:auto;display:block;';img.onload=()=>{const ph=el.querySelector('.copt-ph');if(ph)ph.replaceWith(img);};obs.unobserve(el);});},{root:cpg,rootMargin:'100px',threshold:0});
  cpg.querySelectorAll('.copt').forEach(el=>obs.observe(el));window._cpgObs=obs;
}
function selCov(id){document.querySelectorAll('.copt').forEach(e=>e.classList.remove('on'));const el=document.getElementById('co'+id);if(el)el.classList.add('on');window._cv=id;}
async function saveCov(cid){
  const c=S.chars.find(x=>x.id===cid);if(!c)return;
  const pick=window._cv!=null?Number(window._cv):null;
  await apiJson('PATCH',`/api/chars/${cid}`,{gameId:c.gameId,name:c.name,sort:c.sort??999,coverId:pick});
  c.coverId=pick;
  if(window._cpgObs){window._cpgObs.disconnect();window._cpgObs=null;}
  cm('mcov');await reloadData();render();toast(tr('cover.saved'),'ok');
}

// ══ EXPORT / IMPORT ══
async function exportData(){
  ld(true);
  toast(tr('export.preparing'),'');
  try{
    const a=document.createElement('a');
    a.href='/api/export';
    a.download=`artvault-${new Date().toISOString().slice(0,10)}.json`;
    a.click();
    toast(tr('export.started'),'ok');
  }finally{ld(false);}
}

function blobToDataUrl(blob){
  return new Promise((resolve,reject)=>{
    const r=new FileReader();
    r.onload=()=>resolve(r.result);
    r.onerror=()=>reject(new Error('read failed'));
    r.readAsDataURL(blob);
  });
}

async function exportArt(id){
  const a=S.arts.find(x=>x.id===id);if(!a)return;
  ld(true);
  try{
    const resp=await fetch(artFullUrl(id));
    if(!resp.ok)throw new Error(tr('export.fileFailed'));
    const blob=await resp.blob();
    const data=await blobToDataUrl(blob);
    const game=a.gameId?S.games.find(g=>g.id===a.gameId):null;
    const char=a.charId!=null?S.chars.find(c=>c.id===a.charId):null;
    const cats=(a.cats||[]).map(cid=>S.cats.find(c=>c.id===cid)).filter(Boolean);
    const tags=a.tags||[];
    const tagmeta=tags.map(t=>findTagmeta(t)).filter(Boolean).map(m=>({name:m.name,color:m.color,hidden:!!m.hidden}));
    const {hasThumb,hasFull,...meta}=a;
    void hasThumb;void hasFull;
    const payload={
      format:'artvault-full-v2',
      exportedAt:Date.now(),
      games:game?[game]:[],
      chars:char?[{id:char.id,gameId:char.gameId,name:char.name,coverId:null,sort:char.sort??0}]:[],
      cats,
      tagmeta,
      tags:tags.map(name=>({name})),
      arts:[{...meta,data,thumbnail:data}],
    };
    const json=JSON.stringify(payload);
    const url=URL.createObjectURL(new Blob([json],{type:'application/json'}));
    const link=document.createElement('a');
    const safe=(a.title||`art-${id}`).replace(/[^\wа-яёА-ЯЁ\-]+/gi,'_').slice(0,40);
    link.href=url;
    link.download=`artvault-${safe}-${id}.json`;
    link.click();
    setTimeout(()=>URL.revokeObjectURL(url),2000);
    toast(tr('export.art'),'ok');
  }catch(e){
    toast(tr('toast.error',{message:e.message||e}),'err');
  }finally{ld(false);}
}
async function importData(e){
  const file=e.target.files[0];if(!file)return;
  let data;
  try{data=JSON.parse(await file.text());}catch{toast(tr('import.invalidFile'),'err');e.target.value='';return;}
  if(!data.arts||!data.games){toast(tr('import.invalidFormat'),'err');e.target.value='';return;}
  e.target.value='';
  const pre=window._importPreselect||null;
  window._importPreselect=null;
  openImportScopeModal(data,pre);
}

function triggerImportJson(preselect=null){
  window._importPreselect=preselect||null;
  window.__artvaultLegacyJsonPicker=!!preselect;
  const inp=document.getElementById('import-file');
  if(!inp){toast(tr('import.fieldMissing'),'err');return;}
  inp.value='';
  inp.click();
}

function openImportScopeModal(data, preselect=null){
  document.getElementById('mimport')?.remove();
  window._importData=data;
  window._importTarget=preselect||null;
  window._importMode='all';
  window._importSelected=new Set(data.arts.map((_,i)=>i));
  const games=(data.games||[]);
  const chars=(data.chars||[]);
  let tree='';
  for(const g of games){
    const gChars=chars.filter(c=>c.gameId===g.id);
    const gArtIdxs=data.arts.map((a,i)=>a.gameId===g.id?i:-1).filter(i=>i>=0);
    tree+=`<div class="imp-game" data-gid="${escAttr(g.id)}">
      <label class="imp-game-h"><input type="checkbox" class="av-check imp-g" data-gid="${escAttr(g.id)}" checked onchange="impToggleGame('${escJs(g.id)}',this.checked)"><span>${escHtml(g.id)} — ${escHtml(g.name)}</span><span class="imp-count">${gArtIdxs.length}</span></label>`;
    for(const c of gChars){
      const cIdxs=data.arts.map((a,i)=>a.charId===c.id?i:-1).filter(i=>i>=0);
      tree+=`<div class="imp-char">
        <label class="imp-char-h"><input type="checkbox" class="av-check imp-c" data-cid="${c.id}" data-gid="${escAttr(g.id)}" checked onchange="impToggleChar(${c.id},this.checked)"><span>${escHtml(c.name)}</span><span class="imp-count">${cIdxs.length}</span></label>
        <div class="imp-arts">`;
      data.arts.forEach((a,i)=>{
        if(a.charId!==c.id)return;
        tree+=`<label class="imp-art"><input type="checkbox" class="av-check imp-a" data-idx="${i}" data-cid="${c.id}" data-gid="${escAttr(g.id)}" checked onchange="impToggleArt(${i},this.checked)"><span>${escHtml(a.title||('Арт #'+(i+1)))}</span></label>`;
      });
      tree+=`</div></div>`;
    }
    const orphan=data.arts.map((a,i)=>(a.gameId===g.id&&!gChars.some(c=>c.id===a.charId))?i:-1).filter(i=>i>=0);
    if(orphan.length){
      tree+=`<div class="imp-char"><label class="imp-char-h"><span style="margin-left:24px;color:var(--faint)">${tr('import.noCharacter')}</span><span class="imp-count">${orphan.length}</span></label><div class="imp-arts">`;
      orphan.forEach(i=>{
        const a=data.arts[i];
        tree+=`<label class="imp-art"><input type="checkbox" class="av-check imp-a" data-idx="${i}" data-gid="${escAttr(g.id)}" checked onchange="impToggleArt(${i},this.checked)"><span>${escHtml(a.title||('Арт #'+(i+1)))}</span></label>`;
      });
      tree+=`</div></div>`;
    }
    tree+=`</div>`;
  }
  const hint=preselect?.charId?tr('import.matchCharacter')
    :(preselect?.gameId?tr('import.matchGame')
    :tr('import.chooseVolume',{arts:tp('art',data.arts.length),games:tp('game',games.length)}));
  document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mimport" onclick="cm('mimport',event)">
  <div class="modal" style="max-width:560px;display:flex;flex-direction:column;max-height:90vh"><button class="mc" onclick="cm('mimport')">×</button>
  <div class="mt">${tr('import.title')}</div>
  <div style="font-size:12px;color:var(--dim);margin-bottom:10px;letter-spacing:1px">${escHtml(hint)}</div>
  <div class="imp-scope">
    <button class="tbtn on" id="imp-mode-all" onclick="setImportMode('all')">${tr('import.allMode')}</button>
    <button class="tbtn" id="imp-mode-pick" onclick="setImportMode('pick')">${tr('import.pickMode')}</button>
  </div>
  <div id="imp-tree" class="imp-tree" style="opacity:.45;pointer-events:none">${tree||`<div style="color:var(--faint);padding:12px">${tr('import.noData')}</div>`}</div>
  <div class="mact" style="margin-top:14px">
    <button class="btn bg" onclick="cm('mimport')">${tr('common.cancel')}</button>
    <button class="btn bp" onclick="confirmImportScope()">${tr('confirm.import.ok')}</button>
  </div></div></div>`);
  if(preselect?.gameId||preselect?.charId) applyImportPreselect(preselect);
}

function applyImportPreselect(pre){
  const data=window._importData;if(!data||!pre)return;
  setImportMode('pick');
  window._importSelected=new Set();
  document.querySelectorAll('#imp-tree input[type=checkbox]').forEach(cb=>{cb.checked=false;});

  const localChar=pre.charId!=null?S.chars.find(c=>c.id===Number(pre.charId)):null;
  const gameId=pre.gameId||localChar?.gameId||null;
  const charName=localChar?.name||pre.charName||null;

  let idxs=[];
  if(charName&&gameId){
    const matchCharIds=new Set(
      (data.chars||[])
        .filter(c=>c.gameId===gameId&&String(c.name).toLowerCase()===String(charName).toLowerCase())
        .map(c=>c.id)
    );
    idxs=data.arts.map((a,i)=>{
      if(a.gameId!==gameId)return -1;
      if(matchCharIds.size&&matchCharIds.has(a.charId))return i;
      if(!matchCharIds.size&&String(a.title||'').toLowerCase().includes(String(charName).toLowerCase()))return i;
      return -1;
    }).filter(i=>i>=0);
    if(!idxs.length){
      idxs=data.arts.map((a,i)=>a.gameId===gameId?i:-1).filter(i=>i>=0);
    }
  }else if(gameId){
    idxs=data.arts.map((a,i)=>a.gameId===gameId?i:-1).filter(i=>i>=0);
  }

  if(!idxs.length){
    toast(tr('import.noMatches'),'');
    return;
  }
  idxs.forEach(i=>{
    window._importSelected.add(i);
    const cb=document.querySelector(`#imp-tree .imp-a[data-idx="${i}"]`);
    if(cb)cb.checked=true;
  });
  // sync parent checkboxes
  document.querySelectorAll('#imp-tree .imp-c').forEach(cb=>{
    const cid=cb.dataset.cid;
    const arts=[...document.querySelectorAll(`#imp-tree .imp-a[data-cid="${cid}"]`)];
    cb.checked=arts.length>0&&arts.every(a=>a.checked);
  });
  document.querySelectorAll('#imp-tree .imp-g').forEach(cb=>{
    const gid=cb.dataset.gid;
    const arts=[...document.querySelectorAll(`#imp-tree .imp-a[data-gid="${CSS.escape?CSS.escape(gid):gid}"]`)];
    cb.checked=arts.length>0&&arts.every(a=>a.checked);
  });
  toast(tr('import.preselected',{arts:tp('art',idxs.length)}),'ok');
}

function setImportMode(mode){
  window._importMode=mode;
  document.getElementById('imp-mode-all')?.classList.toggle('on',mode==='all');
  document.getElementById('imp-mode-pick')?.classList.toggle('on',mode==='pick');
  const tree=document.getElementById('imp-tree');
  if(tree){
    const pick=mode==='pick';
    tree.style.opacity=pick?'1':'.45';
    tree.style.pointerEvents=pick?'auto':'none';
  }
  if(mode==='all'&&window._importData){
    window._importSelected=new Set(window._importData.arts.map((_,i)=>i));
    document.querySelectorAll('#imp-tree input[type=checkbox]').forEach(cb=>{cb.checked=true;});
  }
}

function impToggleArt(idx,on){
  if(!window._importSelected)window._importSelected=new Set();
  if(on)window._importSelected.add(idx);else window._importSelected.delete(idx);
}

function impToggleChar(cid,on){
  document.querySelectorAll(`#imp-tree .imp-a[data-cid="${cid}"]`).forEach(cb=>{
    cb.checked=on;impToggleArt(Number(cb.dataset.idx),on);
  });
  const parent=document.querySelector(`#imp-tree .imp-c[data-cid="${cid}"]`);
  if(parent)parent.checked=on;
}

function impToggleGame(gid,on){
  document.querySelectorAll(`#imp-tree .imp-c[data-gid="${CSS.escape?CSS.escape(gid):gid}"], #imp-tree .imp-a[data-gid="${CSS.escape?CSS.escape(gid):gid}"]`).forEach(cb=>{
    cb.checked=on;
    if(cb.classList.contains('imp-a'))impToggleArt(Number(cb.dataset.idx),on);
  });
}

async function confirmImportScope(){
  const data=window._importData;if(!data)return;
  const mode=window._importMode||'all';
  let idxs;
  if(mode==='all')idxs=data.arts.map((_,i)=>i);
  else idxs=[...window._importSelected||[]].sort((a,b)=>a-b);
  if(!idxs.length){toast(tr('import.noneSelected'),'err');return;}
  let payload;
  if(mode==='all'){
    payload=data;
  }else{
    const arts=idxs.map(i=>data.arts[i]);
    const charIds=new Set(arts.map(a=>a.charId).filter(x=>x!=null));
    const gameIds=new Set(arts.map(a=>a.gameId).filter(Boolean));
    const catIds=new Set();
    arts.forEach(a=>(a.cats||[]).forEach(c=>catIds.add(c)));
    payload={
      format:data.format||'artvault-full-v2',
      games:(data.games||[]).filter(g=>gameIds.has(g.id)),
      chars:(data.chars||[]).filter(c=>charIds.has(c.id)),
      cats:(data.cats||[]).filter(c=>catIds.has(c.id)),
      arts,
      tagmeta:data.tagmeta||[],
      tags:data.tags||[],
    };
  }
  const target=window._importTarget||null;
  if(target){
    payload={...payload};
    if(target.gameId)payload.targetGameId=target.gameId;
    if(target.charId!=null)payload.targetCharacterId=Number(target.charId);
    if(target.catId!=null)payload.targetFolderId=Number(target.catId);
  }
  const artCount=(payload.arts||[]).length;
  // Profile identity guard (Stage 4.1)
  const srcProfile=data.profileId||payload.profileId||null;
  const curProfile=(window.__artvaultProfile&&window.__artvaultProfile.profileId)||null;
  if(srcProfile&&curProfile&&srcProfile!==curProfile){
    const ok=await confirmDlg(
      tr('confirm.profile.title'),
      `Файл экспорта: ${srcProfile}\nТекущий профиль: ${curProfile}\n\nИмпорт смешает данные разных пространств. Продолжить?`,
      {okLabel:tr('import.otherProfile.ok'),danger:true});
    if(!ok)return;
    payload={...payload,forceProfileMismatch:true,profileId:srcProfile};
  }else if(srcProfile){
    payload={...payload,profileId:srcProfile};
  }
  if(!await confirmDlg(tr('confirm.import.title'),tr('import.adding',{arts:tp('art',artCount)}),{okLabel:tr('confirm.import.ok'),danger:false}))return;
  cm('mimport');ld(true);
  try{
    const r=await apiJson('POST','/api/import',payload);
    await reloadData();render();
    const fail=r.failed?tr('count.failed',{count:r.failed}):'';
    toast(tr('toast.imported',{count:r.imported})+fail,'ok');
  }catch(err){toast(tr('toast.profileImportFailed',{message:err.message}),'err');}
  finally{ld(false);window._importData=null;window._importTarget=null;}
}

// ══ BULK SELECT ══
function toggleBSelMode(){
  bSelMode=!bSelMode;
  bSelIds.clear();
  selIds.clear();
  if(document.getElementById('bsel-bar')||document.querySelector('.bsel-toggle'))updateBSelUI();
  else render();
}
function clearBSel(){
  bSelIds.clear();
  selIds.clear();
  updateBSelUI();
}
function toggleBSel(id,e){
  e.stopPropagation();
  if(!bSelMode)return;
  if(bSelIds.has(id))bSelIds.delete(id);else bSelIds.add(id);
  updateBSelUI();
}

// ══ BULK TAG MODAL (with color support) ══
function openBulkTagModal(preselectIds=null){
  const ids=preselectIds instanceof Set?preselectIds:(preselectIds?new Set(preselectIds):(bSelIds.size?bSelIds:null));
  if(!ids||!ids.size){toast(tr('toast.selectArts'),'err');return;}
  const existing=new Set();
  ids.forEach(id=>{const a=S.arts.find(x=>x.id===id);(a?.tags||[]).forEach(t=>existing.add(t));});
  const allT=allTags(S.arts);
  const chips=allT.length?allT.map(t=>{
    const meta=findTagmeta(t)||{};const col=meta.color||'var(--dim)';
    const hideMark=meta.hidden?` (${tr('tag.hidden')})`:'';
    return`<button class="cat-chip${existing.has(t)?' on':''}" style="border-color:${col}44;color:${col}" onclick="this.classList.toggle('on')" data-tag="${escAttr(t)}">${escHtml(t)}${hideMark}</button>`;
  }).join(''):`<span style="color:var(--faint);font-size:12px">${tr('bulk.noTags')}</span>`;
  document.body.insertAdjacentHTML('beforeend',`<div class="mbg" id="mbulktag" onclick="cm('mbulktag',event)">
  <div class="modal" style="max-width:440px"><button class="mc" onclick="cm('mbulktag')">×</button>
  <div class="mt">${tr('bulk.tagsForArts',{arts:tp('art',ids.size)})}</div>
  <div class="field"><label>${tr('forms.existingTags')}</label><div class="cat-chips" id="btchips">${chips}</div></div>
  <div class="field"><label>${tr('forms.newTags')}</label><input id="btnew" type="text" placeholder="${tr('art.tagPlaceholder')}" autocomplete="off"></div>
  <div style="font-size:11px;color:var(--faint);letter-spacing:1px;margin-bottom:4px">${tr('bulk.tagInstruction')}</div>
  <div class="mact">
    <button class="btn bg" onclick="cm('mbulktag')">${tr('common.cancel')}</button>
    <button class="btn bp" onclick="applyBulkTags()">${tr('common.apply')}</button>
  </div></div></div>`);
  window._bulkIds=ids;
}
async function applyBulkTags(){
  const ids=window._bulkIds||bSelIds;
  const onChips=[...document.querySelectorAll('#btchips .cat-chip.on')].map(el=>el.dataset.tag);
  const offChips=[...document.querySelectorAll('#btchips .cat-chip:not(.on)')].map(el=>el.dataset.tag);
  const newRaw=document.getElementById('btnew').value;
  const newTags=newRaw.split(',').map(s=>normUserTagName(s)).filter(Boolean);
  const toAdd=[...new Set([...onChips,...newTags])];
  for(const id of ids){
    const a=S.arts.find(x=>x.id===id);if(!a)continue;
    let tags=new Set(a.tags||[]);
    offChips.forEach(t=>{
      for(const x of [...tags]){if(tagKeysMatch(x,t))tags.delete(x);}
    });
    toAdd.forEach(t=>tags.add(t));
    a.tags=[...tags];
    await dbPut('arts',a);
  }
  cm('mbulktag');await reloadData();render();toast(tr('toast.tagsUpdated',{arts:tp('art',ids.size)}),'ok');
  bSelIds.clear();selIds.clear();
}

function openBulkTagsForChar(chid){
  const ids=S.arts.filter(a=>a.charId===chid).map(a=>a.id);
  if(!ids.length){toast(tr('toast.noCharacterArts'),'err');return;}
  openBulkTagModal(ids);
}
function openBulkTagsForCat(catid){
  const ids=S.arts.filter(a=>(a.cats||[]).includes(catid)).map(a=>a.id);
  if(!ids.length){toast(tr('toast.noFolderArts'),'err');return;}
  openBulkTagModal(ids);
}
function openBulkTagsForGame(gid){
  const ids=S.arts.filter(a=>a.gameId===gid).map(a=>a.id);
  if(!ids.length){toast(tr('toast.noGameArts'),'err');return;}
  openBulkTagModal(ids);
}

// ══ CONTEXT MENU ══
let _ctxBound=false;

function hideCtxMenu(){
  document.getElementById('ctx')?.classList.remove('vis');
}

function showCtxMenu(x,y,title,items){
  const el=document.getElementById('ctx');
  const body=document.getElementById('ctx-body');
  const ttl=document.getElementById('ctx-title');
  if(!el||!body)return;
  ttl.textContent=title||'';
  ttl.style.display=title?'block':'none';
  body.innerHTML=items.map(it=>{
    if(it.sep)return'<div class="ctx-sep"></div>';
    return`<div class="ctx-item${it.dng?' dng':''}" data-idx="${it.idx}">${it.icon?`<span>${it.icon}</span>`:''}<span>${escHtml(it.label)}</span></div>`;
  }).join('');
  items.forEach((it,i)=>{if(!it.sep)body.querySelector(`[data-idx="${it.idx}"]`)?.addEventListener('click',e=>{e.stopPropagation();hideCtxMenu();it.action();});});
  el.classList.add('vis');
  el.style.left='0';el.style.top='0';
  const r=el.getBoundingClientRect();
  let left=x,top=y;
  if(left+r.width>window.innerWidth-8)left=window.innerWidth-r.width-8;
  if(top+r.height>window.innerHeight-8)top=window.innerHeight-r.height-8;
  if(left<8)left=8;if(top<8)top=8;
  el.style.left=left+'px';el.style.top=top+'px';
}

function ctxArtMenu(id){
  const a=S.arts.find(x=>x.id===id);if(!a)return;
  const c=S.chars.find(x=>x.id===a.charId);
  const cap=window.ArtVaultCaptions?ArtVaultCaptions.resolveArtCaption(a):null;
  const title=cap?cap.line1:(a.title||c?.name||tr('common.art',{id:id}));
  const sel=bSelIds.has(id);
  const items=[
    {idx:0,icon:'⤢',label:tr('common.open'),action:()=>openLB(id)},
    {idx:1,icon:'✎',label:tr('art.rename'),action:()=>renameArt(id)},
    {idx:8,icon:'⚙',label:tr('common.editData'),action:()=>openEdit(id)},
    {idx:2,icon:a.fav?'♡':'❤',label:a.fav?tr('context.unfavorite'):tr('context.favorite'),action:()=>toggleFav(id)},
  ];
  if(migrationAvailable())items.push({idx:9,icon:'⇄',label:tr('bulk.migrate'),action:()=>openMigrationModal([id])});
  if(isHybridDesktop() && a.hasFull)
    items.push({idx:10,icon:'⧉',label:tr('context.copyArt'),action:()=>copyArt(id)});
  if(bSelMode){
    items.push({idx:3,icon:'☑',label:sel?tr('common.clearSelection'):tr('common.select'),action:()=>toggleBSel(id,{stopPropagation:()=>{}})});
    items.push({idx:4,icon:'☐',label:tr('context.disableSelection'),action:()=>toggleBSelMode()});
  }else{
    items.push({idx:3,icon:'☑',label:tr('context.enableSelection'),action:()=>toggleBSelMode()});
  }
  items.push(
    {idx:5,icon:'⎘',label:tr('context.copyLink'),action:()=>{
      const u=location.origin+artFullUrl(id);
      navigator.clipboard?.writeText(u).then(()=>toast(tr('toast.linkCopied'),'ok')).catch(()=>toast(u));
    }},
    {idx:7,icon:'⬇',label:tr('common.export'),action:()=>exportArt(id)},
    {sep:true,idx:-1},
    {idx:6,icon:'✕',label:tr('common.delete'),dng:true,action:()=>delArt(id)},
  );
  showCtxMenu(_ctxX,_ctxY,title,items);
}

function ctxGameCharsAreaMenu(gid){
  showCtxMenu(_ctxX,_ctxY,tr('context.characters'),[
    {idx:0,icon:'⊕',label:tr('context.addCharacter'),action:()=>openAddCharModal(gid)},
    {idx:1,icon:'⬆',label:tr('context.importJson'),action:()=>triggerImportJson({gameId:gid})},
  ]);
}

function ctxArtsAreaMenu(){
  showCtxMenu(_ctxX,_ctxY,tr('context.arts'),[
    {idx:0,icon:'⊕',label:tr('context.addArt'),action:()=>openAddModal()},
    {idx:1,icon:'⬆',label:tr('context.importJson'),action:()=>triggerImportJson({
      gameId:S.gameId||null,
      charId:S.charId||null,
    })},
  ]);
}

function ctxTagMenu(tag){
  if(!tag)return;
  const cnt=S.arts.filter(a=>(a.tags||[]).includes(tag)).length;
  const items=[
    {idx:0,icon:'→',label:tr('context.showArts'),action:()=>goNav('tags',null,null,null,tag)},
  ];
  if(tagCtxHasGalleryFilter()){
    items.push({idx:1,icon:'⌕',label:S.activeTag===tag?tr('context.removeFilter'):tr('context.galleryFilter'),action:()=>toggleTag(tag)});
  }
  items.push(
    {idx:2,icon:'✎',label:tr('context.change'),action:()=>openTagEditModal(tag)},
    {sep:true,idx:-1},
    {idx:3,icon:'✕',label:tr('context.deleteTag',{count:cnt}),dng:true,action:()=>deleteTag(tag)},
  );
  showCtxMenu(_ctxX,_ctxY,tag,items);
}

function ctxTagsAreaMenu(){
  showCtxMenu(_ctxX,_ctxY,tr('nav.tags'),[
    {idx:0,icon:'⊕',label:tr('context.addTag'),action:()=>openTagEditModal()},
    {idx:1,icon:'⚙',label:tr('tag.manage'),action:()=>openManageTagsModal()},
  ]);
}

function ctxGameMenu(gid){
  const g=S.games.find(x=>x.id===gid);if(!g)return;
  showCtxMenu(_ctxX,_ctxY,g.name,[
    {idx:0,icon:'→',label:tr('common.open'),action:()=>goNav('game',gid)},
    {idx:1,icon:'✎',label:tr('common.edit'),action:()=>openEditGameModal(gid)},
    {idx:2,icon:'⊕',label:tr('context.tagsForAllArts'),action:()=>openBulkTagsForGame(gid)},
    {idx:4,icon:'⬆',label:tr('context.importJson'),action:()=>triggerImportJson({gameId:gid})},
    {sep:true,idx:-1},
    {idx:3,icon:'✕',label:tr('context.deleteGame'),dng:true,action:()=>delGame(gid)},
  ]);
}

function ctxCharMenu(chid){
  const c=S.chars.find(x=>x.id===chid);if(!c)return;
  const items=[
    {idx:0,icon:'→',label:tr('common.open'),action:()=>goNav('char',c.gameId,chid)},
    {idx:1,icon:'✎',label:tr('common.rename'),action:()=>renameChar(chid)},
    {idx:2,icon:'⊡',label:tr('context.cover'),action:()=>openCoverPicker(chid)},
    {idx:4,icon:'⊕',label:tr('context.tagsForAllArts'),action:()=>openBulkTagsForChar(chid)},
    {idx:5,icon:'⬆',label:tr('context.importJson'),action:()=>triggerImportJson({gameId:c.gameId,charId:chid,charName:c.name})},
    {idx:6,icon:'⊕',label:tr('context.addArts'),action:()=>{S.gameId=c.gameId;S.charId=chid;openAddModal();}},
    {sep:true,idx:-1},{idx:3,icon:'✕',label:tr('context.deleteCharacter'),dng:true,action:()=>delChar(chid)},
  ];
  showCtxMenu(_ctxX,_ctxY,c.name,items);
}

function ctxCatMenu(catid){
  const c=S.cats.find(x=>x.id===catid);if(!c)return;
  showCtxMenu(_ctxX,_ctxY,c.name,[
    {idx:0,icon:'→',label:tr('common.open'),action:()=>goNav('cat',null,null,catid)},
    {idx:1,icon:'✎',label:tr('common.rename'),action:()=>renameCat(catid)},
    {idx:3,icon:'⊕',label:tr('context.tagsForAllArts'),action:()=>openBulkTagsForCat(catid)},
    {idx:4,icon:'⬆',label:tr('context.importJson'),action:()=>triggerImportJson({catId:catid})},
    {sep:true,idx:-1},
    {idx:2,icon:'✕',label:tr('context.deleteFolder'),dng:true,action:()=>delCat(catid)},
  ]);
}

let _ctxX=0,_ctxY=0;

function onContextMenu(e){
  if(e.target.closest('input,textarea,select,.modal,.mbg,#ctx'))return;
  hideCtxMenu();
  if(document.getElementById('lb')?.classList.contains('open')&&lbList.length){
    e.preventDefault();_ctxX=e.clientX;_ctxY=e.clientY;ctxArtMenu(lbList[lbIdx]);return;
  }
  const art=e.target.closest('.aitem');
  if(art&&!e.target.closest('.favbtn')){e.preventDefault();_ctxX=e.clientX;_ctxY=e.clientY;ctxArtMenu(Number(art.dataset.id));return;}
  const tagEl=e.target.closest('[data-tag]');
  if(tagEl){e.preventDefault();_ctxX=e.clientX;_ctxY=e.clientY;ctxTagMenu(tagEl.getAttribute('data-tag'));return;}
  if(S.view==='tags'&&!S.tagFilter&&e.target.closest('#content')&&!e.target.closest('.tag-card,.sh-btn,.toolbar,.tbtn,#topbar')){
    e.preventDefault();_ctxX=e.clientX;_ctxY=e.clientY;ctxTagsAreaMenu();return;
  }
  if(S.view==='game'&&S.gameId&&e.target.closest('.chgrid')&&!e.target.closest('.chwrap')){
    e.preventDefault();_ctxX=e.clientX;_ctxY=e.clientY;ctxGameCharsAreaMenu(S.gameId);return;
  }
  if((S.view==='game'||S.view==='char')&&e.target.closest('[data-drop="arts"]')&&!e.target.closest('.aitem,.favbtn')){
    e.preventDefault();_ctxX=e.clientX;_ctxY=e.clientY;ctxArtsAreaMenu();return;
  }
  const game=e.target.closest('.tile[data-gameid]');
  if(game&&!e.target.closest('.aab,.tile-add')){e.preventDefault();_ctxX=e.clientX;_ctxY=e.clientY;ctxGameMenu(game.dataset.gameid);return;}
  const ch=e.target.closest('.chwrap[data-chid]');
  if(ch&&!e.target.closest('.aab,.chadd')){e.preventDefault();_ctxX=e.clientX;_ctxY=e.clientY;ctxCharMenu(Number(ch.dataset.chid));return;}
  const cat=e.target.closest('.tile[data-catid]');
  if(cat&&!e.target.closest('.aab,.tile-add')){e.preventDefault();_ctxX=e.clientX;_ctxY=e.clientY;ctxCatMenu(Number(cat.dataset.catid));return;}
  if(e.target.closest('#content')&&!e.target.closest('#topbar'))e.preventDefault();
}

function bindCtxMenu(){
  if(_ctxBound)return;
  _ctxBound=true;
  document.addEventListener('contextmenu',onContextMenu);
  document.addEventListener('click',hideCtxMenu);
  document.addEventListener('scroll',hideCtxMenu,true);
  window.addEventListener('resize',hideCtxMenu);
  document.addEventListener('keydown',e=>{if(e.key==='Escape')hideCtxMenu();});
}

function resetProfileNavigation() {
  S.hist = [];
  S.view = 'home';
  S.gameId = null;
  S.charId = null;
  S.catId = null;
  S.tagFilter = null;
  S.search = '';
  S.activeTag = null;
  S.activeCatFilter = null;
  const si = document.getElementById('si');
  if (si) si.value = '';
}

async function softReloadProfile() {
  closeLB();
  closeAddModal();
  cm('mtrash');
  hideCtxMenu();
  bSelMode = false;
  bSelIds.clear();
  selIds.clear();
  currentArtList = [];
  stopGallery();
  _artObs?.disconnect();
  _artObs = null;
  Object.assign(S, { games: [], chars: [], arts: [], cats: [], tagmeta: {}, standaloneTags: new Set() });
  await reloadData();
  resetProfileNavigation();
  updNav();
  render();
}

window.__artvaultApplyProfileData = softReloadProfile;
window.__artvaultResetProfileNavigation = resetProfileNavigation;
window.reloadData = reloadData;
window.render = render;
window.updNav = updNav;

export const handlers = {
  goNav, goBack, openAddModal, closeAddModal, openTrash, onSearch, setSort, setCharSort, toggleTag, clearTagFilter, toggleCatFilter,
  toggleShowHidden, setShowHidden, setRevealSpoilers, resetRevealSpoilers, toggleRevealSpoilers,
  toggleBSelMode, clearBSel, toggleBSel, openBulkTagModal, applyBulkTags,
  openBulkTagsForChar, openBulkTagsForCat, openBulkTagsForGame,
  exportData, exportArt, importData, triggerImportJson, setImportMode, impToggleArt, impToggleChar, impToggleGame, confirmImportScope,
  openMigrationModal, confirmMigration, openMigrateDuplicateModal, openDupArtsLightbox,
  deleteAllArts, deleteSelectedArts, openAddGameModal, saveGame,
  openAddCharModal, saveChar, openAddCatModal, saveCat, renameGame, openEditGameModal, saveEditGame, renameArt, renameChar, renameCat,
  delGame, delChar, delCat, delArt, openEdit, saveEdit, toggleFav,
  openCoverPicker, selCov, saveCov, closeLB, lbStep, lbClickZoom,
  cm, confirmDlgClose, createNewTag, saveTagEdit, selectTagEditSwatch,
  previewTagEditName, previewTagEditColor, clearTagEditColor, openManageTagsModal,
  openTagEditModal, selectGameSwatch, previewGameColor,
  hdrop, hfi, hdropFolder, hFolderInput, loadUrl, saveArts, rp, rt, tkd,
  toggleSelCat, toggleESelCat, toggleETag, updCS, hcsc, createCI, cancelCI, updECS, hECC, createECI, cancelECI,
  chDragStart, chDragOver, chDrop, chDragEnd, gameDragStart, gameDragOver, gameDrop, gameDragEnd,
  sortDragStart, sortDragOver, sortDragDrop, sortDragEnd,
  removeFolderBatch,
  reloadData, render,
};

export async function bootstrap() {
  bindCtxMenu();
  document.addEventListener('paste',importClipboardImages);
  await init();
}
