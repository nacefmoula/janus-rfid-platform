import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CityScene, CityStageComponent } from '../../city/city-stage.component';
import { CityService } from '../../city/city.service';
import { CityLabel, placeLabelsOf } from '../../city/labels';
import { MonthBlockerCode, MonthSummary } from '../../core/models/accounting.model';
import { AccountingApiService } from '../../core/services/accounting-api.service';
import { NetworkService } from '../../core/services/network.service';
import { capitalize, formatCount, formatDinars, formatGap, formatMoment, formatMonth, formatMonthName, formatPlural } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { daysOfMonth } from '../../core/utils/service-day';
import { AskService } from '../../shared/ask/ask.service';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { counterPlace } from './counter-places';
import { FinanceMonth } from './finance-month';
import { MoneyFlowComponent } from './money-flow.component';
import { FlowView, counterName, dinarStory, monthPlan } from './month-flow';
import { MonthPickerComponent } from './month-picker.component';

interface Blocker {
  readonly text: string;
  readonly link?: string;
}

/** Hauteur du plus grand pic, en mètres. */
const PEAK = 3600;


const BLOCKERS: Readonly<Record<MonthBlockerCode, (count: number) => Blocker>> = {
  month_not_ended: () => ({ text: "Le mois n'est pas terminé." }),
  previous_month_open: () => ({ text: 'Le mois précédent est encore ouvert. Fermez-le avant celui-ci.' }),
  sales_without_till: count => ({ text: `${formatPlural(count, "vente n'est", 'ventes ne sont')} dans aucune caisse clôturée.`, link: '/finance/caisses' }),
  tills_open: count => ({ text: `${formatPlural(count, 'caisse est encore ouverte', 'caisses sont encore ouvertes')} au guichet.`, link: '/finance/caisses' }),
  tills_to_review: count => ({ text: `${formatPlural(count, 'caisse attend', 'caisses attendent')} votre vérification.`, link: '/finance/caisses' })
};

/** Le mois d'un coup d'œil : combien, où, pour quand, et ce qui manque pour le fermer. */
@Component({
  selector: 'app-finance-month',
  imports: [CityStageComponent, IconComponent, MoneyFlowComponent, MonthPickerComponent, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './month.component.html',
  styleUrl: './month.component.css'
})
export class FinanceMonthComponent {
  readonly finance = inject(FinanceMonth);
  private readonly api = inject(AccountingApiService);
  private readonly network = inject(NetworkService);
  private readonly ask = inject(AskService);
  private readonly drawing = viewChild(MoneyFlowComponent);
  private followed = 0;

  readonly dinars = formatDinars;
  readonly gap = formatGap;
  readonly count = formatCount;
  readonly plural = formatPlural;
  readonly moment = formatMoment;
  readonly view = signal<FlowView>('months');
  readonly reading = new Reading<MonthSummary>();
  readonly summary = this.reading.value;
  readonly title = computed(() => capitalize(formatMonth(this.finance.month())));
  readonly lastDay = computed(() => Number(daysOfMonth(this.finance.month()).to.slice(8)));
  readonly monthName = computed(() => formatMonthName(this.finance.month()));
  readonly plan = computed(() => {
    const summary = this.summary();
    return summary && monthPlan(summary, this.view());
  });
  readonly caption = computed(() => (this.view() === 'months' ? 'Du guichet où il est payé au mois où il est gagné.' : 'Du guichet où il est payé au compte en banque.'));
  readonly blockers = computed(() => (this.summary()?.blockers ?? []).map(({ code, count }) => BLOCKERS[code](count)));

  readonly scene = computed<CityScene>(() => {
    const counters = (this.summary()?.counters ?? []).map(counter => ({ ...counter, place: counterPlace(counter.label, this.network.lines()) }));
    const highest = Math.max(1, ...counters.map(counter => counter.amountMillimes));
    const height = (amount: number): number => (amount / highest) ** 0.8 * PEAK;
    const peaks = new Map(counters.filter(counter => counter.place).map(counter => [`${counter.place!.line}/${counter.place!.stop}`, height(counter.amountMillimes)]));
    return {
      key: 'counters',
      state: {
        hour: 20.6, curtain: true, vehicles: false, flow: (line, stop) => peaks.get(`${line}/${stop}`) ?? 0,
        colors: Object.fromEntries(this.network.lines().map(line => [line.lineCode, line.color]))
      },
      camera: city => city.fit(Object.values(city.lines).flatMap(line => line.P), { az: 0.5, el: 0.58, extra: PEAK }),
      labels: city => [
        ...counters.flatMap<CityLabel>(counter => {
          const line = counter.place && city.lines[counter.place.line];
          if (!line) return [];
          const at = line.at(line.s[counter.place!.stop]);
          return [{
            key: `g-${counter.counterCode}`, kind: 'stop', text: `${counterName(counter.label)}, ${formatDinars(counter.amountMillimes)}`, anchors: [[at.x, at.y]],
            height: height(counter.amountMillimes), priority: 60 + (counter.amountMillimes / highest) * 40, until: 400
          }];
        }),
        ...placeLabelsOf((longitude, latitude) => this.city.toMeters(longitude, latitude))
      ]
    };
  });
  private readonly city = inject(CityService);

  constructor() {
    void this.network.load();
    effect(() => {
      const month = this.finance.month();
      if (month) untracked(() => this.load());
    });
  }

  load(): void {
    this.drawing()?.rest();
    void this.reading.load(this.api.month(this.finance.month()));
  }

  show(view: FlowView): void {
    this.drawing()?.rest();
    this.view.set(view);
  }

  follow(): void {
    const story = dinarStory(this.plan()!, this.followed++, this.view(), this.finance.month());
    if (story) this.drawing()?.follow(story);
  }

  async close(): Promise<void> {
    const month = this.finance.month();
    const answer = await this.ask.open({
      title: `Fermer ${formatMonth(month)}`,
      text: 'Les écritures du mois sont figées et numérotées. Une vente reçue plus tard ira dans le premier mois ouvert. Cette fermeture ne se défait pas.',
      action: 'Fermer le mois',
      run: () => this.api.closeMonth(month)
    });
    if (!answer) return;
    this.finance.refresh();
    this.load();
  }
}
