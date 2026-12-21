import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ProfileNature } from '../../../core/models/referential.model';
import { ChoiceComponent } from '../shared/choice.component';
import { CounterFlow } from '../shared/counter-flow';
import { CounterStore } from '../shared/counter-store';
import { StepComponent } from '../shared/step.component';

const DOCUMENTS: Readonly<Record<ProfileNature, string>> = {
  CIVIL: 'Tout le monde, sans document',
  SCHOOL: 'Avec un document de l\'école',
  UNIVERSITY: 'Avec un document de l\'université',
  FREE: 'Avec un document en cours de validité'
};

@Component({
  selector: 'app-tariff-step',
  standalone: true,
  imports: [ChoiceComponent, StepComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-step [heading]="renewing() ? 'Quel est son tarif\u00a0?' : 'Quel tarif pour ce client\u00a0?'"
      [disabled]="!flow.profile() || flow.nothingToRenew()" (confirmed)="flow.next()">
      <div class="choices" id="tariffs">
        @for (p of profiles(); track p.profileCode) {
          <app-choice [label]="p.name" [detail]="documents[p.nature]" [selected]="p.profileCode === flow.profileCode()" (chosen)="flow.chooseProfile(p.profileCode)"></app-choice>
        } @empty {
          <p>Aucun tarif n'est proposé aujourd'hui. Prévenez votre responsable.</p>
        }
      </div>
      @if (flow.nothingToRenew()) {
        <p class="note" id="nothingToRenew">Ce tarif n'a pas de date de fin : il n'y a rien à renouveler.</p>
      } @else if (flow.needsProof()) {
        <p class="note">Demandez maintenant le document du client.</p>
      }
    </app-step>
  `,
  styleUrl: '../shared/counter.shared.css'
})
export class TariffStepComponent {
  readonly flow = inject(CounterFlow);
  private readonly store = inject(CounterStore);
  readonly documents = DOCUMENTS;
  readonly profiles = computed(() => this.store.catalog()!.profiles);
  readonly renewing = computed(() => this.flow.journey() === 'renewal');
}
