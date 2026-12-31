import { textOf } from './text-of';

/** Nom de chaque type de vente. */
export const SALE_TYPE_NAMES: Readonly<Record<string, string>> = {
  SUBSCRIPTION: 'Abonnement',
  CARD_ISSUE: 'Nouvelle carte',
  PROFILE_RENEWAL: 'Renouvellement de tarif',
  RECONSTITUTION: 'Abonnement remis après perte',
  NEW_CARD_FEE: 'Frais de nouvelle carte'
};

/** Titres numériques : ils comptent dans la recette, mais n'ont pas de ligne dans le journal signé des guichets de cartes. */
const DIGITAL_PASS = 'DIGITAL_PASS';

export const saleTypeName = (type: string): string => (type === DIGITAL_PASS ? 'Titre numérique' : textOf(SALE_TYPE_NAMES, type));
