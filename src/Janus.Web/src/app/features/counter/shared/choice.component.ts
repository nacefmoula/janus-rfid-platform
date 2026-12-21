import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IconComponent } from './icon.component';

/** Réponse à une question : un grand bouton, avec son prix s'il y en a un. */
@Component({
  selector: 'app-choice',
  standalone: true,
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button type="button" [attr.aria-pressed]="selected()" [disabled]="disabled()" (click)="chosen.emit()">
      <span class="text"><strong>{{ label() }}</strong><span class="detail">{{ detail() }}</span></span>
      @if (price()) { <strong class="price">{{ price() }}</strong> }
      @if (selected()) { <app-icon name="check" [size]="26" [weight]="3"></app-icon> }
    </button>
  `,
  styles: `
    :host { display: block; }
    button { width: 100%; min-height: 84px; display: flex; align-items: center; gap: 16px; padding: 14px 20px; border: 2px solid var(--border-strong); border-radius: 14px; background: var(--bg-surface); color: var(--color-text-main); font: inherit; text-align: left; cursor: pointer; }
    button:hover:not(:disabled) { border-color: var(--color-primary); }
    button:focus-visible { outline: 4px solid #0284C7; outline-offset: 2px; }
    button:disabled { cursor: not-allowed; opacity: .6; }
    button[aria-pressed=true] { background: #E0F2FE; border-color: var(--color-primary); box-shadow: inset 0 0 0 1px var(--color-primary); }
    .text { flex: 1; min-width: 0; display: flex; flex-direction: column; font-size: 1.3125rem; line-height: 1.25; }
    .detail { font-size: 1rem; line-height: 1.45; color: var(--color-text-muted); }
    .price { font-size: 1.4375rem; white-space: nowrap; font-variant-numeric: tabular-nums; }
    app-icon { color: var(--color-primary); }
    @media (max-width: 640px) { .text { font-size: 1.125rem; } .price { font-size: 1.1875rem; } }
  `
})
export class ChoiceComponent {
  readonly label = input.required<string>();
  readonly detail = input('');
  readonly price = input('');
  readonly selected = input(false);
  readonly disabled = input(false);
  readonly chosen = output<void>();
}
