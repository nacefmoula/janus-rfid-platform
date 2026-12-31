import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { catchError, firstValueFrom, map, of, startWith, switchMap } from 'rxjs';
import { CityScene, CityStageComponent } from '../../city/city-stage.component';
import { CityService } from '../../city/city.service';
import { lineLabelsOf, placeLabelsOf, stopLabelsOf } from '../../city/labels';
import { PassageStatistics } from '../../core/models/passage.model';
import { LineVersion } from '../../core/models/referential.model';
import { MODE_NAMES, NetworkService } from '../../core/services/network.service';
import { NotificationService } from '../../core/services/notification.service';
import { PassageApiService } from '../../core/services/passage-api.service';
import { ReferentialApiService } from '../../core/services/referential-api.service';
import { SessionService } from '../../core/services/session.service';
import { formatCount, formatPlural } from '../../core/utils/format';
import { PeriodKey, periodOf } from '../../core/utils/periods';
import { addDays, formatDay } from '../../core/utils/service-day';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';
import { LineEditorComponent } from './line-editor.component';

const PERIODS: readonly (readonly [PeriodKey, string])[] = [['today', "Aujourd'hui"], ['week', '7 jours'], ['month', '30 jours']];

/** Une ligne à la fois : son vrai tracé, l'endroit où l'on monte, et toutes ses versions. */
@Component({
  selector: 'app-lines',
  imports: [CityStageComponent, IconComponent, LineBadgeComponent, LineEditorComponent, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './lines.component.html',
  styleUrl: './lines.component.css'
})
export class LinesComponent {
  readonly network = inject(NetworkService);
  private readonly api = inject(ReferentialApiService);
  private readonly passages = inject(PassageApiService);
  private readonly session = inject(SessionService);
  private readonly notifications = inject(NotificationService);
  private readonly city = inject(CityService);
  private readonly router = inject(Router);

  /** Ligne demandée dans l'adresse. */
  readonly ligne = input<string>();

  readonly periods = PERIODS;
  readonly modeNames = MODE_NAMES;
  readonly count = formatCount;
  readonly plural = formatPlural;
  readonly formatDay = formatDay;
  readonly period = signal<PeriodKey>('today');
  readonly editing = signal<'none' | 'version' | 'new'>('none');
  readonly versions = signal<readonly LineVersion[]>([]);
  readonly failed = signal(false);
  /** Lignes publiées qui ne sont pas encore en service. */
  readonly upcoming = signal<readonly LineVersion[]>([]);

  readonly tabs = computed(() => [...this.network.lines(), ...this.upcoming()]);
  readonly code = computed(() => {
    const asked = this.ligne();
    return asked && this.tabs().some(line => line.lineCode === asked) ? asked : (this.tabs()[0]?.lineCode ?? '');
  });
  readonly line = computed(() => this.tabs().find(line => line.lineCode === this.code()));
  readonly latest = computed(() => this.versions().at(0) ?? null);

  private readonly statistics = toSignal(
    toObservable(computed(() => ({ line: this.code(), today: this.network.serviceDay(), period: this.period() }))).pipe(
      switchMap(({ line, today, period }) =>
        line
          ? this.passages.statistics(this.session.organization(), { ...periodOf(period, today, today), line }).pipe(catchError(() => of(null)), startWith(undefined))
          : of(undefined)
      )
    ),
    { initialValue: undefined as PassageStatistics | null | undefined }
  );
  readonly unread = computed(() => this.statistics() === null);
  readonly total = computed(() => (this.statistics()?.accepted ?? 0) + (this.statistics()?.refused ?? 0));

  /** Autocollants scannés : comptés dans le total, mais sans arrêt connu. */
  readonly scans = computed(() => this.statistics()?.sources.find(source => source.source === 'PASS')?.accepted ?? 0);

  /** Passages aux bornes de chaque arrêt, dans l'ordre du trajet. */
  readonly stops = computed(() => {
    const counts = new Map(this.statistics()?.sections.map(section => [section.sectionCode, section.accepted + section.refused]));
    const stops = (this.line()?.sections ?? []).map(({ code, name }) => ({ code, name, count: counts.get(code) ?? 0 }));
    const highest = Math.max(1, ...stops.map(stop => stop.count));
    return stops.map(stop => ({ ...stop, share: stop.count / highest, top: stop.count === highest }));
  });

  readonly length = signal('');
  readonly scene = computed<CityScene>(() => {
    const code = this.code();
    const line = this.line();
    return {
      key: `ligne-${code}`,
      state: { hour: 10.7, focus: code, vehicles: false, colors: Object.fromEntries(this.tabs().map(l => [l.lineCode, l.color])) },
      camera: city => {
        const path = city.lines[code];
        this.length.set(path && line?.sections.length === path.s.length ? `${(path.len / 1000).toLocaleString('fr-FR', { maximumFractionDigits: 1 })} km` : '');
        return city.fit(path?.P ?? Object.values(city.lines).flatMap(other => other.P), { az: 0.35, el: 0.72, margin: 1.08 });
      },
      labels: city => {
        const captions = this.network.captions(city).filter(caption => caption.code === code);
        return [
          ...lineLabelsOf(city.lines, captions, code),
          ...stopLabelsOf(city.lines, captions, { priority: 60, until: 30 }),
          ...placeLabelsOf((longitude, latitude) => this.city.toMeters(longitude, latitude))
        ];
      }
    };
  });

  constructor() {
    void this.network.load().then(() => this.readUpcoming());
    effect(() => {
      const code = this.code();
      untracked(() => {
        if (this.editing() === 'version') this.editing.set('none');
        if (code) void this.readVersions(code);
      });
    });
  }

  choose(code: string): void {
    this.editing.set('none');
    void this.router.navigate([], { queryParams: { ligne: code }, replaceUrl: true });
  }

  async edit(): Promise<void> {
    await this.readVersions(this.code());
    if (this.latest()) this.editing.set('version');
  }

  async done(version: LineVersion): Promise<void> {
    this.editing.set('none');
    this.notifications.success(`Ligne ${version.lineCode}, version ${version.version}`, `Elle prend effet le ${formatDay(version.effectiveFrom)}.`);
    await this.network.load(true);
    await this.readUpcoming();
    if (version.lineCode === this.code()) await this.readVersions(version.lineCode);
    else this.choose(version.lineCode);
  }

  async readVersions(code: string): Promise<void> {
    this.failed.set(false);
    try {
      const versions = await firstValueFrom(this.api.getLineVersions(this.session.organization(), code));
      if (code === this.code()) this.versions.set([...versions].sort((a, b) => b.version - a.version));
    } catch {
      this.versions.set([]);
      this.failed.set(true);
    }
  }

  private async readUpcoming(): Promise<void> {
    const later = addDays(this.network.serviceDay(), 365);
    const lines = await firstValueFrom(
      this.api.getLines(this.session.organization(), later).pipe(map(result => result.lines), catchError(() => of([] as LineVersion[])))
    );
    this.upcoming.set(lines.filter(line => line.status === 'ACTIVE' && !this.network.line(line.lineCode)));
  }
}
