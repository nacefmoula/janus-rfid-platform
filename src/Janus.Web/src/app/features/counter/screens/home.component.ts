import { AfterViewInit, ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, untracked, viewChild } from '@angular/core';
import { PermissionService } from '../../../core/services/permission.service';
import { CounterFlow } from '../shared/counter-flow';
import { cardNumber } from '../shared/counter-messages';
import { CounterStore } from '../shared/counter-store';
import { IconComponent } from '../shared/icon.component';
import { LossFlow } from '../shared/loss-flow';

@Component({
  selector: 'app-counter-home',
  standalone: true,
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page stack">
      <h1 #title tabindex="-1">Que veut le client&nbsp;?</h1>
      <div class="tiles">
        <button type="button" id="newCard" (click)="flow.start('newCard')"><app-icon name="card" [size]="72" [weight]="1.4"></app-icon><span><strong>Une nouvelle carte</strong>Première carte du client</span></button>
        <button type="button" id="subscription" (click)="flow.showCard()"><app-icon name="calendar" [size]="72" [weight]="1.4"></app-icon><span><strong>Un abonnement</strong>Sur une carte qu'il a déjà</span></button>
        <button type="button" id="renewTariff" (click)="flow.showCard()"><app-icon name="document" [size]="72" [weight]="1.4"></app-icon><span><strong>Renouveler son tarif</strong>Scolaire, universitaire ou gratuité</span></button>
        @if (canDeclareLoss()) {
          <button type="button" id="lostCard" (click)="loss.start()"><app-icon name="warning" [size]="72" [weight]="1.4"></app-icon><span><strong>Carte perdue ou volée</strong>La bloquer et la remplacer</span></button>
        }
      </div>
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
    .page { max-width: 1366px; margin: 0 auto; padding: 40px 32px; gap: 26px; }
    h1 { font-size: min(2.875rem, 9vw); }
    .tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 480px), 1fr)); gap: 20px; }
    .tiles button { display: flex; align-items: center; gap: 24px; min-height: 176px; padding: 28px; border: 2px solid var(--border-strong); border-radius: 20px; background: var(--bg-surface); color: var(--color-text-muted); font: inherit; font-size: 1.125rem; text-align: left; cursor: pointer; }
    .tiles button:hover { border-color: var(--color-primary); }
    .tiles app-icon { color: var(--color-primary); }
    .tiles strong { display: block; margin-bottom: 6px; font-size: 1.625rem; line-height: 1.15; color: var(--color-text-main); }
    ul { list-style: none; display: flex; flex-direction: column; gap: 10px; }
    li { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; }
    @media (max-width: 640px) {
      .page { padding: 24px 16px; }
      .tiles button { min-height: 120px; padding: 18px; }
      .tiles strong { font-size: 1.375rem; }
    }
  `
})
export class HomeComponent implements AfterViewInit {
  readonly flow = inject(CounterFlow);
  readonly store = inject(CounterStore);
  readonly loss = inject(LossFlow);
  private readonly permissions = inject(PermissionService);
  readonly canDeclareLoss = computed(() => this.permissions.can('counter.declareLoss'));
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
