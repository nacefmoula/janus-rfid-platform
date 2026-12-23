import { HttpClient, HttpContext } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';

export interface PlatformOrganization {
  readonly code: string;
  readonly name: string;
  readonly status: 'Active' | 'Suspended';
  readonly createdAt: string;
  readonly cards: number;
  readonly terminals: number;
  readonly counters: number;
  readonly accounts: number;
  readonly passagesToday: number;
  readonly salesToday: number;
  readonly lastChange: { readonly at: string; readonly by: string; readonly reason: string } | null;
}

export interface PlatformOverview {
  readonly checkedAt: string;
  readonly serviceDay: string;
  readonly organizations: readonly PlatformOrganization[];
  readonly keys: readonly { readonly version: number; readonly cards: number; readonly passages: number; readonly firstUsedAt: string | null; readonly lastUsedAt: string | null }[];
  readonly software: readonly { readonly equipmentType: string; readonly version: string | null; readonly equipment: number; readonly lastSeenAt: string | null }[];
}

/** Administration de la plateforme : des sociétés et des comptages, jamais une carte ni une personne. */
@Injectable({ providedIn: 'root' })
export class PlatformApiService {
  private readonly http = inject(HttpClient);
  private readonly options = { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) };

  overview(): Observable<PlatformOverview> {
    return this.http.get<PlatformOverview>('/api/platform/overview', this.options);
  }

  create(code: string, name: string): Observable<unknown> {
    return this.http.post('/api/organizations', { code, name }, this.options);
  }

  changeStatus(code: string, status: PlatformOrganization['status'], reason: string): Observable<unknown> {
    return this.http.post(`/api/organizations/${encodeURIComponent(code)}/status`, { status, reason }, this.options);
  }
}
