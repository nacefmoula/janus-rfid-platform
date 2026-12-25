import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { DeskChoice, DeskState, PassOrder, PassSale } from '../models/desk.model';
import { PhotoUpload, SubscriptionApplication } from '../models/online.model';
import { OrganizationHttp } from './organization-http';

/** Vente d'un titre numérique au guichet (ADR-020). */
@Injectable({ providedIn: 'root' })
export class DeskApiService {
  private readonly http = inject(OrganizationHttp);

  state(holderId: number): Observable<DeskState> {
    return this.http.get(file(holderId));
  }

  choose(holderId: number, choice: DeskChoice): Observable<SubscriptionApplication> {
    return this.http.put(file(holderId), choice);
  }

  sendPhoto(holderId: number, picture: Blob): Observable<PhotoUpload> {
    return this.http.put(`${file(holderId)}/photo`, picture);
  }

  reusePhoto(holderId: number): Observable<SubscriptionApplication> {
    return this.http.post(`${file(holderId)}/photo/previous`);
  }

  cancel(holderId: number): Observable<SubscriptionApplication> {
    return this.http.post(`${file(holderId)}/cancellation`);
  }

  /** Une réponse perdue se redemande avec la même demande : rien n'est vendu deux fois. */
  sell(counter: string, order: PassOrder): Observable<PassSale> {
    return this.http.post(`counters/${encodeURIComponent(counter)}/till/passes`, order);
  }
}

const file = (holderId: number): string => `holders/${holderId}/application`;
