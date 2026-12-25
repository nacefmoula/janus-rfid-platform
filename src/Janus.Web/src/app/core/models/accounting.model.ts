export interface MonthItem {
  readonly month: string;
  readonly closed: boolean;
  readonly closedAt: string | null;
  readonly closedBy: string | null;
  readonly entryCount: number | null;
  readonly totalMillimes: number | null;
  readonly entriesHash: string | null;
}

export type MonthBlockerCode = 'month_not_ended' | 'previous_month_open' | 'sales_without_till' | 'tills_open' | 'tills_to_review';

export interface MonthSummary {
  readonly month: MonthItem;
  readonly saleCount: number;
  readonly lateSaleCount: number;
  readonly collectedMillimes: number;
  readonly cashMillimes: number;
  readonly cardMillimes: number;
  readonly vatMillimes: number;
  readonly vatPermille: number;
  /** Part gagnée dans le mois, hors taxe. */
  readonly earnedNetMillimes: number;
  /** Encore dû en voyages à la fin du mois, hors taxe. */
  readonly deferredNetMillimes: number;
  readonly tillDifferenceMillimes: number;
  readonly counters: readonly { readonly counterCode: string; readonly label: string; readonly amountMillimes: number }[];
  readonly earnedIn: readonly { readonly month: string; readonly netMillimes: number }[];
  readonly flows: readonly MonthFlow[];
  readonly money: MonthMoney;
  readonly blockers: readonly { readonly code: MonthBlockerCode; readonly count: number }[];
}

/** Argent payé à un guichet pour un produit, et les mois où il est gagné, hors taxe. */
export interface MonthFlow {
  readonly counterCode: string;
  readonly type: string;
  readonly productCode: string | null;
  readonly productName: string | null;
  readonly cashMillimes: number;
  readonly cardMillimes: number;
  readonly vatMillimes: number;
  readonly thisMonthMillimes: number;
  readonly nextMonthMillimes: number;
  readonly laterMillimes: number;
}

export interface MonthMoney {
  readonly cashNotCountedMillimes: number;
  readonly cashInTillsMillimes: number;
  readonly cashOnTheWayMillimes: number;
  readonly cashBankedMillimes: number;
  readonly cardWaitingMillimes: number;
  readonly cardBankedMillimes: number;
}

export interface TillClosing {
  readonly id: number;
  readonly counterCode: string;
  readonly serviceDay: string;
  readonly closedAt: string;
  readonly closedBy: string;
  readonly saleCount: number;
  readonly floatMillimes: number;
  readonly expectedCashMillimes: number;
  readonly countedCashMillimes: number;
  readonly cashDifferenceMillimes: number;
  readonly expectedCardMillimes: number;
  readonly countedCardMillimes: number;
  readonly cardDifferenceMillimes: number;
  /** `valeur x nombre`, par exemple `50000x9,20000x1`. */
  readonly denominations: string;
  readonly note: string | null;
}

export interface AccountantTill {
  readonly closing: TillClosing;
  readonly counterLabel: string;
  readonly review: { readonly recountedCashMillimes: number | null; readonly note: string | null; readonly reviewedBy: string; readonly reviewedAt: string } | null;
  readonly differenceMillimes: number;
  readonly toDepositMillimes: number;
  readonly depositReference: string | null;
}

export interface TillsOfPeriod {
  readonly items: readonly AccountantTill[];
  readonly notClosed: readonly { readonly serviceDay: string; readonly counterCode: string; readonly counterLabel: string | null; readonly sales: number; readonly amountMillimes: number }[];
}

export interface Deposit {
  readonly id: number;
  readonly reference: string;
  readonly day: string;
  readonly amountMillimes: number;
  readonly tillCount: number;
  readonly createdBy: string;
  readonly createdAt: string;
  readonly matchId: number | null;
}

export interface BankLineDraft {
  readonly day: string;
  readonly label: string;
  readonly reference: string;
  readonly amountMillimes: number;
}

export type BankMatchKind = 'DEPOSIT' | 'CARDS' | 'OTHER';

