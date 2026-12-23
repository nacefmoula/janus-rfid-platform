import { AfterViewInit, ChangeDetectionStrategy, Component, ElementRef, computed, inject, input, output, viewChild } from '@angular/core';
import { CounterFlow, Step } from './counter-flow';
import { CounterStore } from './counter-store';
import { IconComponent } from '../../../shared/components/icon/icon.component';

const STEP_NAMES: Readonly<Record<Step, string>> = {
  tariff: 'Tarif', client: 'Client', agreement: 'Carte', confirmation: 'Validation', subscription: 'Abonnement', payment: 'Paiement',
  lostCard: 'Carte', declaration: 'Déclaration', replacement: 'Remplacement'
};

/** Cadre d'une étape : où on en est, une question, ce qui est déjà décidé et un seul bouton principal. */
@Component({
  selector: 'app-step',
  imports: [IconComponent],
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
      <section class="stack question">
          <div><h1 #title tabindex="-1">{{ heading() }}</h1>@if (hint()) { <p class="hint">{{ hint() }}</p> }</div>
          @if (flow.error() || problem()) {
            <p class="note bad" role="alert" id="stepError"><app-icon name="warning"></app-icon><span>{{ flow.error() || problem() }}</span></p>
          }
          <ng-content></ng-content>
      </section>
      <div class="actions">
        <button type="button" class="big" id="back" [disabled]="store.locked()" (click)="flow.back()">
          @if (stopsAtCard()) { Terminer sans abonnement } @else if (canReplaceLater()) { Remplacer plus tard } @else { <app-icon name="arrow" [size]="22"></app-icon> Retour }
        </button>
        <button type="submit" class="big main" id="primary" [disabled]="disabled() || store.locked()">{{ store.busy() ? 'Enregistrement…' : primary() }}</button>
      </div>
    </form>
  `,
  styleUrl: './counter.shared.css',
  styles: `
    form { display: flex; flex: 1; flex-direction: column; gap: 24px; }
    .progress { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px 24px; min-height: 44px; }
    ol { display: flex; flex-wrap: wrap; gap: 8px 22px; }
    li { display: flex; align-items: center; gap: 9px; color: var(--ink-3); }
    li.past, li[aria-current] { color: var(--ink); }
    li[aria-current] { font-weight: 600; }
    .dot { display: grid; width: 28px; height: 28px; border-radius: 50%; background: #fff; font-size: 15px; font-weight: 700; place-items: center; }
    .past .dot { background: var(--ok); color: #fff; }
    [aria-current] .dot { background: var(--action); color: #fff; }
    .question { flex: 1; }
    .hint { margin: 8px 0 0; color: var(--ink-2); font-size: 19px; }
    .actions { position: sticky; bottom: 0; display: flex; flex-wrap: wrap; justify-content: space-between; gap: 12px; margin: 0 -8px -28px; padding: 14px 8px 28px; background: var(--ground); }
    @media (max-width: 640px) {
      ol { gap: 8px; }
      li:not([aria-current]) { gap: 0; font-size: 0; }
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
  /** L'étape de ce cadre : un second clic parti avant l'affichage de la suivante ne doit pas répondre à sa place. */
  private readonly own = this.flow.step();
  readonly position = computed(() => this.flow.steps().indexOf(this.flow.step()));
  /** Une carte créée ne se défait pas : la seule autre issue est de s'arrêter là, avec le numéro de la carte. */
  readonly stopsAtCard = computed(() => this.flow.journey() === 'newCard' && this.flow.step() === 'subscription');
  /** Une carte déclarée ne se défait pas non plus : son remplacement peut attendre. */
  readonly canReplaceLater = computed(() => this.flow.journey() === 'loss' && ['client', 'replacement'].includes(this.flow.step()));
  readonly canAbandon = computed(() => !this.canReplaceLater() && (this.flow.journey() !== 'newCard' || !['subscription', 'payment'].includes(this.flow.step())));

  ngAfterViewInit(): void {
    this.title().nativeElement.focus();
  }

  submit(event: Event): void {
    event.preventDefault();
    if (this.flow.step() === this.own && !this.disabled() && !this.store.locked()) this.confirmed.emit();
  }
}
