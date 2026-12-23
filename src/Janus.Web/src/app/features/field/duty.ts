import { Injectable, computed, inject, signal } from '@angular/core';
import { CityScene } from '../../city/city-stage.component';
import { stopLabelsOf } from '../../city/labels';
import { InspectionDay } from '../../core/models/field.model';
import { FieldApiService } from '../../core/services/field-api.service';
import { NetworkService } from '../../core/services/network.service';
import { SessionService } from '../../core/services/session.service';
import { Reading } from '../../core/utils/reading';

export interface Place {
  readonly line: string;
  readonly stop: string;
}

const STORED = 'janus.controle';

/** Le service du contrôleur : la ligne et l'arrêt où il est monté, et sa journée. Une page rechargée retrouve la ligne et l'arrêt. */
@Injectable({ providedIn: 'root' })
export class FieldDuty {
  private readonly api = inject(FieldApiService);
  readonly network = inject(NetworkService);

  private readonly login = inject(SessionService).account()?.login;
  readonly place = signal<Place | null>(read(this.login));
  readonly day = new Reading<InspectionDay>();
  readonly line = computed(() => this.network.line(this.place()?.line ?? ''));
  readonly stopName = computed(() => (this.place() ? this.network.stopName(this.place()!.line, this.place()!.stop) : ''));
  readonly nextStop = computed(() => {
    const place = this.place();
    return place ? (this.line()?.sections[this.network.stopIndex(place.line, place.stop) + 1] ?? null) : null;
  });

  /** Le véhicule du contrôleur dans la ville, à son arrêt ; toute la ville tant qu'il n'a pas commencé. */
  readonly scene = computed<CityScene>(() => {
    const place = this.place();
    const index = place ? this.network.stopIndex(place.line, place.stop) : -1;
    const code = index < 0 ? null : place!.line;
    return {
      key: code ? `duty-${code}-${index}` : 'duty',
      state: { hour: 10.5, focus: code, colors: Object.fromEntries(this.network.lines().map(line => [line.lineCode, line.color])) },
      camera: city => {
        const line = code ? city.lines[code] : undefined;
        const at = line?.s[index];
        return line && at !== undefined ? { ...line.at(at), d: 1300, az: 0.5, el: 0.6 } : city.fit(Object.values(city.lines).flatMap(l => l.P), { az: 0.35, el: 0.86 });
      },
      labels: city => (code ? stopLabelsOf(city.lines, this.network.captions(city).filter(caption => caption.code === code), { priority: 60, until: 40 }) : []),
      fleet: code ? [{ id: 'moi', line: code, stop: index }] : []
    };
  });

  move(place: Place | null): void {
    this.place.set(place);
    if (place) sessionStorage.setItem(STORED, JSON.stringify({ ...place, login: this.login }));
    else sessionStorage.removeItem(STORED);
  }

  readDay(): void {
    void this.day.load(this.api.day());
  }
}

/** Le lieu gardé par la même personne ; celui d'un collègue ne compte pas. */
function read(login: string | undefined): Place | null {
  try {
    const place = JSON.parse(sessionStorage.getItem(STORED) ?? 'null') as Partial<Place & { login: string }> | null;
    return place?.login === login && typeof place?.line === 'string' && typeof place.stop === 'string' ? { line: place.line, stop: place.stop } : null;
  } catch {
    return null;
  }
}
