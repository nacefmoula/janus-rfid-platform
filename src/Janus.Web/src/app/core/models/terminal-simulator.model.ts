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

/** Façons de présenter un titre QR, bonnes et mauvaises. */
export const PASS_PRESENTATIONS = [
  ['PHONE', 'Son téléphone'],
  ['PAPER', 'Sa feuille imprimée'],
  ['SCREENSHOT', "Une capture d'écran de deux minutes"],
  ['COPY', 'Une copie sur un autre téléphone'],
  ['FORGED', 'Un titre dont la date a été changée']
] as const;

export type PassPresentation = (typeof PASS_PRESENTATIONS)[number][0];

/** Titre en cours d'un voyageur fictif. */
export interface TrialPass {
  passId: number;
  displayName: string;
  productName: string;
  lastServiceDay: string;
}

export interface TrialPassRequest {
  passId: number;
  presentation: PassPresentation;
  lineId: string;
  sectionId: string;
}

export interface TrialPassResult {
  signal: { accepted: boolean; reason: string; checkPhoto: boolean };
  /** Faux si le passage attend le réseau dans la borne. */
  received: boolean;
  unsent: number;
}
