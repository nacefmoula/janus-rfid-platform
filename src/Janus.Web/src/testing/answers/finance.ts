import {
  AccountantTill, AccountingSettings, BankLine, Compensation, LedgerEntries, LineShares, MonthItem, MonthSummary, Reconciliation, ReconciliationDay, Spread, TillsOfPeriod
} from '../../app/core/models/accounting.model';
import { Answers } from '../server';
import { NETWORK } from './network';

const OPEN = { closed: false, closedAt: null, closedBy: null, entryCount: null, totalMillimes: null, entriesHash: null };
export const MONTHS: readonly MonthItem[] = [
  { month: '2026-12', ...OPEN },
  { month: '2026-11', closed: true, closedAt: '2026-12-02T09:00:00Z', closedBy: 'rania.sassi', entryCount: 240, totalMillimes: 90_000_000, entriesHash: 'EMPREINTE'.repeat(8) }
];

/** Un mois simple : deux guichets, un abonnement, une carte neuve ; tout en espèces à Barcelone, moitié carte à République. */
export const MONTH: MonthSummary = {
  month: MONTHS[0], saleCount: 40, lateSaleCount: 2, collectedMillimes: 1_070_000, cashMillimes: 770_000, cardMillimes: 300_000, vatMillimes: 70_000, vatPermille: 70,
  earnedNetMillimes: 640_000, deferredNetMillimes: 360_000, tillDifferenceMillimes: -5000,
  counters: [
    { counterCode: 'GUICHET-BARCELONE', label: 'Guichet Place de Barcelone', amountMillimes: 470_000 }, { counterCode: 'GUICHET-REPUBLIQUE', label: 'Guichet République', amountMillimes: 600_000 }
  ],
  earnedIn: [{ month: '2026-12', netMillimes: 640_000 }, { month: '2027-01', netMillimes: 360_000 }],
  flows: [
    {
      counterCode: 'GUICHET-BARCELONE', type: 'SUBSCRIPTION', productCode: 'RESEAU-30', productName: 'Réseau 30 jours', cashMillimes: 470_000, cardMillimes: 0,
      vatMillimes: 30_000, thisMonthMillimes: 300_000, nextMonthMillimes: 140_000, laterMillimes: 0
    },
    {
      counterCode: 'GUICHET-REPUBLIQUE', type: 'NEW_CARD_FEE', productCode: null, productName: null, cashMillimes: 300_000, cardMillimes: 300_000,
      vatMillimes: 40_000, thisMonthMillimes: 340_000, nextMonthMillimes: 0, laterMillimes: 220_000
    }
  ],
  money: { cashNotCountedMillimes: 70_000, cashInTillsMillimes: 100_000, cashOnTheWayMillimes: 200_000, cashBankedMillimes: 400_000, cardWaitingMillimes: 100_000, cardBankedMillimes: 200_000 },
  blockers: [{ code: 'month_not_ended', count: 1 }, { code: 'tills_open', count: 1 }, { code: 'tills_to_review', count: 2 }]
};

const till = (id: number, counterCode: string, label: string, day: string, counted: number, change: Partial<AccountantTill> = {}): AccountantTill => ({
  closing: {
    id, counterCode, serviceDay: day, closedAt: `${day}T18:00:00Z`, closedBy: 'leila.hamdi', saleCount: 6, floatMillimes: 100_000, expectedCashMillimes: 370_000, countedCashMillimes: counted,
    cashDifferenceMillimes: counted - 370_000, expectedCardMillimes: 60_000, countedCardMillimes: 60_000, cardDifferenceMillimes: 0, denominations: '50000x7,10000x1,5000x1', note: null
  },
  counterLabel: label, review: null, differenceMillimes: counted - 370_000, toDepositMillimes: counted - 100_000, depositReference: null, ...change
});
const REVIEW = { recountedCashMillimes: null, note: null, reviewedBy: 'rania.sassi', reviewedAt: '2026-12-16T08:00:00Z' };
export const TILLS: TillsOfPeriod = {
  items: [
    till(1, 'GUICHET-BARCELONE', 'Guichet Place de Barcelone', '2026-12-15', 370_000, { review: REVIEW, depositReference: 'REM-1' }),
    till(2, 'GUICHET-BARCELONE', 'Guichet Place de Barcelone', '2026-12-16', 365_000),
    till(3, 'GUICHET-REPUBLIQUE', 'Guichet République', '2026-12-16', 370_000),
    till(4, 'GUICHET-REPUBLIQUE', 'Guichet République', '2026-12-15', 370_000, { review: REVIEW })
  ],
  notClosed: [{ serviceDay: '2026-12-22', counterCode: 'GUICHET-ARIANA', counterLabel: null, sales: 3, amountMillimes: 95_000 }]
};

