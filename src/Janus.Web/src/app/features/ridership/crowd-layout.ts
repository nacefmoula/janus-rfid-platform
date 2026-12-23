import { hourRank } from '../../core/utils/day-hours';
import { CrowdPoint, productOf } from './ridership.model';

export type CrowdView = 'hours' | 'lines' | 'products' | 'answers';

export interface Placed {
  readonly x: number;
  readonly y: number;
}

/** Endroit du dessin que l'on peut survoler ou choisir. */
export interface Zone {
  readonly key: string;
  readonly left: number;
  readonly top: number;
  readonly width: number;
  readonly height: number;
  readonly points: number;
}

export interface Caption {
  readonly key: string;
  readonly x: number;
  readonly y: number;
  readonly align: 'center' | 'left';
}

export interface CrowdLayout {
  /** Écart entre deux points, en pixels. */
  readonly step: number;
  readonly places: ReadonlyMap<CrowdPoint, Placed>;
  readonly zones: readonly Zone[];
  readonly captions: readonly Caption[];
  /** Repère de la période comparée, sous les colonnes. */
  readonly ghosts: readonly { readonly left: number; readonly top: number; readonly width: number; readonly height: number }[];
}

interface Frame {
  readonly width: number;
  readonly height: number;
}

const AXIS = 30;
const NARROW = 620;

function groupPoints(points: readonly CrowdPoint[], key: (point: CrowdPoint) => string): Map<string, CrowdPoint[]> {
  const groups = new Map<string, CrowdPoint[]>();
  for (const point of points) {
    const k = key(point);
    const group = groups.get(k);
    if (group) group.push(point);
    else groups.set(k, [point]);
  }
  return groups;
}

/** Une colonne de points par heure, avec en repère la hauteur de la période comparée. */
export function byHour(points: readonly CrowdPoint[], hours: readonly number[], reference: ReadonlyMap<number, number>, { width, height }: Frame): CrowdLayout {
  const groups = groupPoints(points, point => String(point.cell.hour));
  const column = width / Math.max(1, hours.length);
  const base = height - AXIS;
  const highest = Math.max(1, ...[...groups.values()].map(group => group.length), ...reference.values());
  let step = 14;
  const perRow = (): number => Math.max(1, Math.floor((column - 6) / step));
  while (step > 2 && Math.ceil(highest / perRow()) * step > base - 26) step -= 0.1;
  const across = perRow();
  const places = new Map<CrowdPoint, Placed>();
  const zones: Zone[] = [];
  const captions: Caption[] = [];
  const ghosts: { left: number; top: number; width: number; height: number }[] = [];
  hours.forEach((hour, index) => {
    const left = index * column + (column - across * step) / 2;
    const group = [...(groups.get(String(hour)) ?? [])].sort((a, b) => a.cell.lineCode.localeCompare(b.cell.lineCode));
    group.forEach((point, rank) => places.set(point, { x: left + ((rank % across) + 0.5) * step, y: base - (Math.floor(rank / across) + 0.5) * step }));
    const ghost = ((reference.get(hour) ?? 0) / across) * step;
    if (ghost > 0) ghosts.push({ left: left - 2, top: base - ghost, width: across * step + 4, height: ghost });
    zones.push({ key: String(hour), left: index * column, top: 0, width: column, height, points: group.length });
    // Colonnes étroites : une heure sur deux, les noms ne se touchent pas.
    if (column >= 32 || index % 2 === 0) captions.push({ key: String(hour), x: (index + 0.5) * column, y: base + 6, align: 'center' });
  });
  return { step, places, zones, captions, ghosts };
}

