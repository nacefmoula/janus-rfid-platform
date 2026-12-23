import { HttpClient, HttpContext } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import { CardDetail, CardLedgerResponse, CardUpdateRequest, CardUpdateResult, PagedResult, TransitCard } from '../models/card.model';
import { paramsOf } from './organization-http';

/** Cartes de la société. Chaque écran affiche lui-même ses erreurs. */
@Injectable({ providedIn: 'root' })
export class CardsApiService {
  private readonly http = inject(HttpClient);

  getCards(page: number, pageSize: number, search: string, status: string | null): Observable<PagedResult<TransitCard>> {
    return this.http.get<PagedResult<TransitCard>>('/api/cards', { params: paramsOf({ page, pageSize, q: search, status }), context: silent() });
  }

  getCard(uid: string): Observable<CardDetail> {
    return this.http.get<CardDetail>(address(uid), { context: silent() });
  }

  /** Journal de l'ancien porte-monnaie, en lecture seule. */
  getCardLedger(uid: string): Observable<CardLedgerResponse> {
    return this.http.get<CardLedgerResponse>(`${address(uid)}/ledger`, { context: silent() });
  }

  updateCard(uid: string, request: CardUpdateRequest): Observable<CardUpdateResult> {
    return this.http.put<CardUpdateResult>(address(uid), request, { context: silent() });
  }
}

const address = (uid: string): string => `/api/cards/${encodeURIComponent(uid)}`;
const silent = () => new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true);
