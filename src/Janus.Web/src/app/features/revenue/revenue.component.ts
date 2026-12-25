import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { CardOpening } from '../../core/services/card-opening.service';
import { NetworkService } from '../../core/services/network.service';
import { SalesApiService } from '../../core/services/sales-api.service';
import { SessionService } from '../../core/services/session.service';
import { Sale, SaleSummary } from '../../core/models/sale.model';
import { shortCardNumber } from '../../core/utils/card-number';
import { formatChange, formatCount, formatDinars, formatLongDay, formatMoment, formatMoney, formatPlural, formatShare } from '../../core/utils/format';
import { PeriodKey, comparedWith, periodOf } from '../../core/utils/periods';
import { Listing, Reading } from '../../core/utils/reading';
import { SALE_TYPE_NAMES, saleTypeName } from '../../core/utils/sale-names';
import { addDays } from '../../core/utils/service-day';
import { DayBarsComponent } from '../../shared/charts/day-bars.component';

const PERIODS: readonly (readonly [PeriodKey, string])[] = [['today', "Aujourd'hui"], ['yesterday', 'Hier'], ['week', '7 jours'], ['month', '30 jours'], ['year', '12 mois']];

/** La recette : combien, quel jour, pour quoi, à quel guichet, puis chaque vente signée. */
@Component({
  selector: 'app-revenue',
  imports: [DayBarsComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './revenue.component.html',
  styleUrl: './revenue.component.css'
})
export class RevenueComponent {
  readonly cards = inject(CardOpening);
  private readonly api = inject(SalesApiService);
  private readonly session = inject(SessionService);
  private readonly network = inject(NetworkService);

  readonly periods = PERIODS;
  readonly types = Object.entries(SALE_TYPE_NAMES);
  readonly typeName = saleTypeName;
  readonly dinars = formatDinars;
  readonly money = formatMoney;
  readonly plural = formatPlural;
  readonly count = formatCount;
  readonly moment = formatMoment;
  readonly shortCard = shortCardNumber;

  readonly key = signal<PeriodKey>('month');
  readonly day = signal<string | null>(null);
  readonly type = signal('');
  readonly counter = signal('');

  readonly summary = new Reading<SaleSummary>();
  readonly before = new Reading<SaleSummary>();
  readonly sales = new Listing<Sale>(afterId => this.api.list(this.session.organization(), { ...this.window(), type: this.type(), counter: this.counter(), afterId }));

  private readonly period = computed(() => periodOf(this.key(), this.network.serviceDay(), this.network.serviceDay()));
  private readonly window = computed(() => (this.day() ? { from: this.day()!, to: this.day()! } : this.period()));

  /** La période finit aujourd'hui : elle n'est pas terminée, la précédente s'arrête à la même heure. */
  readonly current = computed(() => this.period().to === this.network.serviceDay());

  /** Une barre par journée de la période, y compris celles sans vente. */
  readonly bars = computed(() => {
    const amounts = new Map(this.summary.value()?.days.map(day => [day.serviceDay, day.amountMillimes]));
    const { from, to } = this.period();
    const days: { day: string; value: number }[] = [];
    for (let day = from; day <= to; day = addDays(day, 1)) days.push({ day, value: amounts.get(day) ?? 0 });
    return days;
  });

  readonly change = computed(() => {
    const now = this.summary.value();
    const before = this.before.value();
    return now && before ? formatChange(now.totalAmountMillimes, before.totalAmountMillimes) : '';
  });

  readonly byType = computed(() => this.shares((this.summary.value()?.types ?? []).map(line => ({ ...line, code: line.type, name: saleTypeName(line.type) }))));
  readonly byCounter = computed(() => this.shares((this.summary.value()?.counters ?? []).map(line => ({ ...line, code: line.counterCode, name: line.counterCode === 'EN-LIGNE' ? 'Vente en ligne' : line.counterCode }))));
  readonly dayName = computed(() => (this.day() ? formatLongDay(this.day()!) : ''));

  constructor() {
    void this.network.load();
    effect(() => {
      const period = this.period();
      untracked(() => {
        this.day.set(null);
        const organization = this.session.organization();
        const previous = comparedWith(period, 'before');
        void this.summary.load(this.api.summary(organization, period.from, period.to));
        void this.before.load(this.api.summary(organization, previous.from, previous.to, this.current()));
      });
    });
    effect(() => {
      this.window();
      this.type();
      this.counter();
      untracked(() => void this.sales.open());
    });
  }

  private shares<T extends { count: number; amountMillimes: number }>(lines: readonly T[]) {
    const total = this.summary.value()?.totalAmountMillimes || 1;
    return lines.filter(line => line.count > 0).map(line => ({ ...line, share: line.amountMillimes / total, percent: formatShare(line.amountMillimes / total) }));
  }
}