export interface BankLine extends BankLineDraft {
  readonly id: number;
  readonly match: {
    readonly id: number;
    readonly kind: BankMatchKind;
    readonly depositId: number | null;
    readonly cardDay: string | null;
    readonly expectedMillimes: number;
    readonly note: string | null;
    readonly matchedBy: string;
    readonly matchedAt: string;
  } | null;
}

export interface BankMatchRequest {
  readonly bankLineId: number;
  readonly kind: BankMatchKind;
  readonly depositId?: number | null;
  readonly cardDay?: string | null;
  readonly note?: string | null;
}

export interface ReconciliationDay {
  readonly day: string;
  readonly salesMillimes: number;
  readonly countedMillimes: number;
  readonly bankedMillimes: number;
  readonly expectedBankMillimes: number;
  readonly tillsToReview: number;
  readonly countersNotClosed: number;
}

export interface ExpectedSettlement {
  readonly kind: 'DEPOSIT' | 'CARDS';
  readonly depositId: number | null;
  readonly cardDay: string | null;
  readonly label: string | null;
  readonly day: string;
  readonly expectedMillimes: number;
  readonly suggestedBankLineId: number | null;
}

export interface Reconciliation {
  readonly month: string;
  readonly days: readonly ReconciliationDay[];
  readonly expected: readonly ExpectedSettlement[];
  readonly unmatchedLines: readonly BankLine[];
}

export interface CompensationLine {
  readonly profileCode: string;
  readonly profileName: string;
  readonly count: number;
  readonly withoutProof: number;
  readonly withoutFullPrice: number;
  readonly fullMillimes: number;
  readonly paidMillimes: number;
  readonly dueMillimes: number;
}

export interface Compensation {
  readonly month: string;
  readonly closed: boolean;
  readonly lines: readonly CompensationLine[];
  readonly totalDueMillimes: number;
}

export interface Spread {
  readonly from: string;
  readonly soldNetMillimes: readonly number[];
  readonly earnedNetMillimes: readonly number[];
  readonly weeks: readonly { readonly week: string; readonly productCode: string; readonly productName: string; readonly firstDay: string; readonly lastDay: string; readonly netMillimes: number }[];
}

export interface LineShares {
  readonly month: string;
  readonly earnedNetMillimes: number;
  readonly passNetMillimes: number;
  readonly lines: readonly { readonly lineCode: string; readonly passages: number; readonly boardings: number; readonly netMillimes: number }[];
  readonly passagesWithoutLine: number;
}

export interface LedgerEntry {
  readonly day: string;
  readonly journal: 'VT' | 'BQ' | 'OD';
  readonly account: string;
  readonly label: string;
  readonly debitMillimes: number;
  readonly creditMillimes: number;
}

export interface LedgerEntries {
  readonly month: MonthItem;
  readonly entries: readonly LedgerEntry[];
  readonly debitMillimes: number;
  readonly creditMillimes: number;
}

export interface AccountingSettings {
  readonly version: number;
  readonly cashAccount: string;
  readonly bankAccount: string;
  readonly cardAccount: string;
  readonly salesAccount: string;
  readonly deferredAccount: string;
  readonly vatAccount: string;
  readonly differenceAccount: string;
  readonly vatPermille: number;
  readonly reason: string;
  readonly createdBy: string;
  readonly createdAt: string | null;
}

export interface SignedSale {
  readonly saleNumber: number;
  readonly soldAt: string;
  readonly type: string;
  readonly amountMillimes: number;
  readonly previousHash: string;
  readonly lineHash: string;
  readonly line: string;
  readonly signature: string;
  readonly hashValid: boolean;
  readonly linkValid: boolean;
  readonly signatureValid: boolean;
}

export interface JournalVerification {
  readonly counterCode: string;
  readonly counterLabel: string;
  readonly checked: number;
  readonly fromNumber: number | null;
  readonly toNumber: number | null;
  readonly valid: boolean;
  readonly firstInvalidNumber: number | null;
  readonly missingNumbers: number;
  readonly publicKey: string | null;
  readonly latest: readonly SignedSale[];
}
