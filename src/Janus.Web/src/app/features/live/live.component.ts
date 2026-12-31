import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, exhaustMap, of, timer } from 'rxjs';
import { CityScene, CityStageComponent, ParkedVehicle } from '../../city/city-stage.component';
import type { City } from '../../city/engine/city.js';
import { CityLabel, lineLabelsOf, placeLabelsOf, stopLabelsOf } from '../../city/labels';
import { CityService } from '../../city/city.service';
import { LivePassages, TerminalPosition } from '../../core/models/passage.model';
import { TransportMode } from '../../core/models/referential.model';
import { MODE_NAMES, NetworkService } from '../../core/services/network.service';
import { PassageApiService } from '../../core/services/passage-api.service';
import { SessionService } from '../../core/services/session.service';
import { formatChange, formatCount, formatShare, formatTime } from '../../core/utils/format';
import { refusalName } from '../../core/utils/refusals';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';
import { DayRibbonComponent } from './day-ribbon.component';
import { hourColumns } from '../../core/utils/day-hours';

/** Rythme de lecture : une borne en ligne ou un téléphone envoie ses passages en quelques secondes. */
export const REFRESH_MS = 10_000;

const EMPTY: LivePassages = {
  organizationCode: '', serviceDay: '', at: '', accepted: 0, refused: 0, lastHour: { accepted: 0, refused: 0 }, sameTimeLastWeek: { accepted: 0, refused: 0, boardings: 0 },
  lines: [], sections: [], cells: [], terminals: [], recent: [], passBoardings: 0, buses: 0
};

type Panel = 'lines' | 'passages';

/**
 * Le réseau en direct. Chaque véhicule dessiné est une borne réelle, posée à l'arrêt de son dernier passage : rien n'est
 * simulé entre deux passages. Le relief montre les passages du jour à chaque arrêt. Un autocollant scanné compte dans les totaux, mais il ne
 * connaît pas son arrêt : son bus n'est jamais dessiné.
 */
