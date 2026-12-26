import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { CityScene, CityStageComponent } from '../../city/city-stage.component';
import { lineLabelsOf } from '../../city/labels';
import { LineShares } from '../../core/models/accounting.model';
import { TransportMode } from '../../core/models/referential.model';
import { AccountingApiService } from '../../core/services/accounting-api.service';
import { MODE_NAMES, NetworkService } from '../../core/services/network.service';
import { formatCount, formatDinars, formatMonthName, formatPlural, formatShare } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';
import { FinanceMonth } from './finance-month';
import { MonthPickerComponent } from './month-picker.component';

/** Hauteur de la ligne qui gagne le plus, en mètres. */
const WALL = 3300;

/** La recette gagnée dans le mois, partagée entre les lignes : celle des cartes d'après les bornes, celle des titres numériques d'après les scans (ADR-021). */
@Component({
  selector: 'app-finance-shares',
  imports: [CityStageComponent, LineBadgeComponent, MonthPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './shares.component.html',
  styleUrl: './shares.component.css'
})
export class FinanceSharesComponent {
  readonly finance = inject(FinanceMonth);
  readonly network = inject(NetworkService);
  private readonly api = inject(AccountingApiService);

  readonly dinars = formatDinars;
  readonly count = formatCount;
  readonly plural = formatPlural;
  readonly percent = formatShare;
  readonly reading = new Reading<LineShares>();
  readonly focus = signal<string | null>(null);
  readonly monthName = computed(() => formatMonthName(this.finance.month()));
  readonly lines = computed(() => this.reading.value()?.lines ?? []);
  readonly highest = computed(() => Math.max(1, ...this.lines().map(line => line.netMillimes)));
  readonly total = computed(() => Math.max(1, this.lines().reduce((sum, line) => sum + line.netMillimes, 0)));
  readonly modes = computed(() => {
    const sums = new Map<TransportMode, number>();
    for (const line of this.lines()) {
      const mode = this.network.line(line.lineCode)?.mode;
      if (mode) sums.set(mode, (sums.get(mode) ?? 0) + line.netMillimes);
    }
    return [...sums].map(([mode, amount]) => ({ name: MODE_NAMES[mode], amount }));
  });

  readonly scene = computed<CityScene>(() => {
    const amounts = new Map(this.lines().map(line => [line.lineCode, line.netMillimes]));
    const focus = this.focus();
    return {
      key: `shares/${focus ?? ''}`,
      state: {
        hour: 10, focus, curtain: true, vehicles: false, flow: code => ((amounts.get(code) ?? 0) / this.highest()) * WALL,
        colors: Object.fromEntries(this.network.lines().map(line => [line.lineCode, line.color]))
      },
      camera: city => city.fit(focus ? (city.lines[focus]?.P ?? []) : Object.values(city.lines).flatMap(line => line.P), { az: 0.34, el: 0.56, extra: WALL }),
      labels: city =>
        lineLabelsOf(city.lines, this.network.captions(city).map(caption => ({ ...caption, name: formatDinars(amounts.get(caption.code) ?? 0) })), focus).map(label => ({
          ...label, height: ((amounts.get(label.line!) ?? 0) / this.highest()) * WALL
        }))
    };
  });

  constructor() {
    void this.network.load();
    effect(() => {
      if (this.finance.month()) untracked(() => this.load());
    });
  }

  load(): void {
    void this.reading.load(this.api.lineShares(this.finance.month()));
  }

  toggle(code: string): void {
    this.focus.update(current => (current === code ? null : code));
  }
}
