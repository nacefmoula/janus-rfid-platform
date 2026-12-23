import { textOf } from './text-of';

/** Motifs d'une borne, écrits pour une personne. */
const REFUSALS: Readonly<Record<string, string>> = {
  SUBSCRIPTION_VALID: 'Abonnement valable',
  OUTSIDE_PERIMETER: 'Ligne non comprise',
  SUBSCRIPTION_NOT_IN_PERIOD: 'Abonnement hors dates',
  ALREADY_VALIDATED: 'Déjà validée',
  CARD_OPPOSED: 'Carte bloquée',
  EQUIPMENT_OPPOSED: 'Équipement bloqué',
  PROFILE_EXPIRED: 'Profil expiré',
  NO_SUBSCRIPTION: 'Sans abonnement',
  DAY_NOT_COVERED: 'Jour non compris',
  CARD_EXPIRED: 'Carte expirée',
  CARD_WRITE_ABORTED: 'Carte retirée trop tôt',
  CARD_NOT_AUTHENTICATED: 'Carte non reconnue',
  CARD_DATA_INVALID: 'Carte illisible',
  CARD_COUNTER_REWIND: 'Copie de carte possible',
  SAM_UNAVAILABLE: 'Module de sécurité absent'
};

export const refusalName = (reason: string): string => textOf(REFUSALS, reason);
