import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import type { TillClosing } from '../models/accounting.model';
import type { PaymentMethod, TillState } from '../models/till.model';
import { OrganizationHttp } from './organization-http';

export interface TillCount {
  readonly requestId: string;
  /** Nombre de billets et de pièces, par valeur en millimes. */
  readonly pieces: Readonly<Record<number, number>>;
  /** Total imprimé par le terminal de paiement. */
  readonly cardMillimes: number;
  readonly note: string | null;
}

/** Caisse d'un guichet : son ouverture, les moyens de paiement et sa clôture. */
@Injectable({ providedIn: 'root' })
export class TillApiService {
  private readonly http = inject(OrganizationHttp);

  state(counter: string): Observable<TillState> {
    return this.http.get(till(counter));
  }

  open(counter: string, floatMillimes: number, requestId: string): Observable<TillState> {
    return this.http.post(`${till(counter)}/openings`, { requestId, floatMillimes });
  }

  /** Le montant n'est pas envoyé : c'est celui de la vente signée. */
  pay(counter: string, saleNumber: number, method: PaymentMethod): Observable<unknown> {
    return this.http.post(`${till(counter)}/payments`, { saleNumber, method });
  }

  close(counter: string, count: TillCount): Observable<TillClosing> {
    return this.http.post(`${till(counter)}/closings`, count);
  }
}

const till = (counter: string): string => `counters/${encodeURIComponent(counter)}/till`;
