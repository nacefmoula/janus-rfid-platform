import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LossReason } from '../../core/models/counter.model';
import { TravellerCard, TravellerContract } from '../../core/models/traveller.model';
import { NotificationService } from '../../core/services/notification.service';
import { TravellerApiService } from '../../core/services/traveller-api.service';
import { cardNumber } from '../../core/utils/card-number';
import { formatDay } from '../../core/utils/service-day';
import { AskService } from '../../shared/ask/ask.service';
import { CardPictureComponent } from '../../shared/components/card-picture/card-picture.component';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';
import { PocketStage } from '../../shell/pocket-stage.service';
import { daysLeft, isLost, runningContracts } from './reminders';
import { TravellerStore } from './traveller.store';

/** Le tour du cadran vaut un mois : au-delà, l'anneau reste plein. */
const FULL_RING = 30;

/** La carte du voyageur : ce qui lui reste, ses abonnements, et le bouton qui la bloque s'il la perd. */
@Component({
  selector: 'app-traveller-card',
  imports: [CardPictureComponent, IconComponent, LineBadgeComponent, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './my-card.component.html',
  styleUrls: ['../field/field.shared.css', './my-card.component.css']
})
export class TravellerCardComponent {
  readonly store = inject(TravellerStore);
  private readonly api = inject(TravellerApiService);
  private readonly ask = inject(AskService);
  private readonly notifications = inject(NotificationService);

  readonly number = cardNumber;
  readonly day = formatDay;
  readonly lost = isLost;
  readonly turned = signal(false);
  readonly best = computed(() => {
    const card = this.store.card();
    return card && card.state === 'USABLE' ? (runningContracts(card, this.store.today())[0] ?? null) : null;
  });
  readonly left = computed(() => (this.best() ? daysLeft(this.store.today(), this.best()!.lastServiceDay) : 0));
  /** Part de l'anneau, de 0 à 100. */
  readonly ring = computed(() => Math.min(100, (this.left() / FULL_RING) * 100));
  readonly urgent = computed(() => this.store.reminders().filter(reminder => reminder.tone !== 'ok').length);

  constructor() {
    const stage = inject(PocketStage);
    effect(() => {
      const trip = this.store.trips.value()?.trips[0];
      stage.show(this.store.scene(trip ? { line: trip.lineCode, stop: trip.sectionCode } : null));
    });
  }

  stateOf(contract: TravellerContract): string {
    const today = this.store.today();
    if (contract.firstServiceDay > today) return `Commence le ${formatDay(contract.firstServiceDay)}`;
    return contract.lastServiceDay < today ? `Fini depuis le ${formatDay(contract.lastServiceDay)}` : `Jusqu'au ${formatDay(contract.lastServiceDay)}`;
  }

  async declareLoss(card: TravellerCard): Promise<void> {
    const requestId = crypto.randomUUID();
    const answer = await this.ask.open({
      title: 'Bloquer votre carte ?',
      text: "C'est définitif : même retrouvée, elle ne marchera plus. Vos abonnements seront remis sur une nouvelle carte, au guichet.",
      fields: [{ id: 'reason', label: 'Votre carte est', type: 'select', options: [['LOST', 'Perdue'], ['STOLEN', 'Volée']] }],
      action: 'Bloquer ma carte',
      danger: true,
      run: values => this.api.declareLoss({ cardUid: card.cardUid, reason: values['reason'] as LossReason, requestId })
    });
    if (!answer) return;
    this.notifications.success('Carte bloquée', "Plus personne ne peut s'en servir.");
    this.store.readCards();
  }
}
