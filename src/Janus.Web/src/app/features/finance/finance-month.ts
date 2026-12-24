import { Injectable, computed, inject, signal } from '@angular/core';
import { AccountingApiService } from '../../core/services/accounting-api.service';
import { SessionService } from '../../core/services/session.service';
import { MonthItem } from '../../core/models/accounting.model';
import { Reading } from '../../core/utils/reading';

/** Le mois regardé : le même sur tous les écrans de la comptabilité. */
@Injectable({ providedIn: 'root' })
export class FinanceMonth {
  private readonly api = inject(AccountingApiService);
  private readonly session = inject(SessionService);
  private readonly chosen = signal('');
  private loadedFor = '';

  readonly reading = new Reading<{ items: MonthItem[] }>();
  /** Du plus récent au plus ancien. */
  readonly items = computed<readonly MonthItem[]>(() => this.reading.value()?.items ?? []);
  readonly item = computed(() => this.items().find(item => item.month === this.chosen()) ?? this.items()[0] ?? null);
  readonly month = computed(() => this.item()?.month ?? '');
  readonly closed = computed(() => this.item()?.closed ?? false);
  /** Fermer, valider, rapprocher : le comptable seul. Le responsable lit. */
  readonly manages = computed(() => this.session.can('accounting:manage'));

  open(): void {
    const organization = this.session.organization();
    if (this.loadedFor === organization && this.items().length) return;
    this.loadedFor = organization;
    this.refresh();
  }

  refresh(): void {
    void this.reading.load(this.api.months());
  }

  choose(month: string): void {
    this.chosen.set(month);
  }

  /** Mois voisin : -1 pour le précédent, 1 pour le suivant. */
  move(step: number): void {
    const items = this.items();
    const target = items[items.findIndex(item => item.month === this.month()) - step];
    if (target) this.chosen.set(target.month);
  }
}
