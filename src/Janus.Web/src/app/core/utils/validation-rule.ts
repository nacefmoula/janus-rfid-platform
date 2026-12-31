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

/** Les vérifications d'un titre QR, dans l'ordre (ADR-022). */
export const PASS_RULE_STEPS = ['Titre signé par la société', 'Titre non bloqué et à jour', "Code du bon téléphone, à l'instant", 'Abonnement en cours', 'Ligne et arrêt compris', 'Pas déjà passé dans ce bus'] as const;

const FAILED_PASS_STEPS: Readonly<Record<string, number>> = {
  UNREADABLE: 0,
  OTHER_ORGANIZATION: 0,
  FORGED: 0,
  TERMINAL_NOT_READY: 0,
  BLOCKED: 1,
  CREDENTIAL_EXPIRED: 1,
  WRONG_DEVICE: 2,
  STALE: 2,
  NOT_STARTED: 3,
  EXPIRED: 3,
  DAY_NOT_COVERED: 3,
  PLACE_NOT_COVERED: 4
};

/** Rang de la vérification qui arrête un titre QR. */
export const failedPassStep = (accepted: boolean, reason: string): number => (accepted ? PASS_RULE_STEPS.length : (FAILED_PASS_STEPS[reason] ?? PASS_RULE_STEPS.length - 1));

/** Rang de la vérification qui a échoué ; `RULE_STEPS.length` si toutes ont réussi. */
export const failedStep = (accepted: boolean, reason: string): number => (accepted ? RULE_STEPS.length : (FAILED_STEPS[reason] ?? RULE_STEPS.length - 1));
