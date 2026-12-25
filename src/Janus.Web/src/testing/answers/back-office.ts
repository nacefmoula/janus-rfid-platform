import { Holder } from '../../app/core/models/counter.model';
import { FieldActivity, FieldReport } from '../../app/core/models/field.model';
import { Sale, SaleAnomaly } from '../../app/core/models/sale.model';
import { TeamAccount } from '../../app/core/services/accounts-api.service';
import { Equipment } from '../../app/core/services/terminals-api.service';
import { Answers } from '../server';
import { TODAY } from './network';

export const CARD = '04AABBCCDDEEFF';
export const LOST_CARD = '04112233445566';
const AT = `${TODAY}T08:30:00Z`;

export const CARDS: Answers = {
  'GET /api/cards': {
    items: [{ uid: CARD, status: 'Active', label: 'Sana Trabelsi' }, { uid: LOST_CARD, status: 'Revoked', label: '' }], page: 1, pageSize: 25, totalCount: 27, totalPages: 2
  },
  [`GET /api/cards/${CARD}`]: { uid: CARD, organizationCode: 'DEMO-TRANSIT', status: 'Active', label: 'Sana Trabelsi', balanceMillimes: 0, transactionsCount: 0, limit: 50, offset: 0, transactions: [] },
  [`GET /api/cards/${CARD}/holder`]: { holderId: 7 },
  [`GET sales?cardUid=${CARD}`]: { items: [], nextAfterId: null },
  [`GET sales?cardUid=${CARD}&type=CARD_ISSUE`]: { items: [], nextAfterId: null }
};

export const HOLDER: Holder = {
  id: 7, revision: 3, erased: false, lastName: 'Trabelsi', firstName: 'Sana', birthDate: '2008-04-12', retentionEndsOn: '2027-12-20',
  proofs: [
    { id: 1, profileCode: 'SCOLAIRE', documentReference: 'ATT-2026-118', issuer: 'Lycée Bourguiba', lastValidDay: '2027-06-30', status: 'VALID' },
    { id: 2, profileCode: 'SCOLAIRE', documentReference: null, issuer: null, lastValidDay: '2026-06-30', status: 'EXPIRED' }
  ]
};

export const CLIENTS: Answers = {
  ...CARDS,
  'GET holders/purge-preview': { retentionDays: 365, dueCount: 1 },
  'POST holders/search': { items: [{ id: 7, lastName: 'Trabelsi', firstName: 'Sana', birthDate: '2008-04-12' }], totalCount: 12 },
  'GET holders/7': HOLDER,
  'GET holders/7/cards': [{ cardUid: CARD, state: 'USABLE', replacementCardUid: null }, { cardUid: LOST_CARD, state: 'LOST', replacementCardUid: CARD }]
};

const sale = (id: number, change: Partial<Sale> = {}): Sale => ({
  id, counterCode: 'GUICHET-BARCELONE', saleNumber: id, type: 'SUBSCRIPTION', serviceDay: TODAY, soldAt: AT, cardUid: CARD, profileCode: 'CIVIL', productCode: 'RESEAU-30',
  firstServiceDay: TODAY, lastServiceDay: '2027-01-20', replacedCardUid: null, amountMillimes: 60_000, result: 'RECORDED', ...change
});

export const REVENUE: Answers = {
  'GET sales/summary': {
    from: '2026-11-23', to: TODAY, totalCount: 3, totalAmountMillimes: 125_000,
    types: [{ type: 'SUBSCRIPTION', count: 2, amountMillimes: 120_000 }, { type: 'NEW_CARD_FEE', count: 1, amountMillimes: 5000 }, { type: 'CARD_ISSUE', count: 0, amountMillimes: 0 }],
    days: [{ serviceDay: '2026-12-21', count: 1, amountMillimes: 60_000 }, { serviceDay: TODAY, count: 2, amountMillimes: 65_000 }],
    counters: [{ counterCode: 'GUICHET-BARCELONE', count: 2, amountMillimes: 65_000 }, { counterCode: 'GUICHET-REPUBLIQUE', count: 1, amountMillimes: 60_000 }]
  },
  'GET sales': { items: [sale(3), sale(2, { type: 'NEW_CARD_FEE', amountMillimes: 5000, result: 'ANOMALY' })], nextAfterId: 2 }
};

