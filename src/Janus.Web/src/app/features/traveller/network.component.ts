import { ChangeDetectionStrategy, Component, effect, inject, signal } from '@angular/core';
import { MODE_NAMES } from '../../core/services/network.service';
import { formatLongDay } from '../../core/utils/format';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';
import { PocketStage } from '../../shell/pocket-stage.service';
import { TravellerStore } from './traveller.store';

/** Les lignes et leurs arrêts, avec la ville en trois dimensions, même sur un téléphone. */
@Component({
  selector: 'app-traveller-network',
  imports: [LineBadgeComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1>Les lignes</h1>
    @if (store.network.error()) {
      <p class="notice bad" role="alert">{{ store.network.error() }} <button type="button" class="btn-link" (click)="store.readNetwork()">Réessayer</button></p>
    } @else {
      @if (store.network.value()?.nextHoliday; as holiday) {
        <p>Prochain jour férié : {{ holiday.name }}, {{ longDay(holiday.day).toLowerCase() }}.</p>
      }
      <ul>
        @for (line of store.lines.lines(); track line.lineCode) {
          <li [style.--c]="line.color">
            <button type="button" [attr.aria-expanded]="line.lineCode === open()" (click)="choose(line.lineCode)">
              <app-line-badge [code]="line.lineCode" [color]="line.color" /><span><b>{{ line.sections[0].name }}, {{ store.lines.shortName(line.lineCode) }}</b><small>{{ modes[line.mode] }}, {{ line.sections.length }} arrêts</small></span>
            </button>
            @if (line.lineCode === open()) {
              <ol>
                @for (stop of line.sections; track stop.code) {
                  <li><button type="button" [attr.aria-pressed]="stop.code === stopCode()" (click)="stopCode.set(stop.code === stopCode() ? '' : stop.code)">{{ stop.name }}</button></li>
                }
              </ol>
            }
          </li>
        }
      </ul>
    }
  `,
  styleUrl: '../field/field.shared.css',
  styles: `
    ul { display: grid; gap: 8px; }
    ul > li { overflow: hidden; border-radius: 18px; background: #fff; }
    button { width: 100%; border: 0; background: none; color: var(--ink); font: inherit; text-align: left; cursor: pointer; }
    ul > li > button { display: flex; align-items: center; gap: 14px; min-height: 62px; padding: 8px 16px; }
    button:hover { background: #f3f6fa; }
    b, small { display: block; }
    b { font-weight: 600; line-height: 1.25; }
    small { color: var(--ink-3); font-size: 14px; }
    ol { padding: 2px 16px 14px 27px; }
    ol li { position: relative; padding-left: 26px; }
    ol li::before { content: ''; position: absolute; top: 0; bottom: 0; left: 0; width: 5px; background: var(--c); }
    ol li:first-child::before { top: 50%; }
    ol li:last-child::before { bottom: 50%; }
    ol li::after { content: ''; position: absolute; top: calc(50% - 7px); left: -4.5px; width: 14px; height: 14px; border: 3px solid var(--c); border-radius: 50%; background: #fff; box-sizing: border-box; }
    ol button { min-height: 44px; padding: 0 10px; border-radius: 10px; }
    ol [aria-pressed='true'] { background: var(--fill); font-weight: 650; }
  `
})
export class TravellerNetworkComponent {
  readonly store = inject(TravellerStore);
  readonly longDay = formatLongDay;
  readonly modes = MODE_NAMES;
  readonly open = signal('');
  readonly stopCode = signal('');

  constructor() {
    const stage = inject(PocketStage);
    effect(() => stage.show(this.store.scene(this.open() ? { line: this.open(), stop: this.stopCode() } : null), true));
  }

  choose(code: string): void {
    this.stopCode.set('');
    this.open.update(open => (open === code ? '' : code));
  }
}
