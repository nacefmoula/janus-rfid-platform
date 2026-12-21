import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { shortCardNumber } from './counter-messages';
import { IconComponent } from './icon.component';

/** Dessin de la carte posée sur le lecteur. */
@Component({
  selector: 'app-card-visual',
  standalone: true,
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="card" [class.blank]="!uid()">
      <div class="top"><strong>Janus</strong><app-icon name="tap" [size]="30"></app-icon></div>
      <div><strong class="name">{{ name() }}</strong><span>{{ line() }}</span>@if (uid()) { <span>Carte n°&nbsp;{{ number() }}</span> }</div>
    </div>
  `,
  styles: `
    :host { display: block; width: 100%; max-width: 380px; }
    .card { aspect-ratio: 1.586; display: flex; flex-direction: column; justify-content: space-between; padding: 20px; border-radius: 16px; background: var(--color-primary); color: #fff; }
    .card.blank { background: var(--bg-surface); color: var(--color-text-main); border: 3px dashed #64748B; }
    .top { display: flex; justify-content: space-between; align-items: center; font-size: 1.1875rem; }
    .name, span { display: block; overflow-wrap: anywhere; }
    .name { font-size: 1.25rem; }
  `
})
export class CardVisualComponent {
  readonly name = input.required<string>();
  readonly line = input('');
  readonly uid = input<string | null>(null);
  readonly number = computed(() => shortCardNumber(this.uid() ?? ''));
}
