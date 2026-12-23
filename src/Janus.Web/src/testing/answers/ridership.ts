import { LivePassages, PassageCell, PassageStatistics, RecentPassage, SectionPassages, TerminalPosition } from '../../app/core/models/passage.model';
import { Answers } from '../server';
import { TODAY } from './network';

/** Passages du jour : heure, ligne, produit, refus, nombre. Tout le reste s'en déduit. */
export const CELLS: readonly PassageCell[] = (
  [
    [7, '4', 'RESEAU-30', null, 40], [7, '4', 'L4-30', null, 20], [7, 'TGM', 'RESEAU-30', null, 25], [7, '20B', 'RESEAU-30', null, 10],
    [8, '4', 'RESEAU-30', null, 30], [8, '4', null, 'ALREADY_VALIDATED', 4], [8, '20B', 'RESEAU-30', null, 12],
    [17, 'TGM', 'RESEAU-30', null, 35], [17, '4', 'L4-30', null, 18], [17, 'TGM', null, 'SUBSCRIPTION_NOT_IN_PERIOD', 6]
  ] as const
).map(([hour, lineCode, productCode, refusal, count]) => ({ hour, lineCode, productCode, refusal, count }));

const sum = (cells: readonly PassageCell[]) => cells.reduce((total, cell) => total + cell.count, 0);
const counts = (cells: readonly PassageCell[]) => ({ accepted: sum(cells.filter(cell => !cell.refusal)), refused: sum(cells.filter(cell => cell.refusal)) });
const by = <K extends string | number>(cells: readonly PassageCell[], key: (cell: PassageCell) => K): [K, PassageCell[]][] => [
  ...cells.reduce((groups, cell) => groups.set(key(cell), [...(groups.get(key(cell)) ?? []), cell]), new Map<K, PassageCell[]>())
];
/** Les trois quarts des passages au premier arrêt de la ligne, le reste au suivant. */
const sectionsOf = (cells: readonly PassageCell[]): SectionPassages[] =>
  by(cells, cell => cell.lineCode).flatMap(([lineCode, own]) => {
    const { accepted, refused } = counts(own);
    const first = Math.round(accepted * 0.75);
    return [{ lineCode, sectionCode: 'S01', accepted: first, refused }, { lineCode, sectionCode: 'S02', accepted: accepted - first, refused: 0 }];
  });

/** Statistiques calculées des cellules, comme le fait le serveur. */
export function statisticsOf(from: string, to: string, cells: readonly PassageCell[] = CELLS): PassageStatistics {
  const hours = by(cells, cell => cell.hour).map(([hour, own]) => ({ hour, ...counts(own) }));
  return {
    organizationCode: 'DEMO-TRANSIT', from, to, ...counts(cells), cards: 120, days: [{ day: to, ...counts(cells) }], hours,
    weekHours: hours.map(hour => ({ weekday: 2, ...hour })), lines: by(cells, cell => cell.lineCode).map(([lineCode, own]) => ({ lineCode, ...counts(own) })), sections: sectionsOf(cells),
    products: by(cells.filter(cell => !cell.refusal), cell => cell.productCode ?? '').map(([productCode, own]) => ({ productCode, accepted: sum(own) })),
    refusals: by(cells.filter(cell => cell.refusal), cell => cell.refusal!).map(([reason, own]) => ({ reason, refused: sum(own) })), cells
  };
}

const terminal = (terminalCode: string, lineCode: string, sectionCode: string, accepted: number, refused: number): TerminalPosition => ({ terminalCode, lineCode, sectionCode, at: '2026-12-22T16:40:00Z', accepted, refused });
const recent = (id: number, terminalCode: string, lineCode: string, accepted: boolean, reason: string): RecentPassage => ({
  id, at: '2026-12-22T16:40:00Z', terminalCode, lineCode, sectionCode: 'S02', accepted, reason, productCode: accepted ? 'RESEAU-30' : null, cardEnd: `0A${id}F`
});

export const LIVE: LivePassages = {
  organizationCode: 'DEMO-TRANSIT', serviceDay: TODAY, at: '2026-12-22T16:45:00Z', ...counts(CELLS), lastHour: { accepted: 53, refused: 6 }, sameTimeLastWeek: { accepted: 150, refused: 10 },
  lines: by(CELLS, cell => cell.lineCode).map(([lineCode, own]) => ({ lineCode, ...counts(own) })), sections: sectionsOf(CELLS), cells: CELLS,
  terminals: [terminal('METRO-4-01', '4', 'S03', 108, 4), terminal('METRO-4-02', '4', 'S03', 0, 0), terminal('TGM-01', 'TGM', 'S04', 60, 6), terminal('BUS-20B-01', '20B', 'S01', 22, 0)],
  recent: [recent(3, 'TGM-01', 'TGM', false, 'SUBSCRIPTION_NOT_IN_PERIOD'), recent(2, 'METRO-4-01', '4', true, 'SUBSCRIPTION_VALID')]
};

export const RIDERSHIP: Answers = {
  'GET passages/live': LIVE,
  'GET passages/statistics': request => statisticsOf(
    request.params.get('from')!, request.params.get('to')!, CELLS.filter(cell => !request.params.get('line') || cell.lineCode === request.params.get('line'))
  )
};
