import { Injectable, computed, inject } from '@angular/core';
import { CityScene } from '../../city/city-stage.component';
import { lineLabelsOf, stopLabelsOf } from '../../city/labels';
import { LineVersion } from '../../core/models/referential.model';
import { TravellerCards, TravellerNetwork, TravellerTrips } from '../../core/models/traveller.model';
import { NetworkService } from '../../core/services/network.service';
import { TravellerApiService } from '../../core/services/traveller-api.service';
import { Reading } from '../../core/utils/reading';
import { isLost, remindersOf } from './reminders';

/** Ce que le voyageur lit de lui-même : ses cartes, ses trajets et le réseau. Lu une fois, partagé par ses quatre écrans. */
@Injectable()
export class TravellerStore {
  private readonly api = inject(TravellerApiService);
  readonly lines = inject(NetworkService);

  readonly cards = new Reading<TravellerCards>();
  readonly trips = new Reading<TravellerTrips>();
  readonly network = new Reading<TravellerNetwork>();

  readonly today = computed(() => this.cards.value()?.serviceDay ?? '');
  /** La carte qui sert : la plus récente qui n'est ni perdue ni volée, sinon la plus récente. */
  readonly card = computed(() => {
    const cards = this.cards.value()?.cards ?? [];
    return cards.find(card => !isLost(card)) ?? cards.at(0) ?? null;
  });
  readonly others = computed(() => (this.cards.value()?.cards ?? []).filter(card => card !== this.card()));
  readonly reminders = computed(() => remindersOf(this.cards.value(), this.network.value()));

  constructor() {
    this.readCards();
    this.readTrips();
    void this.readNetwork();
  }

  readCards(): void {
    void this.cards.load(this.api.cards());
  }

  readTrips(): void {
    void this.trips.load(this.api.trips());
  }

  async readNetwork(): Promise<void> {
    const network = await this.network.load(this.api.network());
    if (network) this.lines.adopt(network.serviceDay, network.lines.map(asLine));
  }

  /** La ville tournée vers un arrêt, vers une ligne, ou vers tout le réseau. */
  scene(place: { line: string; stop?: string } | null, hour = 10.5): CityScene {
    const { lines } = this;
    const code = place && lines.line(place.line) ? place.line : null;
    const index = code && place?.stop ? lines.stopIndex(code, place.stop) : -1;
    return {
      key: `traveller-${code ?? ''}-${index}`,
      state: { hour, focus: code, colors: Object.fromEntries(lines.lines().map(line => [line.lineCode, line.color])) },
      camera: city => {
        const line = code ? city.lines[code] : undefined;
        if (line && line.s[index] !== undefined) return { ...line.at(line.s[index]), d: 1500, az: 0.6, el: 0.55 };
        return city.fit(line ? line.P : Object.values(city.lines).flatMap(l => l.P), { az: 0.35, el: 0.8, margin: 1.05 });
      },
      labels: city => {
        const captions = lines.captions(city);
        return code ? stopLabelsOf(city.lines, captions.filter(caption => caption.code === code), { priority: 60, until: 45 }) : lineLabelsOf(city.lines, captions, null).map(label => ({ ...label, action: false }));
      }
    };
  }
}

const asLine = (line: TravellerNetwork['lines'][number]): LineVersion => ({
  lineCode: line.code, organizationCode: '', mode: line.mode, color: line.color, defaultSectionCode: null, version: 0, effectiveFrom: '', status: 'ACTIVE', name: line.name,
  reason: '', createdBy: '', createdAt: '', sections: line.stops.map((stop, position) => ({ ...stop, position }))
});
