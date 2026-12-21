import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { formatDay } from '../../../core/utils/service-day';
import { CounterFlow } from '../shared/counter-flow';
import { CounterStore } from '../shared/counter-store';
import { StepComponent } from '../shared/step.component';

@Component({
  selector: 'app-confirmation-step',
  standalone: true,
  imports: [StepComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-step heading="Renouveler son tarif&nbsp;?" hint="C'est gratuit. Laissez la carte sur le lecteur." primary="Renouveler le tarif" [disabled]="unchanged()" (confirmed)="flow.renew()">
      <div class="panel" id="renewal">
        <p>Aujourd'hui sur la carte : <strong>{{ before() }}</strong></p>
        <p>Après le renouvellement : <strong>{{ after() }}</strong></p>
      </div>
      @if (unchanged()) {
        <p class="note warn" id="unchanged">Ce document ne change pas la date de fin : il n'y a rien à renouveler. Demandez un document plus récent.</p>
      }
    </app-step>
  `,
  styleUrl: '../shared/counter.shared.css'
})
export class ConfirmationStepComponent {
  readonly flow = inject(CounterFlow);
  private readonly store = inject(CounterStore);

  readonly before = computed(() => {
    const profile = this.store.card()?.profile;
    return profile ? this.describe(this.store.profileName(profile.profileCode), profile.lastServiceDay) : '';
  });
  readonly after = computed(() => this.describe(this.flow.profile()?.name ?? '', this.flow.proof()?.lastValidDay ?? null));

  readonly unchanged = computed(() => {
    const [proof, current] = [this.flow.proof(), this.store.card()?.profile];
    return proof !== null && proof.profileCode === current?.profileCode && proof.lastValidDay === current.lastServiceDay;
  });

  private describe(name: string, lastDay: string | null): string {
    return lastDay ? `${name}, jusqu'au ${formatDay(lastDay)}` : `${name}, sans date de fin`;
  }
}
