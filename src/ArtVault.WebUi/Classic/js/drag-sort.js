/**
 * Pointer drag-sort: ghost at origin, neighbors shift via transform, spring snap on drop.
 * initDragSort(containerEl, { itemSelector, onCommit })
 */

const DRAG_THRESHOLD = 6;
const NEIGHBOR_TRANSITION = 'transform 320ms cubic-bezier(0.33, 1, 0.68, 1)';
const SPRING_K = 200;
const SPRING_D = 22;

let activeSession = null;

export function isDragSortActive() {
  return !!activeSession;
}

function getItems(container, itemSelector) {
  return [...container.querySelectorAll(itemSelector)];
}

function getId(el) {
  return el.dataset.gameid || el.dataset.chid || '';
}

function virtualOrder(order, dragIndex, hoverIndex) {
  const next = order.slice();
  const [id] = next.splice(dragIndex, 1);
  next.splice(hoverIndex, 0, id);
  return next;
}

/** Final index 0..n-1 where the dragged card should land */
function hoverIndexFromPointer(slots, clientX, clientY, dragIndex) {
  const n = slots.length;
  if (n <= 1) return 0;

  const indices = Array.from({ length: n }, (_, i) => i);
  indices.sort((a, b) => {
    const cyA = slots[a].top + slots[a].height / 2;
    const cyB = slots[b].top + slots[b].height / 2;
    if (Math.abs(cyA - cyB) > 28) return cyA - cyB;
    return slots[a].left - slots[b].left;
  });

  const row = indices.filter(i => {
    const s = slots[i];
    return clientY >= s.top - 8 && clientY <= s.bottom + 8;
  });
  const rowSorted = (row.length >= 2 ? row : indices)
    .slice()
    .sort((a, b) => slots[a].left - slots[b].left);

  const first = rowSorted[0];
  const last = rowSorted[rowSorted.length - 1];

  if (clientX < slots[first].left) {
    return dragIndex > first ? Math.min(first + 1, n - 1) : first;
  }
  if (clientX < slots[first].left + slots[first].width * 0.22) {
    return first;
  }
  if (clientX > slots[last].right) {
    return dragIndex < last ? Math.max(last - 1, 0) : last;
  }
  if (clientX > slots[last].right - slots[last].width * 0.22) {
    return last;
  }

  for (let j = 0; j < rowSorted.length - 1; j++) {
    const leftIdx = rowSorted[j];
    const rightIdx = rowSorted[j + 1];
    const gapStart = slots[leftIdx].right;
    const gapEnd = slots[rightIdx].left;
    if (clientX >= gapStart - 4 && clientX <= gapEnd + 4) {
      const gapMid = (gapStart + gapEnd) / 2;
      return clientX < gapMid ? leftIdx + 1 : rightIdx;
    }
  }

  for (const i of rowSorted) {
    const s = slots[i];
    if (clientX < s.left || clientX > s.right) continue;
    const leftCut = s.left + s.width * 0.28;
    const rightCut = s.right - s.width * 0.28;
    if (clientX < leftCut) return i;
    if (clientX > rightCut) return Math.min(i + 1, n - 1);
    if (dragIndex > i) return Math.min(i + 1, n - 1);
    if (dragIndex < i) return i;
    return i;
  }

  let nearest = dragIndex;
  let minD = Infinity;
  for (const i of indices) {
    const s = slots[i];
    const cx = s.left + s.width / 2;
    const cy = s.top + s.height / 2;
    const d = Math.hypot(clientX - cx, (clientY - cy) * 1.8);
    if (d < minD) {
      minD = d;
      nearest = i;
    }
  }
  const ns = slots[nearest];
  if (clientX > ns.left + ns.width * 0.55) {
    return Math.min(nearest + 1, n - 1);
  }
  return nearest;
}

