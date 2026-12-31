import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { catchError, combineLatest, filter, map, of, startWith, switchMap } from 'rxjs';
import { CityScene, CityStageComponent } from '../../city/city-stage.component';
import { CityService } from '../../city/city.service';
import { lineLabelsOf, placeLabelsOf, stopLabelsOf } from '../../city/labels';
import { PassageCell, PassageSource, PassageStatistics, StatisticsFilter, UNKNOWN_LINE, atTerminal } from '../../core/models/passage.model';
import { Product, TransportMode } from '../../core/models/referential.model';
import { MODE_NAMES, NetworkService } from '../../core/services/network.service';
import { PassageApiService } from '../../core/services/passage-api.service';
import { ReferentialApiService } from '../../core/services/referential-api.service';
import { SessionService } from '../../core/services/session.service';
import { DAY_START, hourRank } from '../../core/utils/day-hours';
import { formatChange, formatCount, formatLongDay, formatPlural, formatShare } from '../../core/utils/format';
import { refusalName } from '../../core/utils/refusals';
import { addDays, formatDay } from '../../core/utils/service-day';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';
import { ACCEPTED, CrowdView } from './crowd-layout';
import { CrowdCaption, CrowdComponent } from './crowd.component';
import { COMPARISON_NAMES, ComparisonKey, PERIOD_NAMES, Period, PeriodKey, comparedWith, periodOf } from '../../core/utils/periods';
import { CrowdPoint, Facet, Selection, UNKNOWN_PRODUCT, WHOLE, matches, productOf, toPoints, total, totalsBy, unitFor } from './ridership.model';
import { YearCalendarComponent } from './year-calendar.component';

export type RidershipView = CrowdView | 'city' | 'year';

const VIEWS: readonly (readonly [RidershipView, string])[] = [
  ['hours', 'Par heure'], ['lines', 'Par ligne'], ['products', 'Par titre'], ['answers', 'Réponses'], ['city', 'Dans la ville'], ['year', "L'année"]
];
const FACETS: Partial<Record<RidershipView, Facet>> = { hours: 'hours', lines: 'line', products: 'product' };

/** En dessous, une part tirée des contrôles tromperait. */
const ENOUGH_CHECKS = 30;

interface Reading {
  readonly current: PassageStatistics | null;
  readonly reference: PassageStatistics | null;
  readonly failed: boolean;
}

const NOTHING: Reading = { current: null, reference: null, failed: false };

/**
 * Fréquentation. La phrase est le filtre, et la foule est la réponse : les mêmes points se rangent par heure, par ligne, par
 * titre ou par réponse de la borne. Tous les chiffres viennent des passages remontés et des autocollants scannés, aucun n'est estimé : ce qui
 * manque aux scans est dit à côté, d'après les contrôles.
 */
