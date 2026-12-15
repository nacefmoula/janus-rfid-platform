import { ChangeDetectionStrategy, Component, input, model, output } from '@angular/core';
import { FormsModule } from '@angular/forms';

/** Fin commune des formulaires du référentiel : journée, motif, messages et boutons. */
@Component({
  selector: 'app-change-fields',
  standalone: true,
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./referential.shared.css'],
  template: `
    <div class="form-grid">
      @if (dayLabel()) {
        <div>
          <label class="form-label" for="changeDay">{{ dayLabel() }}</label>
          <input id="changeDay" type="date" class="form-input" [min]="minDay()" [(ngModel)]="day" />
        </div>
      }
      <div class="wide">
        <label class="form-label" for="changeReason">Motif (obligatoire)</label>
        <input id="changeReason" type="text" class="form-input" maxlength="256" [(ngModel)]="reason" />
      </div>
    </div>
    @if (notice()) {
      <p class="form-notice" role="status">{{ notice() }}</p>
    }
    <ng-content></ng-content>
    @if (error()) {
      <p class="form-error" role="alert">{{ error() }}</p>
    }
    <div class="form-actions">
      <button type="button" class="btn btn-secondary" id="changeCancel" [disabled]="saving()" (click)="cancelled.emit()">Annuler</button>
      <button type="button" class="btn btn-primary" id="changeSubmit" [disabled]="saving()" (click)="submitted.emit()">
        {{ saving() ? 'Envoi…' : submitLabel() }}
      </button>
    </div>
  `
})
export class ChangeFieldsComponent {
  /** Libellé de la journée ; vide si le formulaire n'en demande pas. */
  readonly dayLabel = input('Journée d\'effet');
  readonly submitLabel = input('Publier');
  readonly minDay = input.required<string>();
  readonly notice = input<string | null>(null);
  readonly error = input<string | null>(null);
  readonly saving = input(false);
  readonly day = model('');
  readonly reason = model('');
  readonly submitted = output<void>();
  readonly cancelled = output<void>();
}
