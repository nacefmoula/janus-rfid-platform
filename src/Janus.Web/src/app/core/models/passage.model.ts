/** D'où vient un passage : une carte ou un titre QR à une borne, ou l'autocollant d'un bus scanné avec un titre numérique. */
export type PassageSource = 'CARD' | 'READER' | 'PASS';

/** Une borne décide et connaît son arrêt ; un autocollant ne fait que compter. */
export const atTerminal = (passage: { readonly source: PassageSource }): boolean => passage.source !== 'PASS';

/** Ligne d'un bus à qui aucune ligne n'est donnée. */
export const UNKNOWN_LINE = '?';

/** Passages acceptés et refusés d'un regroupement. */
export interface PassageCount {
  readonly accepted: number;
  readonly refused: number;
}

export interface LinePassages extends PassageCount {
  readonly lineCode: string;
}

export interface SectionPassages extends LinePassages {
  readonly sectionCode: string;
}

/** Passages d'une heure, d'une ligne et d'un produit ou d'un motif de refus : les écrans les somment selon leurs filtres. */
export interface PassageCell {
  readonly hour: number;
  readonly lineCode: string;
  readonly productCode: string | null;
  readonly refusal: string | null;
  readonly count: number;
  readonly source: PassageSource;
}

export interface PassageStatistics extends PassageCount {
  readonly organizationCode: string;
  readonly from: string;
  readonly to: string;
  readonly cards: number;
  readonly days: readonly (PassageCount & { readonly day: string })[];
  readonly hours: readonly (PassageCount & { readonly hour: number })[];
  readonly weekHours: readonly (PassageCount & { readonly weekday: number; readonly hour: number })[];
  readonly lines: readonly LinePassages[];
  readonly sections: readonly SectionPassages[];
  readonly products: readonly { readonly productCode: string | null; readonly accepted: number }[];
  readonly refusals: readonly { readonly reason: string; readonly refused: number }[];
  readonly cells: readonly PassageCell[];
  readonly sources: readonly (PassageCount & { readonly source: PassageSource; readonly holders: number })[];
  readonly coverage: ScanCoverage;
}

/** Voyageurs contrôlés avec un titre numérique valable : combien avaient scanné leur bus, combien avaient un titre papier. */
export interface ScanCoverage {
  readonly checked: number;
  readonly scanned: number;
  readonly paper: number;
}

/** Dernier endroit connu d'une borne : la ligne et la section de son dernier passage. */
export interface TerminalPosition extends SectionPassages {
  readonly terminalCode: string;
  readonly at: string;
}

export interface RecentPassage {
  readonly id: number;
  readonly at: string;
  readonly terminalCode: string;
  readonly lineCode: string;
  /** Absent pour un autocollant : il ne connaît pas l'arrêt. */
  readonly sectionCode: string | null;
  readonly accepted: boolean;
  readonly reason: string;
  readonly productCode: string | null;
  /** Quatre derniers caractères de la carte ; absent pour un titre numérique. */
  readonly cardEnd: string | null;
  readonly source: PassageSource;
}

export interface LivePassages extends PassageCount {
  readonly organizationCode: string;
  readonly serviceDay: string;
  readonly at: string;
  readonly lastHour: PassageCount;
  /** `boardings` : autocollants scannés, compris dans les acceptés. */
  readonly sameTimeLastWeek: PassageCount & { readonly boardings: number };
  readonly lines: readonly LinePassages[];
  readonly sections: readonly SectionPassages[];
  readonly cells: readonly PassageCell[];
  readonly terminals: readonly TerminalPosition[];
  readonly recent: readonly RecentPassage[];
  /** Autocollants scannés, compris dans les passages acceptés. */
  readonly passBoardings: number;
  readonly buses: number;
}

export interface StatisticsFilter {
  readonly from: string;
  readonly to: string;
  readonly line?: string;
  readonly product?: string;
  readonly source?: PassageSource;
  readonly fromHour?: number;
  readonly toHour?: number;
  /** Arrête la dernière journée à l'heure qu'il est maintenant : une journée en cours se compare à la même durée. */
  readonly untilNow?: boolean;
}