/** Une bande de points par ligne, la plus chargée en haut. */
export function byLine(points: readonly CrowdPoint[], { width, height }: Frame): CrowdLayout {
  const groups = [...groupPoints(points, point => point.cell.lineCode)].sort((a, b) => b[1].length - a[1].length);
  const row = height / Math.max(1, groups.length);
  const left = width < NARROW ? 64 : 210;
  const room = width - left - 84;
  const longest = Math.max(1, ...groups.map(([, group]) => group.length));
  let rows = 1;
  let step = 1;
  for (; rows < 12; rows++) {
    step = Math.min(10, (row - 8) / rows);
    if (Math.ceil(longest / rows) * step <= room) break;
  }
  step = Math.max(1.2, Math.min(step, room / Math.ceil(longest / rows)));
  const places = new Map<CrowdPoint, Placed>();
  const zones: Zone[] = [];
  const captions: Caption[] = [];
  groups.forEach(([line, group], index) => {
    const top = index * row + (row - rows * step) / 2;
    group
      .sort((a, b) => hourRank(a.cell.hour) - hourRank(b.cell.hour))
      .forEach((point, rank) => places.set(point, { x: left + (Math.floor(rank / rows) + 0.5) * step, y: top + ((rank % rows) + 0.5) * step }));
    zones.push({ key: line, left: 0, top: index * row, width, height: row, points: group.length });
    captions.push({ key: line, x: 8, y: (index + 0.5) * row, align: 'left' });
  });
  return { step, places, zones, captions, ghosts: [] };
}

/** Angle d'or : les points remplissent un disque sans laisser de trou. */
const GOLDEN = Math.PI * (3 - Math.sqrt(5));

/** Un disque de points par groupe ; la surface dit le nombre. */
function asDiscs(groups: readonly (readonly [string, CrowdPoint[]])[], { width, height }: Frame): CrowdLayout {
  const narrow = width < NARROW;
  const label = narrow ? 0 : 62;
  const cell = narrow ? height / Math.max(1, groups.length) : width / Math.max(1, groups.length);
  const largest = Math.max(1, ...groups.map(([, group]) => group.length));
  const radius = (count: number, step: number): number => 0.57 * step * Math.sqrt(count);
  let step = 9;
  // Un très grand groupe a droit à plus de place que les autres : seule la somme des largeurs compte.
  const widths = (): number[] => groups.map(([, group]) => Math.max(narrow ? 0 : 118, radius(group.length, step) * 2 + 24));
  if (narrow) while (step > 1.4 && radius(largest, step) * 2 > Math.min(cell - 8, width - 170)) step -= 0.1;
  else while (step > 1.4 && (widths().reduce((sum, w) => sum + w, 0) > width || radius(largest, step) * 2 > height - label - 12)) step -= 0.1;
  const places = new Map<CrowdPoint, Placed>();
  const zones: Zone[] = [];
  const captions: Caption[] = [];
  const columns = widths();
  const free = narrow ? 0 : Math.max(0, (width - columns.reduce((sum, w) => sum + w, 0)) / (groups.length + 1));
  let x = free;
  groups.forEach(([key, group], index) => {
    const centre = narrow ? { x: 160 + radius(largest, step), y: (index + 0.5) * cell } : { x: x + columns[index] / 2, y: (height - label) / 2 };
    group.forEach((point, rank) => {
      const r = 0.57 * step * Math.sqrt(rank + 0.5);
      places.set(point, { x: centre.x + r * Math.cos(rank * GOLDEN), y: centre.y + r * Math.sin(rank * GOLDEN) });
    });
    zones.push(
      narrow
        ? { key, left: 0, top: index * cell, width, height: cell, points: group.length }
        : { key, left: x, top: 0, width: columns[index], height, points: group.length }
    );
    captions.push(narrow ? { key, x: 8, y: (index + 0.5) * cell, align: 'left' } : { key, x: centre.x, y: height - label + 4, align: 'center' });
    x += columns[index] + free;
  });
  return { step, places, zones, captions, ghosts: [] };
}

export function byProduct(points: readonly CrowdPoint[], frame: Frame): CrowdLayout {
  const accepted = points.filter(point => !point.cell.refusal);
  return asDiscs([...groupPoints(accepted, point => productOf(point.cell)!)].sort((a, b) => b[1].length - a[1].length), frame);
}

export const ACCEPTED = 'ACCEPTED';

export function byAnswer(points: readonly CrowdPoint[], frame: Frame): CrowdLayout {
  const groups = [...groupPoints(points, point => point.cell.refusal ?? ACCEPTED)];
  const rank = ([key, group]: [string, CrowdPoint[]]): number => (key === ACCEPTED ? Infinity : group.length);
  return asDiscs(groups.sort((a, b) => (rank(b) > rank(a) ? 1 : -1)), frame);
}
