/** Passage présenté à la borne de démonstration. Le numéro de la carte est dans le corps, jamais dans l'adresse. */
export interface TrialPassageRequest {
  cardUid: string;
  lineId: string;
  sectionId: string;
  sectionSource: 'GPS';
}

export interface TrialPassageResult {
  decision: 'ACCEPTED' | 'REJECTED';
  /** Motif de la règle en 6 étapes. */
  reason: string;
  /** Ce que la borne montre au voyageur ; une carte retirée trop tôt change la réponse. */
  signal: { accepted: boolean; reason: string };
  contractIndex: number | null;
  /** Réponse du serveur pour ce passage ; nulle s'il attend le réseau. */
  upload: { result: string; anomalies: string[]; reason: string | null } | null;
  unsent: number;
}
