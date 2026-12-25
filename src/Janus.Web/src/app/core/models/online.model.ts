import { ProfileNature } from './referential.model';

export type ApplicationStatus = 'DRAFT' | 'SUBMITTED' | 'TO_FIX' | 'APPROVED' | 'ISSUED' | 'REJECTED' | 'CANCELLED' | 'EXPIRED';
export type PhotoVerdict = 'ACCEPTED' | 'TO_REVIEW' | 'REFUSED';
export type PaymentStatus = 'PENDING' | 'PAID' | 'FAILED' | 'TO_REFUND' | 'REFUNDED';

export interface OnlineProfile {
  readonly code: string;
  readonly name: string;
  readonly nature: ProfileNature;
  readonly documentTypes: readonly string[];
}

export interface OnlineProduct {
  readonly code: string;
  readonly name: string;
  readonly durationDays: number;
  readonly variant: 'ALL_DAYS' | 'SUNDAYS_AND_HOLIDAYS';
  readonly wholeNetwork: boolean;
  readonly lines: readonly string[];
  readonly prices: readonly { readonly profileCode: string; readonly priceMillimes: number }[];
}

export interface OnlineShop {
  readonly organizationName: string;
  /** Aucun argent ne bouge : le prestataire est le nôtre. */
  readonly simulatedPayment: boolean;
  readonly catalog: { readonly serviceDay: string; readonly profiles: readonly OnlineProfile[]; readonly products: readonly OnlineProduct[] };
}

export interface ApplicationPhoto {
  readonly id: number;
  readonly verdict: PhotoVerdict;
  readonly issues: readonly string[];
}

export interface ApplicationProof {
  readonly id: number;
  readonly documentType: string;
  readonly createdAt: string;
  readonly erased: boolean;
}

/** Dossier d'abonnement en ligne. */
export interface SubscriptionApplication {
  readonly id: number;
  readonly status: ApplicationStatus;
  readonly productCode: string;
  readonly productName: string;
  readonly profileCode: string;
  readonly profileName: string;
  readonly profileNature: ProfileNature;
  readonly requestedFirstDay: string;
  readonly firstServiceDay: string | null;
  readonly lastServiceDay: string | null;
  readonly shortenedByProfile: boolean;
  readonly priceMillimes: number;
  readonly minor: boolean;
  readonly guardianName: string | null;
  readonly documentTypes: readonly string[];
  readonly photo: ApplicationPhoto | null;
  readonly proofs: readonly ApplicationProof[];
  readonly missing: string | null;
  readonly decisionReason: string | null;
  readonly photosLeft: number;
  readonly paymentStatus: PaymentStatus | null;
  readonly expiresAt: string;
  readonly passId: number | null;
}

export interface PhotoUpload {
  readonly verdict: PhotoVerdict;
  readonly issues: readonly string[];
  readonly application: SubscriptionApplication;
}

export interface ApplicationChoice {
  readonly requestId: string;
  readonly productCode: string;
  readonly profileCode: string;
  readonly firstServiceDay: string;
  readonly guardianName: string | null;
  readonly consent: boolean;
}

export interface TravellerPass {
  readonly id: number;
  readonly productName: string;
  readonly profileName: string;
  readonly profileNature: ProfileNature;
  readonly wholeNetwork: boolean;
  readonly lines: readonly string[];
  readonly firstServiceDay: string;
  readonly lastServiceDay: string;
  readonly blocked: boolean;
  readonly phoneSince: string | null;
}

export interface ApplicationListItem {
  readonly id: number;
  readonly status: ApplicationStatus;
  readonly lastName: string;
  readonly firstName: string;
  readonly profileName: string;
  readonly profileNature: ProfileNature;
  readonly productName: string;
  readonly submittedAt: string | null;
  readonly createdAt: string;
  readonly decidedBy: string | null;
  readonly photoVerdict: PhotoVerdict | null;
}

export interface ApplicationList {
  readonly waiting: number;
  readonly toRefund: number;
  readonly items: readonly ApplicationListItem[];
}

export interface ApplicationReview {
  readonly application: SubscriptionApplication;
  readonly holderId: number;
  readonly lastName: string;
  readonly firstName: string;
  readonly birthDate: string;
  readonly sameIdentity: number;
  readonly needsValidUntil: boolean;
  readonly payments: readonly { readonly id: number; readonly status: PaymentStatus; readonly amountMillimes: number; readonly providerPaymentId: string; readonly method: string | null; readonly createdAt: string; readonly refundedAt: string | null; readonly refundedBy: string | null }[];
  readonly events: readonly { readonly type: string; readonly detail: string | null; readonly actor: string; readonly at: string }[];
}

export interface ApplicationDecision {
  readonly action: 'APPROVE' | 'FIX' | 'REJECT';
  readonly reason?: string;
  readonly documentReference?: string;
  readonly issuer?: string;
  readonly validUntil?: string;
}

export interface Vehicle {
  readonly code: string;
  readonly lineCode: string | null;
  readonly sticker: string;
  readonly boardingsToday: number;
  readonly lastBoardingAt: string | null;
}
