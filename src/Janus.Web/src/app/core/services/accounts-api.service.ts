import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AccountRole } from '../models/session.model';
import { OrganizationHttp } from './organization-http';

export interface TeamAccount {
  readonly id: number;
  readonly login: string;
  readonly displayName: string | null;
  readonly role: AccountRole;
  readonly status: 'Active' | 'Disabled';
  readonly counterCode: string | null;
  readonly mustChangePassword: boolean;
  readonly secondFactorEnabled: boolean;
  readonly lockedUntil: string | null;
  readonly lastSeenAt: string | null;
  readonly createdAt: string;
  readonly createdBy: string;
}

export interface AccountAccess {
  readonly account: TeamAccount;
  readonly temporaryPassword: string;
}

/** Comptes de la société. */
@Injectable({ providedIn: 'root' })
export class AccountsApiService {
  private readonly http = inject(OrganizationHttp);

  list(): Observable<{ items: TeamAccount[] }> {
    return this.http.get('accounts');
  }

  create(account: { login: string; displayName: string; role: string; counterCode: string | null }): Observable<AccountAccess> {
    return this.http.post('accounts', account);
  }

  resetAccess(id: number, reason: string): Observable<AccountAccess> {
    return this.http.post(`accounts/${id}/access-reset`, { reason });
  }

  setEnabled(id: number, enabled: boolean, reason: string): Observable<TeamAccount> {
    return this.http.post(`accounts/${id}/${enabled ? 'enablement' : 'disablement'}`, { reason });
  }
}
