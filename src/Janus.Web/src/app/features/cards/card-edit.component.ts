import { ChangeDetectionStrategy, Component, ElementRef, afterNextRender, inject, input, output, signal, viewChild } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { CardStatus } from '../../core/models/card.model';
import { CardsApiService } from '../../core/services/cards-api.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { NotificationService } from '../../core/services/notification.service';
import { cardNumber } from '../counter/shared/counter-messages';
import { CardEdit } from './card-file/card-file.component';

/** Changer l'état ou le libellé d'une carte, avec le motif que garde le journal. */
@Component({
  selector: 'app-card-edit',
  imports: [ReactiveFormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <dialog #dialog class="dialog" aria-labelledby="edit-title" (cancel)="$event.preventDefault(); cancel()">
      <h2 id="edit-title">Carte n° {{ cardNumber(edit().card.uid) }}</h2>
      <form [formGroup]="form" (ngSubmit)="submit()">
        <label class="field"><span>Libellé</span><input formControlName="label" maxlength="100" /></label>
        @if (edit().declared) {
          <p class="notice">Cette carte est déclarée perdue ou volée : son état ne change plus.</p>
        } @else {
          <fieldset class="field">
            <span>État</span>
            <div class="segmented">
              <button type="button" [attr.aria-pressed]="status() === 'Active'" (click)="status.set('Active')">En service</button>
              <button type="button" [attr.aria-pressed]="status() === 'Revoked'" (click)="status.set('Revoked')">Bloquée</button>
            </div>
          </fieldset>
        }
        <label class="field"><span>Motif</span><input formControlName="reason" maxlength="200" placeholder="Ce que le journal gardera" /></label>
        @if (error()) {
          <p class="notice bad" role="alert">{{ error() }}</p>
        }
        <div class="actions">
          <button class="btn btn-primary" type="submit" [disabled]="busy()">{{ busy() ? 'Enregistrement…' : 'Enregistrer' }}</button>
          <button class="btn" type="button" [disabled]="busy()" (click)="cancel()">Annuler</button>
        </div>
      </form>
    </dialog>
  `
})
export class CardEditComponent {
  private readonly api = inject(CardsApiService);
  private readonly notification = inject(NotificationService);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  readonly edit = input.required<CardEdit>();
  /** Vrai si la carte a changé. */
  readonly done = output<boolean>();

  readonly cardNumber = cardNumber;
  readonly form = inject(FormBuilder).nonNullable.group({ label: '', reason: '' });
  readonly status = signal<CardStatus>('Active');
  readonly busy = signal(false);
  readonly error = signal('');

  constructor() {
    afterNextRender(() => {
      const { card } = this.edit();
      this.form.controls.label.setValue(card.label ?? '');
      this.status.set(card.status as CardStatus);
      this.dialog().nativeElement.showModal();
    });
  }

  cancel(): void {
    if (!this.busy()) this.done.emit(false);
  }

  submit(): void {
    const { card } = this.edit();
    const { label, reason } = this.form.getRawValue();
    if (this.busy()) return;
    if (label.trim() === (card.label ?? '').trim() && this.status() === card.status) {
      this.error.set('Rien n’a changé : modifiez le libellé ou l’état.');
      return;
    }
    if (!reason.trim()) {
      this.error.set('Indiquez un motif : il est gardé dans le journal.');
      return;
    }
    this.error.set('');
    this.busy.set(true);
    this.api.updateCard(card.uid, { label: label.trim() || undefined, status: this.status(), reason: reason.trim() }).subscribe({
      next: () => {
        this.notification.success('Carte enregistrée', `Carte n° ${cardNumber(card.uid)} : le changement est fait.`);
        this.done.emit(true);
      },
      error: (failure: HttpErrorResponse) => {
        this.busy.set(false);
        this.error.set(apiErrorMessage(failure));
      }
    });
  }
}
