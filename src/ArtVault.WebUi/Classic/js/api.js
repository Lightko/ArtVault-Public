let _authToken = sessionStorage.getItem('artvault-token') || '';
let _tokenRequired = false;
let _profileGen = 1;
let _exportPrefix = 'artvault';

export function getAuthToken() { return _authToken; }
export function setAuthToken(t) {
  _authToken = t || '';
  if (_authToken) sessionStorage.setItem('artvault-token', _authToken);
  else sessionStorage.removeItem('artvault-token');
}
export function isTokenRequired() { return _tokenRequired; }

export function setProfileMeta(meta) {
  if (!meta) return;
  if (meta.generation != null && Number(meta.generation) < _profileGen) return;
  if (Number(meta.generation) > _profileGen) invalidateCache();
  if (meta.generation != null) _profileGen = Number(meta.generation) || 1;
  if (meta.exportPrefix) _exportPrefix = meta.exportPrefix;
}
export function getProfileGeneration() { return _profileGen; }
// Bridge for hybrid-profile.js (non-module)
if (typeof window !== 'undefined') {
  window.__setArtVaultProfileMeta = setProfileMeta;
}

export async function fetchConfig() {
  try {
    const r = await fetch('/api/config', { cache: 'no-store' });
    if (r.ok) {
      const j = await r.json();
      _tokenRequired = !!j.tokenRequired;
      setProfileMeta(j);
      if (Number(j.generation) === _profileGen) window.__artvaultProfile = j;
    }
  } catch {}
}

async function ensureToken() {
  if (!_tokenRequired || _authToken) return true;
  const t = prompt('Введите токен доступа ArtVault:');
  if (!t) return false;
  setAuthToken(t.trim());
  return true;
}

function authHeaders(extra) {
  const headers = Object.assign({}, extra || {});
  if (_authToken) headers['X-ArtVault-Token'] = _authToken;
  headers['X-ArtVault-Profile-Gen'] = String(_profileGen);
  return headers;
}

export async function apiJson(method, path, body, generation = _profileGen) {
  if (!await ensureToken()) throw new Error('Требуется токен доступа');
  const opts = { method, headers: authHeaders(), cache: 'no-store' };
  opts.headers['X-ArtVault-Profile-Gen'] = String(generation);
  if (body !== undefined) {
    opts.headers['Content-Type'] = 'application/json';
    opts.body = JSON.stringify(body);
  }
  const r = await fetch(path, opts);
  if (r.status === 401) {
    setAuthToken('');
    if (_tokenRequired && await ensureToken()) return apiJson(method, path, body, generation);
    throw new Error('Неверный токен');
  }
  if (r.status === 409) {
    const err = await r.json().catch(() => ({}));
    throw new Error(err.message || err.error || 'Профиль изменился — обновите страницу');
  }
  if (!r.ok) {
    const err = await r.json().catch(() => ({}));
    throw new Error(err.error || r.statusText || 'Ошибка сервера');
  }
  const ct = r.headers.get('content-type') || '';
  if (ct.includes('application/json')) return r.json();
  return null;
}

export function artThumbUrl(id) { return `/api/arts/${id}/thumb?pv=${_profileGen}`; }
export function artCoverUrl(id) { return `/api/arts/${id}/cover-thumb?v=2&pv=${_profileGen}`; }
export function artFullUrl(id) { return `/api/arts/${id}/full?pv=${_profileGen}`; }
export function getExportPrefix() { return _exportPrefix; }

export let dataCacheValid = false;
export let cacheRevision = 0;
export function invalidateCache() {
  dataCacheValid = false;
  cacheRevision++;
}
export function setCacheValid(v) { dataCacheValid = v; }

async function loadArtCatalog(generation){
  const arts=[];
  let beforeId=null;
  do{
    const query=beforeId===null?'':'?beforeId='+encodeURIComponent(beforeId);
    const batch=await apiJson('GET','/api/art-catalog'+query,undefined,generation);
    for(const art of batch.items)arts.push(art);
    beforeId=batch.next;
  }while(beforeId!==null && generation===getProfileGeneration());
  return arts.sort((a,b)=>b.addedAt-a.addedAt || b.id-a.id);
}

