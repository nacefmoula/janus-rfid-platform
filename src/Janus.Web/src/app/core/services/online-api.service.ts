import { HttpClient, HttpContext } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import { ApplicationChoice, OnlineShop, PhotoUpload, SubscriptionApplication, TravellerPass } from '../models/online.model';

export interface SignUp {
  readonly requestId: string;
  readonly lastName: string;
  readonly firstName: string;
  readonly birthDate: string;
  readonly password: string;
}

const APPLICATION = '/api/traveller/application';

/** Vente en ligne : le catalogue public, l'inscription, puis le dossier de la personne connectée. */
@Injectable({ providedIn: 'root' })
export class OnlineApiService {
  private readonly http = inject(HttpClient);
  private readonly options = { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) };

  shop(): Observable<OnlineShop> {
    return this.http.get<OnlineShop>('/api/online/catalog', this.options);
  }

  signUp(request: SignUp): Observable<{ login: string }> {
    return this.http.post<{ login: string }>('/api/online/accounts', request, this.options);
  }

  /** Dossier en cours, ou le dernier fermé ; null s'il n'y en a jamais eu. */
  application(): Observable<SubscriptionApplication | null> {
    return this.http.get<SubscriptionApplication | null>(APPLICATION, this.options);
  }

  choose(choice: ApplicationChoice): Observable<SubscriptionApplication> {
    return this.http.put<SubscriptionApplication>(APPLICATION, choice, this.options);
  }

  sendPhoto(picture: Blob): Observable<PhotoUpload> {
    return this.http.put<PhotoUpload>(`${APPLICATION}/photo`, picture, this.options);
  }

  photo(): Observable<Blob> {
    return this.http.get(`${APPLICATION}/photo`, { ...this.options, responseType: 'blob' });
  }

  sendProof(documentType: string, picture: Blob): Observable<SubscriptionApplication> {
    return this.http.post<SubscriptionApplication>(`${APPLICATION}/proofs`, picture, { ...this.options, params: { documentType } });
  }

  removeProof(id: number): Observable<SubscriptionApplication> {
    return this.step(`/proofs/${id}/removal`);
  }

  submit(): Observable<SubscriptionApplication> {
    return this.step('/submission');
  }

  cancel(): Observable<SubscriptionApplication> {
    return this.step('/cancellation');
  }

  pay(): Observable<{ paymentUrl: string }> {
    return this.http.post<{ paymentUrl: string }>(`${APPLICATION}/payment`, null, this.options);
  }

  checkPayment(): Observable<SubscriptionApplication> {
    return this.step('/payment/check');
  }

  passes(): Observable<TravellerPass[]> {
    return this.http.get<TravellerPass[]>('/api/traveller/passes', this.options);
  }

  /** Retire le titre du téléphone qui le porte, après une perte. */
  releasePhone(passId: number): Observable<unknown> {
    return this.http.post(`/api/traveller/passes/${passId}/release`, null, this.options);
  }

  simulatedPayment(id: string): Observable<{ amountMillimes: number; status: string }> {
    return this.http.get<{ amountMillimes: number; status: string }>(`/api/simulated-payments/${encodeURIComponent(id)}`, this.options);
  }

  answerSimulatedPayment(id: string, paid: boolean, method: string): Observable<unknown> {
    return this.http.post(`/api/simulated-payments/${encodeURIComponent(id)}`, { paid, method }, this.options);
  }

  private step(path: string): Observable<SubscriptionApplication> {
    return this.http.post<SubscriptionApplication>(APPLICATION + path, null, this.options);
  }
}
