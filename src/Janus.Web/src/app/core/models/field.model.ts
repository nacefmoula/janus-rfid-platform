export interface FieldReport {
  readonly id: number;
  readonly category: 'OFFENCE' | 'INCIDENT';
  readonly kind: string;
  readonly lineCode: string;
  readonly sectionCode: string | null;
  readonly note: string | null;
  readonly reportedAt: string;
  readonly createdBy: string;
  readonly cardEnd: string | null;
}

export interface FieldMessage {
  readonly id: number;
  readonly text: string;
  readonly createdBy: string;
  readonly createdAt: string;
}

export interface FieldActivity {
  readonly serviceDay: string;
  readonly inspectors: readonly { readonly login: string; readonly displayName: string | null; readonly checked: number; readonly accepted: number; readonly reports: number }[];
}

export interface InspectionCheck {
  readonly id: number;
  readonly checkedAt: string;
  readonly cardUid: string;
  readonly lineCode: string;
  readonly sectionCode: string;
  readonly accepted: boolean;
  readonly reason: string;
  readonly productName: string | null;
  readonly lastServiceDay: string | null;
  readonly profileName: string | null;
  readonly lastPassage: { readonly at: string; readonly lineCode: string; readonly sectionCode: string } | null;
}

export interface InspectionDay {
  readonly serviceDay: string;
  readonly checked: number;
  readonly accepted: number;
  readonly reports: number;
  readonly items: readonly {
    readonly id: number; readonly checkedAt: string; readonly cardEnd: string; readonly lineCode: string; readonly sectionCode: string; readonly accepted: boolean; readonly reason: string;
    readonly reported: boolean;
  }[];
}

/** Constats faits à une personne, puis incidents du matériel. */
export const OFFENCES: readonly (readonly [string, string])[] = [
  ['NO_VALID_TICKET', 'Pas de titre valable'], ['WRONG_LINE', 'Titre valable, mais pas sur cette ligne'], ['OTHER_PERSON', "Carte d'une autre personne"], ['MISSING_DOCUMENT', 'Document absent pour un tarif réduit']
];
export const INCIDENTS: readonly (readonly [string, string])[] = [
  ['EQUIPMENT_DOWN', 'La borne ne répond pas'], ['EQUIPMENT_DAMAGED', 'La borne est abîmée'], ['SCREEN_UNREADABLE', "L'écran est illisible"], ['OTHER', 'Autre incident']
];

const NAMES = new Map([...OFFENCES, ...INCIDENTS]);

export const reportName = (kind: string): string => NAMES.get(kind) ?? kind;