function applyNeighborTransforms(session, hoverIndex) {
  const { items, slots, dragIndex } = session;
  if (hoverIndex === session.hoverIndex) return;
  session.hoverIndex = hoverIndex;

  const order = items.map(getId);
  const vOrder = virtualOrder(order, dragIndex, hoverIndex);

  items.forEach((el, i) => {
    if (i === dragIndex) return;
    const id = getId(el);
    const vi = vOrder.indexOf(id);
    const dx = slots[vi].left - slots[i].left;
    const dy = slots[vi].top - slots[i].top;
    el.classList.add('dgs-shift');
    el.style.transform = Math.abs(dy) < 8
      ? `translateX(${dx}px)`
      : `translate(${dx}px, ${dy}px)`;
  });
}

function springSnap(el, fromX, fromY, toX, toY, onDone) {
  let x = fromX;
  let y = fromY;
  let vx = 0;
  let vy = 0;
  let last = performance.now();
  const t0 = last;
  const maxMs = 1100;

  function frame(now) {
    const dt = Math.min(0.032, (now - last) / 1000) || 0.016;
    last = now;
    const ax = -SPRING_K * (x - toX) - SPRING_D * vx;
    const ay = -SPRING_K * (y - toY) - SPRING_D * vy;
    vx += ax * dt;
    vy += ay * dt;
    x += vx * dt;
    y += vy * dt;
    el.style.left = `${x}px`;
    el.style.top = `${y}px`;
    el.style.transform = 'scale(0.97)';

    const done = Math.hypot(x - toX, y - toY) < 1.2 && Math.hypot(vx, vy) < 8;
    if (done || now - t0 > maxMs) {
      el.style.left = `${toX}px`;
      el.style.top = `${toY}px`;
      onDone();
      return;
    }
    requestAnimationFrame(frame);
  }
  requestAnimationFrame(frame);
}

function resetShiftedItems(session) {
  session.items.forEach((el, i) => {
    if (i === session.dragIndex) return;
    el.classList.remove('dgs-shift');
    el.style.transform = '';
    el.style.transition = '';
  });
}

function insertDraggedBack(session, beforeEl) {
  const { container, dragEl } = session;
  if (beforeEl && beforeEl.parentNode === container) {
    container.insertBefore(dragEl, beforeEl);
  } else {
    const anchor = container.querySelector('.tile-add, .chadd');
    container.insertBefore(dragEl, anchor);
  }
}

function commitDomOrder(container, items, dragIndex, dragEl, orderIds) {
  const anchor = [...container.children].find(
    ch => ch.classList.contains('tile-add') || ch.classList.contains('chadd'),
  );
  const byId = new Map(items.map(el => [getId(el), el]));
  orderIds.forEach(id => {
    const el = byId.get(id);
    if (el) container.insertBefore(el, anchor || null);
  });
  if (dragEl.parentNode !== container) container.insertBefore(dragEl, anchor || null);
}

/**
 * @param {HTMLElement} containerEl
 * @param {{ itemSelector: string, onCommit?: (ids: string[]) => void|Promise<void> }} options
 */
