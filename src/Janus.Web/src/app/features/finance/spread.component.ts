import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { Spread } from '../../core/models/accounting.model';
import { AccountingApiService } from '../../core/services/accounting-api.service';
import { capitalize, formatDinars, formatLongDay, formatMonth, formatMonthName } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { addDays, daysOfMonth, formatDay } from '../../core/utils/service-day';
import { FinanceMonth } from './finance-month';
import { MonthPickerComponent } from './month-picker.component';
import { drawSpread } from './spread-chart';

/** Durées proposées, en mois. */
const LENGTHS: readonly (readonly [number, string])[] = [[3, 'Trois mois'], [13, 'Un an']];

/** Un abonnement se gagne jour après jour : la date de clôture partage l'argent entre ce qui est gagné et ce qui reste dû. */
@Component({
  selector: 'app-finance-spread',
  imports: [MonthPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './spread.component.html',
  styleUrl: './spread.component.css'
})
export class FinanceSpreadComponent {
  readonly finance = inject(FinanceMonth);
  private readonly api = inject(AccountingApiService);
  private readonly area = viewChild.required<ElementRef<HTMLElement>>('area');

  readonly lengths = LENGTHS;
  readonly dinars = formatDinars;
  readonly monthName = formatMonthName;
  readonly length = signal(3);
  readonly reading = new Reading<Spread>();
  readonly size = signal({ width: 0, height: 0 });
  /** Jour choisi, compté depuis le premier. */
  readonly closing = signal(0);
  readonly pointed = signal('');

  readonly days = computed(() => this.reading.value()?.earnedNetMillimes.length ?? 0);
  readonly closingDay = computed(() => {
    const spread = this.reading.value();
    return spread ? formatLongDay(addDays(spread.from, this.closing())) : '';
  });
  readonly sold = computed(() => this.reading.value()?.soldNetMillimes[this.closing()] ?? 0);
  readonly earned = computed(() => this.reading.value()?.earnedNetMillimes[this.closing()] ?? 0);
  readonly chart = computed(() => {
    const spread = this.reading.value();
    const { width, height } = this.size();
    if (!spread?.weeks.length || !width || !height) return null;
    return drawSpread(spread, width, height, (name, week) => `${name}, vendus la semaine du ${formatDay(week.week)} : ${formatDinars(week.netMillimes)}, gagnés du ${formatDay(week.firstDay)} au ${formatDay(week.lastDay)}`);
  });
  readonly cut = computed(() => this.chart()?.at(this.closing() + 1) ?? 0);
  readonly hint = computed(() => this.pointed() || `Chaque barre est une semaine de ventes ${this.finance.month() ? 'de ' + formatMonth(this.finance.month()) : ''}, étalée sur les jours où l'abonnement sert.`);

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const element = this.area().nativeElement;
      const observer = new ResizeObserver(() => this.size.set({ width: element.clientWidth, height: element.clientHeight }));
      observer.observe(element);
      destroyRef.onDestroy(() => observer.disconnect());
    });
    effect(() => {
      this.length();
      if (this.finance.month()) untracked(() => void this.load());
    });
  }

  async load(): Promise<void> {
    const month = this.finance.month();
    const spread = await this.reading.load(this.api.spread(month, this.length()));
    if (spread) this.closing.set(Number(daysOfMonth(month).to.slice(8)) - 1);
  }

  caption(month: string): string {
    return month.endsWith('-01') ? capitalize(formatMonth(month)) : capitalize(formatMonthName(month));
  }
}
