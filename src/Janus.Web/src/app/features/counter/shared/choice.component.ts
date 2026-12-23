import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IconComponent } from '../../../shared/components/icon/icon.component';

/** Réponse à une question : un grand bouton, avec son prix s'il y en a un. */
@Component({
  selector: 'app-choice',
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
    button { display: flex; align-items: center; gap: 16px; width: 100%; min-height: 84px; padding: 14px 20px; border: 0; border-radius: 16px; background: #fff; color: var(--ink); font: inherit; text-align: left; cursor: pointer; }
    button:hover:not(:disabled, [aria-pressed='true']) { background: var(--fill); }
    button:disabled { cursor: not-allowed; opacity: 0.6; }
    button[aria-pressed='true'] { background: var(--action); color: #fff; }
    .text { display: flex; flex: 1; flex-direction: column; min-width: 0; font-size: 20px; line-height: 1.25; }
    .detail { color: var(--ink-3); font-size: 16px; line-height: 1.45; }
    [aria-pressed='true'] .detail { color: rgba(255, 255, 255, 0.82); }
    .price { font: 700 23px/1 var(--display); white-space: nowrap; }
    @media (max-width: 640px) { .text { font-size: 18px; } }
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
