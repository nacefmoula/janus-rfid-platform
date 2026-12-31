import { LivePassages, PassageCell, PassageSource, PassageStatistics, RecentPassage, SectionPassages, TerminalPosition, atTerminal } from '../../app/core/models/passage.model';
import { Answers } from '../server';
import { TODAY } from './network';

/** Passages du jour : heure, ligne, produit, refus, nombre. Tout le reste s'en déduit. */
export const CELLS: readonly PassageCell[] = (
  [
    [7, '4', 'RESEAU-30', null, 40], [7, '4', 'L4-30', null, 20], [7, 'TGM', 'RESEAU-30', null, 25], [7, '20B', 'RESEAU-30', null, 10],
    [8, '4', 'RESEAU-30', null, 30], [8, '4', null, 'ALREADY_VALIDATED', 4], [8, '20B', 'RESEAU-30', null, 12],
    [17, 'TGM', 'RESEAU-30', null, 35], [17, '4', 'L4-30', null, 18], [17, 'TGM', null, 'SUBSCRIPTION_NOT_IN_PERIOD', 6]
  ] as const
).map(([hour, lineCode, productCode, refusal, count]) => ({ hour, lineCode, productCode, refusal, count, source: 'CARD' }));

/** Autocollants scannés, ajoutés aux passages des bornes. */
export const SCANS: readonly PassageCell[] = ([[8, '20B', 40], [17, '20B', 6], [17, '?', 4]] as const).map(([hour, lineCode, count]) => ({
  hour, lineCode, productCode: 'RESEAU-30', refusal: null, count, source: 'PASS'
}));

/** Titres QR lus par les bornes. */
export const READINGS: readonly PassageCell[] = ([[8, '4', null, 16], [17, '4', 'ALREADY_USED', 4]] as const).map(([hour, lineCode, refusal, count]) => ({
  hour, lineCode, productCode: refusal ? null : 'RESEAU-30', refusal, count, source: 'READER'
}));

const sum = (cells: readonly PassageCell[]) => cells.reduce((total, cell) => total + cell.count, 0);
const counts = (cells: readonly PassageCell[]) => ({ accepted: sum(cells.filter(cell => !cell.refusal)), refused: sum(cells.filter(cell => cell.refusal)) });
const by = <K extends string | number>(cells: readonly PassageCell[], key: (cell: PassageCell) => K): [K, PassageCell[]][] => [
  ...cells.reduce((groups, cell) => groups.set(key(cell), [...(groups.get(key(cell)) ?? []), cell]), new Map<K, PassageCell[]>())
];
/** Les trois quarts des passages au premier arrêt de la ligne, le reste au suivant. */
const sectionsOf = (cells: readonly PassageCell[]): SectionPassages[] =>
  by(cells.filter(atTerminal), cell => cell.lineCode).flatMap(([lineCode, own]) => {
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
    refusals: by(cells.filter(cell => cell.refusal), cell => cell.refusal!).map(([reason, own]) => ({ reason, refused: sum(own) })), cells,
    sources: by(cells, (cell): PassageSource => cell.source).map(([source, own]) => ({ source, ...counts(own), holders: source === 'CARD' ? 120 : 31 })), coverage: { checked: 0, scanned: 0, paper: 0 }
  };
}

const terminal = (terminalCode: string, lineCode: string, sectionCode: string, accepted: number, refused: number): TerminalPosition => ({ terminalCode, lineCode, sectionCode, at: '2026-12-22T16:40:00Z', accepted, refused });
const recent = (id: number, terminalCode: string, lineCode: string, accepted: boolean, reason: string): RecentPassage => ({
  id, at: '2026-12-22T16:40:00Z', terminalCode, lineCode, sectionCode: 'S02', accepted, reason, productCode: accepted ? 'RESEAU-30' : null, cardEnd: `0A${id}F`, source: 'CARD'
});

export const LIVE: LivePassages = {
  organizationCode: 'DEMO-TRANSIT', serviceDay: TODAY, at: '2026-12-22T16:45:00Z', ...counts(CELLS), lastHour: { accepted: 53, refused: 6 }, sameTimeLastWeek: { accepted: 150, refused: 10, boardings: 0 },
  lines: by(CELLS, cell => cell.lineCode).map(([lineCode, own]) => ({ lineCode, ...counts(own) })), sections: sectionsOf(CELLS), cells: CELLS,
  terminals: [terminal('METRO-4-01', '4', 'S03', 108, 4), terminal('METRO-4-02', '4', 'S03', 0, 0), terminal('TGM-01', 'TGM', 'S04', 60, 6), terminal('BUS-20B-01', '20B', 'S01', 22, 0)],
  recent: [recent(3, 'TGM-01', 'TGM', false, 'SUBSCRIPTION_NOT_IN_PERIOD'), recent(2, 'METRO-4-01', '4', true, 'SUBSCRIPTION_VALID')], passBoardings: 0, buses: 0
};

/** La même journée avec cinquante autocollants scannés dans trois bus. */
const TOGETHER = [...CELLS, ...SCANS];
export const LIVE_WITH_SCANS: LivePassages = {
  ...LIVE, ...counts(TOGETHER), cells: TOGETHER, passBoardings: 50, buses: 3,
  recent: [{ id: 3, at: '2026-12-22T16:41:00Z', terminalCode: 'BUS-20B-Q1', lineCode: '20B', sectionCode: null, accepted: true, reason: 'BOARDED', productCode: 'RESEAU-30', cardEnd: null, source: 'PASS' }, ...LIVE.recent]
};
export const statisticsWithScans = (from: string, to: string, checked = 80): PassageStatistics => ({ ...statisticsOf(from, to, TOGETHER), coverage: { checked, scanned: checked / 2, paper: checked / 5 } });

export const RIDERSHIP: Answers = {
  'GET passages/live': LIVE,
  'GET passages/statistics': request => statisticsOf(
    request.params.get('from')!, request.params.get('to')!, CELLS.filter(cell => !request.params.get('line') || cell.lineCode === request.params.get('line'))
  )
};
