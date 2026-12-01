const GAP = 12;

export function galleryAspect(value) {
  return Math.max(0.4, Math.min(Number(value) || 1.4, 2.6));
}

export function layoutGallery(arts, width, columns) {
  const cardWidth = Math.max(2, (width - GAP * (columns - 1)) / columns);
  const heights = Array(columns).fill(0);
  let tallest = 0;
  const cards = arts.map(art => {
    const column = heights.indexOf(Math.min(...heights));
    const top = heights[column];
    const height = Math.ceil(2 + (cardWidth - 2) * galleryAspect(art.aspect));
    heights[column] += height + GAP;
    tallest = Math.max(tallest, height);
    return { top, height, left: column * (cardWidth + GAP) };
  });
  return { cards, cardWidth, tallest, height: Math.max(...heights) };
}

export function galleryRange(layout, upper, lower) {
  const { cards, tallest } = layout;
  let start = 0;
  let end = cards.length;
  // Card starts are monotonic. A card can intersect the window only if it starts
  // within one maximum card height of its top.
  while (start < end) {
    const mid = Math.floor((start + end) / 2);
    if (cards[mid].top + tallest < upper) start = mid + 1;
    else end = mid;
  }
  const indices = [];
  for (let i = start; i < cards.length && cards[i].top <= lower; i++) {
    if (cards[i].top + cards[i].height >= upper) indices.push(i);
  }
  return indices;
}
