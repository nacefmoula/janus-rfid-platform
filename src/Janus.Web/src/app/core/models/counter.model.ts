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
  /** Démarrage du guichet de démonstration : s'il change, les cartes et le journal ont été perdus. */
  startedAt: string;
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
  /** VALID, EXPIRED ou WITHDRAWN. */
  status: string;
}

export interface Holder {
  id: number;
  /** Change à chaque correction : une correction part toujours de la dernière lecture. */
  revision: number;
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
  /** Carte perdue ou volée que celle-ci remplace. */
  replacementOf: string | null;
  /** Remplacement à terminer avant de vendre un abonnement (guichet guidé 1b-2). */
  replacementIncomplete: boolean;
}

/** Client auquel une carte est liée. */
export interface CardHolder {
  holderId: number;
}

export type LossReason = 'LOST' | 'STOLEN';

/** Carte connue de la plateforme, avec sa carte de remplacement si elle est déjà émise. */
export interface KnownCard {
  cardUid: string;
  state: CardState;
  replacementCardUid: string | null;
}

export interface ReplacementContract {
  productCode: string;
  firstServiceDay: string;
  lastServiceDay: string;
}

/** Ce qu'il faut remettre sur la carte de remplacement, calculé par la plateforme (lot 7.2b-2). */
export interface ReplacementPlan {
  cardUid: string;
  reason: LossReason;
  /** Heure de la déclaration. */
  declaredAt: string;
  /** `proofId` nul pour un tarif avec document : le document n'est plus valable. */
  profile: { profileCode: string; holderId: number | null; proofId: number | null } | null;
  contracts: ReplacementContract[];
  /** Nul sans grille de prix en vigueur. */
  newCardFeeMillimes: number | null;
  newCardFeeCharged: boolean;
  replacementCardUid: string | null;
  unreceivedContracts: number;
}

/** Remplacement commencé : `READY` peut être terminé, `WAITING` attend une vente d'un autre guichet. */
export interface IncompleteReplacement {
  lostCardUid: string;
  replacementCardUid: string;
  state: 'READY' | 'WAITING';
}

/** Page de la liste : elle peut être vide et avoir une suite. */
export interface IncompleteReplacementPage {
  items: IncompleteReplacement[];
  nextAfter: number | null;
}

/** La carte perdue suffit à reconnaître la demande : la renvoyer reprend le même remplacement. */
export interface ReplacementRequest {
  lostCardUid: string;
  newCardUid: string;
  holderId: number | null;
  proofId: number | null;
  proofLastValidDay: string | null;
}

export interface ReplacementResult {
  /** Nul si la carte de remplacement n'a pas été émise. */
  newCardUid: string | null;
  resumed: boolean;
  unreceivedContracts: number;
  /** Une issue par opération faite cette fois ; la dernière est le refus s'il y en a un. */
  outcomes: CounterOutcome[];
}
