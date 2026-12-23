/** Les six vérifications d'une borne, dans l'ordre. La première qui échoue donne le motif du refus. */
export const RULE_STEPS = ['Carte authentique', 'Carte non bloquée', 'Compteur qui avance', 'Carte non expirée', 'Pas de double passage', 'Abonnement valable'] as const;

const FAILED_STEPS: Readonly<Record<string, number>> = {
  SAM_UNAVAILABLE: 0,
  CARD_DATA_INVALID: 0,
  CARD_NOT_AUTHENTICATED: 0,
  CARD_OPPOSED: 1,
  EQUIPMENT_OPPOSED: 1,
  CARD_COUNTER_REWIND: 2,
  CARD_EXPIRED: 3,
  ALREADY_VALIDATED: 4
};

/** Rang de la vérification qui a échoué ; `RULE_STEPS.length` si toutes ont réussi. */
export const failedStep = (accepted: boolean, reason: string): number => (accepted ? RULE_STEPS.length : (FAILED_STEPS[reason] ?? RULE_STEPS.length - 1));
