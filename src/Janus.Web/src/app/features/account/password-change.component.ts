import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { landingPath } from '../../core/guards/session.guards';
import { NotificationService } from '../../core/services/notification.service';
import { SessionService } from '../../core/services/session.service';
import { AccountFrameComponent } from './account-frame.component';
import { apiErrorCode } from '../../core/utils/api-errors';

/** Longueur minimale acceptée par le serveur (ADR-011) ; il reste seul juge des autres règles. */
export const PASSWORD_MIN_LENGTH = 15;

const MESSAGES: Readonly<Record<string, string>> = {
  invalid_current_password: 'Le mot de passe actuel est incorrect. Après plusieurs essais, patientez quelques minutes.',
  password_unchanged: 'Choisissez un mot de passe différent de l’actuel.',
  password_too_short: `Il faut au moins ${PASSWORD_MIN_LENGTH} caractères.`,
  password_too_long: 'Ce mot de passe est trop long : 128 caractères au plus.',
  password_too_common: 'Ce mot de passe est trop courant. Une phrase de quatre mots est facile à retenir et difficile à deviner.',
  password_contains_login: 'Le mot de passe ne doit pas contenir votre identifiant.',
  password_too_simple: 'Ce mot de passe répète les mêmes caractères. Prenez plutôt une phrase.',
  password_already_changed: 'Le mot de passe vient d’être changé ailleurs. Connectez-vous de nouveau.'
};

@Component({
  selector: 'app-password-change',
  imports: [ReactiveFormsModule, AccountFrameComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-account-frame title="Changer le mot de passe" [back]="mandatory() ? '' : '/compte'">
      @if (mandatory()) {
        <p class="notice">Votre mot de passe est provisoire. Choisissez le vôtre pour entrer dans Janus.</p>
      }
      <form [formGroup]="form" (ngSubmit)="submit()">
        <label class="field"><span>Mot de passe actuel</span><input type="password" formControlName="current" autocomplete="current-password" maxlength="256" /></label>
        <label class="field">
          <span>Nouveau mot de passe</span>
          <input type="password" formControlName="next" autocomplete="new-password" maxlength="256" aria-describedby="password-rule" />
          <small id="password-rule">Au moins {{ minLength }} caractères. Une phrase convient très bien, espaces compris.</small>
        </label>
        <label class="field"><span>Le même, une seconde fois</span><input type="password" formControlName="again" autocomplete="new-password" maxlength="256" /></label>
        @if (error()) {
          <p class="notice bad" role="alert">{{ error() }}</p>
        }
        <button class="btn btn-primary" type="submit" [disabled]="busy()">{{ busy() ? 'Enregistrement…' : 'Changer le mot de passe' }}</button>
      </form>
    </app-account-frame>
  `,
  styles: `
    form {
      display: grid;
      gap: 18px;
      justify-items: start;
    }
    .field {
      width: 100%;
    }
    .notice {
      margin: 0;
      width: 100%;
      max-width: none;
    }
    .notice + form {
      margin-top: 20px;
    }
  `
})
export class PasswordChangeComponent {
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);
  private readonly notification = inject(NotificationService);

  readonly minLength = PASSWORD_MIN_LENGTH;
  readonly mandatory = computed(() => this.session.account()?.pendingStep === 'password_change_required');
  readonly form = inject(FormBuilder).nonNullable.group({ current: '', next: '', again: '' });
  readonly busy = signal(false);
  readonly error = signal('');

  submit(): void {
    const { current, next, again } = this.form.getRawValue();
    const refusal = !current
      ? 'Saisissez votre mot de passe actuel.'
      : next.length < PASSWORD_MIN_LENGTH
        ? MESSAGES['password_too_short']
        : next !== again
          ? 'Les deux saisies du nouveau mot de passe sont différentes.'
          : '';
    this.error.set(refusal);
    if (refusal || this.busy()) return;
    this.busy.set(true);
    this.session.changePassword(current, next).subscribe({
      next: account => {
        this.notification.success('Mot de passe changé', 'Vos autres sessions ont été fermées.');
        void this.router.navigateByUrl(account.pendingStep ? landingPath(account) : '/compte');
      },
      error: (failure: HttpErrorResponse) => {
        this.busy.set(false);
        this.error.set(MESSAGES[apiErrorCode(failure) ?? ''] ?? 'Le changement n’a pas pu être enregistré. Réessayez.');
      }
    });
  }
}
