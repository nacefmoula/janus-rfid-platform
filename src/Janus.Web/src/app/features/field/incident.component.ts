import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { INCIDENTS } from '../../core/models/field.model';
import { FieldApiService } from '../../core/services/field-api.service';
import { NotificationService } from '../../core/services/notification.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { PocketStage } from '../../shell/pocket-stage.service';
import { FieldDuty } from './duty';

/** Signaler un incident du matériel, là où il se trouve. */
@Component({
  selector: 'app-field-incident',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1>Signaler un incident</h1>
    @if (duty.place(); as place) {
      <p>Ligne {{ place.line }}, {{ duty.stopName() }}.</p>
    } @else {
      <label class="field">
        <span>Ligne</span>
        <select id="incidentLine" (change)="line.set($any($event.target).value)">
          <option value="">Choisir la ligne</option>
          @for (item of duty.network.lines(); track item.lineCode) {
            <option [value]="item.lineCode" [selected]="item.lineCode === line()">{{ item.lineCode }}, {{ duty.network.shortName(item.lineCode) }}</option>
          }
        </select>
      </label>
    }
    <form (submit)="send($event, note.value)">
      <fieldset>
        <legend>Que se passe-t-il ?</legend>
        @for (item of incidents; track item[0]) {
          <label><input type="radio" name="kind" [value]="item[0]" [checked]="kind() === item[0]" (change)="kind.set(item[0])" /><span>{{ item[1] }}</span><app-icon name="check" [size]="20" /></label>
        }
      </fieldset>
      <label class="field">
        <span>Précision{{ kind() === 'OTHER' ? '' : ' (facultatif)' }}</span>
        <textarea #note id="incidentNote" rows="3" maxlength="240" [required]="kind() === 'OTHER'"></textarea>
        <small>N'écrivez pas le nom d'une personne.</small>
      </label>
      @if (error()) {
        <p class="notice bad" role="alert">{{ error() }}</p>
      }
      <button class="btn btn-primary btn-lg wide" id="sendIncident" [disabled]="busy() || !kind() || !where()">{{ busy() ? 'Envoi…' : 'Envoyer au responsable' }}</button>
    </form>
  `,
  styleUrl: './field.shared.css',
  styles: `
    form { display: grid; gap: 16px; }
    fieldset { display: grid; gap: 8px; margin: 0; padding: 0; border: 0; }
    legend { margin-bottom: 8px; padding: 0; font-weight: 600; }
    fieldset label { position: relative; display: flex; align-items: center; justify-content: space-between; min-height: 56px; padding: 8px 16px; border-radius: 16px; background: #fff; font-weight: 600; cursor: pointer; }
    fieldset input { position: absolute; opacity: 0; }
    fieldset app-icon { visibility: hidden; color: var(--action); }
    fieldset label:has(:checked) { box-shadow: inset 0 0 0 2.5px var(--action); }
    fieldset label:has(:checked) app-icon { visibility: visible; }
    fieldset label:has(:focus-visible) { outline: 3px solid var(--link); outline-offset: 2px; }
  `
})
export class FieldIncidentComponent {
  readonly duty = inject(FieldDuty);
  private readonly api = inject(FieldApiService);
  private readonly notifications = inject(NotificationService);

  readonly incidents = INCIDENTS;
  readonly kind = signal('');
  readonly line = signal('');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly where = computed(() => this.duty.place()?.line ?? this.line());
  /** Gardé tant que l'envoi n'est pas confirmé : un second appui ne crée pas un second signalement. */
  private requestId = crypto.randomUUID();

  constructor() {
    inject(PocketStage).show(this.duty.scene());
    void this.duty.network.load();
  }

  async send(event: Event, note: string): Promise<void> {
    event.preventDefault();
    if (this.busy() || !this.kind() || !this.where()) return;
    const form = event.target as HTMLFormElement;
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.api.report({ requestId: this.requestId, checkId: null, kind: this.kind(), lineCode: this.where(), sectionCode: this.duty.place()?.stop ?? null, note: note.trim() || null }));
      this.requestId = crypto.randomUUID();
      this.kind.set('');
      form.reset();
      this.notifications.success('Signalement envoyé', 'Le responsable le voit dès maintenant.');
    } catch (error) {
      this.error.set(apiErrorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
