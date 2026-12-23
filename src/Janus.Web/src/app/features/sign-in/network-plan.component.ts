import { ChangeDetectionStrategy, Component } from '@angular/core';
import { PLAN_LINES, PLAN_WATER } from './network-plan.data';

/** Lieux nommés sur le plan : nom, puis position dans le repère du dessin. */
const PLACES: readonly (readonly [string, number, number])[] = [
  ['Tunis', -180, -30],
  ['L’Ariana', -60, -760],
  ['La Marsa', 1140, -985],
  ['La Goulette', 1010, -110],
  ['Ben Arous', 330, 520],
  ['La Manouba', -1010, -260],
  ['El Mourouj', 40, 985]
];

/** Plan des douze lignes du Grand Tunis, dessiné en place : il part avec la page et ne demande rien au réseau. */
@Component({
  selector: 'app-network-plan',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <svg viewBox="-1390 -1290 2780 2540" preserveAspectRatio="xMidYMid slice" role="img" aria-label="Plan des lignes de métro, de TGM et de bus du Grand Tunis">
      <path class="water" [attr.d]="water" />
      <g fill="none" stroke-linecap="round" stroke-linejoin="round">
        @for (line of lines; track line.code) {
          <path class="line" [class.bus]="line.mode === 'bus'" pathLength="1" [attr.d]="line.path" [attr.stroke]="line.color" [style.animation-delay.ms]="$index * 60" />
        }
      </g>
      <g class="stops">
        @for (line of lines; track line.code) {
          @if (line.mode !== 'bus') {
            @for (stop of line.stops; track $index) {
              <circle [attr.cx]="stop[0]" [attr.cy]="stop[1]" r="9" [attr.stroke]="line.color" />
            }
          }
        }
      </g>
      <g class="places">
        @for (place of places; track place.name) {
          <g [attr.transform]="place.transform">
            <rect [attr.width]="place.width" height="60" [attr.x]="-place.width / 2" y="-30" rx="14" />
            <text text-anchor="middle" y="12">{{ place.name }}</text>
          </g>
        }
      </g>
    </svg>
    <small class="credit">© OpenStreetMap contributors</small>
  `,
  styles: `
    :host {
      display: block;
      position: relative;
      overflow: hidden;
      background: #eef1f6;
    }
    svg {
      display: block;
      width: 100%;
      height: 100%;
    }
    .water {
      fill: #cfe1ec;
    }
    .line {
      stroke-width: 15;
      stroke-dasharray: 1;
      animation: draw 1.1s var(--ease) backwards;
    }
    .line.bus {
      stroke-width: 7;
    }
    .stops circle {
      fill: #fff;
      stroke-width: 5;
    }
    .places rect {
      fill: #fff;
    }
    .places text {
      fill: #0e1a33;
      font: 600 34px var(--text);
    }
    .credit {
      position: absolute;
      left: 0;
      bottom: 0;
      padding: 3px 10px;
      border-radius: 0 8px 0 0;
      background: #fff;
      color: var(--ink-2);
      font-size: 12.5px;
    }
    @keyframes draw {
      from {
        stroke-dashoffset: 1;
      }
    }
  `
})
export class NetworkPlanComponent {
  readonly water = PLAN_WATER;
  readonly lines = PLAN_LINES;
  readonly places = PLACES.map(([name, x, y]) => ({ name, transform: `translate(${x} ${y})`, width: name.length * 18 + 44 }));
}
