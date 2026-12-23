import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { capitalize, formatMonth } from '../../core/utils/format';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { FinanceMonth } from './finance-month';

/** Mois regardé, et s'il est encore provisoire. */
@Component({
  selector: 'app-month-picker',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (finance.month(); as month) {
      <span class="status" [class.ok]="finance.closed()" [class.warn]="!finance.closed()">{{ finance.closed() ? 'Mois fermé' : 'Provisoire' }}</span>
      <div class="picker" role="group" aria-label="Mois">
        <button type="button" aria-label="Mois précédent" [disabled]="last() === month" (click)="finance.move(-1)"><app-icon name="previous" [size]="18" /></button>
        <select aria-label="Mois" [value]="month" (change)="finance.choose($any($event.target).value)">
          @for (item of finance.items(); track item.month) {
            <option [value]="item.month" [selected]="item.month === month">{{ name(item.month) }}</option>
          }
        </select>
        <button type="button" aria-label="Mois suivant" [disabled]="first() === month" (click)="finance.move(1)"><app-icon name="forward" [size]="18" /></button>
      </div>
    } @else if (finance.reading.error()) {
      <p class="notice bad" role="alert">{{ finance.reading.error() }} <button type="button" class="btn-link" (click)="finance.refresh()">Réessayer</button></p>
    }
  `,
  styles: `
    :host { display: flex; align-items: center; gap: 10px; }
    .picker { display: flex; align-items: center; border-radius: 14px; background: #fff; }
    .picker button { display: grid; width: 44px; height: 44px; border: 0; border-radius: 14px; background: none; color: var(--ink); place-items: center; }
    .picker button:hover:not(:disabled) { background: var(--fill); }
    .picker button:disabled { color: var(--field-rule); }
    .picker select { height: 44px; border: 0; background: none; color: var(--ink); font: 600 16px var(--text); text-align: center; appearance: none; cursor: pointer; }
    .picker select:hover { text-decoration: underline; }
  `
})
export class MonthPickerComponent {
  readonly finance = inject(FinanceMonth);
  readonly first = computed(() => this.finance.items()[0]?.month);
  readonly last = computed(() => this.finance.items().at(-1)?.month);

  constructor() {
    this.finance.open();
  }

  name(month: string): string {
    return capitalize(formatMonth(month));
  }
}
