import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import { SessionService } from './session.service';

/** Appels aux routes de la société du compte. L'écran affiche lui-même ses erreurs. */
@Injectable({ providedIn: 'root' })
export class OrganizationHttp {
  private readonly http = inject(HttpClient);
  private readonly session = inject(SessionService);

  get<T>(path: string, query: object = {}): Observable<T> {
    return this.http.get<T>(this.url(path), { params: paramsOf(query), context: silent() });
  }

  post<T>(path: string, body: object = {}): Observable<T> {
    return this.http.post<T>(this.url(path), body, { context: silent() });
  }

  put<T>(path: string, body: object): Observable<T> {
    return this.http.put<T>(this.url(path), body, { context: silent() });
  }

  /** Fichier préparé par le serveur. */
  download(path: string): Observable<Blob> {
    return this.http.get(this.url(path), { responseType: 'blob', context: silent() });
  }

  private url(path: string): string {
    return `/api/organizations/${encodeURIComponent(this.session.organization())}/${path}`;
  }
}

const silent = () => new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true);

/** Un filtre vide n'est pas envoyé. */
export function paramsOf(query: object): HttpParams {
  return new HttpParams({ fromObject: Object.fromEntries(Object.entries(query).filter(([, value]) => value !== undefined && value !== null && value !== '')) });
}
