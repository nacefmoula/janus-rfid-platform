import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { formatDay } from '../../core/utils/service-day';

export interface DayBar {
  readonly day: string;
  readonly value: number;
}

const WEEKDAYS = ['dimanche', 'lundi', 'mardi', 'mercredi', 'jeudi', 'vendredi', 'samedi'];

/** Une barre par journée, à choisir pour lire cette journée seule. La valeur est toujours écrite dans son intitulé. */
@Component({
  selector: 'app-day-bars',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ol [style.--n]="bars().length">
      @for (bar of bars(); track bar.day) {
        <li>
          <button type="button" [attr.aria-pressed]="chosen() === bar.day" [attr.aria-label]="bar.name + ' : ' + format()(bar.value)" (click)="choose.emit(chosen() === bar.day ? null : bar.day)">
            <em>{{ format()(bar.value) }}</em><i [style.height.%]="bar.height"></i>
          </button>
          @if (bar.tick) {
            <span aria-hidden="true">{{ bar.tick }}</span>
          }
        </li>
      }
    </ol>
  `,
  styles: `
    :host { display: block; }
    ol { display: flex; align-items: stretch; gap: clamp(1px, calc(24px / var(--n)), 6px); height: 100%; min-height: 208px; margin: 0; padding: 0 0 22px; list-style: none; }
    li { position: relative; flex: 1; min-width: 0; }
    button { position: relative; display: flex; align-items: flex-end; width: 100%; height: 100%; padding: 26px 0 0; border: 0; background: none; }
    i { width: 100%; min-height: 2px; border-radius: 4px 4px 0 0; background: #2c56a8; transition: background 0.15s; }
    button:hover i, button:focus-visible i { background: var(--ink); }
    ol:has([aria-pressed='true']) i { background: #b9c6df; }
    ol [aria-pressed='true'] i { background: var(--ink); }
    em { position: absolute; z-index: 1; top: 0; left: 50%; display: none; padding: 1px 8px; border-radius: 8px; background: var(--ink); color: #fff; font-size: 13.5px; font-style: normal; font-weight: 600; white-space: nowrap; transform: translateX(-50%); }
    button:hover em, button:focus-visible em, [aria-pressed='true'] em { display: block; }
    li:first-child em { left: 0; transform: none; }
    li:last-child em { right: 0; left: auto; transform: none; }
    span { position: absolute; bottom: -22px; left: 50%; color: var(--ink-3); font-size: 13px; white-space: nowrap; transform: translateX(-50%); }
    li:first-child span { left: 0; transform: none; }
  `
})
export class DayBarsComponent {
  readonly days = input.required<readonly DayBar[]>();
  readonly format = input<(value: number) => string>(String);
  readonly chosen = input<string | null>(null);
  readonly choose = output<string | null>();

  readonly bars = computed(() => {
    const days = this.days();
    const highest = Math.max(1, ...days.map(day => day.value));
    // Au plus huit repères, pour qu'aucun ne touche son voisin.
    const step = Math.ceil(days.length / 8);
    return days.map((day, index) => ({
      ...day,
      height: (Math.max(0, day.value) / highest) * 100,
      name: `${WEEKDAYS[new Date(`${day.day}T00:00:00Z`).getUTCDay()]} ${formatDay(day.day)}`,
      tick: index % step === 0 && index + step / 2 < days.length ? formatDay(day.day).slice(0, 5) : ''
    }));
  });
}
