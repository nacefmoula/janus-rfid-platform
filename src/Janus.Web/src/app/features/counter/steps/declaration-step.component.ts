import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ChoiceComponent } from '../shared/choice.component';
import { cardNumber } from '../shared/counter-messages';
import { CounterStore } from '../shared/counter-store';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { fullName } from '../shared/labels';
import { LossFlow } from '../shared/loss-flow';
import { LOSS_DEFINITIVE, LOSS_REASONS, lossAction, lossConfirmation } from '../shared/loss-texts';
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
        @for (r of reasons; track r.value) {
          <app-choice [label]="r.label" [detail]="r.detail" [selected]="loss.reason() === r.value" (chosen)="loss.chooseReason(r.value)"></app-choice>
        }
      </div>
      @if (loss.reason(); as reason) {
        <p class="note bad" id="definitive"><app-icon name="warning"></app-icon><span>{{ definitive }}</span></p>
        <label class="check">
          <input type="checkbox" id="confirmLoss" [checked]="loss.confirmed()" (change)="loss.confirmed.set($any($event.target).checked)" />
          <span>{{ confirmation(loss.lost()!.cardUid, reason) }}</span>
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
  readonly reasons = LOSS_REASONS;
  readonly definitive = LOSS_DEFINITIVE;
  readonly confirmation = lossConfirmation;
  readonly primary = computed(() => lossAction(this.loss.reason()));
}
