import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpContext, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Observable, catchError, map, of, switchMap, throwError } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import { CardDetail, CardLedgerResponse } from '../models/card.model';
import { Holder, LossReason, ReplacementPlan } from '../models/counter.model';
import { SalePage } from '../models/sale.model';
import { CardsApiService } from './cards-api.service';
import { CounterApiService } from './counter-api.service';
import { apiErrorCode } from '../utils/api-errors';

/** Tout ce que la fiche d'une carte demande au serveur (administrateur). La fiche affiche elle-même les erreurs. */
@Injectable({
  providedIn: 'root'
})
export class CardFileApiService {
  private readonly http = inject(HttpClient);
  private readonly cards = inject(CardsApiService);
  private readonly counter = inject(CounterApiService);

  getCard(uid: string): Observable<CardDetail> {
    return this.cards.getCard(uid);
  }

  /** Journal de l'ancien porte-monnaie. */
  getLedger(uid: string): Observable<CardLedgerResponse> {
    return this.cards.getCardLedger(uid);
  }

  /** Déclaration de perte ou de vol, avec le remplacement ; `null` si la carte n'est pas déclarée. */
  getDeclaration(uid: string): Observable<ReplacementPlan | null> {
    return this.counter.getReplacementPlan(uid).pipe(orNull('card_not_declared'));
  }

  /** Client de la carte ; `null` pour une carte sans nom. */
  getHolder(organization: string, uid: string): Observable<Holder | null> {
    return this.counter.getCardHolder(uid).pipe(
      orNull('card_holder_not_found'),
      switchMap(link => link ? this.counter.getHolder(organization, link.holderId) : of(null))
    );
  }

  getSales(organization: string, uid: string, options: { type?: string; afterId?: number } = {}): Observable<SalePage> {
    let params = new HttpParams().set('cardUid', uid);
    if (options.type) params = params.set('type', options.type);
    if (options.afterId) params = params.set('afterId', options.afterId);
    return this.http.get<SalePage>(`/api/organizations/${encodeURIComponent(organization)}/sales`, {
      params, context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true)
    });
  }

  /** Carte perdue ou volée que celle-ci remplace : sa vente d'émission le dit. */
  getReplacedCard(organization: string, uid: string): Observable<string | null> {
    return this.getSales(organization, uid, { type: 'CARD_ISSUE' }).pipe(
      map(page => page.items.find(sale => sale.replacedCardUid)?.replacedCardUid ?? null)
    );
  }

  declareLoss(uid: string, reason: LossReason, requestId: string): Observable<unknown> {
    return this.counter.declareLoss(uid, { reason, requestId });
  }
}

/** Une réponse attendue du serveur, et pas une panne : il n'y a rien à lire. */
function orNull<T>(code: string) {
  return catchError<T, Observable<T | null>>((error: HttpErrorResponse) =>
    apiErrorCode(error) === code ? of(null) : throwError(() => error));
}