@Component({
  selector: 'app-ridership',
  imports: [CityStageComponent, CrowdComponent, FormsModule, IconComponent, LineBadgeComponent, YearCalendarComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './ridership.component.html',
  styleUrl: './ridership.component.css'
})
export class RidershipComponent {
  readonly network = inject(NetworkService);
  private readonly api = inject(PassageApiService);
  private readonly session = inject(SessionService);
  private readonly city = inject(CityService);
  private readonly products = toSignal(inject(ReferentialApiService).getProducts(this.session.organization()).pipe(catchError(() => of([] as Product[]))), { initialValue: [] as Product[] });

  readonly views = VIEWS;
  readonly periods = Object.entries(PERIOD_NAMES) as [PeriodKey, string][];
  readonly comparisons = Object.entries(COMPARISON_NAMES) as [ComparisonKey, string][];
  readonly modes = Object.entries(MODE_NAMES) as [TransportMode, string][];
  readonly count = formatCount;
  readonly plural = formatPlural;
  readonly longDay = formatLongDay;

  readonly view = signal<RidershipView>('hours');
  readonly table = signal(false);
  readonly periodKey = signal<PeriodKey>('today');
  readonly day = signal('');
  readonly comparison = signal<ComparisonKey>('week');
  readonly selection = signal<Selection>(WHOLE);

  readonly today = this.network.serviceDay;
  readonly period = computed<Period>(() => periodOf(this.periodKey(), this.today(), this.day() || this.today()));
  readonly comparedPeriod = computed(() => comparedWith(this.period(), this.comparison()));

  private readonly reading = toSignal(
    toObservable(computed(() => ({ period: this.period(), compared: this.comparedPeriod(), today: this.today() }))).pipe(
      filter(({ today }) => !!today),
      switchMap(({ period, compared, today }) =>
        combineLatest([this.read(period), this.read({ ...compared, untilNow: period.to === today || undefined })]).pipe(
          map(([current, reference]): Reading => ({ current, reference, failed: !current })),
          startWith<Reading | null>(null)
        )
      )
    ),
    { initialValue: null }
  );
  readonly loading = computed(() => this.reading() === null);
  private readonly shown = signal<Reading>(NOTHING);
  readonly failed = computed(() => this.reading()?.failed ?? false);

  private readonly yearReading = this.readUntilToday('year');
  /** Lue à part : l'année est longue à lire, et la bande des sept jours est toujours visible. */
  private readonly weekReading = this.readUntilToday('week');
  readonly year = computed(() => {
    const days = new Map(this.yearReading()?.days.map(day => [day.day, day.accepted + day.refused]));
    return { from: addDays(this.today(), -364), to: this.today(), days };
  });
  readonly lastDays = computed(() => {
    const counts = new Map(this.weekReading()?.days.map(day => [day.day, day.accepted + day.refused]));
    const days = Array.from({ length: 7 }, (_, index) => addDays(this.today(), index - 6)).map(day => ({ day, count: counts.get(day) ?? 0 }));
    const highest = Math.max(1, ...days.map(({ count }) => count));
    return days.map(({ day, count }) => ({ day, count, share: count / highest, name: formatLongDay(day).slice(0, 3) }));
  });

  private readonly modeOf = (line: string): TransportMode => this.network.line(line)?.mode ?? 'BUS';
  readonly colorOf = (line: string): string => this.network.color(line);
  readonly cells = computed(() => this.shown().current?.cells ?? []);
  private readonly reference = computed(() => this.shown().reference?.cells ?? []);
  readonly picked = computed(() => this.keep(this.cells()));
  readonly pickedReference = computed(() => this.keep(this.reference()));
  readonly passages = computed(() => total(this.picked()));
  /** Bornes et scans mélangés : seules les bornes se comparent, sinon de nouveaux autocollants passeraient pour des voyageurs en plus. */
  readonly terminalsCompared = computed(() => new Set(this.picked().map(atTerminal)).size > 1);
  readonly change = computed(() => {
    const compared = (cells: readonly PassageCell[]): number => total(this.terminalsCompared() ? cells.filter(atTerminal) : cells);
    const terminals = this.picked().some(atTerminal);
    return formatChange(compared(this.picked()), compared(this.pickedReference().filter(cell => this.terminalsCompared() || atTerminal(cell) === terminals)));
  });
  /** Une journée en cours se compare à la même durée, pas à une journée entière. */
  readonly partial = computed(() => this.period().from === this.today() && this.period().to === this.today());

  private readonly facetCells = computed(() => {
    const facet = FACETS[this.view()];
    // Un autocollant ne répond pas : la vue des réponses se lit sur les bornes seules.
    const answers = this.view() === 'answers';
    return this.cells().filter(cell => (!answers || atTerminal(cell)) && matches(cell, this.selection(), this.modeOf, facet));
  });
  readonly unit = computed(() => unitFor(total(this.cells())));
  readonly points = computed(() => toPoints(this.facetCells(), this.unit()));
  readonly lit = computed(() => {
    const selection = this.selection();
    return (point: CrowdPoint): boolean => matches(point.cell, selection, this.modeOf);
  });
  readonly hours = computed(() => {
    const ranks = [...this.cells(), ...this.reference()].map(cell => hourRank(cell.hour));
    const first = Math.min(hourRank(5), ...ranks);
    const last = Math.max(hourRank(23), ...ranks);
    return Array.from({ length: last - first + 1 }, (_, index) => (first + index + DAY_START) % 24);
  });
  readonly ghosts = computed(() => {
    const cells = this.reference().filter(cell => matches(cell, this.selection(), this.modeOf, 'hours'));
    return new Map(totalsBy(cells, cell => cell.hour).map(([hour, count]) => [hour, count / this.unit()]));
  });

  readonly describe = computed(() => {
    const totals = new Map<string, number>(this.groups().map(([key, count]) => [String(key), count]));
    return (key: string): CrowdCaption => ({ title: this.title(key), count: formatCount(totals.get(key) ?? 0) });
  });
  /** Totaux de l'axe affiché, sous les autres filtres : ce sont les chiffres écrits et ceux du tableau. */
  readonly groups = computed<[string | number, number][]>(() => {
    const cells = this.facetCells();
    switch (this.view()) {
      case 'lines':
      case 'city':
        return totalsBy(cells, cell => cell.lineCode);
      case 'products':
        return totalsBy(cells, productOf);
      case 'answers':
        return totalsBy(cells, cell => cell.refusal ?? ACCEPTED);
      case 'year':
        return [...this.year().days].sort(([a], [b]) => b.localeCompare(a));
      case 'hours':
        return totalsBy(cells, cell => cell.hour).sort(([a], [b]) => hourRank(a) - hourRank(b));
    }
  });
  readonly rows = computed(() => {
    const sum = Math.max(1, this.groups().reduce((all, [, count]) => all + count, 0));
    return this.groups().map(([key, count]) => ({ key: String(key), title: this.title(String(key)), count, share: formatShare(count / sum) }));
  });
  readonly productChoices = computed(() => totalsBy(this.cells(), productOf).map(([code]) => ({ code, name: this.productName(code) })));
  readonly filtered = computed(() => this.selection() !== WHOLE);
  readonly facts = computed(() => this.readFacts());
  /** Plusieurs origines : on peut en choisir une. */
  readonly severalSources = computed(() => new Set(this.cells().map(cell => cell.source)).size > 1);
  /** Montées scannées de la période, et ce que les contrôles disent de celles qui manquent ; sur tout le réseau, sans les filtres. */
  readonly scans = computed(() => {
    const current = this.shown().current;
    const pass = current?.sources.find(source => source.source === 'PASS');
    if (!current || (!pass && !current.coverage.checked)) return null;
    const { checked, scanned, paper } = current.coverage;
    return {
      count: pass?.accepted ?? 0, share: formatShare((pass?.accepted ?? 0) / Math.max(1, current.accepted)), checked, paper, missing: scanned < checked,
      covered: checked >= ENOUGH_CHECKS ? formatShare(scanned / checked) : null
    };
  });

  /** Passages par arrêt, relus avec les filtres : les cellules ne portent pas l'arrêt. */
  private readonly sections = toSignal(
    toObservable(computed(() => ({ wanted: this.view() === 'city', period: this.period(), selection: this.selection() }))).pipe(
      filter(({ wanted }) => wanted),
      switchMap(({ period, selection }) =>
        this.api
          .statistics(this.session.organization(), {
            ...period, source: selection.source ?? undefined, product: selection.product === UNKNOWN_PRODUCT ? undefined : (selection.product ?? undefined), fromHour: selection.hours?.[0], toHour: selection.hours?.[1]
          })
          .pipe(map(statistics => (selection.source === 'PASS' ? [] : statistics.sections)), catchError(() => of([])))
      )
    ),
    { initialValue: [] }
  );
  readonly scene = computed<CityScene>(() => {
    const { line, mode, hours } = this.selection();
    const counts = new Map(this.sections().map(section => [`${section.lineCode}/${this.network.stopIndex(section.lineCode, section.sectionCode)}`, section.accepted + section.refused]));
    const highest = Math.max(1, ...counts.values());
    const captions = this.network.lines().filter(l => !mode || l.mode === mode);
    return {
      key: `${line ?? ''}/${mode ?? ''}`,
      state: {
        hour: hours ? hours[0] + 0.5 : 10, focus: line, curtain: true, vehicles: false, hidden: mode ? this.network.lines().filter(l => l.mode !== mode).map(l => l.lineCode) : null,
        flow: (code, stop) => ((counts.get(`${code}/${stop}`) ?? 0) / highest) ** 0.8 * 4200,
        colors: Object.fromEntries(this.network.lines().map(l => [l.lineCode, l.color]))
      },
      camera: city => {
        const paths = (line ? [line] : captions.map(l => l.lineCode)).flatMap(code => city.lines[code]?.P ?? []);
        return city.fit(paths.length ? paths : Object.values(city.lines).flatMap(l => l.P), { az: -0.35, el: 0.56, extra: 4200 });
      },
      labels: city => {
        const known = this.network.captions(city).filter(caption => (!mode || caption.mode === mode) && (!line || caption.code === line));
        return [
          ...lineLabelsOf(city.lines, known, line),
          ...stopLabelsOf(city.lines, known, line ? { priority: 60, until: 30 } : {}),
          ...placeLabelsOf((longitude, latitude) => this.city.toMeters(longitude, latitude))
        ];
      }
    };
  });

  constructor() {
    void this.network.load();
    const line = inject(ActivatedRoute).snapshot.queryParamMap.get('ligne');
    if (line) this.selection.update(selection => ({ ...selection, line }));
    // Les anciens points restent à l'écran pendant une lecture : ils se rangent ensuite, sans page blanche.
    effect(() => {
      const reading = this.reading();
      if (reading && !reading.failed) this.shown.set(reading);
    });
  }

  choose([first, last]: readonly [string, string]): void {
    if (this.view() === 'hours') this.chooseHours(Number(first), Number(last));
    else if (this.view() === 'lines') this.toggle('line', first);
    else if (this.view() === 'products') this.toggle('product', first);
  }

  chooseHours(a: number, b: number): void {
    const range: [number, number] = hourRank(a) <= hourRank(b) ? [a, b] : [b, a];
    const current = this.selection().hours;
    this.refine({ hours: current && current[0] === range[0] && current[1] === range[1] ? null : range });
  }

  toggle(key: 'line' | 'product', value: string): void {
    this.refine({ [key]: this.selection()[key] === value ? null : value });
  }

  /** Une ligne ou un mode, dans la même liste de la phrase. */
  chooseLines(value: string): void {
    const mode = value.startsWith('mode:') ? (value.slice(5) as TransportMode) : null;
    this.refine({ mode, line: mode || !value ? null : value });
  }

  chooseProduct(value: string): void {
    this.refine({ product: value || null });
  }

  chooseSource(value: string): void {
    this.refine({ source: (value || null) as PassageSource | null });
  }

  chooseDay(day: string): void {
    if (!day) return;
    this.day.set(day);
    this.periodKey.set('day');
    if (this.view() === 'year') this.view.set('hours');
  }

  clear(): void {
    this.selection.set(WHOLE);
  }

  private refine(part: Partial<Selection>): void {
    const next = { ...this.selection(), ...part };
    this.selection.set(next.hours || next.mode || next.line || next.product || next.source ? next : WHOLE);
  }

  private readUntilToday(key: 'week' | 'year') {
    return toSignal(toObservable(this.today).pipe(filter(Boolean), switchMap(today => this.read(periodOf(key, today, today)))), { initialValue: null });
  }

  private read(filter: StatisticsFilter) {
    return this.api.statistics(this.session.organization(), filter).pipe(catchError(() => of(null)));
  }

  private keep(cells: readonly PassageCell[]): PassageCell[] {
    return cells.filter(cell => matches(cell, this.selection(), this.modeOf));
  }

  private productName(code: string): string {
    return code === UNKNOWN_PRODUCT ? 'Vente pas encore reçue' : (this.products().find(product => product.code === code)?.name ?? code);
  }

  private title(key: string): string {
    switch (this.view()) {
      case 'hours':
        return `${key}\u00a0h`;
      case 'lines':
      case 'city':
        return this.network.shortName(key);
      case 'products':
        return this.productName(key);
      case 'answers':
        return key === ACCEPTED ? 'Acceptés' : refusalName(key);
      case 'year':
        return formatDay(key);
    }
  }

  private readFacts(): { view: RidershipView; title: string; detail: string }[] {
    const cells = this.picked();
    const sum = total(cells);
    if (!sum) return [];
    const facts: { view: RidershipView; title: string; detail: string }[] = [];
    const selection = this.selection();
    if (!selection.hours) {
      const [hour, count] = totalsBy(cells, cell => cell.hour)[0];
      facts.push({ view: 'hours', title: `La pointe est à ${hour}\u00a0h`, detail: `${formatPlural(count, 'passage')}, ${formatShare(count / sum)} du total.` });
    }
    if (!selection.line) {
      const [line, count] = totalsBy(cells, cell => cell.lineCode)[0];
      facts.push({ view: 'lines', title: line === UNKNOWN_LINE ? 'Des bus sans ligne en tête' : `La ligne ${line} est en tête`, detail: `${this.network.shortName(line)} fait ${formatShare(count / sum)} des passages.` });
    }
    const refused = totalsBy(cells, cell => cell.refusal);
    const refusedSum = refused.reduce((all, [, count]) => all + count, 0);
    // Un autocollant ne refuse jamais : sans borne, la part des refus n'a pas de sens.
    const shown = cells.filter(atTerminal);
    if (shown.length) facts.push(
      refusedSum
        ? { view: 'answers', title: `${formatShare(refusedSum / total(shown))} de refus`, detail: `Premier motif : ${refusalName(refused[0][0]).toLowerCase()}, ${formatCount(refused[0][1])} fois.` }
        : { view: 'answers', title: 'Aucun refus', detail: 'Tout ce qui a été présenté aux bornes est passé.' }
    );
    if (!selection.product) {
      const products = totalsBy(cells, productOf);
      if (products.length) facts.push({ view: 'products', title: this.productName(products[0][0]), detail: `Le titre le plus utilisé : ${formatShare(products[0][1] / sum)} des passages.` });
    }
    return facts;
  }
}
