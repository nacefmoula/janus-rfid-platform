import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { DatePipe } from '@angular/common';
import { ReferentialVersion } from '../../../core/models/referential.model';
import { formatDay } from '../../../core/utils/service-day';
import { StatusBadgeComponent } from './status-badge.component';

/** Historique des versions publiées d'une ligne ou d'un profil. */
@Component({
  selector: 'app-version-history',
  standalone: true,
  imports: [DatePipe, StatusBadgeComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./referential.shared.css'],
  template: `
    @if (versions(); as list) {
      <table class="data-table history-table">
        <thead>
          <tr><th>Version</th><th>Effet</th><th>Statut</th><th>Nom</th><th>Motif</th><th>Publiée par</th></tr>
        </thead>
        <tbody>
          @for (v of list; track v.version) {
            <tr>
              <td>{{ v.version }}</td>
              <td>{{ formatDay(v.effectiveFrom) }}</td>
              <td><app-status-badge [status]="v.status"></app-status-badge></td>
              <td class="free">{{ v.name }}</td>
              <td class="free">{{ v.reason }}</td>
              <td>{{ v.createdBy }}, {{ v.createdAt | date: 'dd/MM/yyyy HH:mm' }}</td>
            </tr>
          }
        </tbody>
      </table>
    } @else {
      <p class="state-text">Chargement de l'historique…</p>
    }
  `
})
export class VersionHistoryComponent {
  readonly versions = input.required<ReferentialVersion[] | null>();
  readonly formatDay = formatDay;
}
