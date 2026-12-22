import { ChangeDetectionStrategy, Component, ElementRef, HostListener, computed, effect, inject, untracked, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LayoutService } from '../../core/services/layout.service';
import { PermissionService } from '../../core/services/permission.service';
import { SessionService } from '../../core/services/session.service';
import { CardScreenComponent } from './screens/card-screen.component';
import { DemoToolsComponent } from './screens/demo-tools.component';
import { DoneScreenComponent } from './screens/done-screen.component';
import { HomeComponent } from './screens/home.component';
import { ReplacedScreenComponent } from './screens/replaced-screen.component';
import { UnverifiedScreenComponent } from './screens/unverified-screen.component';
import { CounterFlow } from './shared/counter-flow';
import { CounterStore } from './shared/counter-store';
import { IconComponent } from './shared/icon.component';
import { longDay } from './shared/labels';
import { LossFlow } from './shared/loss-flow';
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
 * Guichet guidé, pour un agent non technicien : une question, de grands boutons et des étapes. Il occupe toute la page. Il
 * vend avec le guichet de démonstration hébergé par l'API ; sans le droit de vendre, aucune route n'est appelée.
 */
@Component({
  selector: 'app-counter',
  standalone: true,
  imports: [
    AgreementStepComponent, CardScreenComponent, ClientStepComponent, ConfirmationStepComponent, DeclarationStepComponent,
    DemoToolsComponent, DoneScreenComponent, HomeComponent, IconComponent, LostCardStepComponent, PaymentStepComponent, ReplacedScreenComponent,
    ReplacementStepComponent, RouterLink, SubscriptionStepComponent, TariffStepComponent, UnverifiedScreenComponent
  ],
  providers: [CounterStore, CounterFlow, LossFlow],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './counter.component.html',
  styleUrls: ['./shared/counter.shared.css', './counter.component.css']
})
export class CounterComponent {
  private readonly session = inject(SessionService);
  private readonly permissions = inject(PermissionService);
  private readonly layout = inject(LayoutService);
  readonly store = inject(CounterStore);
  readonly flow = inject(CounterFlow);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('leaveDialog');

  readonly canSell = computed(() => this.permissions.can('counter.sell'));
  readonly canUseDemoTools = computed(() => this.permissions.can('counter.demoTools'));
  readonly longDay = longDay;
  /** Quitter maintenant laisserait des ventes à envoyer ou une opération sans réponse. */
  readonly unfinished = computed(() => this.store.waiting() > 0 || this.store.locked());

  private decide?: (leave: boolean) => void;

  constructor() {
    effect(onCleanup => {
      this.session.sessionVersion();
      const allowed = this.canSell();
      untracked(() => {
        this.flow.clear();
        this.layout.fullPage.set(allowed);
        if (allowed) this.store.load();
        else this.store.clear();
      });
      onCleanup(() => this.layout.fullPage.set(false));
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
