/** Guichet de démonstration (lots 7.2b et 7.2e) et porteurs (lot 7.1c) : journées en `yyyy-MM-dd`, montants en millimes entiers. */
import { LineVersion, PriceGrid, Product, ProfileVersion } from './referential.model';

export type CounterWriteType = 'CARD_ISSUE' | 'SUBSCRIPTION' | 'PROFILE_RENEWAL';

export interface CounterJournalEntry {
  saleNumber: number;
  type: string;
  status: string;
  upload: string;
  uploadResult: string | null;
  cardUid: string;
  amountMillimes: number;
  canonical: string;
  lineHash: string;
  signature: string;
  abandonReason: string | null;
}

export interface CounterJournal {
  counterCode: string;
  journalPublicKey: string;
  online: boolean;
  stopped: boolean;
  unsent: number;
  cards: number;
  entries: CounterJournalEntry[];
}

export interface CounterOutcome {
  succeeded: boolean;
  refusal: string | null;
  equipmentFault: boolean;
  sale: CounterJournalEntry | null;
  /** La demande avait déjà abouti : `sale` est la vente d'origine. */
  duplicate: boolean;
}

export interface CardContract {
  index: number;
  productCode: string;
  firstServiceDay: string;
  lastServiceDay: string;
  saleCounterCode: string;
  saleNumber: number;
}

export interface CardImage {
  cardUid: string;
  transactionCounter: number;
  cardLastServiceDay: string;
  profile: { profileCode: string; lastServiceDay: string | null };
  contracts: CardContract[];
  recentPassages: number;
}

export interface CounterQuote {
  isAllowed: boolean;
  refusal: string | null;
  amountMillimes: number | null;
  firstServiceDay: string | null;
  lastServiceDay: string | null;
  truncatedByProfile: boolean;
}

export interface QuoteRequest {
  cardUid: string;
  productCode: string;
  firstServiceDay: string | null;
}

/** Une vente reprend les valeurs du devis affiché : le guichet la refuse si elles ont changé. */
export interface SaleRequest extends QuoteRequest {
  expectedAmountMillimes: number;
  expectedLastServiceDay: string;
}

/** Attribution d'un profil : émission d'une carte ou renouvellement. */
export interface ProfileRequest {
  cardUid: string;
  profileCode: string;
  holderId: number | null;
  proofId: number | null;
  proofLastValidDay: string | null;
}

/** Une écriture renvoyée avec le même identifiant rend la vente déjà faite. */
export type Identified<T> = T & { requestId: string };

export interface CounterSyncResult {
  status: string;
  accepted: number;
  unsent: number;
}

/** Référentiel de la journée, pour proposer les profils et les produits vendus. */
export interface CounterCatalog {
  serviceDay: string;
  lines: LineVersion[];
  profiles: ProfileVersion[];
  products: Product[];
  grid: PriceGrid | null;
}

export interface HolderIdentity {
  lastName: string;
  firstName: string;
  birthDate: string;
}

export interface HolderCreateRequest extends HolderIdentity {
  requestId: string;
}

export interface HolderSummary extends HolderIdentity {
  id: number;
}

export interface HolderSearchResult {
  items: HolderSummary[];
  totalCount: number;
}

export interface HolderProof {
  id: number;
  profileCode: string;
  documentReference: string | null;
  issuer: string | null;
  lastValidDay: string;
  status: string;
}

export interface Holder {
  id: number;
  erased: boolean;
  lastName: string | null;
  firstName: string | null;
  birthDate: string | null;
  retentionEndsOn: string | null;
  proofs: HolderProof[];
}

export interface HolderProofRequest {
  requestId: string;
  profileCode: string;
  documentReference: string;
  issuer: string | null;
  validUntil: string | null;
}

/** État d'une carte lu par le guichet avant une vente (guichet guidé 1b-1). */
export type CardState = 'USABLE' | 'BLOCKED' | 'LOST' | 'STOLEN';

/** Réponse du guichet : `checked` faux hors réseau (état inconnu) ; `state` nul pour une carte inconnue de la plateforme. */
export interface CardCheck {
  cardUid: string;
  state: CardState | null;
  checked: boolean;
}

/** Client auquel une carte est liée. */
export interface CardHolder {
  holderId: number;
}
