import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { formatDay } from '../../../core/utils/service-day';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { CounterFlow } from './counter-flow';
import { CounterStore } from './counter-store';
import { fullName } from './labels';

/** Réponses déjà données, dans l'ordre des questions, et le prix dès qu'il est connu. */
@Component({
  selector: 'app-counter-recap',
  imports: [MillimesPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 id="recapTitle">Récapitulatif</h2>
    <dl>
      @for (row of rows(); track row[0]) {
        <div><dt>{{ row[0] }}</dt><dd>{{ row[1] }}</dd></div>
      }
      @if (flow.quote(); as quote) {
        <div class="total"><dt>À payer</dt><dd>{{ quote.sale.expectedAmountMillimes | millimes }}</dd></div>
      }
    </dl>
  `,
  styles: `
    :host { display: block; }
    h2 { margin-bottom: 12px; font-size: 20px; }
    dl { display: grid; gap: 10px; margin: 0; }
    div { display: flex; justify-content: space-between; gap: 16px; }
    dt { color: var(--ink-3); }
    dd { min-width: 0; margin: 0; font-weight: 600; text-align: right; overflow-wrap: anywhere; }
    .total { align-items: baseline; padding-top: 12px; border-top: 1px solid var(--rule); }
    .total dt { color: var(--ink); font-weight: 600; }
    .total dd { font: 700 30px/1 var(--display); letter-spacing: -0.03em; }
  `
})
export class RecapComponent {
  readonly flow = inject(CounterFlow);
  private readonly store = inject(CounterStore);

  readonly rows = computed<[string, string][]>(() => {
    const rows: [string, string][] = [];
    const profile = this.flow.profile();
    const holder = this.store.holder();
    const offer = this.flow.offer();
    const quote = this.flow.quote();
    if (profile) rows.push(['Tarif', profile.name]);
    if (holder) rows.push(['Client', fullName(holder)]);
    else if (profile && this.flow.named() === false) rows.push(['Client', 'Carte sans nom']);
    const tariffEnd = this.flow.journey() === 'sale' ? this.store.card()?.profile.lastServiceDay : this.flow.proof()?.lastValidDay;
    if (tariffEnd) rows.push(["Tarif valable jusqu'au", formatDay(tariffEnd)]);
    if (this.flow.journey() === 'newCard') rows.push(['Carte', 'Gratuite']);
    if (offer) rows.push(['Abonnement', offer.product.name]);
    if (quote) rows.push(['Du', formatDay(quote.firstDay)], ['Au', `${formatDay(quote.sale.expectedLastServiceDay)} inclus`]);
    return rows;
  });
}
