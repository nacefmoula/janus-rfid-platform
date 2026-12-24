import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { TravellerTrip } from '../../core/models/traveller.model';
import { formatLongDay, formatTime } from '../../core/utils/format';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';
import { PocketStage } from '../../shell/pocket-stage.service';
import { TravellerStore } from './traveller.store';

/** Les trajets du voyageur, jour par jour. Toucher un trajet montre l'arrêt dans la ville. */
@Component({
  selector: 'app-traveller-trips',
  imports: [LineBadgeComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1>Mes trajets</h1>
    @if (store.trips.error()) {
      <p class="notice bad" role="alert">{{ store.trips.error() }} <button type="button" class="btn-link" (click)="store.readTrips()">Réessayer</button></p>
    } @else if (store.trips.value(); as trips) {
      <p>À jour à {{ time(trips.asOf) }}. Vos derniers trajets peuvent apparaître plus tard.</p>
      @if (trips.since) {
        <p class="notice">Votre accès a été refait le {{ longDay(trips.since.slice(0, 10)).toLowerCase() }}. Pour vous protéger, vos trajets d'avant ne sont plus montrés.</p>
      }
      @for (day of days(); track day.day) {
        <section>
          <h2>{{ day.day === store.today() ? "Aujourd'hui" : longDay(day.day) }}</h2>
          <ol>
            @for (trip of day.trips; track trip.at) {
              <li [style.--c]="store.lines.color(trip.lineCode)">
                <button type="button" [attr.aria-pressed]="trip === chosen()" (click)="chosen.set(trip)">
                  <time>{{ time(trip.at) }}</time><app-line-badge [code]="trip.lineCode" [color]="store.lines.color(trip.lineCode)" /><span>{{ store.lines.stopName(trip.lineCode, trip.sectionCode) }}</span>
                </button>
              </li>
            }
          </ol>
        </section>
      } @empty {
        <p class="notice warn">Aucun trajet reçu pour vos cartes.</p>
      }
    } @else {
      <p role="status">Lecture de vos trajets…</p>
    }
  `,
  styleUrl: '../field/field.shared.css',
  styles: `
    h2 { margin-bottom: 8px; font-size: 17px; }
    ol { overflow: hidden; border-radius: 18px; background: #fff; }
    li + li { border-top: 1px solid var(--rule); }
    button { display: flex; align-items: center; gap: 12px; width: 100%; min-height: 54px; padding: 8px 16px; border: 0; background: none; color: var(--ink); font: inherit; text-align: left; cursor: pointer; }
    button:hover { background: #f3f6fa; }
    button[aria-pressed='true'] { box-shadow: inset 4px 0 0 var(--c); }
    time { color: var(--ink-2); font-variant-numeric: tabular-nums; }
    button span { font-weight: 600; }
  `
})
export class TravellerTripsComponent {
  readonly store = inject(TravellerStore);
  readonly time = formatTime;
  readonly longDay = formatLongDay;
  readonly chosen = signal<TravellerTrip | null>(null);
  readonly days = computed(() => {
    const days = new Map<string, TravellerTrip[]>();
    for (const trip of this.store.trips.value()?.trips ?? []) {
      const trips = days.get(trip.serviceDay);
      if (trips) trips.push(trip);
      else days.set(trip.serviceDay, [trip]);
    }
    return [...days].map(([day, trips]) => ({ day, trips }));
  });

  constructor() {
    const stage = inject(PocketStage);
    effect(() => {
      const trip = this.chosen() ?? this.store.trips.value()?.trips[0];
      stage.show(this.store.scene(trip ? { line: trip.lineCode, stop: trip.sectionCode } : null), this.chosen() !== null);
    });
  }
}
