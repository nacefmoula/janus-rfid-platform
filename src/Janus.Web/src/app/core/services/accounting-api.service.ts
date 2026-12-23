import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  AccountantTill, AccountingSettings, BankLine, BankLineDraft, BankMatchRequest, Compensation, Deposit, JournalVerification, LedgerEntries, LineShares, MonthItem, MonthSummary, Reconciliation,
  Spread, TillsOfPeriod
} from '../models/accounting.model';
import { OrganizationHttp } from './organization-http';

/** Comptabilité de la société. */
@Injectable({ providedIn: 'root' })
export class AccountingApiService {
  private readonly http = inject(OrganizationHttp);

  months(): Observable<{ items: MonthItem[] }> {
    return this.http.get('accounting/months');
  }

  month(month: string): Observable<MonthSummary> {
    return this.http.get(`accounting/months/${month}`);
  }

  closeMonth(month: string): Observable<MonthItem> {
    return this.http.post(`accounting/months/${month}/closing`);
  }

  compensation(month: string): Observable<Compensation> {
    return this.http.get(`accounting/months/${month}/compensation`);
  }

  spread(month: string, months: number): Observable<Spread> {
    return this.http.get(`accounting/months/${month}/spread`, { months });
  }

  lineShares(month: string): Observable<LineShares> {
    return this.http.get(`accounting/months/${month}/line-shares`);
  }

  entries(month: string): Observable<LedgerEntries> {
    return this.http.get(`accounting/months/${month}/entries`);
  }

  entriesFile(month: string): Observable<Blob> {
    return this.http.download(`accounting/months/${month}/entries.csv`);
  }

  reconciliation(month: string): Observable<Reconciliation> {
    return this.http.get(`accounting/months/${month}/reconciliation`);
  }

  tills(from: string, to: string): Observable<TillsOfPeriod> {
    return this.http.get('accounting/tills', { from, to });
  }

  reviewTill(closingId: number, recountedCashMillimes: number | null, note: string | null): Observable<AccountantTill['review']> {
    return this.http.post(`accounting/tills/${closingId}/review`, { recountedCashMillimes, note });
  }

  deposits(from: string, to: string): Observable<{ items: Deposit[] }> {
    return this.http.get('accounting/deposits', { from, to });
  }

  deposit(request: { requestId: string; reference: string; day: string; closingIds: number[] }): Observable<Deposit> {
    return this.http.post('accounting/deposits', request);
  }

  bankLines(from: string, to: string): Observable<{ items: BankLine[] }> {
    return this.http.get('accounting/bank-lines', { from, to });
  }

  importBankLines(lines: readonly BankLineDraft[]): Observable<{ added: number; alreadyKnown: number }> {
    return this.http.post('accounting/bank-lines', { lines });
  }

  match(request: BankMatchRequest): Observable<unknown> {
    return this.http.post('accounting/bank-matches', request);
  }

  cancelMatch(id: number, reason: string): Observable<unknown> {
    return this.http.post(`accounting/bank-matches/${id}/cancellation`, { reason });
  }

  settings(): Observable<AccountingSettings> {
    return this.http.get('accounting/settings');
  }

  publishSettings(settings: Omit<AccountingSettings, 'version' | 'createdBy' | 'createdAt'>): Observable<AccountingSettings> {
    return this.http.post('accounting/settings', settings);
  }

  journal(counter: string, limit = 500): Observable<JournalVerification> {
    return this.http.get(`accounting/journals/${encodeURIComponent(counter)}`, { limit });
  }
}
