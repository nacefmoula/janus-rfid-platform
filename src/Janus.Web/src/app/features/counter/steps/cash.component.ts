import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { formatMillimesInput, parseMillimes } from '../../../core/utils/millimes-input';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { TillStore } from '../shared/till-store';

/** Billets en circulation, en millimes. */
const NOTES = [5_000, 10_000, 20_000, 50_000];

/** Sommes que le client donne le plus souvent : le montant exact, puis arrondi à chaque billet. */
export function usualPayments(amountMillimes: number): number[] {
  const sums = [amountMillimes, ...NOTES.map(note => Math.ceil(amountMillimes / note) * note)];
  return [...new Set(sums)].sort((a, b) => a - b);
}

/** Encaissement : par carte, le terminal de paiement fait foi ; en espèces, l'écran calcule le rendu, qui n'est pas enregistré. */
@Component({
  selector: 'app-cash',
  imports: [FormsModule, MillimesPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="panel" id="cash">
      <p class="due"><span>À encaisser</span><strong class="amount">{{ amount() | millimes }}</strong></p>
      <div class="segmented" role="group" aria-label="Moyen de paiement">
        <button type="button" id="payCash" [attr.aria-pressed]="till.method() === 'CASH'" (click)="till.method.set('CASH')">Espèces</button>
        <button type="button" id="payCard" [attr.aria-pressed]="till.method() === 'CARD'" (click)="till.method.set('CARD')">Carte bancaire</button>
      </div>
      @if (till.method() === 'CARD') {
        <p class="by-card">Faites payer sur le terminal de paiement, attendez son ticket, puis validez.</p>
      } @else {
      <div class="row given" role="group" aria-label="Le client donne">
        <span class="label">Le client donne</span>
        @for (sum of usual(); track sum) {
          <button type="button" class="big" [attr.aria-pressed]="sum === given()" (click)="pick(sum)">{{ sum | millimes }}</button>
        }
        <label class="field">Autre somme, en dinars
          <input id="given" inputmode="decimal" autocomplete="off" maxlength="8" [ngModel]="text()" (ngModelChange)="text.set($event)" (keydown.enter)="$event.preventDefault()" />
        </label>
      </div>
      <p class="due change" role="status" id="change">
        @if (problem(); as p) { <strong class="missing">{{ p }}</strong> }
        @else if (given() !== null) { <span>À rendre</span><strong class="amount">{{ given()! - amount() | millimes }}</strong> }
      </p>
      }
    </div>
  `,
  styleUrl: '../shared/counter.shared.css',
  styles: `
    :host { display: block; flex: none; }
    .due { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 12px; max-width: none; margin: 0; font-size: 20px; }
    .segmented { align-self: flex-start; }
    .due strong { font: 700 min(72px, 15vw) / 0.95 var(--display); letter-spacing: -0.05em; }
    .change { min-height: 52px; padding-top: 14px; border-top: 1px solid var(--rule); }
    .change strong { font-size: 34px; letter-spacing: -0.03em; }
    .change .missing { color: var(--bad); font-size: 20px; letter-spacing: 0; }
    .given { align-items: center; }
    .label { flex: 1 1 100%; color: var(--ink-3); }
    .given .big { min-height: 52px; padding: 0 20px; background: var(--fill); }
    .given .big[aria-pressed='true'] { background: var(--action); color: #fff; }
  `
})
export class CashComponent {
  readonly till = inject(TillStore);
  readonly amount = input.required<number>();
  readonly text = signal('');
  readonly usual = computed(() => usualPayments(this.amount()));
  readonly given = computed(() => parseMillimes(this.text()));
  readonly problem = computed(() => {
    if (this.till.method() === 'CARD' || !this.text().trim()) return null;
    const given = this.given();
    if (given === null) return 'Écrivez une somme comme 50 ou 12,500.';
    return given < this.amount() ? `Il manque ${new MillimesPipe().transform(this.amount() - given)}` : null;
  });

  pick(sum: number): void {
    this.text.set(formatMillimesInput(sum));
  }
}
