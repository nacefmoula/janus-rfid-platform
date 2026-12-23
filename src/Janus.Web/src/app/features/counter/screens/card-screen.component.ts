import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { CardContract } from '../../../core/models/counter.model';
import { formatDay } from '../../../core/utils/service-day';
import { BLOCKED_NEXT } from '../shared/counter-messages';
import { CounterFlow } from '../shared/counter-flow';
import { CounterStore } from '../shared/counter-store';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { fullName } from '../shared/labels';
import { LossFlow } from '../shared/loss-flow';

/** La carte que le client a posée : à qui elle est, ce qu'elle contient et ce qu'on peut faire. */
@Component({
  selector: 'app-card-screen',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './card-screen.component.html',
  styleUrl: '../shared/counter.shared.css',
  styles: 'ul { display: grid; gap: 10px; }'
})
export class CardScreenComponent {
  readonly flow = inject(CounterFlow);
  readonly store = inject(CounterStore);
  readonly loss = inject(LossFlow);
  readonly formatDay = formatDay;

  private readonly today = computed(() => this.store.catalog()!.serviceDay);
  readonly name = computed(() => {
    const holder = this.store.holder();
    if (holder) return fullName(holder);
    return this.store.cardHolderId() === null ? 'Carte sans nom' : 'Carte du client';
  });
  readonly cardEnded = computed(() => this.store.card()!.cardLastServiceDay < this.today());
  readonly tariffEnded = computed(() => {
    const lastDay = this.store.card()!.profile.lastServiceDay;
    return lastDay !== null && lastDay < this.today();
  });
  /** Vente possible : état de la carte lu (ou inconnu hors réseau) et carte ni perdue, ni volée, ni bloquée. */
  readonly saleOpen = computed(() => this.store.cardCheck() !== null && !this.store.cardBlocked());
  /** Il manque un abonnement ou les frais sur cette carte de remplacement : un nouvel abonnement prendrait sa place. */
  readonly replacementLeft = computed(() => this.store.cardCheck()?.replacementIncomplete === true && !this.store.cardBlocked());
  readonly declared = computed(() => ['LOST', 'STOLEN'].includes(this.store.cardCheck()?.state ?? ''));
  readonly blockedText = computed(() => {
    switch (this.store.cardCheck()?.state) {
      case 'LOST': return 'Cette carte a été déclarée perdue. Aucune vente n\'est possible dessus : le client a besoin d\'une carte de remplacement.';
      case 'STOLEN': return 'Cette carte a été déclarée volée. Aucune vente n\'est possible dessus : le client a besoin d\'une carte de remplacement.';
      case 'BLOCKED': return `Cette carte est bloquée par le responsable. Aucune vente n'est possible dessus. ${BLOCKED_NEXT}`;
      default: return null;
    }
  });
  /** Le client de la carte doit être connu pour renouveler : un autre client serait refusé plus tard. */
  readonly holderKnown = computed(() => this.store.cardHolderId() === null || this.store.holder() !== null);

  state(contract: CardContract): string {
    if (contract.lastServiceDay < this.today()) return `Terminé le ${formatDay(contract.lastServiceDay)}.`;
    if (contract.firstServiceDay > this.today()) return `Du ${formatDay(contract.firstServiceDay)} au ${formatDay(contract.lastServiceDay)}.`;
    return `En cours, jusqu'au ${formatDay(contract.lastServiceDay)}.`;
  }
}
