import { textOf } from './text-of';

/** Nom de chaque type de vente. */
export const SALE_TYPE_NAMES: Readonly<Record<string, string>> = {
  SUBSCRIPTION: 'Abonnement',
  CARD_ISSUE: 'Nouvelle carte',
  PROFILE_RENEWAL: 'Renouvellement de tarif',
  RECONSTITUTION: 'Abonnement remis après perte',
  NEW_CARD_FEE: 'Frais de nouvelle carte'
};

export const saleTypeName = (type: string): string => textOf(SALE_TYPE_NAMES, type);
