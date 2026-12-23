import { PassageCell } from '../models/passage.model';
import { TransportMode } from '../models/referential.model';

/** Première heure de la journée de service : 3 h du matin. */
export const DAY_START = 3;

/** Rang d'une heure dans la journée de service : 3 h vaut 0, 2 h du matin vaut 23. */
export const hourRank = (hour: number): number => (hour - DAY_START + 24) % 24;

export const MODES: readonly TransportMode[] = ['METRO', 'TRAIN', 'BUS'];

export interface HourColumn {
  readonly hour: number;
  readonly byMode: Readonly<Record<TransportMode, number>>;
  readonly total: number;
}

/** Colonnes du ruban : de la première à la dernière heure utile, toujours au moins de 5 h à minuit. */
export function hourColumns(cells: readonly PassageCell[], modeOf: (line: string) => TransportMode): HourColumn[] {
  const byRank = new Map<number, Record<TransportMode, number>>();
  let first = hourRank(5);
  let last = hourRank(23);
  for (const cell of cells) {
    const rank = hourRank(cell.hour);
    first = Math.min(first, rank);
    last = Math.max(last, rank);
    const sums = byRank.get(rank) ?? { METRO: 0, TRAIN: 0, BUS: 0 };
    sums[modeOf(cell.lineCode)] += cell.count;
    byRank.set(rank, sums);
  }
  return Array.from({ length: last - first + 1 }, (_, index) => {
    const rank = first + index;
    const byMode = byRank.get(rank) ?? { METRO: 0, TRAIN: 0, BUS: 0 };
    return { hour: (rank + DAY_START) % 24, byMode, total: byMode.METRO + byMode.TRAIN + byMode.BUS };
  });
}
