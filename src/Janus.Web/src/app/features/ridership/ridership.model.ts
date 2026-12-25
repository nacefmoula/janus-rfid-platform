import { PassageCell, PassageSource } from '../../core/models/passage.model';
import { TransportMode } from '../../core/models/referential.model';
import { hourRank } from '../../core/utils/day-hours';

/** Ce que la personne regarde. Chaque filtre se combine aux autres, sans nouvelle lecture du serveur. */
export interface Selection {
  /** Première et dernière heure comprises, ou toute la journée. */
  readonly hours: readonly [number, number] | null;
  readonly mode: TransportMode | null;
  readonly line: string | null;
  /** Code d'un produit ; `UNKNOWN` pour un abonnement dont la vente n'est pas arrivée. */
  readonly product: string | null;
  readonly source: PassageSource | null;
}

export const UNKNOWN_PRODUCT = 'UNKNOWN';
export const WHOLE: Selection = { hours: null, mode: null, line: null, product: null, source: null };

export type Facet = 'hours' | 'line' | 'product';

export const productOf = (cell: PassageCell): string | null => (cell.refusal ? null : (cell.productCode ?? UNKNOWN_PRODUCT));

/** Vrai si la cellule répond aux filtres ; `except` laisse libre l'axe affiché, pour comparer le choix au reste. */
export function matches(cell: PassageCell, selection: Selection, modeOf: (line: string) => TransportMode, except?: Facet): boolean {
  const { hours, mode, line, product, source } = selection;
  if (source && cell.source !== source) return false;
  if (hours && except !== 'hours' && (hourRank(cell.hour) < hourRank(hours[0]) || hourRank(cell.hour) > hourRank(hours[1]))) return false;
  if (mode && except !== 'line' && modeOf(cell.lineCode) !== mode) return false;
  if (line && except !== 'line' && cell.lineCode !== line) return false;
  return !product || except === 'product' || productOf(cell) === product;
}

export const total = (cells: readonly PassageCell[]): number => cells.reduce((sum, cell) => sum + cell.count, 0);

/** Totaux par clé, du plus grand au plus petit. */
export function totalsBy<K extends string | number>(cells: readonly PassageCell[], key: (cell: PassageCell) => K | null): [K, number][] {
  const sums = new Map<K, number>();
  for (const cell of cells) {
    const k = key(cell);
    if (k !== null) sums.set(k, (sums.get(k) ?? 0) + cell.count);
  }
  return [...sums].sort((a, b) => b[1] - a[1]);
}

const UNITS = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000, 10_000];

/** Nombre de passages d'un point : assez petit pour voir la forme, assez grand pour rester lisible. */
export const unitFor = (count: number, wanted = 1600): number => UNITS.find(unit => count / unit <= wanted) ?? UNITS.at(-1)!;

/** Un point de la foule : il garde sa cellule, donc toutes ses propriétés, quand il change de place. */
export interface CrowdPoint {
  readonly cell: PassageCell;
  /** Retard de départ, de 0 à 1 : les points ne partent pas tous ensemble. */
  readonly delay: number;
}

/**
 * Transforme les cellules en points d'une même valeur. Les restes sont distribués aux plus grands : la somme des points est
 * juste à un point près, et une petite cellule n'est pas gonflée.
 */
export function toPoints(cells: readonly PassageCell[], unit: number): CrowdPoint[] {
  const wanted = Math.round(total(cells) / unit);
  const shares = cells.map((cell, index) => ({ cell, index, whole: Math.floor(cell.count / unit), rest: (cell.count % unit) / unit }));
  let missing = wanted - shares.reduce((sum, share) => sum + share.whole, 0);
  for (const share of [...shares].sort((a, b) => b.rest - a.rest || a.index - b.index)) {
    if (missing-- <= 0) break;
    share.whole++;
  }
  let rank = 0;
  return shares.flatMap(({ cell, whole }) => Array.from({ length: whole }, () => ({ cell, delay: ((rank++ * 0.618034) % 1) })));
}
