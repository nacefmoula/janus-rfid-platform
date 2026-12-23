import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { LineVersion, ReferentialStatus, SectionInput, TransportMode } from '../../core/models/referential.model';
import { MODE_NAMES } from '../../core/services/network.service';
import { ReferentialApiService } from '../../core/services/referential-api.service';
import { SessionService } from '../../core/services/session.service';
import { apiErrorCode } from '../../core/utils/api-errors';
import { addDays, formatDay } from '../../core/utils/service-day';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';
import { referentialErrorMessage } from '../referential/shared/referential-errors';
import { checkCode, checkName, checkOpenDay, checkReason, firstError, normalizeCode } from '../referential/shared/referential-rules';

const MAX_STOPS = 64;
const DEFAULT_COLORS: Readonly<Record<TransportMode, string>> = { METRO: '#0a74c4', TRAIN: '#00797c', BUS: '#3346a8' };

interface Stop extends SectionInput {
  readonly key: number;
}

/** Nouvelle ligne, ou nouvelle version d'une ligne : rien ne change avant le lendemain, et l'ancienne version reste écrite. */
@Component({
  selector: 'app-line-editor',
  imports: [IconComponent, LineBadgeComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './line-editor.component.html',
  styleUrl: './line-editor.component.css'
})
export class LineEditorComponent {
  private readonly api = inject(ReferentialApiService);
  private readonly session = inject(SessionService);

  /** Dernière version publiée ; nulle pour une nouvelle ligne. */
  readonly latest = input.required<LineVersion | null>();
  readonly today = input.required<string>();
  readonly published = output<LineVersion>();
  readonly cancelled = output();
  /** Une autre version a été publiée pendant la saisie. */
  readonly outdated = output();

  readonly modes = Object.entries(MODE_NAMES) as [TransportMode, string][];
  readonly formatDay = formatDay;
  readonly maxStops = MAX_STOPS;

  readonly code = signal('');
  readonly name = signal('');
  readonly mode = signal<TransportMode>('BUS');
  readonly color = signal(DEFAULT_COLORS.BUS);
  readonly status = signal<ReferentialStatus>('ACTIVE');
  readonly stops = signal<readonly Stop[]>([]);
  readonly day = signal('');
  readonly reason = signal('');
  readonly saving = signal(false);
  readonly error = signal('');

  readonly minDay = computed(() => addDays(this.today(), 1));
  /** Version déjà publiée mais pas encore en vigueur : la publication la remplace. */
  readonly pending = computed(() => {
    const latest = this.latest();
    return latest && latest.effectiveFrom > this.today() ? latest : null;
  });
  private nextKey = 0;
  private loadedCode = '';

  constructor() {
    effect(() => {
      const latest = this.latest();
      untracked(() => this.fill(latest));
    });
  }

  chooseMode(mode: TransportMode): void {
    const wasDefault = Object.values(DEFAULT_COLORS).includes(this.color());
    this.mode.set(mode);
    if (wasDefault) this.color.set(DEFAULT_COLORS[mode]);
  }

  addStop(): void {
    this.stops.update(stops => (stops.length < MAX_STOPS ? [...stops, this.stop('', '')] : stops));
  }

  editStop(key: number, change: Partial<SectionInput>): void {
    this.stops.update(stops => stops.map(stop => (stop.key === key ? { ...stop, ...change } : stop)));
  }

  removeStop(key: number): void {
    this.stops.update(stops => stops.filter(stop => stop.key !== key));
  }

  moveStop(index: number, offset: -1 | 1): void {
    this.stops.update(stops => {
      const moved = [...stops];
      [moved[index], moved[index + offset]] = [moved[index + offset], moved[index]];
      return moved;
    });
  }

  save(event: Event): void {
    event.preventDefault();
    if (this.saving()) return;
    const error = this.check();
    this.error.set(error ?? '');
    if (error) return;
    const latest = this.latest();
    const code = normalizeCode(this.code());
    const common = {
      name: this.name().trim(),
      effectiveFrom: this.day(),
      sections: this.status() === 'ACTIVE' ? this.stops().map(stop => ({ code: normalizeCode(stop.code), name: stop.name.trim() })) : [],
      reason: this.reason().trim(),
      mode: this.mode(),
      color: this.color().toUpperCase()
    };
    this.saving.set(true);
    const request = latest
      ? this.api.publishLineVersion(this.session.organization(), code, { baseVersion: latest.version, status: this.status(), ...common })
      : this.api.createLine(this.session.organization(), { code, ...common });
    request.subscribe({
      next: version => {
        this.saving.set(false);
        this.published.emit(version);
      },
      error: (failure: HttpErrorResponse) => {
        this.saving.set(false);
        this.error.set(referentialErrorMessage(failure));
        if (apiErrorCode(failure) === 'stale_version') this.outdated.emit();
      }
    });
  }

  /** Remplit la fiche. Après une version publiée par quelqu'un d'autre, la saisie en cours est gardée. */
  private fill(latest: LineVersion | null): void {
    if (latest && latest.lineCode === this.loadedCode) return;
    this.loadedCode = latest?.lineCode ?? '';
    this.code.set(latest?.lineCode ?? '');
    this.name.set(latest?.name ?? '');
    this.mode.set(latest?.mode ?? 'BUS');
    this.color.set(latest?.color.toLowerCase() ?? DEFAULT_COLORS.BUS);
    this.status.set(latest?.status ?? 'ACTIVE');
    this.stops.set((latest?.sections ?? [{ code: '', name: '' }, { code: '', name: '' }]).map(({ code, name }) => this.stop(code, name)));
    this.day.set(this.pending()?.effectiveFrom ?? this.minDay());
    this.reason.set('');
    this.error.set('');
  }

  private stop(code: string, name: string): Stop {
    return { key: this.nextKey++, code, name };
  }

  private check(): string | null {
    return firstError(
      checkCode(this.code(), 'Numéro de la ligne'),
      checkName(this.name(), 'Nom de la ligne'),
      this.status() === 'ACTIVE' ? this.checkStops() : null,
      checkOpenDay(this.day(), this.today()),
      checkReason(this.reason())
    );
  }

  private checkStops(): string | null {
    const stops = this.stops();
    if (!stops.length) return 'Une ligne en service a au moins un arrêt.';
    if (new Set(stops.map(stop => normalizeCode(stop.code))).size !== stops.length) return "Deux arrêts ont le même code.";
    return firstError(...stops.flatMap((stop, index) => [checkCode(stop.code, `Code de l'arrêt ${index + 1}`), checkName(stop.name, `Nom de l'arrêt ${index + 1}`)]));
  }
}
