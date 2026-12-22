import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { LossReason } from '../../../core/models/counter.model';
import { LOSS_DEFINITIVE, LOSS_REASONS, lossAction, lossConfirmation } from '../../counter/shared/loss-texts';

/** « Perdue ou volée ? » : le même avertissement et la même confirmation qu'au guichet. */
@Component({
  selector: 'app-loss-declaration',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <fieldset [disabled]="busy()">
      <legend class="form-label">Perdue ou volée&nbsp;?</legend>
      @for (r of reasons; track r.value) {
        <label class="line">
          <input type="radio" name="lossReason" [value]="r.value" [checked]="reason() === r.value" (change)="choose(r.value)" />
          <span><strong>{{ r.label }}</strong> : {{ r.detail }}</span>
        </label>
      }
      @if (reason(); as chosen) {
        <p class="text-danger" id="definitive"><strong>{{ definitive }}</strong></p>
        <label class="line">
          <input type="checkbox" id="confirmLoss" [checked]="confirmed()" (change)="confirmed.set($any($event.target).checked)" />
          <span>{{ confirmation(uid(), chosen) }}</span>
        </label>
      }
      @if (error()) { <p class="text-danger" id="declareError" role="alert">{{ error() }}</p> }
      <div class="line">
        <button type="button" class="btn btn-danger" id="declare" [disabled]="!ready()" (click)="submit()">{{ busy() ? 'Déclaration en cours…' : action() }}</button>
        <button type="button" class="btn btn-secondary" id="cancelDeclare" (click)="cancelled.emit()">Annuler</button>
      </div>
    </fieldset>
  `,
  styles: `
    fieldset { border: 0; padding: 0; margin: 0; display: flex; flex-direction: column; gap: 10px; }
    .line { display: flex; align-items: center; gap: 8px; }
  `
})
export class LossDeclarationComponent {
  readonly uid = input.required<string>();
  readonly busy = input(false);
  readonly error = input<string | null>(null);
  readonly submitted = output<LossReason>();
  readonly cancelled = output<void>();

  readonly reasons = LOSS_REASONS;
  readonly definitive = LOSS_DEFINITIVE;
  readonly confirmation = lossConfirmation;
  readonly reason = signal<LossReason | null>(null);
  readonly confirmed = signal(false);
  readonly action = computed(() => lossAction(this.reason()));
  readonly ready = computed(() => this.reason() !== null && this.confirmed() && !this.busy());

  /** Un autre motif demande une nouvelle confirmation. */
  choose(reason: LossReason): void {
    this.reason.set(reason);
    this.confirmed.set(false);
  }

  submit(): void {
    const reason = this.reason();
    if (reason && this.ready()) this.submitted.emit(reason);
  }
}
