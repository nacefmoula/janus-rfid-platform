/** Un point de passage de l'argent : un guichet, un produit, un mois. */
export interface FlowNode {
  readonly key: string;
  readonly name: string;
  readonly color: string;
  readonly value: number;
}

/** Argent qui va d'un point au suivant. */
export interface FlowLink {
  readonly from: string;
  readonly to: string;
  readonly value: number;
}

export interface FlowPlan {
  readonly columns: readonly (readonly FlowNode[])[];
  /** Liens entre deux colonnes voisines. */
  readonly links: readonly (readonly FlowLink[])[];
}

export interface PlacedNode extends FlowNode {
  readonly x: number;
  readonly y: number;
  readonly width: number;
  readonly height: number;
}

export interface Ribbon extends FlowLink {
  readonly path: string;
  readonly color: string;
  readonly caption: string;
  /** Milieu du ruban aux deux bouts : le chemin d'une pièce qui le suit. */
  readonly start: readonly [number, number];
  readonly end: readonly [number, number];
}

export interface FlowDrawing {
  readonly nodes: readonly PlacedNode[];
  readonly ribbons: readonly (readonly Ribbon[])[];
}

const GAP = 7;
const WIDEST_GAP = 34;
const NARROW = 640;

const sum = (values: readonly number[]): number => values.reduce((all, value) => all + value, 0);

/** Garde les plus gros points et réunit les autres sous un seul nom. */
export function gather<T>(items: readonly T[], keyOf: (item: T) => string, valueOf: (item: T) => number, most: number, rest: string): (item: T) => string {
  const totals = new Map<string, number>();
  for (const item of items) totals.set(keyOf(item), (totals.get(keyOf(item)) ?? 0) + valueOf(item));
  if (totals.size <= most) return keyOf;
  const kept = new Set([...totals].sort(([, a], [, b]) => b - a).slice(0, most - 1).map(([key]) => key));
  return item => (kept.has(keyOf(item)) ? keyOf(item) : rest);
}

/**
 * Dessine l'argent à l'échelle : la largeur d'un ruban est son montant. Un bloc trop petit pour porter son nom reçoit la hauteur
 * minimale ; ses rubans, eux, gardent leur vraie largeur.
 */
export function drawFlow(plan: FlowPlan, width: number, height: number, format: (value: number) => string): FlowDrawing {
  const columns = plan.columns.map(column => column.filter(node => node.value > 0));
  if (width <= 0 || height <= 0 || columns.some(column => !column.length)) return { nodes: [], ribbons: [] };
  const crowded = Math.max(...columns.map(column => column.length));
  const least = Math.min(46, (height - 2) / crowded - GAP);
  const scale = Math.min(...columns.map(column => scaleOf(column, height, least)));
  const block = width < NARROW ? width * 0.3 : Math.min(210, Math.max(156, width * 0.165));
  const step = (width - block) / Math.max(1, columns.length - 1);
  const placed = columns.map((column, index) => place(column, index * step, block, height, least, scale));

  const ribbons = plan.links.map((links, index) => {
    const left = tray(placed[index], scale);
    const right = tray(placed[index + 1], scale);
    const order = (column: readonly PlacedNode[], key: string): number => column.findIndex(node => node.key === key);
    return [...links]
      .filter(link => link.value > 0 && left.has(link.from) && right.has(link.to))
      .sort((a, b) => order(placed[index], a.from) - order(placed[index], b.from) || order(placed[index + 1], a.to) - order(placed[index + 1], b.to))
      .map(link => ribbon(link, left.get(link.from)!, right.get(link.to)!, link.value * scale, index === 0, format));
  });
  return { nodes: placed.flat(), ribbons };
}

interface Tray {
  readonly node: PlacedNode;
  /** Prochaine place libre sur le bord du bloc. */
  offset: number;
}

const tray = (nodes: readonly PlacedNode[], scale: number): Map<string, Tray> =>
  new Map(nodes.map(node => [node.key, { node, offset: node.y + (node.height - node.value * scale) / 2 }]));

/** Plus grande échelle qui fait tenir la colonne. */
function scaleOf(column: readonly FlowNode[], height: number, least: number): number {
  let low = 0;
  let high = height / sum(column.map(node => node.value));
  for (let turn = 0; turn < 40; turn++) {
    const middle = (low + high) / 2;
    const needed = sum(column.map(node => Math.max(least, node.value * middle))) + GAP * (column.length - 1);
    if (needed > height - 2) high = middle;
    else low = middle;
  }
  return low;
}

function place(column: readonly FlowNode[], x: number, width: number, height: number, least: number, scale: number): PlacedNode[] {
  const heights = column.map(node => Math.max(least, node.value * scale));
  const free = (height - 2 - sum(heights)) / Math.max(1, column.length - 1);
  const gap = column.length > 1 ? Math.min(free, WIDEST_GAP) : 0;
  let y = 1 + (height - 2 - sum(heights) - gap * (column.length - 1)) / 2;
  return column.map((node, index) => {
    const placed = { ...node, x, y, width, height: heights[index] };
    y += heights[index] + gap;
    return placed;
  });
}

function ribbon(link: FlowLink, left: Tray, right: Tray, thickness: number, colorOfTarget: boolean, format: (value: number) => string): Ribbon {
  const band = Math.max(0.8, thickness);
  const [x0, y0, x1, y1] = [left.node.x + left.node.width, left.offset, right.node.x, right.offset];
  left.offset += thickness;
  right.offset += thickness;
  const middle = (x0 + x1) / 2;
  const n = (value: number): string => value.toFixed(1);
  return {
    ...link,
    color: (colorOfTarget ? right : left).node.color,
    caption: `${left.node.name}, ${right.node.name} : ${format(link.value)}`,
    path: `M${n(x0)} ${n(y0)}C${n(middle)} ${n(y0)} ${n(middle)} ${n(y1)} ${n(x1)} ${n(y1)}V${n(y1 + band)}C${n(middle)} ${n(y1 + band)} ${n(middle)} ${n(y0 + band)} ${n(x0)} ${n(y0 + band)}Z`,
    start: [x0, y0 + band / 2],
    end: [x1, y1 + band / 2]
  };
}

/** Point du ruban au temps `t`, de 0 à 1, sur la même courbe que ses bords. */
export function alongRibbon({ start: [x0, y0], end: [x1, y1] }: Pick<Ribbon, 'start' | 'end'>, t: number): [number, number] {
  const middle = (x0 + x1) / 2;
  const u = 1 - t;
  return [u ** 3 * x0 + 3 * u * u * t * middle + 3 * u * t * t * middle + t ** 3 * x1, (u ** 3 + 3 * u * u * t) * y0 + (3 * u * t * t + t ** 3) * y1];
}
