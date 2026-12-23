import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { formatCount, formatLongDay, formatPlural } from '../../core/utils/format';
import { addDays } from '../../core/utils/service-day';

const MONTH = new Intl.DateTimeFormat('fr-FR', { month: 'short', timeZone: 'UTC' });
const LEVELS = 6;

interface DaySquare {
  readonly day: string;
  readonly count: number;
  readonly level: number;
  readonly label: string;
}

/** L'année en carrés, un par jour, une colonne par semaine : les creux et les pointes se voient d'un coup d'œil. */
@Component({
  selector: 'app-year-calendar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="scroll">
      <div class="weeks" [style.--weeks]="weeks().length">
        @for (week of weeks(); track week.start) {
          <div class="week">
            <span class="month">{{ week.month }}</span>
            @for (square of week.days; track $index) {
              @if (square) {
                <button type="button" [class]="'l' + square.level" [attr.aria-pressed]="square.day === selected()" [attr.aria-label]="square.label" [title]="square.label" (click)="pick.emit(square.day)"></button>
              } @else {
                <i></i>
              }
            }
          </div>
        }
      </div>
    </div>
    <ol class="months">
      @for (month of months(); track month.key) {
        <li>
          <b>{{ month.name }}</b>
          <span><i [style.height.%]="month.share * 100"></i></span>
          <small>{{ month.text }}</small>
        </li>
      }
    </ol>
  `,
  styleUrl: './year-calendar.component.css'
})
export class YearCalendarComponent {
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  readonly counts = input.required<ReadonlyMap<string, number>>();
  readonly selected = input('');
  readonly pick = output<string>();

  readonly weeks = computed(() => {
    const counts = this.counts();
    const highest = Math.max(1, ...counts.values());
    const lead = (new Date(`${this.from()}T00:00:00Z`).getUTCDay() + 6) % 7;
    const weeks: { start: string; month: string; days: (DaySquare | null)[] }[] = [];
    for (let day = this.from(), index = lead; day <= this.to(); day = addDays(day, 1), index++) {
      if (!weeks.length || index % 7 === 0) weeks.push({ start: day, month: '', days: weeks.length ? [] : Array.from({ length: lead }, () => null) });
      const week = weeks.at(-1)!;
      if (day.endsWith('-01')) week.month = MONTH.format(new Date(`${day}T00:00:00Z`));
      const count = counts.get(day) ?? 0;
      week.days.push({ day, count, level: count ? Math.min(LEVELS, Math.ceil((count / highest) * LEVELS)) : 0, label: `${formatLongDay(day)}, ${formatPlural(count, 'passage')}` });
    }
    return weeks;
  });
  readonly months = computed(() => {
    const totals = new Map<string, number>();
    for (const [day, count] of this.counts()) totals.set(day.slice(0, 7), (totals.get(day.slice(0, 7)) ?? 0) + count);
    const highest = Math.max(1, ...totals.values());
    return [...totals]
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([key, count]) => ({ key, name: MONTH.format(new Date(`${key}-01T00:00:00Z`)), share: count / highest, text: formatCount(count) }));
  });
}
