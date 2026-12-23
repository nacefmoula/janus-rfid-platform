import { AfterViewInit, ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, firstValueFrom } from 'rxjs';
import type { TillClosing } from '../../../core/models/accounting.model';
import { apiErrorMessage } from '../../../core/utils/api-errors';
import { formatGap, formatMoment, formatMoney, formatPlural } from '../../../core/utils/format';
import { formatMillimesInput, readAmount } from '../../../core/utils/millimes-input';
import { CashPiecesComponent, Pieces, totalOf } from '../../../shared/components/cash-pieces/cash-pieces.component';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { CounterFlow } from '../shared/counter-flow';
import { CounterStore } from '../shared/counter-store';
import { TillStore } from '../shared/till-store';

/**
 * La caisse de l'agent. Il compte ses billets et ses pièces sans que l'écran dise ce qui est attendu : l'écart n'apparaît
 * qu'une fois la caisse clôturée, et ne peut plus être changé.
 */
@Component({
  selector: 'app-till-screen',
  imports: [CashPiecesComponent, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './till-screen.component.html',
  styleUrls: ['../shared/counter.shared.css', './till-screen.component.css']
})
export class TillScreenComponent implements AfterViewInit {
  readonly flow = inject(CounterFlow);
  readonly store = inject(CounterStore);
  readonly till = inject(TillStore);
  private readonly title = viewChild.required<ElementRef<HTMLElement>>('title');

  readonly money = formatMoney;
  readonly plural = formatPlural;
  readonly gap = formatGap;
  readonly moment = formatMoment;

  readonly pieces = signal<Pieces>({});
  readonly card = signal('');
  readonly note = signal('');
  readonly float = signal(formatMillimesInput(0));
  readonly busy = signal(false);
  readonly error = signal('');
  readonly closed = signal<TillClosing | null>(null);
  /** Une réponse perdue se redemande avec le même identifiant : la caisse n'est jamais clôturée deux fois. */
  private request = crypto.randomUUID();

  readonly total = computed(() => totalOf(this.pieces()));
  readonly heading = computed(() => {
    if (this.closed()) return 'Caisse clôturée';
    return this.till.state.value()?.open ? 'Comptez votre caisse' : 'Ouvrir la caisse';
  });
  readonly blocked = computed(() => {
    if (this.store.waiting()) return "Des ventes attendent l'envoi. La caisse se clôture une fois toutes les ventes envoyées.";
    if (this.till.unrecorded().length) return "Un paiement par carte n'est pas encore enregistré. Réessayez depuis l'accueil.";
    return '';
  });

  ngAfterViewInit(): void {
    this.title().nativeElement.focus();
  }

  async open(): Promise<void> {
    const amount = readAmount(this.float());
    if (amount === null || amount < 0) this.error.set('Écrivez une somme comme 50 ou 12,500.');
    // Caisse ouverte : l'agent vend. L'écran de comptage ne vient qu'à la clôture.
    else if (await this.send(this.till.open(amount, this.request))) this.flow.home();
  }

  async close(): Promise<void> {
    const cardMillimes = readAmount(this.card().trim() || '0');
    if (cardMillimes === null || cardMillimes < 0) {
      this.error.set('Total des cartes : écrivez une somme comme 50 ou 12,500.');
      return;
    }
    const pieces = Object.fromEntries(Object.entries(this.pieces()).filter(([, count]) => count > 0));
    const closing = await this.send(this.till.close({ requestId: this.request, pieces, cardMillimes, note: this.note().trim() || null }));
    if (closing) this.closed.set(closing);
  }

  private async send<T>(request: Observable<T>): Promise<T | null> {
    if (this.busy()) return null;
    this.busy.set(true);
    this.error.set('');
    try {
      const answer = await firstValueFrom(request);
      this.request = crypto.randomUUID();
      return answer;
    } catch (error) {
      this.error.set(apiErrorMessage(error));
      // Ouverte ou clôturée depuis un autre écran : celui-ci montre aussitôt l'état réel.
      if (error instanceof HttpErrorResponse && error.status === 409) this.till.load();
      return null;
    } finally {
      this.busy.set(false);
    }
  }
}
