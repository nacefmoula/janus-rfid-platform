import { ChangeDetectionStrategy, Component, ElementRef, HostListener, computed, effect, inject, untracked, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HOME_PATHS } from '../../core/navigation';
import { SessionService } from '../../core/services/session.service';
import { cardNumber } from '../../core/utils/card-number';
import { cardFace } from '../../objects/card-face';
import { ReaderStageComponent } from '../../objects/reader-stage.component';
import { CardScreenComponent } from './screens/card-screen.component';
import { DemoToolsComponent } from './screens/demo-tools.component';
import { DoneScreenComponent } from './screens/done-screen.component';
import { HomeComponent } from './screens/home.component';
import { ReplacedScreenComponent } from './screens/replaced-screen.component';
import { TillScreenComponent } from './screens/till-screen.component';
import { UnverifiedScreenComponent } from './screens/unverified-screen.component';
import { CounterFlow } from './shared/counter-flow';
import { CounterStore } from './shared/counter-store';
import { AccountMenuComponent } from '../../shared/components/account-menu/account-menu.component';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { MarkComponent } from '../../shared/components/mark/mark.component';
import { fullName, longDay } from './shared/labels';
import { LossFlow } from './shared/loss-flow';
import { RecapComponent } from './shared/recap.component';
import { TillOwner } from './shared/till-owner';
import { TillStore } from './shared/till-store';
import { AgreementStepComponent } from './steps/agreement-step.component';
import { ClientStepComponent } from './steps/client-step.component';
import { ConfirmationStepComponent } from './steps/confirmation-step.component';
import { DeclarationStepComponent } from './steps/declaration-step.component';
import { LostCardStepComponent } from './steps/lost-card-step.component';
import { PaymentStepComponent } from './steps/payment-step.component';
import { ReplacementStepComponent } from './steps/replacement-step.component';
import { SubscriptionStepComponent } from './steps/subscription-step.component';
import { TariffStepComponent } from './steps/tariff-step.component';

/**
 * Guichet guidé, pour un agent non technicien : une question, de grands boutons et des étapes. Il occupe toute la page et
 * vend avec le guichet de démonstration hébergé par l'API.
 */
@Component({
  selector: 'app-counter',
  imports: [
    AccountMenuComponent, AgreementStepComponent, CardScreenComponent, ClientStepComponent, ConfirmationStepComponent, DeclarationStepComponent,
    DemoToolsComponent, DoneScreenComponent, HomeComponent, IconComponent, LostCardStepComponent, MarkComponent, PaymentStepComponent, ReaderStageComponent, RecapComponent, ReplacedScreenComponent,
    ReplacementStepComponent, RouterLink, SubscriptionStepComponent, TariffStepComponent, TillScreenComponent, UnverifiedScreenComponent
  ],
  providers: [CounterStore, { provide: TillOwner, useExisting: CounterStore }, TillStore, CounterFlow, LossFlow],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './counter.component.html',
  styleUrls: ['./shared/counter.shared.css', './counter.component.css']
})
export class CounterComponent {
  private readonly session = inject(SessionService);
  readonly store = inject(CounterStore);
  readonly flow = inject(CounterFlow);
  private readonly till = inject(TillStore);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('leaveDialog');

  /** Le responsable revient à son menu ; pour l'agent, l'accueil est déjà ce guichet. */
  readonly home = computed(() => HOME_PATHS[this.session.account()?.role ?? 'COUNTER_CLERK']);
  readonly longDay = longDay;
  readonly cardNumber = cardNumber;
  /** Carte posée sur le lecteur, au nom de son client dès qu'il est connu. */
  readonly face = computed(() => {
    const card = this.store.card();
    if (!card) return null;
    const holder = this.store.cardHolderId() ? this.store.holder() : null;
    const profile = this.store.catalog()?.profiles.find(item => item.profileCode === card.profile.profileCode);
    return cardFace(card.cardUid, profile?.nature, holder ? fullName(holder) : 'Carte sans nom');
  });
  readonly refused = computed(() => this.store.cardBlocked());
  /** Quitter maintenant laisserait des ventes à envoyer ou une opération sans réponse. */
  readonly unfinished = computed(() => this.store.waiting() > 0 || this.till.unrecorded().length > 0 || this.store.locked());

  private decide?: (leave: boolean) => void;

  constructor() {
    this.store.load();
    // La caisse se relit à chaque envoi : le serveur ne compte que les ventes reçues.
    effect(() => {
      this.store.waiting();
      if (this.till.counter()) untracked(() => this.till.load());
    });
  }

  retry(): void {
    if (this.store.catalog()) this.store.refreshJournal();
    else this.store.load();
  }

  /** Avant de changer de page : l'agent confirme s'il reste des ventes à envoyer. */
  canLeave(): boolean | Promise<boolean> {
    if (!this.unfinished()) return true;
    this.store.send();
    this.answer(false);
    const dialog = this.dialog().nativeElement;
    if (!dialog.open) dialog.showModal();
    return new Promise(resolve => { this.decide = resolve; });
  }

  answer(leave: boolean): void {
    this.dialog().nativeElement.close();
    this.decide?.(leave);
    this.decide = undefined;
  }

  /** Fermeture ou rechargement de l'onglet : le navigateur affiche sa propre question. */
  @HostListener('window:beforeunload', ['$event'])
  beforeUnload(event: Event): void {
    if (this.unfinished()) event.preventDefault();
  }
}
