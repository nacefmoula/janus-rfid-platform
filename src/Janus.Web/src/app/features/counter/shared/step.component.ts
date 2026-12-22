import { AfterViewInit, ChangeDetectionStrategy, Component, ElementRef, computed, inject, input, output, viewChild } from '@angular/core';
import { formatDay } from '../../../core/utils/service-day';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { CounterFlow, Step } from './counter-flow';
import { CounterStore } from './counter-store';
import { IconComponent } from './icon.component';
import { fullName } from './labels';

const STEP_NAMES: Readonly<Record<Step, string>> = {
  tariff: 'Tarif', client: 'Client', agreement: 'Carte', confirmation: 'Validation', subscription: 'Abonnement', payment: 'Paiement',
  lostCard: 'Carte', declaration: 'Déclaration', replacement: 'Remplacement'
};

/** Cadre d'une étape : où on en est, une question, ce qui est déjà décidé et un seul bouton principal. */
@Component({
  selector: 'app-step',
  standalone: true,
  imports: [IconComponent, MillimesPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form novalidate (submit)="submit($event)">
      <div class="progress">
        <ol aria-label="Étapes">
          @for (s of flow.steps(); track s; let i = $index) {
            <li [class.past]="i < position()" [attr.aria-current]="i === position() ? 'step' : null">
              <span class="dot">@if (i < position()) { <app-icon name="check" [size]="16" [weight]="3"></app-icon> } @else { {{ i + 1 }} }</span>{{ names[s] }}
            </li>
          }
        </ol>
        @if (canAbandon()) {
          <button type="button" class="link" id="abandon" [disabled]="store.locked()" (click)="flow.home()">Abandonner</button>
        }
      </div>
      <div class="body">
        <section class="stack question">
          <div><h1 #title tabindex="-1">{{ heading() }}</h1>@if (hint()) { <p class="hint">{{ hint() }}</p> }</div>
          @if (flow.error() || problem()) {
            <p class="note bad" role="alert" id="stepError"><app-icon name="warning"></app-icon><span>{{ flow.error() || problem() }}</span></p>
          }
          <ng-content></ng-content>
        </section>
        <aside class="panel" aria-labelledby="recapTitle" id="recap">
          <h2 id="recapTitle">Récapitulatif</h2>
          <dl>
            @for (row of recap(); track row[0]) { <div><dt>{{ row[0] }}</dt><dd>{{ row[1] }}</dd></div> }
            @if (flow.quote(); as q) {
              <div class="total"><dt>À payer</dt><dd class="amount">{{ q.sale.expectedAmountMillimes | millimes }}</dd></div>
            }
          </dl>
        </aside>
      </div>
      <div class="actions">
        <button type="button" class="big" id="back" [disabled]="store.locked()" (click)="flow.back()">
          @if (stopsAtCard()) { Terminer sans abonnement } @else if (canReplaceLater()) { Remplacer plus tard } @else { <app-icon name="back" [size]="22"></app-icon> Retour }
        </button>
        <button type="submit" class="big main" id="primary" [disabled]="disabled() || store.locked()">{{ store.busy() ? 'Enregistrement…' : primary() }}</button>
      </div>
    </form>
  `,
  styleUrl: './counter.shared.css',
  styles: `
    form { flex: 1; display: flex; flex-direction: column; }
    .progress { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px 32px; padding: 14px 32px; background: var(--bg-surface); border-bottom: 1px solid var(--border-strong); }
    ol { list-style: none; display: flex; flex-wrap: wrap; gap: 10px 28px; }
    li { display: flex; align-items: center; gap: 10px; color: var(--color-text-muted); }
    li.past, li[aria-current] { color: var(--color-text-main); }
    li[aria-current] { font-weight: 700; }
    .dot { width: 32px; height: 32px; border-radius: 50%; border: 2px solid #64748B; display: flex; align-items: center; justify-content: center; font-size: .9375rem; font-weight: 700; }
    .past .dot { background: var(--color-success-text); border-color: var(--color-success-text); color: #fff; }
    [aria-current] .dot { background: var(--color-primary); border-color: var(--color-primary); color: #fff; }
    .body { flex: 1; display: flex; flex-wrap: wrap; align-items: flex-start; gap: 32px; width: 100%; max-width: 1366px; margin: 0 auto; padding: 28px 32px; }
    .question { flex: 999 1 min(100%, 560px); }
    .hint { margin-top: 6px; font-size: 1.125rem; color: var(--color-text-muted); }
    aside { flex: 1 1 min(100%, 330px); }
    dl { display: flex; flex-direction: column; gap: 12px; }
    dl div { display: flex; justify-content: space-between; gap: 16px; }
    dt { color: var(--color-text-muted); }
    dd { font-weight: 600; text-align: right; min-width: 0; overflow-wrap: anywhere; }
    .total { align-items: baseline; border-top: 2px solid var(--color-text-main); padding-top: 14px; }
    .total dt { font-weight: 700; color: var(--color-text-main); }
    .total dd { font-size: 1.875rem; font-weight: 800; }
    .actions { position: sticky; bottom: 0; display: flex; flex-wrap: wrap; justify-content: space-between; gap: 12px; padding: 16px 32px; background: var(--bg-surface); border-top: 1px solid var(--border-strong); }
    @media (max-width: 640px) {
      .progress, .body, .actions { padding-left: 16px; padding-right: 16px; }
      ol { gap: 8px; }
      li:not([aria-current]) { font-size: 0; gap: 0; }
      .actions .big { flex: 1 1 100%; }
      .actions .main { order: -1; }
    }
  `
})
export class StepComponent implements AfterViewInit {
  readonly flow = inject(CounterFlow);
  readonly store = inject(CounterStore);
  private readonly title = viewChild.required<ElementRef<HTMLElement>>('title');

  readonly heading = input.required<string>();
  readonly hint = input('');
  readonly primary = input('Continuer');
  readonly disabled = input(false);
  readonly problem = input<string | null>(null);
  readonly confirmed = output<void>();

  readonly names = STEP_NAMES;
  readonly position = computed(() => this.flow.steps().indexOf(this.flow.step()));
  /** Une carte créée ne se défait pas : la seule autre issue est de s'arrêter là, avec le numéro de la carte. */
  readonly stopsAtCard = computed(() => this.flow.journey() === 'newCard' && this.flow.step() === 'subscription');
  /** Une carte déclarée ne se défait pas non plus : son remplacement peut attendre. */
  readonly canReplaceLater = computed(() => this.flow.journey() === 'loss' && ['client', 'replacement'].includes(this.flow.step()));
  readonly canAbandon = computed(() => !this.canReplaceLater() && (this.flow.journey() !== 'newCard' || !['subscription', 'payment'].includes(this.flow.step())));

  /** Réponses déjà données, dans l'ordre des questions. */
  readonly recap = computed<[string, string][]>(() => {
    const rows: [string, string][] = [];
    const profile = this.flow.profile();
    const holder = this.store.holder();
    const offer = this.flow.offer();
    const quote = this.flow.quote();
    if (profile) rows.push(['Tarif', profile.name]);
    if (holder) rows.push(['Client', fullName(holder)]);
    else if (profile && this.flow.named() === false) rows.push(['Client', 'Carte sans nom']);
    const tariffEnd = this.flow.journey() === 'sale' ? this.store.card()?.profile.lastServiceDay : this.flow.proof()?.lastValidDay;
    if (tariffEnd) rows.push(['Tarif valable jusqu\'au', formatDay(tariffEnd)]);
    if (this.flow.journey() === 'newCard') rows.push(['Carte', 'Gratuite']);
    if (offer) rows.push(['Abonnement', offer.product.name]);
    if (quote) rows.push(['Du', formatDay(quote.firstDay)], ['Au', `${formatDay(quote.sale.expectedLastServiceDay)} inclus`]);
    return rows;
  });

  ngAfterViewInit(): void {
    this.title().nativeElement.focus();
  }

  submit(event: Event): void {
    event.preventDefault();
    if (!this.disabled() && !this.store.locked()) this.confirmed.emit();
  }
}
