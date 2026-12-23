import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { formatDay } from '../../../core/utils/service-day';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { CounterFlow } from '../shared/counter-flow';
import { IconComponent } from '../../../shared/components/icon/icon.component';

/** Ce que le client doit savoir avant de payer. */
@Component({
  selector: 'app-quote-notes',
  standalone: true,
  imports: [IconComponent, MillimesPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (flow.quote(); as q) {
      @if (flow.priceChanged()) {
        <p class="note bad" id="priceChanged" role="alert"><app-icon name="warning"></app-icon>
          <span>Le prix n'est plus celui montré au client : {{ q.sale.expectedAmountMillimes | millimes }}. Demandez-lui de nouveau son accord.</span></p>
      }
      @if (q.truncated) {
        <p class="note warn" id="truncated"><app-icon name="warning"></app-icon>
          <span>Cet abonnement s'arrêtera le {{ formatDay(q.sale.expectedLastServiceDay) }}, avec le tarif du client, au même prix. Dites-le-lui avant de payer.</span></p>
      }
    }
  `,
  styleUrl: '../shared/counter.shared.css',
  styles: ':host { display: contents; }'
})
export class QuoteNotesComponent {
  readonly flow = inject(CounterFlow);
  readonly formatDay = formatDay;
}
