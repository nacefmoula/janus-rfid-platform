import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { formatMillimesInput, parseMillimes } from '../../../core/utils/millimes-input';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { CounterFlow } from '../shared/counter-flow';
import { IconComponent } from '../shared/icon.component';
import { StepComponent } from '../shared/step.component';
import { QuoteNotesComponent } from './quote-notes.component';

/** Billets en circulation, en millimes. */
const NOTES = [5_000, 10_000, 20_000, 50_000];

/** Sommes que le client donne le plus souvent : le montant exact, puis arrondi à chaque billet. */
export function usualPayments(amountMillimes: number): number[] {
  const sums = [amountMillimes, ...NOTES.map(note => Math.ceil(amountMillimes / note) * note)];
  return [...new Set(sums)].sort((a, b) => a - b);
}

/** Paiement en espèces : le rendu est un calcul à l'écran, rien n'en est enregistré. */
@Component({
  selector: 'app-payment-step',
  standalone: true,
  imports: [FormsModule, IconComponent, MillimesPipe, QuoteNotesComponent, StepComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-step [heading]="amount() ? 'Encaissez, puis validez' : 'Rien à payer, validez'" [primary]="primary()"
      [disabled]="!flow.quote() || problem() !== null" (confirmed)="flow.sell()">
      @if (amount()) {
        <div class="panel" id="cash">
          <p class="due"><span>À encaisser</span><strong class="amount">{{ amount() | millimes }}</strong></p>
          <div class="row given" role="group" aria-label="Le client donne">
            <span class="label">Le client donne</span>
            @for (sum of usual(); track sum) {
              <button type="button" class="big" [attr.aria-pressed]="sum === given()" (click)="pick(sum)">{{ sum | millimes }}</button>
            }
            <label class="field">Autre somme, en TND
              <input id="given" inputmode="decimal" autocomplete="off" maxlength="8" [ngModel]="text()" (ngModelChange)="text.set($event)" (keydown.enter)="$event.preventDefault()" />
            </label>
          </div>
          <p class="due change" role="status" id="change">
            @if (problem(); as p) { <strong class="missing">{{ p }}</strong> }
            @else if (given() !== null) { <span>À rendre</span><strong class="amount">{{ given()! - amount() | millimes }}</strong> }
          </p>
        </div>
      }
      <app-quote-notes></app-quote-notes>
      <p class="note warn"><app-icon name="warning"></app-icon><span>Une vente validée ne peut pas être annulée. Vérifiez l'abonnement et les dates avec le client.</span></p>
    </app-step>
  `,
  styleUrl: '../shared/counter.shared.css',
  styles: `
    .due { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 12px; font-size: 1.375rem; font-weight: 600; }
    .due strong { font-size: min(3.5rem, 12vw); line-height: 1; font-weight: 800; color: var(--color-primary); }
    .change { min-height: 3.5rem; border-top: 1px solid var(--border-strong); padding-top: 16px; }
    .change strong { font-size: 2rem; color: inherit; }
    .change .missing { font-size: 1.375rem; color: var(--color-danger-text); }
    .given { align-items: center; }
    .label { flex: 1 1 100%; font-weight: 600; }
    .big { padding: 0 18px; }
    .big[aria-pressed=true] { border-color: var(--color-primary); background: #E0F2FE; }
  `
})
export class PaymentStepComponent {
  readonly flow = inject(CounterFlow);
  readonly text = signal('');
  readonly amount = computed(() => this.flow.quote()?.sale.expectedAmountMillimes ?? 0);
  readonly usual = computed(() => usualPayments(this.amount()));
  readonly given = computed(() => parseMillimes(this.text()));
  readonly primary = computed(() => this.amount() ? `J'ai encaissé ${new MillimesPipe().transform(this.amount())}` : 'Valider');
  readonly problem = computed(() => {
    if (!this.text().trim()) return null;
    const given = this.given();
    if (given === null) return 'Écrivez une somme comme 50 ou 12,500.';
    return given < this.amount() ? `Il manque ${new MillimesPipe().transform(this.amount() - given)}` : null;
  });

  pick(sum: number): void {
    this.text.set(formatMillimesInput(sum));
  }
}
