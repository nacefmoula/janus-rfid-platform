import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { ReferentialStatus } from '../../../core/models/referential.model';

@Component({
  selector: 'app-status-badge',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./referential.shared.css'],
  template: `<span class="status-badge" [class.inactive]="status() === 'INACTIVE'">{{ status() === 'INACTIVE' ? 'Inactif' : 'Actif' }}</span>`
})
export class StatusBadgeComponent {
  readonly status = input.required<ReferentialStatus>();
}
