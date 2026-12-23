import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, firstValueFrom, tap } from 'rxjs';
import type { TillClosing } from '../../../core/models/accounting.model';
import { PaymentMethod, TillState } from '../../../core/models/till.model';
import { TillApiService, TillCount } from '../../../core/services/till-api.service';
import { apiErrorMessage } from '../../../core/utils/api-errors';
import { Reading } from '../../../core/utils/reading';
import { CounterStore } from './counter-store';

/** La caisse du guichet, et le moyen de paiement de chaque vente. Le serveur compte en espèces ce qui n'est pas dit payé par carte. */
@Injectable()
export class TillStore {
  private readonly api = inject(TillApiService);
  private readonly store = inject(CounterStore);

  readonly state = new Reading<TillState>();
  readonly counter = computed(() => this.store.journal()?.counterCode ?? '');
  /** Moyen choisi par le client pour la vente en cours. */
  readonly method = signal<PaymentMethod>('CASH');
  /** Ventes payées par carte que le serveur ne sait pas encore. */
  readonly unrecorded = signal<readonly number[]>([]);
  readonly problem = signal('');
  /** Fermer avant l'envoi des ventes compterait un montant attendu trop petit. */
  readonly closable = computed(() => !!this.state.value()?.open && !this.store.waiting() && !this.unrecorded().length);

  load(): void {
    if (this.counter()) void this.state.load(this.api.state(this.counter()));
  }

  open(floatMillimes: number, requestId: string): Observable<TillState> {
    return this.api.open(this.counter(), floatMillimes, requestId).pipe(tap(() => this.load()));
  }

  close(count: TillCount): Observable<TillClosing> {
    return this.api.close(this.counter(), count).pipe(tap(() => this.load()));
  }

  /** Garde le moyen de paiement d'une vente qui vient d'être faite. */
  record(saleNumber: number | null | undefined): void {
    if (saleNumber && this.method() === 'CARD') {
      this.unrecorded.update(sales => [...sales, saleNumber]);
      void this.send();
    }
    this.method.set('CASH');
  }

  /** Envoie les moyens de paiement gardés ici ; ce qui échoue reste à envoyer. */
  async send(): Promise<void> {
    this.problem.set('');
    for (const sale of this.unrecorded()) {
      try {
        await firstValueFrom(this.api.pay(this.counter(), sale, 'CARD'));
      } catch (error) {
        this.problem.set(apiErrorMessage(error));
        // La caisse est fermée, ou un autre moyen est déjà enregistré : recommencer ne changerait rien.
        if (!(error instanceof HttpErrorResponse) || error.status !== 409) return;
      }
      this.unrecorded.update(sales => sales.filter(number => number !== sale));
    }
  }
}