@Component({
  selector: 'app-live',
  imports: [CityStageComponent, DayRibbonComponent, IconComponent, LineBadgeComponent, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './live.component.html',
  styleUrl: './live.component.css'
})
export class LiveComponent {
  readonly network = inject(NetworkService);
  private readonly api = inject(PassageApiService);
  private readonly session = inject(SessionService);
  private readonly city = inject(CityService);

  /** Borne à suivre, demandée dans l'adresse. */
  readonly borne = input<string>();

  readonly live = signal<LivePassages>(EMPTY);
  readonly loaded = signal(false);
  readonly unreachable = signal(false);

  readonly mode = signal<TransportMode | null>(null);
  readonly focus = signal<string | null>(null);
  readonly hour = signal<number | null>(null);
  readonly relief = signal(false);
  readonly panel = signal<Panel>('lines');
  readonly terminalCode = linkedSignal<string | null>(() => this.borne() ?? null);
  readonly wall = signal(false);

  readonly modes = Object.entries(MODE_NAMES) as [TransportMode, string][];
  readonly count = formatCount;
  readonly time = formatTime;
  readonly refusal = refusalName;

  readonly currentHour = computed(() => (this.live().at ? Number(formatTime(this.live().at).slice(0, 2)) : 12));
  readonly columns = computed(() =>
    hourColumns(
      this.live().cells.filter(cell => this.shows(cell.lineCode)),
      line => this.modeOf(line)
    )
  );

  /** Passages de chaque ligne, sur la journée ou sur l'heure choisie. */
  readonly lines = computed(() => {
    const hour = this.hour();
    const totals = new Map<string, number>();
    for (const cell of this.live().cells) {
      if (hour === null || cell.hour === hour) totals.set(cell.lineCode, (totals.get(cell.lineCode) ?? 0) + cell.count);
    }
    const unknown = [...totals.keys()].filter(code => !this.network.line(code));
    const highest = Math.max(1, ...totals.values());
    return [...this.network.lines().map(line => line.lineCode), ...unknown]
      .filter(code => !this.mode() || this.modeOf(code) === this.mode())
      .map(code => ({ code, name: this.network.shortName(code), color: this.network.color(code), count: totals.get(code) ?? 0, share: (totals.get(code) ?? 0) / highest }));
  });
  readonly total = computed(() => this.lines().reduce((sum, line) => sum + (!this.focus() || line.code === this.focus() ? line.count : 0), 0));
  readonly refusedShare = computed(() => {
    const { accepted, refused, passBoardings } = this.live();
    // Un autocollant ne refuse jamais : la part se lit sur les seules bornes.
    const terminals = accepted + refused - passBoardings;
    return terminals ? formatShare(refused / terminals) : '';
  });
  readonly change = computed(() => {
    const { accepted, refused, passBoardings, sameTimeLastWeek: week } = this.live();
    const terminals = accepted + refused - passBoardings;
    // Des bus qui reçoivent leur autocollant ne sont pas des voyageurs en plus : chaque mesure se compare à elle-même.
    return terminals ? formatChange(terminals, week.accepted + week.refused - week.boardings) : formatChange(passBoardings, week.boardings);
  });
  readonly terminal = computed<TerminalPosition | null>(() => this.live().terminals.find(t => t.terminalCode === this.terminalCode()) ?? null);
  /** Les arrêts autour de la borne suivie, dans l'ordre de la ligne. */
  readonly around = computed(() => {
    const terminal = this.terminal();
    const line = terminal && this.network.line(terminal.lineCode);
    if (!terminal || !line) return [];
    const index = line.sections.findIndex(stop => stop.code === terminal.sectionCode);
    return line.sections.slice(Math.max(0, index - 2), index + 3).map(stop => ({ name: stop.name, here: stop.code === terminal.sectionCode }));
  });
  readonly recent = computed(() => this.live().recent.filter(passage => this.shows(passage.lineCode)));

  readonly scene = computed<CityScene>(() => {
    const focus = this.focus();
    const terminal = this.terminal();
    const hidden = this.mode() ? this.network.lines().filter(line => line.mode !== this.mode()).map(line => line.lineCode) : null;
    return {
      key: terminal ? `t-${terminal.terminalCode}` : focus ? `l-${focus}` : `all-${this.mode() ?? ''}-${this.relief()}`,
      state: {
        hour: this.hour() === null ? this.currentHour() + 0.5 : this.hour()! + 0.5,
        focus,
        hidden,
        curtain: this.relief(),
        vehicles: !this.relief(),
        flow: this.relief() ? this.flow() : null,
        colors: Object.fromEntries(this.network.lines().map(line => [line.lineCode, line.color]))
      },
      camera: city => this.camera(city),
      labels: city => this.labels(city),
      fleet: this.fleet()
    };
  });

  constructor() {
    void this.network.load();
    timer(0, REFRESH_MS)
      .pipe(
        exhaustMap(() => this.api.live(this.session.organization()).pipe(catchError(() => of(null)))),
        takeUntilDestroyed(inject(DestroyRef))
      )
      .subscribe(live => {
        this.unreachable.set(!live);
        if (!live) return;
        this.live.set(live);
        this.loaded.set(true);
      });
  }

  chooseMode(mode: TransportMode | null): void {
    this.mode.set(mode);
    this.focus.set(null);
    this.terminalCode.set(null);
  }

  chooseLine(code: string): void {
    this.terminalCode.set(null);
    this.focus.update(current => (current === code ? null : code));
  }

  chooseLabel(label: CityLabel): void {
    if (label.line) this.chooseLine(label.line);
  }

  follow(terminalCode: string): void {
    this.relief.set(false);
    this.terminalCode.set(terminalCode);
  }

  /** Un bus à autocollant peut ne pas avoir de ligne : il reste un bus. */
  private modeOf(line: string): TransportMode {
    return this.network.line(line)?.mode ?? 'BUS';
  }

  private shows(line: string): boolean {
    return (!this.mode() || this.modeOf(line) === this.mode()) && (!this.focus() || this.focus() === line);
  }

  private fleet(): ParkedVehicle[] {
    return this.live()
      .terminals.filter(terminal => this.shows(terminal.lineCode))
      .map(terminal => ({ id: terminal.terminalCode, line: terminal.lineCode, stop: this.network.stopIndex(terminal.lineCode, terminal.sectionCode) }));
  }

  private flow(): (line: string, stop: number) => number {
    const counts = new Map(this.live().sections.map(section => [`${section.lineCode}/${this.network.stopIndex(section.lineCode, section.sectionCode)}`, section.accepted + section.refused]));
    const highest = Math.max(1, ...counts.values());
    return (line, stop) => ((counts.get(`${line}/${stop}`) ?? 0) / highest)  ** 0.8 * 4200;
  }

  private camera(city: City) {
    const terminal = this.terminal();
    if (terminal) {
      const line = city.lines[terminal.lineCode];
      const distance = line?.s[this.network.stopIndex(terminal.lineCode, terminal.sectionCode)];
      if (distance !== undefined) return { ...line.at(distance), d: 900, az: 0.5, el: 0.62 };
    }
    const codes = this.focus() ? [this.focus()!] : this.network.captions(city).filter(caption => !this.mode() || caption.mode === this.mode()).map(caption => caption.code);
    const points = codes.flatMap(code => city.lines[code]?.P ?? []);
    return points.length ? city.fit(points, { az: 0.35, el: this.relief() ? 0.62 : 0.86, margin: 1.04 }) : city.fit(Object.values(city.lines).flatMap(line => line.P), { az: 0.35, el: 0.86 });
  }

  private labels(city: City): CityLabel[] {
    const captions = this.network.captions(city).filter(caption => this.shows(caption.code));
    return [
      ...lineLabelsOf(city.lines, captions, this.focus()),
      ...stopLabelsOf(city.lines, captions, this.focus() ? { priority: 60, until: 30 } : {}),
      ...placeLabelsOf((longitude, latitude) => this.city.toMeters(longitude, latitude))
    ];
  }
}
