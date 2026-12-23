import { Holiday, HolidayEvent, LineVersion, PriceGrid, Product, ProfileVersion, ReferentialTrace, TransportMode } from '../../app/core/models/referential.model';
import { Answers } from '../server';

export const TODAY = '2026-12-22';
const TRACE: ReferentialTrace = { reason: 'Ouverture du réseau', createdBy: 'nour.ayari', createdAt: '2026-01-05T08:00:00Z' };
const FROM = { version: 1, effectiveFrom: '2026-01-06', status: 'ACTIVE' as const, organizationCode: 'DEMO-TRANSIT' };

const line = (lineCode: string, mode: TransportMode, color: string, name: string, stops: readonly string[]): LineVersion => ({
  ...FROM, ...TRACE, lineCode, mode, color, name, defaultSectionCode: 'S01', sections: stops.map((stop, index) => ({ position: index + 1, code: `S0${index + 1}`, name: stop }))
});

/** Un métro, un train et un bus, de quoi voir chaque cas du réseau. */
export const LINES: readonly LineVersion[] = [
  line('4', 'METRO', '#0f7b3c', 'Place de Barcelone, Kheireddine', ['Place de Barcelone', 'République', 'Bardo', 'Kheireddine']),
  line('TGM', 'TRAIN', '#1f4e9e', 'Tunis Marine, La Marsa', ['Tunis Marine', 'La Goulette', 'Sidi Bou Saïd', 'La Marsa']),
  line('20B', 'BUS', '#c2410c', 'Passage, Aouina', ['Passage', 'Charguia', 'Aouina'])
];

const profile = (profileCode: string, nature: ProfileVersion['nature'], name: string, endOfYear: string | null = null): ProfileVersion => ({ ...FROM, ...TRACE, profileCode, nature, name, endOfYear });
export const PROFILES: readonly ProfileVersion[] = [
  profile('CIVIL', 'CIVIL', 'Civil'), profile('SCOLAIRE', 'SCHOOL', 'Scolaire', '06-30'), profile('UNIVERSITAIRE', 'UNIVERSITY', 'Universitaire', '07-31'), profile('GRAT-HANDICAP', 'FREE', 'Gratuité handicap')
];

const product = (code: string, name: string, durationDays: number, lineCode: string | null): Product => ({
  ...TRACE, organizationCode: 'DEMO-TRANSIT', code, name, durationDays, variant: 'ALL_DAYS', wholeNetwork: !lineCode, lines: lineCode ? [{ lineCode, sectionCodes: ['S01', 'S02', 'S03'] }] : []
});
export const PRODUCTS: readonly Product[] = [product('RESEAU-30', 'Réseau 30 jours', 30, null), product('L4-30', 'Ligne 4, 30 jours', 30, '4')];

export const GRID: PriceGrid = {
  ...TRACE, organizationCode: 'DEMO-TRANSIT', version: 2, effectiveFrom: '2026-01-06', newCardFeeMillimes: 5000,
  prices: PRODUCTS.flatMap((item, row) => PROFILES.map((who, column) => ({ productCode: item.code, profileCode: who.profileCode, priceMillimes: [[60_000, 20_000, 30_000, 0], [30_000, 10_000, 15_000, 0]][row][column] })))
};

const HOLIDAYS: readonly Holiday[] = [{ day: '2027-01-01', name: 'Jour de l\'An' }, { day: '2027-03-20', name: 'Fête de l\'Indépendance' }];
const EVENTS: readonly HolidayEvent[] = HOLIDAYS.map((holiday, index) => ({ ...TRACE, ...holiday, id: index + 1, action: 'ADDED', movedFrom: null }));

export const NETWORK: Answers = {
  'GET lines': { organizationCode: 'DEMO-TRANSIT', serviceDay: TODAY, lines: LINES },
  'GET profiles': { organizationCode: 'DEMO-TRANSIT', serviceDay: TODAY, profiles: PROFILES },
  'GET products': PRODUCTS,
  'GET price-grids': GRID,
  'GET holidays': { organizationCode: 'DEMO-TRANSIT', from: null, to: null, holidays: HOLIDAYS },
  'GET holidays/events': EVENTS
};
