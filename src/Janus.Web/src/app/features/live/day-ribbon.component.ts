import { ChangeDetectionStrategy, Component, computed, input, model } from '@angular/core';
import { MODE_NAMES } from '../../core/services/network.service';
import { formatPlural } from '../../core/utils/format';
import { HourColumn, MODES, hourRank } from '../../core/utils/day-hours';

/** La journée heure par heure. Une heure choisie règle la lumière de la ville et les chiffres des lignes. */
@Component({
  selector: 'app-day-ribbon',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header>
      <p>
        <b>{{ caption() }}</b>
      </p>
      <ul class="key">
        @for (mode of modes; track mode) {
          <li><i [class]="mode"></i>{{ names[mode] }}</li>
        }
      </ul>
      @if (hour() !== null) {
        <button type="button" class="btn btn-sm" (click)="hour.set(null)">Revenir au direct</button>
      }
    </header>
    <div class="columns" role="group" aria-label="Choisir une heure">
      @for (column of columns(); track column.hour) {
        <button
          type="button"
          [attr.aria-pressed]="hour() === column.hour"
          [attr.aria-label]="column.hour + ' h, ' + plural(column.total, 'passage')"
          [class.now]="column.hour === current()"
          [disabled]="rank(column.hour) > rank(current())"
          (click)="hour.set(hour() === column.hour ? null : column.hour)"
        >
          <span class="bar" [style.height.%]="(column.total / highest()) * 100">
            @for (mode of modes; track mode) {
              <i [class]="mode" [style.flex-grow]="column.byMode[mode]"></i>
            }
          </span>
          <small>{{ column.hour }}<span class="unit">&nbsp;h</span></small>
        </button>
      }
    </div>
  `,
  styleUrl: './day-ribbon.component.css'
})
export class DayRibbonComponent {
  readonly columns = input.required<readonly HourColumn[]>();
  /** Heure en cours sur le réseau. */
  readonly current = input.required<number>();
  /** Heure choisie, ou null pour suivre le direct. */
  readonly hour = model<number | null>(null);

  readonly modes = MODES;
  readonly names = MODE_NAMES;
  readonly plural = formatPlural;
  readonly rank = hourRank;
  readonly highest = computed(() => Math.max(1, ...this.columns().map(column => column.total)));
  readonly caption = computed(() => {
    const hour = this.hour();
    const total = this.columns().find(column => column.hour === hour)?.total ?? 0;
    return hour === null ? 'La journée heure par heure' : `De ${hour} h à ${(hour + 1) % 24} h, ${formatPlural(total, 'passage')}`;
  });
}
