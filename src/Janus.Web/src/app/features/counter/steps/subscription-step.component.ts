import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CounterFlow } from '../shared/counter-flow';
import { StepComponent } from '../shared/step.component';
import { OffersComponent } from './offers.component';
import { QuoteNotesComponent } from './quote-notes.component';

/** Choix de l'abonnement : le prix exact et la vraie date de fin viennent du guichet, pour cette carte. */
@Component({
  selector: 'app-subscription-step',
  standalone: true,
  imports: [FormsModule, OffersComponent, QuoteNotesComponent, StepComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-step heading="Quel abonnement&nbsp;?" hint="Seuls les abonnements vendus à ce tarif sont affichés." [disabled]="!flow.quote()" (confirmed)="flow.next()">
      <app-offers></app-offers>
      <div class="row">
        <label class="field">Premier jour
          <input id="firstDay" type="date" [min]="flow.minDay()" [max]="flow.maxDay()" [ngModel]="flow.firstDay()" (ngModelChange)="flow.chooseDay($event ?? '')" />
        </label>
        <p class="muted help">Vide : le premier jour possible. Au plus tard dans 30 jours.</p>
      </div>
      @if (flow.quoting()) { <p role="status">Calcul du prix…</p> }
      <app-quote-notes></app-quote-notes>
    </app-step>
  `,
  styleUrl: '../shared/counter.shared.css',
  styles: '.help { flex: 2 1 300px; padding-bottom: 14px; }'
})
export class SubscriptionStepComponent {
  readonly flow = inject(CounterFlow);
}
