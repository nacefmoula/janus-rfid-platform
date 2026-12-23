import { HttpClient, HttpContext } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import { OrganizationHttp } from './organization-http';

export type EquipmentType = 'TERMINAL' | 'COUNTER';

export interface Equipment {
  readonly code: string;
  readonly type: EquipmentType;
  readonly label: string;
  readonly status: 'Active' | 'Revoked';
  readonly expiresAt: string;
  /** Fin de son certificat ; null tant qu'il ne l'a pas demandé. */
  readonly certificateExpiresAt: string | null;
  readonly createdAt: string;
  readonly createdBy: string;
  readonly revokedAt: string | null;
  readonly revokedBy: string | null;
  readonly revocationReason: string | null;
}

/** Bornes et guichets de la société. */
@Injectable({ providedIn: 'root' })
export class TerminalsApiService {
  private readonly http = inject(HttpClient);
  private readonly organization = inject(OrganizationHttp);

  list(): Observable<Equipment[]> {
    return this.organization.get('terminals');
  }

  /** La clé n'est rendue qu'ici, une seule fois. */
  enroll(equipment: { code: string; label: string; type: EquipmentType; journalPublicKey?: string }): Observable<Equipment & { token: string }> {
    return this.organization.post('terminals', equipment);
  }

  /** Donne une nouvelle clé, rendue une seule fois : la précédente et son certificat sont refusés aussitôt. */
  resetKey(code: string, reason: string): Observable<Equipment & { token: string }> {
    return this.http.post<Equipment & { token: string }>(`/api/terminals/${encodeURIComponent(code)}/credentials`, { reason }, { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) });
  }

  revoke(code: string, reason: string): Observable<unknown> {
    return this.http.post(`/api/terminals/${encodeURIComponent(code)}/revocation`, { reason }, { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) });
  }
}
