import { ChangeDetectionStrategy, Component, computed, effect, inject, untracked } from '@angular/core';
import { Compensation } from '../../core/models/accounting.model';
import { AccountingApiService } from '../../core/services/accounting-api.service';
import { SessionService } from '../../core/services/session.service';
import { capitalize, formatCount, formatDinars, formatMoney, formatMonth } from '../../core/utils/format';
import { formatMillimesInput } from '../../core/utils/millimes-input';
import { Reading } from '../../core/utils/reading';
import { csvOf, saveFile } from '../../core/utils/save-file';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { MarkComponent } from '../../shared/components/mark/mark.component';
import { FinanceMonth } from './finance-month';
import { MonthPickerComponent } from './month-picker.component';

/** Ce que l'État doit compenser : la différence entre le prix plein et le prix payé, avec le dossier à envoyer. */
@Component({
  selector: 'app-finance-compensation',
  imports: [IconComponent, MarkComponent, MonthPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './compensation.component.html',
  styleUrl: './compensation.component.css'
})
export class FinanceCompensationComponent {
  readonly finance = inject(FinanceMonth);
  private readonly api = inject(AccountingApiService);
  private readonly session = inject(SessionService);

  readonly dinars = formatDinars;
  readonly money = formatMoney;
  readonly count = formatCount;
  readonly reading = new Reading<Compensation>();
  readonly month = computed(() => capitalize(formatMonth(this.finance.month())));
  readonly organization = computed(() => this.session.account()?.organizationName ?? '');
  readonly lines = computed(() => [...(this.reading.value()?.lines ?? [])].filter(line => line.count).sort((a, b) => b.dueMillimes - a.dueMillimes));
  readonly highest = computed(() => Math.max(1, ...this.lines().map(line => line.fullMillimes)));
  readonly withoutProof = computed(() => this.lines().reduce((sum, line) => sum + line.withoutProof, 0));
  readonly withoutPrice = computed(() => this.lines().reduce((sum, line) => sum + line.withoutFullPrice, 0));

  constructor() {
    effect(() => {
      if (this.finance.month()) untracked(() => this.load());
    });
  }

  load(): void {
    void this.reading.load(this.api.compensation(this.finance.month()));
  }

  save(): void {
    const value = this.reading.value();
    if (!value) return;
    const dinars = (millimes: number): string => formatMillimesInput(millimes);
    const rows = [
      ['Bénéficiaires', 'Titres vendus', 'Sans document valable', 'Sans prix plein connu', 'Prix plein (DT)', 'Payé (DT)', 'À compenser (DT)'],
      ...this.lines().map(line => [line.profileName, line.count, line.withoutProof, line.withoutFullPrice, dinars(line.fullMillimes), dinars(line.paidMillimes), dinars(line.dueMillimes)]),
      ['Total', '', '', '', '', '', dinars(value.totalDueMillimes)]
    ];
    saveFile(csvOf(rows), `compensation-${value.month}${value.closed ? '' : '-provisoire'}.csv`);
  }

  print(): void {
    window.print();
  }
}
