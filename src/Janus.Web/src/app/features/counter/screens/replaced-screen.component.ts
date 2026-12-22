import { AfterViewInit, ChangeDetectionStrategy, Component, ElementRef, computed, inject, viewChild } from '@angular/core';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { CardVisualComponent } from '../shared/card-visual.component';
import { CounterFlow } from '../shared/counter-flow';
import { cardNumber, refusalMessage } from '../shared/counter-messages';
import { CounterStore } from '../shared/counter-store';
import { IconComponent } from '../shared/icon.component';
import { fullName } from '../shared/labels';
import { LossFlow } from '../shared/loss-flow';

/** Nouvelle carte remise au client, ou remplacement arrêté en route : ce qui est fait et ce qui reste dû. */
@Component({
  selector: 'app-replaced-screen',
  standalone: true,
  imports: [CardVisualComponent, IconComponent, MillimesPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let r = loss.result()!;
    <div class="page">
      <div class="side"><app-card-visual [name]="name()" line="Carte de remplacement" [uid]="r.newUid"></app-card-visual></div>
      <div class="main-part stack">
        <h1 #title tabindex="-1" [class.unfinished]="r.stoppedBy !== null">{{ r.stoppedBy === null ? 'Carte remplacée' : 'Remplacement à terminer' }}</h1>
        @if (r.stoppedBy === null) {
          <p class="lead">Rendez la nouvelle carte au client. L'ancienne ne fonctionne plus.</p>
          <ul id="replacedFacts">
            <li><app-icon name="check" [weight]="3"></app-icon><span>{{ r.feeMillimes ? 'Frais de nouvelle carte : ' + (r.feeMillimes | millimes) + ' encaissés' : 'Rien à payer' }}</span></li>
            @if (r.contracts) { <li><app-icon name="check" [weight]="3"></app-icon><span>Abonnements remis sur la carte : {{ r.contracts }}</span></li> }
          </ul>
        } @else {
          <p class="note bad" role="alert" id="stopped"><app-icon name="warning"></app-icon><span>{{ full()
            ? 'La nouvelle carte est pleine. L\\'abonnement déjà payé reste dû : demandez au client de revenir quand un abonnement de cette carte sera terminé.'
            : refusal() }}</span></p>
          @if (r.feeMillimes) {
            <p class="note bad" id="feeNotCharged"><app-icon name="warning"></app-icon><span>Les frais de {{ r.feeMillimes | millimes }} ne sont pas enregistrés : rendez-les au client. Ils seront demandés à la fin du remplacement.</span></p>
          }
          <p>Rendez la nouvelle carte au client. Le remplacement reste dans « Remplacements à terminer », à l'accueil.</p>
        }
        @if (r.unreceived) {
          <p class="note warn" id="stillDue"><app-icon name="warning"></app-icon><span>Abonnements pas encore reçus d'un autre guichet : {{ r.unreceived }}. Ils restent dus : demandez au client de revenir.</span></p>
        }
        <p class="note" [class.warn]="!r.named" id="cardNumber"><span>{{ r.named ? 'Numéro de la nouvelle carte' : 'Carte sans nom : le client doit noter son nouveau numéro' }} : <strong class="amount">{{ cardNumber(r.newUid) }}</strong></span></p>
        <p class="muted" id="replacedSent">{{ store.waiting() ? 'Gardé dans ce guichet : l\\'envoi se fera tout seul.' : 'Envoyé.' }}</p>
        <div class="row">
          <button type="button" class="big main" id="nextClient" (click)="flow.home()">Client suivant</button>
          @if (r.stoppedBy !== null && !full()) { <button type="button" class="big" id="resume" (click)="loss.open(r.lostUid)">Reprendre maintenant</button> }
        </div>
      </div>
    </div>
  `,
  styleUrls: ['../shared/counter.shared.css', './done-screen.css']
})
export class ReplacedScreenComponent implements AfterViewInit {
  readonly flow = inject(CounterFlow);
  readonly loss = inject(LossFlow);
  readonly store = inject(CounterStore);
  private readonly title = viewChild.required<ElementRef<HTMLElement>>('title');
  readonly cardNumber = cardNumber;

  readonly full = computed(() => this.loss.result()!.stoppedBy === 'CARD_FULL');
  readonly refusal = computed(() => refusalMessage(this.loss.result()!.stoppedBy));
  readonly name = computed(() => this.store.holder() ? fullName(this.store.holder()!) : this.loss.result()!.named ? 'Carte du client' : 'Carte sans nom');

  ngAfterViewInit(): void {
    this.title().nativeElement.focus();
  }
}
