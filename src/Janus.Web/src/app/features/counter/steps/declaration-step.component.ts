import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ChoiceComponent } from '../shared/choice.component';
import { cardNumber } from '../shared/counter-messages';
import { CounterStore } from '../shared/counter-store';
import { IconComponent } from '../shared/icon.component';
import { fullName } from '../shared/labels';
import { LossFlow } from '../shared/loss-flow';
import { StepComponent } from '../shared/step.component';
import { PendingSalesComponent } from './pending-sales.component';

/** Dernière question avant une déclaration qui ne se défait pas. */
@Component({
  selector: 'app-declaration-step',
  standalone: true,
  imports: [ChoiceComponent, IconComponent, PendingSalesComponent, StepComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-step heading="Perdue ou volée&nbsp;?" [primary]="primary()" [disabled]="!loss.reason() || !loss.confirmed() || store.sending()" (confirmed)="loss.declare()">
      <div class="panel" id="declaredCard">
        <p>Carte : <strong class="amount">{{ number() }}</strong></p>
        <p>Client : <strong>{{ store.holder() ? fullName(store.holder()!) : 'Carte sans nom' }}</strong></p>
      </div>
      <div class="choices" id="reasons">
        <app-choice label="Perdue" detail="Le client ne la retrouve plus" [selected]="loss.reason() === 'LOST'" (chosen)="loss.chooseReason('LOST')"></app-choice>
        <app-choice label="Volée" detail="Quelqu'un l'a prise" [selected]="loss.reason() === 'STOLEN'" (chosen)="loss.chooseReason('STOLEN')"></app-choice>
      </div>
      @if (loss.reason()) {
        <p class="note bad" id="definitive"><app-icon name="warning"></app-icon><span>Cette déclaration est définitive : la carte ne fonctionnera plus jamais, même retrouvée.</span></p>
        <label class="check">
          <input type="checkbox" id="confirmLoss" [checked]="loss.confirmed()" (change)="loss.confirmed.set($any($event.target).checked)" />
          <span>Le client confirme : la carte {{ number() }} est {{ word() }}</span>
        </label>
      }
      <app-pending-sales></app-pending-sales>
    </app-step>
  `,
  styleUrl: '../shared/counter.shared.css'
})
export class DeclarationStepComponent {
  readonly loss = inject(LossFlow);
  readonly store = inject(CounterStore);
  readonly fullName = fullName;
  readonly number = computed(() => cardNumber(this.loss.lost()?.cardUid ?? ''));
  readonly word = computed(() => this.loss.reason() === 'STOLEN' ? 'volée' : 'perdue');
  readonly primary = computed(() => this.loss.reason() ? `Déclarer la carte ${this.word()}` : 'Déclarer la carte');
}
