export type CardStatus = 'Active' | 'Revoked';

/** Lot 7.3b (ADR-010, R1) : l'inventaire n'expose plus aucun solde (porte-monnaie retiré). */
export interface SimulatorCard {
  uid: string;
  status: CardStatus | string;
  label: string;
}

export type TransitCard = SimulatorCard;

/** Débit historique du porte-monnaie retiré (FareTransactions, figée depuis le lot 7.3b). */
export interface FareTransaction {
  id: number;
  terminalId: string;
  eventId: string;
  amountMillimes: number;
  balanceAfterMillimes: number;
  createdAt: string;
}

export interface CardDetail {
  uid: string;
  /** Société de la carte : ses ventes et son client se lisent dans cette société. */
  organizationCode: string;
  status: CardStatus | string;
  label: string;
  /** Solde historique du porte-monnaie retiré : figé en base depuis le lot 7.3b, en lecture seule. */
  balanceMillimes: number;
  transactionsCount: number;
  limit: number;
  offset: number;
  transactions: FareTransaction[];
}

/**
 * Lot 7.3b (ADR-010, R1) : le PUT ne change que le statut et le libellé d'une carte existante ; tout solde est refusé
 * (400 `wallet_removed`) et une carte inconnue répond 404 (une carte ne naît que d'une vente CARD_ISSUE au guichet).
 */
export interface CardUpdateRequest {
  status?: CardStatus | string;
  label?: string;
  reason?: string;
}

/** Réponse du PUT : jamais de solde. */
export interface CardUpdateResult {
  uid: string;
  status: CardStatus | string;
  label: string;
}

/** Écriture historique du journal comptable (WalletLedgerEntries, en lecture seule depuis le lot 7.3b). */
export interface CardLedgerEntry {
  id: number;
  entryType: string;
  amountMillimes: number;
  balanceAfterMillimes: number;
  actor: string;
  reason: string | null;
  createdAt: string;
}

export interface CardLedgerResponse extends PagedResult<CardLedgerEntry> {
  cardUid: string;
  balanceMillimes: number;
  ledgerSumMillimes: number;
  isBalanced: boolean;
}

export interface CardAuditLog {
  id: number;
  action: string;
  previousBalanceMillimes: number | null;
  newBalanceMillimes: number;
  previousStatus: string | null;
  newStatus: string;
  reason: string | null;
  actor: string;
  createdAt: string;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface CardAuditResponse extends PagedResult<CardAuditLog> {
  cardUid: string;
}
