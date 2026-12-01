import { dbAll, cacheRevision, dataCacheValid, getProfileGeneration, invalidateCache, setCacheValid } from './api.js?v=1.1.0-fix7';

export let S = {
  view: 'home', gameId: null, charId: null, catId: null, tagFilter: null,
  search: '', activeTag: null, sort: 'date', charSort: 'name', activeCatFilter: null,
  showHidden: false,
  revealSpoilers: false,
  games: [], chars: [], arts: [], cats: [], tagmeta: {}, standaloneTags: new Set(),
  hist: [],
};

let loadRevision = 0;

export async function loadAll(force = false) {
  if (dataCacheValid && !force) return;
  const generation = getProfileGeneration();
  const revision = ++loadRevision;
  const cacheVersion = cacheRevision;
  let data;
  try {
    data = await Promise.all([
      dbAll('games'), dbAll('chars'), dbAll('arts'), dbAll('cats'), dbAll('tagmeta'), dbAll('tags'),
    ]);
  } catch (error) {
    if (generation !== getProfileGeneration() || revision !== loadRevision) return;
    throw error;
  }
  if (generation !== getProfileGeneration() || revision !== loadRevision) return;
  if (cacheVersion !== cacheRevision) return loadAll(true);
  const [games, chars, arts, cats, tagmeta, tags] = data;
  Object.assign(S, { games, chars, arts, cats,
    tagmeta: Object.fromEntries(tagmeta.map(tag => [tag.name, tag])),
    standaloneTags: new Set(tags.map(tag => tag.name)),
  });
  setCacheValid(true);
}

export async function reloadData() {
  invalidateCache();
  return loadAll(true);
}
