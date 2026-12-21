import { AfterViewInit, ChangeDetectionStrategy, Component, ElementRef, computed, inject, viewChild } from '@angular/core';
import { formatDay } from '../../../core/utils/service-day';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { CardVisualComponent } from '../shared/card-visual.component';
import { CounterFlow, Journey } from '../shared/counter-flow';
import { cardNumber } from '../shared/counter-messages';
import { CounterStore } from '../shared/counter-store';
import { IconComponent } from '../shared/icon.component';
import { fullName } from '../shared/labels';

const TITLES: Readonly<Record<Journey, string>> = { newCard: 'C\'est fait', renewal: 'Tarif renouvelé', sale: 'C\'est fait' };

@Component({
  selector: 'app-done-screen',
  standalone: true,
  imports: [CardVisualComponent, IconComponent, MillimesPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let d = flow.done()!;
    <div class="page">
      <div class="side"><app-card-visual [name]="name()" [line]="line()" [uid]="uid()"></app-card-visual></div>
      <div class="main-part stack">
        <h1 #title tabindex="-1">{{ titles[d.journey] }}</h1>
        <p class="lead" id="doneLead">{{ d.sold ? 'Rendez la carte au client. Il peut voyager dès le premier jour de son abonnement.' : d.journey === 'renewal' ? 'Vous pouvez maintenant lui vendre un abonnement.' : 'Rendez la carte au client. Sans abonnement, elle ne permet pas de voyager.' }}</p>
        <ul id="doneFacts">
          @if (d.sold; as sold) {
            <li><app-icon name="check" [weight]="3"></app-icon><span>{{ sold.amountMillimes ? (sold.amountMillimes | millimes) + ' encaissés' : 'Gratuit' }}, vente n°&nbsp;{{ d.saleNumber }}</span></li>
            <li><app-icon name="check" [weight]="3"></app-icon><span>{{ sold.name }}, jusqu'au {{ formatDay(sold.lastDay) }} inclus</span></li>
          }
          @if (sent()) {
            <li id="doneSent"><app-icon name="check" [weight]="3"></app-icon><span>Envoyé</span></li>
          } @else {
            <li class="wait" id="doneWaiting"><app-icon name="send"></app-icon><span>Gardé dans ce guichet : {{ store.journal()!.stopped ? 'l\\'envoi est bloqué, prévenez votre responsable' : 'l\\'envoi se fera tout seul' }}</span></li>
          }
        </ul>
        @if (d.journey === 'newCard') {
          <p class="note" [class.warn]="!store.cardHolderId()" id="cardNumber"><span>{{ store.cardHolderId() ? 'Numéro de la carte' : 'Carte sans nom : le client doit noter son numéro, sinon elle ne pourra pas être remplacée' }} : <strong class="amount">{{ cardNumber(uid()) }}</strong></span></p>
        }
        <div class="row">
          <button type="button" class="big main" id="nextClient" (click)="flow.home()">Client suivant</button>
          @if (!d.sold) { <button type="button" class="big" id="sellNow" [disabled]="!store.card()" (click)="flow.start('sale')">Vendre un abonnement</button> }
        </div>
      </div>
    </div>
  `,
  styleUrl: '../shared/counter.shared.css',
  styles: `
    .page { display: flex; flex-wrap: wrap; align-items: center; gap: 40px 56px; max-width: 1240px; margin: 0 auto; padding: 48px 32px; }
    .side { flex: 1 1 300px; max-width: 380px; }
    .main-part { flex: 2 1 min(100%, 460px); }
    h1 { font-size: 2.75rem; color: var(--color-success-text); }
    .lead { font-size: 1.3125rem; }
    ul { list-style: none; display: flex; flex-direction: column; gap: 12px; font-size: 1.1875rem; }
    li { display: flex; gap: 12px; }
    li app-icon { color: var(--color-success-text); }
    li.wait, li.wait app-icon { color: var(--color-warning-text); }
    @media (max-width: 640px) { .page { padding: 24px 16px; } }
  `
})
export class DoneScreenComponent implements AfterViewInit {
  readonly flow = inject(CounterFlow);
  readonly store = inject(CounterStore);
  private readonly title = viewChild.required<ElementRef<HTMLElement>>('title');
  readonly titles = TITLES;
  readonly formatDay = formatDay;
  readonly cardNumber = cardNumber;

  /** Reçue par la plateforme, d'après le journal du guichet. */
  readonly sent = computed(() => this.store.journal()!.entries
    .some(e => e.saleNumber === this.flow.done()!.saleNumber && e.upload === 'Accepted'));
  readonly uid = computed(() => this.store.cardUid() ?? '');
  readonly name = computed(() => this.store.holder() && this.store.cardHolderId() ? fullName(this.store.holder()!) : 'Carte sans nom');
  readonly line = computed(() => {
    const done = this.flow.done()!;
    if (done.sold) return `${done.sold.name}, jusqu'au ${formatDay(done.sold.lastDay)}`;
    const code = this.store.card()?.profile.profileCode;
    return code ? this.store.profileName(code) : '';
  });

  ngAfterViewInit(): void {
    this.title().nativeElement.focus();
  }
}
