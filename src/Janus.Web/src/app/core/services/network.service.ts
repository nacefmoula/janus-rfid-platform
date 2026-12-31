import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import type { City } from '../../city/engine/city.js';
import type { LineCaption } from '../../city/labels';
import { UNKNOWN_LINE } from '../models/passage.model';
import { LineVersion, TransportMode } from '../models/referential.model';
import { CLOCK } from '../utils/clock';
import { serviceDayAt } from '../utils/service-day';
import { ReferentialApiService } from './referential-api.service';
import { SessionService } from './session.service';

export const MODE_NAMES: Readonly<Record<TransportMode, string>> = { METRO: 'Métro', TRAIN: 'Train', BUS: 'Bus' };
const MODE_ORDER: Readonly<Record<TransportMode, number>> = { METRO: 0, TRAIN: 1, BUS: 2 };

/** Couleur d'une ligne inconnue du référentiel, par exemple celle d'une borne mal réglée. */
export const UNKNOWN_LINE_COLOR = '#64708a';

const inOrder = (lines: readonly LineVersion[]): LineVersion[] =>
  [...lines].sort((a, b) => MODE_ORDER[a.mode] - MODE_ORDER[b.mode] || a.lineCode.localeCompare(b.lineCode, 'fr', { numeric: true }));

/** Le réseau de la société : ses lignes en vigueur, chargées une fois et partagées par les écrans. */
@Injectable({ providedIn: 'root' })
export class NetworkService {
  private readonly api = inject(ReferentialApiService);
  private readonly session = inject(SessionService);
  private loading?: Promise<void>;
  private loadedFor = '';

  readonly lines = signal<readonly LineVersion[]>([]);
  /** Journée de service en cours : celle du serveur dès qu'elle est lue. */
  readonly serviceDay = signal(serviceDayAt(inject(CLOCK)()));
  readonly failed = signal(false);
  private readonly byCode = computed(() => new Map(this.lines().map(line => [line.lineCode, line])));

  load(refresh = false): Promise<void> {
    const organization = this.session.organization();
    if (!refresh && this.loading && this.loadedFor === organization) return this.loading;
    this.loadedFor = organization;
    return (this.loading = this.read(organization));
  }

  /** Lignes reçues par un autre chemin : celui du voyageur, qui n'a pas accès au référentiel. */
  adopt(serviceDay: string, lines: readonly LineVersion[]): void {
    this.serviceDay.set(serviceDay);
    this.lines.set(inOrder(lines));
  }

  line(code: string): LineVersion | undefined {
    return this.byCode().get(code);
  }

  color(code: string): string {
    return this.line(code)?.color ?? UNKNOWN_LINE_COLOR;
  }

  /** Nom court d'une ligne : son terminus d'arrivée. */
  shortName(code: string): string {
    return this.line(code)?.sections.at(-1)?.name ?? (code === UNKNOWN_LINE ? 'Bus sans ligne' : `Ligne ${code}`);
  }

  stopIndex(code: string, section: string): number {
    return this.line(code)?.sections.findIndex(stop => stop.code === section) ?? -1;
  }

  stopName(code: string, section: string): string {
    return this.line(code)?.sections.find(stop => stop.code === section)?.name ?? section;
  }

  /** Lignes que la ville sait dessiner : même code et même nombre d'arrêts que le tracé relevé. */
  captions(city: City): LineCaption[] {
    return this.lines()
      .filter(line => city.lines[line.lineCode]?.s.length === line.sections.length)
      .map(line => ({ code: line.lineCode, name: this.shortName(line.lineCode), color: line.color, mode: line.mode, stops: line.sections.map(stop => stop.name) }));
  }

  private async read(organization: string): Promise<void> {
    this.failed.set(false);
    try {
      const { lines, serviceDay } = await firstValueFrom(this.api.getLines(organization));
      this.serviceDay.set(serviceDay);
      this.lines.set(inOrder(lines.filter(line => line.status === 'ACTIVE')));
    } catch {
      this.failed.set(true);
      this.loading = undefined;
    }
  }
}
