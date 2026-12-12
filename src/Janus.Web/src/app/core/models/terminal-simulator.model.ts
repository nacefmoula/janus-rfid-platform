/**
 * Borne et guichet de démonstration hébergés par l'API (lot 7.3a, décision R8), en Development seulement.
 * Aucun montant ni solde : une carte ne porte que des abonnements vendus au guichet.
 */

export type SectionSource = 'GPS' | 'DRIVER' | 'LINE_DEFAULT';

/** POST /api/simulator/terminal/passages : l'UID est dans le corps, jamais dans l'URL. */
export interface SimulatorPassageRequest {
  cardUid: string;
  lineId: string;
  sectionId: string;
  sectionSource?: SectionSource;
}

export interface SimulatorPassageResult {
  terminalCode: string;
  cardUid: string;
  decision: 'ACCEPTED' | 'REJECTED';
  /** Motif de la règle en 6 étapes (SUBSCRIPTION_VALID, NO_SUBSCRIPTION, ALREADY_VALIDATED, CARD_OPPOSED…). */
  reason: string;
  signal: { accepted: boolean; reason: string };
  serviceDay: string;
  contractIndex: number | null;
  contractSale: { counterCode: string; saleNumber: number } | null;
  markers: string[];
  sequence: number | null;
  cardTransactionCounter: number | null;
  equipmentFault: boolean;
  /** Réponse de la plateforme pour ce passage ; null s'il attend le réseau. */
  upload: { result: string; anomalies: string[]; reason: string | null } | null;
  unsent: number;
}

/** Ligne du journal signé du guichet de démonstration (GET /api/simulator/counter/journal). */
export interface DemoCounterJournalEntry {
  saleNumber: number;
  type: string;
  status: string;
  upload: string;
  uploadResult: string | null;
  cardUid: string;
}

export interface DemoCounterJournal {
  counterCode: string;
  online: boolean;
  unsent: number;
  cards: number;
  entries: DemoCounterJournalEntry[];
}

export interface DemoCounterOutcome {
  succeeded: boolean;
  refusal: string | null;
  equipmentFault: boolean;
}

export interface DemoCardIssueResult {
  cardUid: string;
  outcome: DemoCounterOutcome;
}

export interface DemoSubscriptionQuote {
  isAllowed: boolean;
  refusal: string | null;
  amountMillimes: number | null;
  firstServiceDay: string | null;
  lastServiceDay: string | null;
}

export interface DemoCounterSyncResult {
  status: string;
  accepted: number;
  unsent: number;
}

/** Passage présenté à la borne de démonstration pendant la session (journal en mémoire du navigateur). */
export interface SimulatedPassageSessionEntry {
  id: string;
  timestamp: Date;
  request: SimulatorPassageRequest;
  response?: SimulatorPassageResult;
  error?: {
    status: number;
    error: string;
    message: string;
  };
  durationMs: number;
}
