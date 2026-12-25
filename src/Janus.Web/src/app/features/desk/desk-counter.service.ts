import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { CounterJournal } from '../../core/models/counter.model';
import { CounterApiService } from '../../core/services/counter-api.service';
import { SessionService } from '../../core/services/session.service';
import { Equipment, TerminalsApiService } from '../../core/services/terminals-api.service';
import { unsentSales } from '../counter/shared/counter-store';
import { TillOwner } from '../counter/shared/till-owner';

/** Guichet où se fait la vente : celui de l'agent, ou celui que le responsable choisit. */
@Injectable({ providedIn: 'root' })
export class DeskCounter extends TillOwner {
  private readonly session = inject(SessionService);
  private readonly terminals = inject(TerminalsApiService);
  private readonly cards = inject(CounterApiService);
  /** Compte qui a lu la liste : elle ne sert pas au suivant. */
  private readonly reader = signal('');
  private readonly known = signal<readonly Equipment[]>([]);
  private readonly chosen = signal('');

  readonly ready = signal(false);
  readonly choices = computed(() => (this.reader() === this.session.account()?.login ? this.known() : []));
  override readonly counterCode = computed(() => {
    const account = this.session.account();
    if (account?.role === 'COUNTER_CLERK') return account.counterCode ?? '';
    return this.choices().find(counter => counter.code === this.chosen())?.code ?? this.choices().at(0)?.code ?? '';
  });
  /** Un titre est enregistré tout de suite. Mais la même caisse peut attendre des cartes vendues hors réseau au guichet des cartes. */
  private readonly journal = signal<CounterJournal | null>(null);
  override readonly waiting = computed(() => (this.journal()?.counterCode === this.counterCode() ? unsentSales(this.journal()) : 0));

  async load(): Promise<void> {
    const account = this.session.account();
    if (account?.role !== 'COUNTER_CLERK' && this.reader() !== account?.login) {
      const equipment = await firstValueFrom(this.terminals.list()).catch(() => []);
      this.known.set(equipment.filter(item => item.type === 'COUNTER' && item.status === 'Active'));
      this.reader.set(account?.login ?? '');
    }
    this.ready.set(true);
  }

  /** Lit les ventes de cartes en attente, avant de compter la caisse. Sans guichet de cartes sur ce serveur, il n'y en a pas. */
  async readWaiting(): Promise<void> {
    this.journal.set(await firstValueFrom(this.cards.getJournal()).catch(() => null));
  }

  choose(code: string): void {
    this.chosen.set(code);
  }
}