export function initDragSort(containerEl, options = {}) {
  const itemSelector = options.itemSelector;
  if (!itemSelector) return;

  const onCommit = options.onCommit || (() => {});

  containerEl.addEventListener('pointerdown', (e) => {
    if (e.button !== 0 || activeSession) return;
    if (e.target.closest('.aab, .chacts, .tile-acts')) return;

    const el = e.target.closest(itemSelector);
    if (!el || !containerEl.contains(el)) return;

    const items = getItems(containerEl, itemSelector);
    const dragIndex = items.indexOf(el);
    if (dragIndex < 0) return;

    const sx = e.clientX;
    const sy = e.clientY;
    let started = false;
    let session = null;

    const onMove = (ev) => {
      if (!started) {
        if (Math.hypot(ev.clientX - sx, ev.clientY - sy) < DRAG_THRESHOLD) return;
        started = true;
        beginDrag();
        try { el.setPointerCapture(ev.pointerId); } catch (_) { /* ignore */ }
      }
      if (session) onDragMove(ev);
    };

    const onUp = async (ev) => {
      document.removeEventListener('pointermove', onMove);
      document.removeEventListener('pointerup', onUp);
      document.removeEventListener('pointercancel', onUp);
      try { el.releasePointerCapture(ev.pointerId); } catch (_) { /* ignore */ }
      if (!started || !session) return;
      await endDrag(ev);
    };

    const beginDrag = () => {
      const freshItems = getItems(containerEl, itemSelector);
      const idx = freshItems.indexOf(el);
      if (idx < 0) return;

      const slots = freshItems.map(it => it.getBoundingClientRect());
      const rect = slots[idx];

      const ghost = document.createElement('div');
      ghost.className = el.classList.contains('tile') ? 'tile dgs-slot' : 'chwrap dgs-slot';
      ghost.setAttribute('aria-hidden', 'true');
      ghost.style.width = `${rect.width}px`;
      ghost.style.height = `${rect.height}px`;
      ghost.style.minHeight = `${rect.height}px`;
      if (el.classList.contains('chwrap')) {
        ghost.innerHTML = '<div class="chcard"></div>';
      }

      containerEl.insertBefore(ghost, el);
      const ox = sx - rect.left;
      const oy = sy - rect.top;

      el.classList.add('dgs-dragging');
      el.style.width = `${rect.width}px`;
      el.style.height = `${rect.height}px`;
      el.style.left = `${rect.left}px`;
      el.style.top = `${rect.top}px`;
      el.style.transform = 'scale(0.97)';
      el.style.opacity = '0.85';
      document.body.appendChild(el);

      freshItems.forEach((it, i) => {
        if (i === idx) return;
        it.classList.add('dgs-shift');
        it.style.transition = NEIGHBOR_TRANSITION;
      });

      containerEl.classList.add('dgs-container');
      document.body.classList.add('dgs-active');
      window._sortDidDrag = false;

      session = {
        container: containerEl,
        items: freshItems,
        dragEl: el,
        dragIndex: idx,
        ghost,
        slots,
        hoverIndex: idx,
        ox,
        oy,
        order: freshItems.map(getId),
        moved: false,
      };
      activeSession = session;
    };

    const onDragMove = (ev) => {
      const { dragEl, slots, dragIndex, ox, oy } = session;
      dragEl.style.left = `${ev.clientX - ox}px`;
      dragEl.style.top = `${ev.clientY - oy}px`;

      const hi = hoverIndexFromPointer(slots, ev.clientX, ev.clientY, dragIndex);
      if (hi !== session.hoverIndex) {
        session.moved = hi !== dragIndex;
        applyNeighborTransforms(session, hi);
      }
    };

    const endDrag = async () => {
      const {
        container, items, dragEl, dragIndex, ghost, slots, hoverIndex, order, moved,
      } = session;

      const finalIndex = hoverIndex;
      const finalOrder = virtualOrder(order, dragIndex, finalIndex);
      const targetSlot = slots[finalIndex];
      const didMove = moved || finalIndex !== dragIndex;

      const fromX = parseFloat(dragEl.style.left) || 0;
      const fromY = parseFloat(dragEl.style.top) || 0;
      const toX = targetSlot.left;
      const toY = targetSlot.top;

      const finish = async () => {
        ghost.remove();
        resetShiftedItems(session);
        dragEl.classList.remove('dgs-dragging');
        dragEl.style.cssText = '';

        if (didMove) {
          window._sortDidDrag = true;
          commitDomOrder(container, items, dragIndex, dragEl, finalOrder);
          try {
            await onCommit(finalOrder);
          } catch (err) {
            console.error(err);
          }
        } else {
          const sortables = getItems(container, itemSelector);
          insertDraggedBack(session, sortables[dragIndex] || null);
        }

        container.classList.remove('dgs-container');
        document.body.classList.remove('dgs-active');
        if (activeSession === session) activeSession = null;
        requestAnimationFrame(() => { window._sortDidDrag = false; });
      };

      springSnap(dragEl, fromX, fromY, toX, toY, finish);
    };

    document.addEventListener('pointermove', onMove);
    document.addEventListener('pointerup', onUp);
    document.addEventListener('pointercancel', onUp);
  });
}
