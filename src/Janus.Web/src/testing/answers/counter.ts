import { CardImage, CounterJournal, CounterJournalEntry } from '../../app/core/models/counter.model';
import { TillState } from '../../app/core/models/till.model';
import { TillClosing } from '../../app/core/models/accounting.model';
import { Answers } from '../server';
import { CARD } from './back-office';
import { NETWORK, TODAY } from './network';

const SIM = '/api/simulator/counter';
export const TILL = 'counters/COUNTER-DEMO-01/till';

/** Lecture de la carte d'essai par le lecteur. */
export const imageOf = (uid: string): string => `GET /api/simulator/cards/${uid}/image`;

export const ISSUE: CounterJournalEntry = {
  saleNumber: 1,
  type: 'CARD_ISSUE',
  cardUid: CARD,
  status: 'Confirmed',
  upload: 'Accepted',
  uploadResult: 'RECORDED',
  amountMillimes: 0,
  canonical: `JANUS-SALE/1|COUNTER-DEMO-01|1|0|0|CARD_ISSUE|${CARD}||9`,
  lineHash: 'ligne-1',
  signature: 'sceau-1',
  abandonReason: null,
};

export const JOURNAL: CounterJournal = {
  counterCode: 'COUNTER-DEMO-01',
  startedAt: `${TODAY}T05:00:00Z`,
  journalPublicKey: 'clé',
  online: true,
  stopped: false,
  unsent: 0,
  cards: 1,
  entries: [ISSUE],
};

export const CIVIL_CARD: CardImage = {
  cardUid: CARD,
  transactionCounter: 1,
  cardLastServiceDay: '2031-12-22',
  profile: { profileCode: 'CIVIL', lastServiceDay: null },
  recentPassages: 0,
  contracts: [],
};

export const CLOSED_TILL: TillState = {
  counterCode: 'COUNTER-DEMO-01',
  counterLabel: 'Guichet Barcelone',
  open: false,
  serviceDay: null,
  openedAt: null,
  openedBy: null,
  floatMillimes: null,
  salesSinceOpening: 0,
  lastClosing: null,
};

export const OPEN_TILL: TillState = {
  ...CLOSED_TILL,
  open: true,
  serviceDay: TODAY,
  openedAt: `${TODAY}T05:30:00Z`,
  openedBy: 'leila.hamdi',
  floatMillimes: 50_000,
  salesSinceOpening: 2,
};

export const CLOSING: TillClosing = {
  id: 9,
  counterCode: 'COUNTER-DEMO-01',
  serviceDay: TODAY,
  closedAt: `${TODAY}T17:00:00Z`,
  closedBy: 'leila.hamdi',
  saleCount: 2,
  floatMillimes: 50_000,
  expectedCashMillimes: 85_500,
  countedCashMillimes: 85_000,
  cashDifferenceMillimes: -500,
  expectedCardMillimes: 12_000,
  countedCardMillimes: 12_000,
  cardDifferenceMillimes: 0,
  denominations: '50000x1,20000x1,5000x3',
  note: null,
};

/** Le guichet de démonstration, avec une carte déjà émise et la caisse ouverte. */
export const COUNTER: Answers = {
  ...NETWORK,
  [`GET ${SIM}/journal`]: JOURNAL,
  [imageOf(CARD)]: CIVIL_CARD,
  [`POST ${SIM}/card-checks`]: { cardUid: CARD, state: 'USABLE', checked: true },
  [`GET ${TILL}`]: OPEN_TILL,
  'GET replacements/incomplete': { items: [], nextAfter: null },
};
