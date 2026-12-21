import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { ChoiceComponent } from '../shared/choice.component';
import { CounterFlow } from '../shared/counter-flow';
import { StepComponent } from '../shared/step.component';
import { OffersComponent } from './offers.component';

/** Le prix est montré et accepté avant de créer la carte : une carte créée ne se défait pas. */
@Component({
  selector: 'app-agreement-step',
  standalone: true,
  imports: [ChoiceComponent, MillimesPipe, OffersComponent, StepComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-step heading="Montrez les prix au client" hint="La carte est gratuite. Choisissez l'abonnement qu'il veut."
      primary="Créer la carte" [disabled]="flow.productCode() === undefined || !flow.agreed()" (confirmed)="flow.issue()">
      <app-offers>
        <app-choice label="Seulement la carte" detail="Sans abonnement, elle ne permet pas de voyager" [selected]="flow.productCode() === null" (chosen)="flow.chooseProduct(null)"></app-choice>
      </app-offers>
      @if (flow.productCode() !== undefined) {
        <label class="check">
          <input type="checkbox" id="agreed" [checked]="flow.agreed()" (change)="flow.agreed.set($any($event.target).checked)" />
          @if (flow.offer(); as o) {
            <span>Le client est d'accord : {{ o.product.name }}, <span class="amount">{{ o.priceMillimes | millimes }}</span></span>
          } @else {
            <span>Le client est d'accord : une carte sans abonnement</span>
          }
        </label>
        <p class="muted">Posez une carte neuve sur le lecteur et laissez-la jusqu'à la fin.</p>
      }
    </app-step>
  `,
  styleUrl: '../shared/counter.shared.css'
})
export class AgreementStepComponent {
  readonly flow = inject(CounterFlow);
}
