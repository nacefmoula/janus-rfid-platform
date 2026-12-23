import { HttpClient, HttpContext } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SKIP_ERROR_TOAST_CONTEXT } from '../interceptors/error.interceptor';
import { LossReason } from '../models/counter.model';
import { TravellerCards, TravellerNetwork, TravellerTrips } from '../models/traveller.model';

/** L'espace du voyageur. Le serveur retrouve le client par son compte : rien ici ne dit de qui il s'agit. */
@Injectable({ providedIn: 'root' })
export class TravellerApiService {
  private readonly http = inject(HttpClient);
  private readonly options = { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, true) };

  cards(): Observable<TravellerCards> {
    return this.http.get<TravellerCards>('/api/traveller/cards', this.options);
  }

  trips(): Observable<TravellerTrips> {
    return this.http.get<TravellerTrips>('/api/traveller/trips', this.options);
  }

  network(): Observable<TravellerNetwork> {
    return this.http.get<TravellerNetwork>('/api/traveller/network', this.options);
  }

  /** Le numéro de la carte part dans le corps de la demande, jamais dans l'adresse. */
  declareLoss(request: { cardUid: string; reason: LossReason; requestId: string }): Observable<unknown> {
    return this.http.post('/api/traveller/loss-declarations', request, this.options);
  }
}
