import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { ReferentialStatus } from '../../../core/models/referential.model';

@Component({
  selector: 'app-status-badge',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="status" [class.ok]="status() === 'ACTIVE'">{{ status() === 'INACTIVE' ? 'Arrêté' : 'En vigueur' }}</span>`
})
export class StatusBadgeComponent {
  readonly status = input.required<ReferentialStatus>();
}
