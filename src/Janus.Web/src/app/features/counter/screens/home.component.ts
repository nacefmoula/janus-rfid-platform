import { AfterViewInit, ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, untracked, viewChild } from '@angular/core';
import { SessionService } from '../../../core/services/session.service';
import { CounterFlow } from '../shared/counter-flow';
import { cardNumber } from '../shared/counter-messages';
import { CounterStore } from '../shared/counter-store';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { LossFlow } from '../shared/loss-flow';
import { TillStore } from '../shared/till-store';
import { formatTime } from '../../../core/utils/format';

@Component({
  selector: 'app-counter-home',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="stack">
      <h1 #title tabindex="-1">Que veut le client&nbsp;?</h1>
      @if (till.closed()) {
        <p class="note warn" id="tillClosed"><app-icon name="till"></app-icon><span>La caisse est fermée : ouvrez-la avant la première vente. Une carte perdue peut être bloquée tout de suite.</span></p>
      }
      <div class="tiles">
        <button type="button" id="newCard" (click)="flow.start('newCard')"><app-icon name="card" [size]="44" [weight]="1.6"></app-icon><span><strong>Une nouvelle carte</strong>Première carte du client</span></button>
        <button type="button" id="subscription" (click)="flow.showCard()"><app-icon name="calendar" [size]="44" [weight]="1.6"></app-icon><span><strong>Un abonnement</strong>Sur une carte qu'il a déjà</span></button>
        <button type="button" id="renewTariff" (click)="flow.showCard()"><app-icon name="document" [size]="44" [weight]="1.6"></app-icon><span><strong>Renouveler son tarif</strong>Scolaire, universitaire ou gratuité</span></button>
        @if (canDeclareLoss()) {
          <button type="button" id="lostCard" (click)="loss.start()"><app-icon name="warning" [size]="44" [weight]="1.6"></app-icon><span><strong>Carte perdue ou volée</strong>La bloquer et la remplacer</span></button>
        }
      </div>
      <button type="button" class="till" id="till" (click)="flow.showTill()">
        <app-icon name="till" [size]="32" />
        @if (till.state.value(); as state) {
          <span><strong>{{ state.open ? 'Caisse ouverte' : 'Caisse fermée' }}</strong>{{ state.open ? 'Depuis ' + since(state.openedAt!) + ', ' + state.salesSinceOpening + (state.salesSinceOpening > 1 ? ' ventes' : ' vente') : 'Comptez votre fond de caisse avant la première vente' }}</span>
          <b>{{ state.open ? 'Clôturer' : 'Ouvrir' }}</b>
        } @else {
          <span><strong>Caisse</strong>{{ till.state.error() || 'Lecture…' }}</span>
        }
      </button>
      @if (till.unrecorded().length) {
        <p class="note warn" id="unrecorded"><app-icon name="warning"></app-icon><span>Paiements par carte pas encore enregistrés : {{ till.unrecorded().length }}. {{ till.problem() }}
          <button type="button" class="link" (click)="till.send()">Réessayer</button></span></p>
      }
      @if (store.offline()) {
        <p class="note warn" id="offlineNote"><app-icon name="offline"></app-icon><span>Le réseau manque. Vous pouvez continuer à vendre : les ventes partiront seules au retour du réseau.</span></p>
      }
      @if (store.readyReplacements(); as list) {
        @if (list.length) {
          <div class="panel" id="incomplete">
            <h2>Remplacements à terminer</h2>
            <ul>
              @for (r of list; track r.lostCardUid) {
                <li><span>Nouvelle carte n° <strong class="amount">{{ cardNumber(r.replacementCardUid) }}</strong></span>
                  <button type="button" class="big" [attr.aria-label]="'Reprendre le remplacement de la carte ' + cardNumber(r.replacementCardUid)" (click)="loss.open(r.lostCardUid)">Reprendre</button></li>
              }
            </ul>
          </div>
        }
      }
      @if (store.waitingReplacements(); as n) {
        <p class="muted" id="waitingReplacements">Remplacements qui attendent une vente d'un autre guichet : {{ n }}. Il n'y a rien à faire ici.</p>
      }
      @if (store.incompleteError()) {
        <p class="note warn" id="incompleteError"><app-icon name="warning"></app-icon><span>La liste des remplacements à terminer n'a pas pu être lue. {{ store.incompleteError() }}
          <button type="button" class="link" id="retryIncomplete" (click)="store.readIncompleteReplacements()">Réessayer</button></span></p>
      }
    </div>
  `,
  styleUrl: '../shared/counter.shared.css',
  styles: `
    h1 { font-size: min(60px, 10vw); }
    .tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 330px), 1fr)); gap: 12px; }
    .tiles button { display: flex; flex-direction: column; justify-content: space-between; gap: 34px; min-height: 196px; padding: 24px; border: 0; border-radius: var(--radius-panel); background: #fff; color: var(--ink-3); font: inherit; text-align: left; cursor: pointer; }
    .tiles button:hover, .till:hover { background: var(--fill-hover); }
    .tiles app-icon, .till app-icon { color: var(--ink); }
    .tiles strong { display: block; margin-bottom: 4px; color: var(--ink); font: 700 27px/1.1 var(--display); letter-spacing: -0.03em; }
    .till { display: flex; align-items: center; gap: 18px; min-height: 84px; padding: 14px 24px; border: 0; border-radius: var(--radius-panel); background: #fff; color: var(--ink-3); font: inherit; text-align: left; cursor: pointer; }
    .till span { flex: 1; }
    .till strong { display: block; color: var(--ink); font-size: 19px; }
    .till b { color: var(--link); }
    ul { display: grid; gap: 10px; }
    li { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; }
    @media (max-width: 640px) {
      .tiles button { flex-direction: row; justify-content: start; align-items: center; gap: 18px; min-height: 96px; }
      .tiles strong { font-size: 21px; }
    }
  `
})
export class HomeComponent implements AfterViewInit {
  readonly flow = inject(CounterFlow);
  readonly store = inject(CounterStore);
  readonly loss = inject(LossFlow);
  readonly till = inject(TillStore);
  readonly since = formatTime;
  private readonly session = inject(SessionService);
  readonly canDeclareLoss = computed(() => this.session.can('cards:serve'));
  readonly cardNumber = cardNumber;
  private readonly title = viewChild.required<ElementRef<HTMLElement>>('title');

  constructor() {
    // À chaque retour à l'accueil, puis quand des ventes viennent d'être reçues.
    effect(() => {
      this.store.waiting();
      untracked(() => this.store.readIncompleteReplacements());
    });
  }

  ngAfterViewInit(): void {
    this.title().nativeElement.focus();
  }
}
