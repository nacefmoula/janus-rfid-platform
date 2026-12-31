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
  SAM_UNAVAILABLE: 'Module de sécurité absent',
  // Titres numériques, contrôlés par leur code (ADR-017).
  VALID: 'Titre valable',
  UNREADABLE: 'Code illisible',
  OTHER_ORGANIZATION: "Titre d'une autre société",
  FORGED: 'Titre fabriqué ou modifié',
  BLOCKED: 'Titre bloqué',
  CREDENTIAL_EXPIRED: 'Titre à renouveler',
  WRONG_DEVICE: 'Copie sur un autre téléphone',
  STALE: "Capture d'écran possible",
  NOT_STARTED: 'Abonnement pas commencé',
  EXPIRED: 'Abonnement fini',
  PLACE_NOT_COVERED: 'Ligne non comprise',
  // Réponses propres au lecteur d'un bus (ADR-022).
  ALREADY_USED: 'Déjà validé dans ce bus',
  JOURNAL_UNAVAILABLE: 'Borne en panne',
  TERMINAL_NOT_READY: 'Borne pas encore prête'
};

export const refusalName = (reason: string): string => textOf(REFUSALS, reason);
