import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import { SaleAnomalyPage, SalePage, SaleSummary } from '../models/sale.model';

export interface SaleQuery {
  readonly type?: string;
  readonly counter?: string;
  readonly from?: string;
  readonly to?: string;
  readonly afterId?: number;
  readonly limit?: number;
}

/** Ventes signées reçues des guichets. L'écran affiche lui-même ses erreurs. */
@Injectable({ providedIn: 'root' })
export class SalesApiService {
  private readonly http = inject(HttpClient);

  list(organization: string, query: SaleQuery): Observable<SalePage> {
    return this.get(organization, 'sales', query);
  }

  /** `untilNow` arrête la dernière journée à l'heure qu'il est maintenant, pour comparer une journée en cours. */
  summary(organization: string, from: string, to: string, untilNow = false): Observable<SaleSummary> {
    return this.get(organization, 'sales/summary', { from, to, untilNow: untilNow || undefined });
  }

  anomalies(organization: string, query: { type?: string; afterId?: number }): Observable<SaleAnomalyPage> {
    return this.get(organization, 'sale-anomalies', query);
  }

  private get<T>(organization: string, path: string, query: object): Observable<T> {
    const params = Object.entries(query).filter(([, value]) => value !== undefined && value !== '');
    return this.http.get<T>(`/api/organizations/${encodeURIComponent(organization)}/${path}`, {
      params: new HttpParams({ fromObject: Object.fromEntries(params) }),
      context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true)
    });
  }
}
