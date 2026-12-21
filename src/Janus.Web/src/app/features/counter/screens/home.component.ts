import { AfterViewInit, ChangeDetectionStrategy, Component, ElementRef, inject, viewChild } from '@angular/core';
import { CounterFlow } from '../shared/counter-flow';
import { CounterStore } from '../shared/counter-store';
import { IconComponent } from '../shared/icon.component';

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
      </div>
      @if (store.offline()) {
        <p class="note warn" id="offlineNote"><app-icon name="offline"></app-icon><span>Le réseau manque. Vous pouvez continuer à vendre : les ventes partiront seules au retour du réseau.</span></p>
      }
    </div>
  `,
  styleUrl: '../shared/counter.shared.css',
  styles: `
    .page { max-width: 1366px; margin: 0 auto; padding: 40px 32px; gap: 26px; }
    h1 { font-size: min(2.875rem, 9vw); }
    .tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 340px), 1fr)); gap: 20px; }
    .tiles button { display: flex; align-items: center; gap: 24px; min-height: 176px; padding: 28px; border: 2px solid var(--border-strong); border-radius: 20px; background: var(--bg-surface); color: var(--color-text-muted); font: inherit; font-size: 1.125rem; text-align: left; cursor: pointer; }
    .tiles button:hover { border-color: var(--color-primary); }
    .tiles app-icon { color: var(--color-primary); }
    .tiles strong { display: block; margin-bottom: 6px; font-size: 1.625rem; line-height: 1.15; color: var(--color-text-main); }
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
  private readonly title = viewChild.required<ElementRef<HTMLElement>>('title');

  ngAfterViewInit(): void {
    this.title().nativeElement.focus();
  }
}
