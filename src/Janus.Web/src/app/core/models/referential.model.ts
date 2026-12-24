/** Référentiel d'une organisation (ADR-010 §10.2) : journées en `yyyy-MM-dd`, montants en millimes entiers. */
export type ReferentialStatus = 'ACTIVE' | 'INACTIVE';
export type TransportMode = 'METRO' | 'TRAIN' | 'BUS';
export type ProfileNature = 'CIVIL' | 'SCHOOL' | 'UNIVERSITY' | 'FREE';
export type ProductVariant = 'ALL_DAYS' | 'SUNDAYS_AND_HOLIDAYS';

export interface Organization {
  code: string;
  name: string;
  status: string;
  createdAt: string;
}

/** Trace commune à toute écriture du référentiel. */
export interface ReferentialTrace {
  reason: string;
  createdBy: string;
  createdAt: string;
}

/** Champs communs aux versions datées. */
export interface ReferentialVersion extends ReferentialTrace {
  version: number;
  effectiveFrom: string;
  status: ReferentialStatus;
  name: string;
}

export interface SectionInput {
  code: string;
  name: string;
}

export interface LineSection extends SectionInput {
  position: number;
}

export interface LineVersion extends ReferentialVersion {
  lineCode: string;
  organizationCode: string;
  mode: TransportMode;
  /** Couleur #RRGGBB. */
  color: string;
  defaultSectionCode: string | null;
  sections: LineSection[];
}

export interface LinesInEffect {
  organizationCode: string;
  serviceDay: string;
  lines: LineVersion[];
}

export interface LineCreateRequest {
  code: string;
  name: string;
  effectiveFrom: string;
  sections: SectionInput[];
  reason: string;
  mode?: TransportMode;
  color?: string;
}

export interface LineVersionRequest {
  baseVersion: number;
  name: string;
  status: ReferentialStatus;
  effectiveFrom: string;
  sections: SectionInput[];
  reason: string;
  mode?: TransportMode;
  color?: string;
}

export interface Holiday {
  day: string;
  name: string;
}

export interface HolidayCalendar {
  organizationCode: string;
  from: string | null;
  to: string | null;
  holidays: Holiday[];
}

/** Où un nom sert d'abord. */
export type ArabicNameKind = 'STOP' | 'PRODUCT' | 'PROFILE' | 'HOLIDAY';

/** Nom français du référentiel et son nom arabe, s'il existe. */
export interface ArabicName {
  kind: ArabicNameKind;
  name: string;
  arabicName: string | null;
}

export interface HolidayEvent extends ReferentialTrace {
  id: number;
  day: string;
  action: string;
  name: string;
  movedFrom: string | null;
}

export interface ProfileVersion extends ReferentialVersion {
  profileCode: string;
  organizationCode: string;
  nature: ProfileNature;
  endOfYear: string | null;
}

export interface ProfilesInEffect {
  organizationCode: string;
  serviceDay: string;
  profiles: ProfileVersion[];
}

export interface ProfileCreateRequest {
  code: string;
  nature: ProfileNature;
  name: string;
  endOfYear: string | null;
  effectiveFrom: string;
  reason: string;
}

export interface ProfileVersionRequest {
  baseVersion: number;
  name: string;
  status: ReferentialStatus;
  endOfYear: string | null;
  effectiveFrom: string;
  reason: string;
}

export interface PerimeterLine {
  lineCode: string;
  sectionCodes: string[];
}

export interface ProductCreateRequest {
  code: string;
  name: string;
  durationDays: number;
  variant: ProductVariant;
  wholeNetwork: boolean;
  lines: PerimeterLine[];
  reason: string;
}

export interface Product extends ProductCreateRequest, ReferentialTrace {
  organizationCode: string;
}

export interface Price {
  productCode: string;
  profileCode: string;
  priceMillimes: number;
}

export interface PriceGridRequest {
  baseVersion: number;
  effectiveFrom: string;
  newCardFeeMillimes: number;
  prices: Price[];
  reason: string;
}

export interface PriceGrid extends ReferentialTrace {
  organizationCode: string;
  version: number;
  effectiveFrom: string;
  newCardFeeMillimes: number;
  prices: Price[];
}
