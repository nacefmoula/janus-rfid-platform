import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { FieldMessage } from '../../core/models/field.model';
import { FieldApiService } from '../../core/services/field-api.service';
import { formatMoment } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { PocketStage } from '../../shell/pocket-stage.service';
import { FieldDuty } from './duty';

/** Les consignes du responsable, la plus récente d'abord. */
@Component({
  selector: 'app-field-messages',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1>Messages</h1>
    @if (messages.error()) {
      <p class="notice bad" role="alert">{{ messages.error() }} <button type="button" class="btn-link" (click)="load()">Réessayer</button></p>
    } @else if (messages.value(); as items) {
      <ul class="feed">
        @for (message of items; track message.id) {
          <li>{{ message.text }}<small>{{ moment(message.createdAt) }}, {{ message.createdBy }}</small></li>
        } @empty {
          <li>Aucun message ces 30 derniers jours.</li>
        }
      </ul>
    } @else {
      <p role="status">Lecture des messages…</p>
    }
  `,
  styleUrl: './field.shared.css'
})
export class FieldMessagesComponent {
  private readonly api = inject(FieldApiService);
  readonly messages = new Reading<FieldMessage[]>();
  readonly moment = formatMoment;

  constructor() {
    const duty = inject(FieldDuty);
    void duty.network.load();
    inject(PocketStage).show(duty.scene());
    this.load();
  }

  load(): void {
    void this.messages.load(this.api.received());
  }
}
