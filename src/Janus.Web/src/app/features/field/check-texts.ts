import { InspectionCheck } from '../../core/models/field.model';

/** Ce que le contrôleur peut dire à la personne, dans les mots d'un réseau de transport. */
const ADVICE: Readonly<Record<string, string>> = {
  OUTSIDE_PERIMETER: "L'abonnement ne comprend pas cette ligne.",
  SUBSCRIPTION_NOT_IN_PERIOD: "L'abonnement est fini, ou il n'a pas encore commencé.",
  CARD_OPPOSED: "Cette carte est bloquée : elle a été déclarée perdue ou volée, ou le responsable l'a arrêtée.",
  PROFILE_EXPIRED: 'Le tarif réduit de cette carte est arrivé à sa fin.',
  NO_SUBSCRIPTION: "Il n'y a pas d'abonnement sur cette carte.",
  DAY_NOT_COVERED: "L'abonnement ne sert que les dimanches et les jours fériés.",
  CARD_EXPIRED: 'La carte a dépassé sa date de fin.',
  CARD_NOT_AUTHENTICATED: "Ce numéro n'est pas celui d'une carte de la société."
};

export const adviceOf = (check: Pick<InspectionCheck, 'accepted' | 'reason'>): string => (check.accepted ? 'La personne peut voyager.' : (ADVICE[check.reason] ?? 'Cette carte ne donne pas accès au réseau.'));

/** Motif de constat proposé en premier : celui que le contrôle montre déjà. */
export const likelyOffence = (check: Pick<InspectionCheck, 'accepted' | 'reason'>): string =>
  check.accepted ? 'OTHER_PERSON' : check.reason === 'OUTSIDE_PERIMETER' ? 'WRONG_LINE' : 'NO_VALID_TICKET';