const anomaly = (id: number, type: string, change: Partial<SaleAnomaly> = {}): SaleAnomaly => ({
  id, type, counterCode: 'GUICHET-REPUBLIQUE', saleId: id, saleNumber: 40 + id, cardUid: CARD, detail: null, detectedAt: AT, ...change
});

export const ANOMALIES: Answers = {
  'GET sale-anomalies': { items: [anomaly(3, 'SALE_SEQUENCE_GAP', { cardUid: null }), anomaly(2, 'SALE_PROOF_MISSING'), anomaly(1, 'SALE_PROOF_MISSING')], nextAfterId: 1 },
  'GET sale-anomalies?afterId=1': { items: [anomaly(0, 'SALE_TERM_MISMATCH')], nextAfterId: null },
  'GET /api/edge-anomalies': { items: [{ id: 9, type: 'CARD_COUNTER_GAP', terminalId: 'METRO-4-01', cardUid: CARD, detail: null, detectedAt: AT }], nextAfterId: null }
};

const equipment = (code: string, label: string, change: Partial<Equipment> = {}): Equipment => ({
  code, label, type: 'TERMINAL', status: 'Active', expiresAt: '2027-12-22T08:00:00Z', certificateExpiresAt: null, createdAt: AT, createdBy: 'nour.ayari', revokedAt: null, revokedBy: null, revocationReason: null, ...change
});
export const EQUIPMENT: readonly Equipment[] = [
  equipment('METRO-4-02', 'Ligne 4, rame 2'), equipment('METRO-4-01', 'Ligne 4, rame 1'),
  equipment('BUS-20B-01', 'Bus 20B', { status: 'Revoked', revokedAt: AT, revokedBy: 'nour.ayari', revocationReason: 'Borne volée' }),
  equipment('GUICHET-BARCELONE', 'Place de Barcelone', { type: 'COUNTER' })
];

const account = (id: number, login: string, change: Partial<TeamAccount> = {}): TeamAccount => ({
  id, login, displayName: null, role: 'COUNTER_CLERK', status: 'Active', counterCode: null, mustChangePassword: false, secondFactorEnabled: false, lockedUntil: null, lastSeenAt: null,
  createdAt: AT, createdBy: 'nour.ayari', ...change
});
export const TEAM: readonly TeamAccount[] = [
  account(1, 'nour.ayari', { displayName: 'Nour Ayari', role: 'MANAGER', secondFactorEnabled: true, lastSeenAt: AT }),
  account(2, 'leila.hamdi', { displayName: 'Leila Hamdi', counterCode: 'GUICHET-BARCELONE', mustChangePassword: true }),
  account(3, 'sami.ouni', { displayName: 'Sami Ouni', role: 'INSPECTOR', status: 'Disabled' }),
  account(4, 'sana.trabelsi', { role: 'TRAVELLER', lockedUntil: AT })
];

const report = (id: number, change: Partial<FieldReport>): FieldReport => ({
  id, category: 'OFFENCE', kind: 'NO_VALID_TICKET', lineCode: '4', sectionCode: 'S03', note: null, reportedAt: AT, receivedAt: null, createdBy: 'sami.ouni',
  check: { cardEnd: 'EE FF', checkedAt: AT, receivedAt: null, accepted: false, reason: 'NO_SUBSCRIPTION', source: 'READER', contradicted: false, passId: null }, ...change
});
const ACTIVITY: FieldActivity = {
  serviceDay: TODAY,
  inspectors: [{ login: 'sami.ouni', displayName: 'Sami Ouni', checked: 42, accepted: 39, reports: 2 }, { login: 'amine.jlassi', displayName: null, checked: 8, accepted: 8, reports: 0 }]
};

export const TEAMWORK: Answers = {
  'GET accounts': { items: TEAM },
  'GET terminals': EQUIPMENT,
  'GET field/activity': ACTIVITY,
  'GET field/reports': { items: [report(2, {}), report(1, { category: 'INCIDENT', kind: 'EQUIPMENT_DOWN', lineCode: '20B', sectionCode: null, note: 'Écran noir', check: null })], nextAfterId: 1 },
  'GET field/reports?afterId=1': { items: [], nextAfterId: null },
  'GET field/messages': [{ id: 1, text: 'Contrôle renforcé au Bardo', createdBy: 'nour.ayari', createdAt: AT }]
};
