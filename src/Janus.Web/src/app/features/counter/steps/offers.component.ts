import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { ChoiceComponent } from '../shared/choice.component';
import { CounterFlow } from '../shared/counter-flow';
import { CounterStore } from '../shared/counter-store';
import { coverage } from '../shared/labels';

/** Abonnements vendus au tarif du client, avec leur prix au catalogue. */
@Component({
  selector: 'app-offers',
  standalone: true,
  imports: [ChoiceComponent, MillimesPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="choices" id="offers">
      @for (o of flow.offers(); track o.product.code) {
        <app-choice [label]="o.product.name" [detail]="coverage(o.product, store.catalog()!)" [price]="o.priceMillimes | millimes"
          [selected]="o.product.code === flow.productCode()" [disabled]="store.locked()" (chosen)="choose(o.product.code)"></app-choice>
      }
      <ng-content></ng-content>
    </div>
    @if (!flow.offers().length) { <p class="note warn" id="noOffer">Aucun abonnement n'est vendu aujourd'hui à ce tarif.</p> }
  `,
  styleUrl: '../shared/counter.shared.css',
  styles: ':host { flex: none; gap: 14px; }'
})
export class OffersComponent {
  readonly flow = inject(CounterFlow);
  readonly store = inject(CounterStore);
  readonly coverage = coverage;

  choose(code: string): void {
    this.flow.chooseProduct(code);
    if (this.flow.step() === 'subscription') this.flow.askQuote();
  }
}
