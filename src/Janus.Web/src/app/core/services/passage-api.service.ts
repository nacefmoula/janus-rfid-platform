import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import { LivePassages, PassageStatistics, StatisticsFilter } from '../models/passage.model';

/** Fréquentation comptée sur les passages remontés par les bornes. L'écran affiche lui-même ses erreurs. */
@Injectable({ providedIn: 'root' })
export class PassageApiService {
  private readonly http = inject(HttpClient);

  live(organization: string): Observable<LivePassages> {
    return this.http.get<LivePassages>(this.path(organization, 'live'), { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) });
  }

  statistics(organization: string, filter: StatisticsFilter): Observable<PassageStatistics> {
    const params = Object.entries(filter).filter(([, value]) => value !== undefined && value !== '');
    return this.http.get<PassageStatistics>(this.path(organization, 'statistics'), {
      params: new HttpParams({ fromObject: Object.fromEntries(params) }),
      context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true)
    });
  }

  private path(organization: string, view: string): string {
    return `/api/organizations/${encodeURIComponent(organization)}/passages/${view}`;
  }
}
