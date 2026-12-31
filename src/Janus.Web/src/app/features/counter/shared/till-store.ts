import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, firstValueFrom, tap } from 'rxjs';
import type { TillClosing } from '../../../core/models/accounting.model';
import { PaymentMethod, TillState } from '../../../core/models/till.model';
import { TillApiService, TillCount } from '../../../core/services/till-api.service';
import { apiErrorMessage } from '../../../core/utils/api-errors';
import { Reading } from '../../../core/utils/reading';
import { TillOwner } from './till-owner';

export const TILL_CLOSED = "La caisse est fermée. Ouvrez-la depuis l'accueil, puis recommencez.";

/** La caisse du guichet, et le moyen de paiement de chaque vente. Le serveur compte en espèces ce qui n'est pas dit payé par carte. */
@Injectable()
export class TillStore {
  private readonly api = inject(TillApiService);
  private readonly owner = inject(TillOwner);

  readonly state = new Reading<TillState>();
  readonly counter = this.owner.counterCode;
  /** Moyen choisi par le client pour la vente en cours. */
  readonly method = signal<PaymentMethod>('CASH');
  /** Ventes payées par carte que le serveur ne sait pas encore. */
  readonly unrecorded = signal<readonly number[]>([]);
  readonly problem = signal('');
  private sending = false;
  /** Guichet des paiements gardés : ils ne suivent pas un responsable qui passe à un autre guichet. */
  private keptFor = '';
  /** Le serveur l'a dit : sans réseau, on ne sait pas, et le guichet continue de vendre. */
  readonly closed = computed(() => this.state.value()?.open === false);
  /** Fermer avant l'envoi des ventes compterait un montant attendu trop petit. */
  readonly closable = computed(() => !!this.state.value()?.open && !this.owner.waiting() && !this.unrecorded().length);

  load(): void {
    const counter = this.counter();
    if (!counter) return;
    void this.state.load(this.api.state(counter));
    // Un paiement par carte gardé avant un rechargement de la page part maintenant : sinon la caisse l'attendrait en espèces.
    const here = this.keptFor === counter ? this.unrecorded() : [];
    this.keptFor = counter;
    this.keep([...new Set([...readKept(counter), ...here])]);
    if (this.unrecorded().length) void this.send();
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
      this.keep([...this.unrecorded(), saleNumber]);
      void this.send();
    }
    this.method.set('CASH');
  }

  /** Envoie les moyens de paiement gardés ici ; ce qui échoue reste à envoyer. */
  async send(): Promise<void> {
    if (this.sending) return;
    this.sending = true;
    try {
      await this.sendAll();
    } finally {
      this.sending = false;
    }
  }

  private async sendAll(): Promise<void> {
    this.problem.set('');
    const counter = this.keptFor;
    for (const sale of this.unrecorded()) {
      if (this.keptFor !== counter) return;
      try {
        await firstValueFrom(this.api.pay(counter, sale, 'CARD'));
      } catch (error) {
        if (this.keptFor !== counter) return;
        this.problem.set(apiErrorMessage(error));
        // La caisse est fermée, ou un autre moyen est déjà enregistré : recommencer ne changerait rien.
        if (!(error instanceof HttpErrorResponse) || error.status !== 409) return;
      }
      if (this.keptFor === counter) this.keep(this.unrecorded().filter(number => number !== sale));
    }
  }

  private keep(sales: readonly number[]): void {
    this.unrecorded.set(sales);
    try {
      if (sales.length) localStorage.setItem(keptUnder(this.keptFor), JSON.stringify(sales));
      else localStorage.removeItem(keptUnder(this.keptFor));
    } catch {
      // Stockage refusé par le navigateur : les paiements restent gardés tant que la page est ouverte.
    }
  }
}

/** Seulement des numéros de vente, par guichet : ni carte, ni client, ni montant. */
const keptUnder = (counter: string): string => `janus.card-payments.${counter}`;

function readKept(counter: string): number[] {
  try {
    const kept: unknown = JSON.parse(localStorage.getItem(keptUnder(counter)) ?? '[]');
    return Array.isArray(kept) ? kept.filter((number): number is number => Number.isSafeInteger(number) && number > 0) : [];
  } catch {
    return [];
  }
}