export async function dbAll(store) {
  if (store === 'games') return apiJson('GET', '/api/games');
  if (store === 'chars') return apiJson('GET', '/api/chars');
  if (store === 'arts') return loadArtCatalog(_profileGen);
  if (store === 'cats') return apiJson('GET', '/api/cats');
  if (store === 'tagmeta') return apiJson('GET', '/api/tagmeta');
  if (store === 'tags') return (await apiJson('GET', '/api/tags')).map(n => ({ name: n }));
  throw new Error('unknown store');
}

export async function dbPut(store, o, generation = _profileGen) {
  const send = (method, path, body) => apiJson(method, path, body, generation);
  let id;
  if (store === 'games') { await send('PUT', `/api/games/${o.id}`, o); id = o.id; }
  else if (store === 'chars') {
    if (o.id) { await send('PATCH', `/api/chars/${o.id}`, o); id = o.id; }
    else id = (await send('POST', '/api/chars', o)).id;
  }
  else if (store === 'cats') {
    if (o.id) { await send('PATCH', `/api/cats/${o.id}`, o); id = o.id; }
    else id = (await send('POST', '/api/cats', o)).id;
  }
  else if (store === 'arts') {
    if (o.id) { await send('PATCH', `/api/arts/${o.id}`, o); id = o.id; }
    else return uploadArtRecord(o, generation);
  }
  else if (store === 'tagmeta') {
    await send('PUT', `/api/tagmeta/${encodeURIComponent(o.name)}`, {
      color: o.color,
      hidden: o.hidden,
    });
    id = o.name;
  }
  else if (store === 'tags') { await send('PUT', `/api/tags/${encodeURIComponent(o.name)}`, {}); id = o.name; }
  else throw new Error('unknown store');
  invalidateCache();
  return id;
}

export async function dbDel(store, id) {
  if (store === 'games') await apiJson('DELETE', `/api/games/${id}`);
  else if (store === 'chars') await apiJson('DELETE', `/api/chars/${id}`);
  else if (store === 'cats') await apiJson('DELETE', `/api/cats/${id}`);
  else if (store === 'arts') await apiJson('DELETE', `/api/arts/${id}`);
  else if (store === 'tagmeta') await apiJson('DELETE', `/api/tagmeta/${encodeURIComponent(id)}`);
  else if (store === 'tags') await apiJson('DELETE', `/api/tags/${encodeURIComponent(id)}`);
  else throw new Error('unknown store');
  invalidateCache();
}

export async function uploadArtRecord(o, generation = _profileGen) {
  if (!await ensureToken()) throw new Error('Требуется токен доступа');
  const meta = { title: o.title, gameId: o.gameId, charId: o.charId, cats: o.cats || [], tags: o.tags || [], addedAt: o.addedAt || Date.now(), fav: !!o.fav, aspect: o.aspect || 1.4 };
  const fd = new FormData();
  if (o.file) fd.append('image', o.file, o.title || o.file.name);
  else if (o.dataUrl) meta.dataUrl = o.dataUrl;
  else if (o.data) {
    const blob = await (await fetch(o.data)).blob();
    fd.append('image', blob, o.title || 'art.webp');
  }
  fd.append('meta', JSON.stringify(meta));
  const headers = authHeaders();
  headers['X-ArtVault-Profile-Gen'] = String(generation);
  const r = await fetch('/api/arts', { method: 'POST', body: fd, headers });
  if (r.status === 401) { setAuthToken(''); throw new Error('Неверный токен'); }
  if (r.status === 409) throw new Error('Профиль изменился — обновите страницу');
  if (!r.ok) { const err = await r.json().catch(() => ({})); throw new Error(err.error || 'upload failed'); }
  const j = await r.json();
  invalidateCache();
  return j.id;
}

export async function checkServer() {
  try { const r = await fetch('/api/health', { cache: 'no-store' }); return r.ok; } catch { return false; }
}

export async function waitForServer(maxMs = 30000) {
  const step = 400;
  const n = Math.ceil(maxMs / step);
  const sub = document.querySelector('#boot-msg .empty-s');
  for (let i = 0; i < n; i++) {
    if (await checkServer()) return true;
    if (sub) sub.textContent = `Подключение к серверу… (${Math.min(100, Math.round((i + 1) / n * 100))}%)`;
    await new Promise(r => setTimeout(r, step));
  }
  return false;
}
