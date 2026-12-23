import { ChangeDetectionStrategy, Component, computed, effect, inject, untracked, viewChild } from '@angular/core';
import { formatDay } from '../../../core/utils/service-day';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { CounterFlow } from '../shared/counter-flow';
import { cardNumber } from '../shared/counter-messages';
import { CounterStore } from '../shared/counter-store';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { LossFlow } from '../shared/loss-flow';
import { TillStore } from '../shared/till-store';
import { StepComponent } from '../shared/step.component';
import { CashComponent } from './cash.component';

/** Ce que le client retrouve sur sa nouvelle carte, et les frais qu'il accepte de payer. */
@Component({
  selector: 'app-replacement-step',
  standalone: true,
  imports: [CashComponent, IconComponent, MillimesPipe, StepComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-step [heading]="loss.issuedUid() ? 'Terminez le remplacement' : 'Remplacez la carte'" hint="L'ancienne carte est bloquée pour toujours. Si le client ne peut pas attendre, le remplacement peut se faire un autre jour."
      [primary]="primary()" [disabled]="blocked()" [problem]="loss.obstacle()" (confirmed)="loss.replace()">
      @if (loss.plan(); as plan) {
        @if (loss.finished()) {
          <p class="note good" id="alreadyReplaced"><app-icon name="check"></app-icon><span>Ce remplacement est terminé. La nouvelle carte est la carte n° <strong class="amount">{{ cardNumber(loss.issuedUid()!) }}</strong>.</span></p>
        } @else {
          <div class="panel" id="plan">
            <h2>Abonnements à remettre, sans payer de nouveau</h2>
            <ul>
              @for (c of plan.contracts; track $index) {
                <li><strong>{{ store.productName(c.productCode) }}</strong>, du {{ formatDay(c.firstServiceDay) }} au {{ formatDay(c.lastServiceDay) }}</li>
              } @empty { <li>Aucun abonnement en cours ou à venir.</li> }
            </ul>
          </div>
          @if (loss.waitsForSales()) {
            <p class="note warn" id="waitsForSales" role="status"><app-icon name="send"></app-icon><span>{{ store.journal()?.stopped
              ? 'Des ventes ne peuvent pas être envoyées : prévenez votre responsable. La carte ne peut pas être remplacée ici.'
              : 'La carte est déclarée. Le remplacement attend que toutes les ventes soient envoyées : il se fera au retour du réseau.' }}</span></p>
          } @else if (loss.fee() !== null) {
            <p class="note"><app-icon name="card"></app-icon><span>{{ loss.issuedUid() ? 'Posez sur le lecteur la nouvelle carte n° ' + cardNumber(loss.issuedUid()!) : 'Posez une carte neuve sur le lecteur' }} et laissez-la jusqu'à la fin.</span></p>
            <label class="check">
              <input type="checkbox" id="agreed" [checked]="flow.agreed()" (change)="flow.agreed.set($any($event.target).checked)" />
              @if (loss.fee()) {
                <span>Le client accepte les frais de nouvelle carte : <span class="amount">{{ loss.fee() | millimes }}</span></span>
              } @else {
                <span>{{ plan.newCardFeeCharged ? 'Les frais sont déjà payés : le client n\\'a rien à payer' : 'Le client est d\\'accord : il n\\'a rien à payer' }}</span>
              }
            </label>
            @if (loss.fee() && flow.agreed()) { <app-cash [amount]="loss.fee()!"></app-cash> }
          }
          @if (plan.unreceivedContracts) {
            <p class="note warn" id="unreceived"><app-icon name="warning"></app-icon><span>Abonnements vendus à un autre guichet et pas encore reçus : {{ plan.unreceivedContracts }}. Ils seront remis plus tard, sans nouveaux frais.</span></p>
          }
        }
      } @else if (loss.planError()) {
        <p class="note bad" role="alert" id="planError"><app-icon name="warning"></app-icon><span>{{ loss.planError() }}
          <button type="button" class="link" id="retryPlan" (click)="loss.readPlan()">Réessayer</button></span></p>
      } @else {
        <p role="status" id="planReading">Lecture des abonnements de l'ancienne carte…</p>
      }
    </app-step>
  `,
  styleUrl: '../shared/counter.shared.css',
  styles: 'ul { list-style: none; display: flex; flex-direction: column; gap: 10px; }'
})
export class ReplacementStepComponent {
  readonly flow = inject(CounterFlow);
  readonly loss = inject(LossFlow);
  readonly store = inject(CounterStore);
  readonly till = inject(TillStore);
  readonly cash = viewChild(CashComponent);
  readonly formatDay = formatDay;
  readonly cardNumber = cardNumber;

  readonly primary = computed(() => {
    if (this.loss.fee() && !this.loss.waitsForSales()) {
      const amount = new MillimesPipe().transform(this.loss.fee());
      return this.till.method() === 'CARD' ? `Payé par carte, ${amount}` : `J'ai encaissé ${amount}`;
    }
    return this.loss.issuedUid() ? 'Terminer le remplacement' : 'Faire le remplacement';
  });
  readonly blocked = computed(() => !this.loss.plan() || this.loss.finished() || this.loss.obstacle() !== null || this.loss.waitsForSales()
    || !this.flow.agreed() || !!this.cash()?.problem());

  constructor() {
    // Toutes les ventes viennent d'être reçues : le plan peut contenir d'autres abonnements.
    let waited = false;
    effect(() => {
      const waits = this.loss.waitsForSales();
      if (waited && !waits) untracked(() => this.loss.readPlan());
      waited = waits;
    });
  }
}
