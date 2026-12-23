import { ChangeDetectionStrategy, Component, computed, inject, viewChild } from '@angular/core';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { CounterFlow } from '../shared/counter-flow';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { TILL_CLOSED, TillStore } from '../shared/till-store';
import { StepComponent } from '../shared/step.component';
import { CashComponent } from './cash.component';
import { QuoteNotesComponent } from './quote-notes.component';

@Component({
  selector: 'app-payment-step',
  standalone: true,
  imports: [CashComponent, IconComponent, QuoteNotesComponent, StepComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-step [heading]="amount() ? 'Encaissez, puis validez' : 'Rien à payer, validez'" [primary]="primary()"
      [disabled]="!flow.quote() || !!cash()?.problem() || till.closed()" [problem]="till.closed() ? tillClosed : null" (confirmed)="flow.sell()">
      @if (amount()) { <app-cash [amount]="amount()"></app-cash> }
      <app-quote-notes></app-quote-notes>
      <p class="note warn"><app-icon name="warning"></app-icon><span>Une vente validée ne peut pas être annulée. Vérifiez l'abonnement et les dates avec le client.</span></p>
    </app-step>
  `,
  styleUrl: '../shared/counter.shared.css'
})
export class PaymentStepComponent {
  readonly flow = inject(CounterFlow);
  readonly till = inject(TillStore);
  readonly cash = viewChild(CashComponent);
  readonly tillClosed = TILL_CLOSED;
  readonly amount = computed(() => this.flow.quote()?.sale.expectedAmountMillimes ?? 0);
  readonly primary = computed(() => {
    if (!this.amount()) return 'Valider';
    const amount = new MillimesPipe().transform(this.amount());
    return this.till.method() === 'CARD' ? `Payé par carte, ${amount}` : `J'ai encaissé ${amount}`;
  });
}
