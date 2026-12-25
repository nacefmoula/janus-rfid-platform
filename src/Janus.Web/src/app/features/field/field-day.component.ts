import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { formatCount, formatLongDay, formatTime } from '../../core/utils/format';
import { refusalName } from '../../core/utils/refusals';
import { LineBadgeComponent } from '../../shared/components/line-badge/line-badge.component';
import { PocketStage } from '../../shell/pocket-stage.service';
import { FieldDuty } from './duty';

/** La journée du contrôleur : ce qu'il a contrôlé, du plus récent au plus ancien. */
@Component({
  selector: 'app-field-day',
  imports: [LineBadgeComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1>Ma journée</h1>
    @if (duty.day.error()) {
      <p class="notice bad" role="alert">{{ duty.day.error() }} <button type="button" class="btn-link" (click)="duty.readDay()">Réessayer</button></p>
    }
    @if (duty.day.value(); as day) {
      <p>{{ longDay(day.serviceDay) }}</p>
      <div class="figures">
        <div><b>{{ count(day.checked) }}</b><span>{{ day.checked === 1 ? 'contrôle' : 'contrôles' }}</span></div>
        <div><b>{{ count(day.checked - day.accepted) }}</b><span>pas en règle</span></div>
        <div><b>{{ count(day.reports) }}</b><span>{{ day.reports === 1 ? 'envoi' : 'envois' }}</span></div>
      </div>
      @if (day.checked) {
        <div class="bar" role="img" [attr.aria-label]="day.accepted + ' en règle sur ' + day.checked"><i [style.flex-grow]="day.accepted"></i><i class="out" [style.flex-grow]="day.checked - day.accepted"></i></div>
      }
      <ul class="feed">
        @for (check of day.items; track check.checkedAt + check.id) {
          <li>
            <app-line-badge [code]="check.lineCode" [color]="duty.network.color(check.lineCode)" />
            <div><b [class.out]="!check.accepted">{{ check.accepted ? 'En règle' : reason(check.reason) }}</b>
              <small>{{ time(check.checkedAt) }}, {{ duty.network.stopName(check.lineCode, check.sectionCode) }}, {{ check.passId === null ? 'carte … ' + check.cardEnd : 'titre sur téléphone ou papier' }}{{ check.reported ? ', constat envoyé' : '' }}</small></div>
          </li>
        } @empty {
          <li class="none">Aucun contrôle aujourd'hui.</li>
        }
      </ul>
      @if (day.items.length < day.checked) {
        <p>Les {{ day.items.length }} derniers contrôles sont affichés.</p>
      }
    } @else if (duty.day.busy()) {
      <p role="status">Lecture de votre journée…</p>
    }
  `,
  styleUrl: './field.shared.css',
  styles: `
    .figures { display: grid; grid-template-columns: repeat(3, 1fr); gap: 8px; }
    .figures div { padding: 14px 12px 12px; border-radius: 18px; background: #fff; }
    .figures b { display: block; font: 700 34px/1 var(--display); letter-spacing: -0.03em; }
    .figures span { color: var(--ink-2); font-size: 14.5px; }
    .bar { display: flex; gap: 3px; height: 10px; }
    .bar i { flex-basis: 0; border-radius: 5px; background: var(--ok); }
    .bar i.out { background: var(--bad-strong); }
    li { display: flex; gap: 12px; align-items: center; }
    li b { font-weight: 600; }
    li .out { color: var(--bad); }
    .none { color: var(--ink-2); }
  `
})
export class FieldDayComponent {
  readonly duty = inject(FieldDuty);
  readonly count = formatCount;
  readonly longDay = formatLongDay;
  readonly time = formatTime;
  readonly reason = refusalName;

  constructor() {
    inject(PocketStage).show(this.duty.scene());
    void this.duty.network.load();
    this.duty.readDay();
  }
}
