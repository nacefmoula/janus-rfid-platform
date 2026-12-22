import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpContext } from '@angular/common/http';
import { Observable } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import {
  CardCheck, CardHolder, CardImage, CounterJournal, CounterOutcome, CounterQuote, CounterSyncResult, Holder, HolderCreateRequest,
  HolderProof, HolderProofRequest, HolderSearchResult, Identified, ProfileRequest, QuoteRequest, SaleRequest
} from '../models/counter.model';

const COUNTER = '/api/simulator/counter';

/**
 * Routes du guichet de démonstration (lot 7.2b) et des porteurs (lot 7.1c), réservées à l'administrateur. Un nom ou une
 * date de naissance voyage toujours dans le corps, jamais dans l'URL. L'écran affiche lui-même les erreurs.
 */
@Injectable({
  providedIn: 'root'
})
export class CounterApiService {
  private readonly http = inject(HttpClient);

  getJournal(): Observable<CounterJournal> {
    return this.get<CounterJournal>(`${COUNTER}/journal`);
  }

  getCard(uid: string): Observable<CardImage> {
    return this.get<CardImage>(`/api/simulator/cards/${encodeURIComponent(uid)}/image`);
  }

  issueCard(request: Identified<ProfileRequest>): Observable<{ cardUid: string; outcome: CounterOutcome }> {
    return this.post(`${COUNTER}/cards`, request);
  }

  quote(request: QuoteRequest): Observable<CounterQuote> {
    return this.post(`${COUNTER}/quotes`, request);
  }

  sell(request: Identified<SaleRequest>): Observable<CounterOutcome> {
    return this.post(`${COUNTER}/sales`, request);
  }

  renewProfile(request: Identified<ProfileRequest>): Observable<CounterOutcome> {
    return this.post(`${COUNTER}/profile-renewals`, request);
  }

  /** État de la carte, lu par le guichet à la plateforme (vraie route du guichet) ; hors réseau, `checked` est faux. */
  checkCard(uid: string): Observable<CardCheck> {
    return this.http.post<CardCheck>(`${COUNTER}/card-checks`, { cardUid: uid }, { context: this.silent() });
  }

  setOnline(online: boolean): Observable<{ online: boolean }> {
    return this.http.put<{ online: boolean }>(`${COUNTER}/network`, { online }, { context: this.silent() });
  }

  sync(): Observable<CounterSyncResult> {
    return this.post(`${COUNTER}/sync`, {});
  }

  searchHolders(organization: string, lastName: string, birthDate: string | null): Observable<HolderSearchResult> {
    return this.post(`${this.holders(organization)}/search`, { lastName, birthDate });
  }

  getHolder(organization: string, id: number): Observable<Holder> {
    return this.get<Holder>(`${this.holders(organization)}/${id}`);
  }

  /** Client lié à la carte ; 404 si la carte est sans nom ou encore inconnue de la plateforme. */
  getCardHolder(uid: string): Observable<CardHolder> {
    return this.get<CardHolder>(`/api/cards/${encodeURIComponent(uid)}/holder`);
  }

  createHolder(organization: string, request: HolderCreateRequest): Observable<Holder> {
    return this.post(this.holders(organization), request);
  }

  addProof(organization: string, holderId: number, request: HolderProofRequest): Observable<HolderProof> {
    return this.post(`${this.holders(organization)}/${holderId}/proofs`, request);
  }

  private holders(organization: string): string {
    return `/api/organizations/${encodeURIComponent(organization)}/holders`;
  }

  private get<T>(url: string): Observable<T> {
    return this.http.get<T>(url, { context: this.silent() });
  }

  private post<T>(url: string, body: object): Observable<T> {
    return this.http.post<T>(url, body, { context: this.silent() });
  }

  private silent(): HttpContext {
    return new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true);
  }
}