const bankLine = (id: number, label: string, amountMillimes: number, match: BankLine['match'] = null): BankLine => ({ id, day: '2026-12-17', label, reference: `REF-${id}`, amountMillimes, match });
const MATCHED = { id: 9, kind: 'DEPOSIT' as const, depositId: 1, cardDay: null, expectedMillimes: 270_000, note: null, matchedBy: 'rania.sassi', matchedAt: '2026-12-17T09:00:00Z' };
export const STATEMENT: readonly BankLine[] = [
  bankLine(1, 'VERSEMENT', 268_000, { ...MATCHED, note: 'Billet refusé' }), bankLine(2, 'CARTES', 60_000), bankLine(3, 'FRAIS', -12_000), bankLine(4, 'VIREMENT', 262_000),
  bankLine(5, 'CARTES', 55_000, { ...MATCHED, id: 10, kind: 'CARDS', depositId: null, cardDay: '2026-12-14', expectedMillimes: 55_000 })
];
const bankDay = (day: string, change: Partial<ReconciliationDay> = {}): ReconciliationDay => ({
  day, salesMillimes: 430_000, countedMillimes: 430_000, bankedMillimes: 430_000, expectedBankMillimes: 430_000, tillsToReview: 0, countersNotClosed: 0, ...change
});
export const RECONCILIATION: Reconciliation = {
  month: '2026-12',
  days: [
    bankDay('2026-12-14'), bankDay('2026-12-15', { countedMillimes: 425_000, bankedMillimes: 420_000, expectedBankMillimes: 425_000 }), bankDay('2026-12-16', { tillsToReview: 2, bankedMillimes: 0, expectedBankMillimes: 0 }),
    bankDay('2026-12-22', { countedMillimes: 0, bankedMillimes: 0, expectedBankMillimes: 0, countersNotClosed: 1 }), bankDay('2026-12-23', { salesMillimes: 0, countedMillimes: 0, bankedMillimes: 0, expectedBankMillimes: 0 })
  ],
  expected: [
    { kind: 'CARDS', depositId: null, cardDay: '2026-12-16', label: null, day: '2026-12-17', expectedMillimes: 60_000, suggestedBankLineId: 2 },
    { kind: 'DEPOSIT', depositId: 5, cardDay: null, label: 'REM-5', day: '2026-12-17', expectedMillimes: 265_000, suggestedBankLineId: null }
  ],
  unmatchedLines: STATEMENT.filter(line => !line.match)
};

export const COMPENSATION: Compensation = {
  month: '2026-12', closed: false, totalDueMillimes: 1_640_000,
  lines: [
    { profileCode: 'SCOLAIRE', profileName: 'Scolaire', count: 3, withoutProof: 1, withoutFullPrice: 0, fullMillimes: 120_000, paidMillimes: 40_000, dueMillimes: 80_000 },
    { profileCode: 'GRAT-HANDICAP', profileName: 'Gratuité handicap', count: 26, withoutProof: 0, withoutFullPrice: 2, fullMillimes: 1_560_000, paidMillimes: 0, dueMillimes: 1_560_000 },
    { profileCode: 'UNIVERSITAIRE', profileName: 'Universitaire', count: 0, withoutProof: 0, withoutFullPrice: 0, fullMillimes: 0, paidMillimes: 0, dueMillimes: 0 }
  ]
};

const DAYS = Array.from({ length: 90 }, (_, index) => index + 1);
export const SPREAD: Spread = {
  from: '2026-12-01', soldNetMillimes: DAYS.map(day => Math.min(31, day) * 10_000), earnedNetMillimes: DAYS.map(day => Math.min(60, day) * 5000),
  weeks: [
    { week: '2026-11-30', productCode: 'RESEAU-30', productName: 'Réseau 30 jours', firstDay: '2026-12-01', lastDay: '2027-01-04', netMillimes: 180_000 },
    { week: '2026-12-07', productCode: 'RESEAU-30', productName: 'Réseau 30 jours', firstDay: '2026-12-08', lastDay: '2027-01-10', netMillimes: 90_000 },
    { week: '2026-12-07', productCode: 'L4-30', productName: 'Ligne 4, 30 jours', firstDay: '2026-12-08', lastDay: '2027-01-09', netMillimes: 40_000 }
  ]
};

export const SHARES: LineShares = {
  month: '2026-12', earnedNetMillimes: 640_000, passNetMillimes: 40_000, passagesWithoutLine: 3,
  lines: [{ lineCode: '4', passages: 600, boardings: 0, netMillimes: 480_000 }, { lineCode: 'TGM', passages: 200, boardings: 12, netMillimes: 160_000 }]
};

export const SETTINGS: AccountingSettings = {
  version: 0, cashAccount: '541', bankAccount: '532', cardAccount: '531', salesAccount: '706', deferredAccount: '472', vatAccount: '4367', differenceAccount: '636', vatPermille: 70,
  reason: 'Valeurs proposées', createdBy: 'JANUS', createdAt: null
};

export const ENTRIES: LedgerEntries = {
  month: MONTHS[0], debitMillimes: 1_070_000, creditMillimes: 1_070_000,
  entries: [
    { day: '2026-12-15', journal: 'VT', account: '541', label: 'Ventes du 15/12/2026, espèces', debitMillimes: 1_000_000, creditMillimes: 0 },
    { day: '2026-12-15', journal: 'VT', account: '531', label: 'Ventes du 15/12/2026, cartes', debitMillimes: 70_000, creditMillimes: 0 },
    { day: '2026-12-15', journal: 'VT', account: '4367', label: 'TVA du 15/12/2026', debitMillimes: 0, creditMillimes: 70_000 },
    { day: '2026-12-31', journal: 'OD', account: '706', label: 'Gagné en décembre', debitMillimes: 0, creditMillimes: 1_000_000 }
  ]
};

const month = 'GET accounting/months/2026-12';
export const FINANCE: Answers = {
  ...NETWORK,
  'GET accounting/months': { items: MONTHS },
  [month]: MONTH,
  'GET accounting/months/2026-11': { ...MONTH, month: MONTHS[1], blockers: [] },
  'GET accounting/tills': TILLS,
  [`${month}/reconciliation`]: RECONCILIATION,
  'GET accounting/bank-lines': { items: STATEMENT },
  [`${month}/compensation`]: COMPENSATION,
  [`${month}/spread`]: SPREAD,
  [`${month}/line-shares`]: SHARES,
  [`${month}/entries`]: ENTRIES,
  'GET accounting/settings': SETTINGS
};
