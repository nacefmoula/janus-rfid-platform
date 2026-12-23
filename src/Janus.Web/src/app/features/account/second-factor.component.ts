import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import qrcode from 'qrcode-generator';
import { landingPath } from '../../core/guards/session.guards';
import { SecondFactorEnrollment } from '../../core/models/session.model';
import { NotificationService } from '../../core/services/notification.service';
import { SessionService } from '../../core/services/session.service';
import { AccountFrameComponent } from './account-frame.component';

const MESSAGES: Readonly<Record<string, string>> = {
  invalid_current_password: 'Le mot de passe est incorrect. Après plusieurs essais, patientez quelques minutes.',
  second_factor_already_enabled: 'La double vérification est déjà active sur ce compte.',
  second_factor_not_requested: 'Recommencez depuis le début : la clé n’a pas été demandée.',
  invalid_second_factor_code: 'Ce code n’est pas valable. Vérifiez l’heure du téléphone, puis attendez le code suivant.'
};

/** Dessin du code QR, calculé dans la page : la clé secrète ne part vers aucun service. */
export function qrPath(text: string): { path: string; size: number } {
  const code = qrcode(0, 'M');
  code.addData(text);
  code.make();
  const count = code.getModuleCount();
  let path = '';
  for (let row = 0; row < count; row++) for (let column = 0; column < count; column++) if (code.isDark(row, column)) path += `M${column} ${row}h1v1h-1z`;
  return { path, size: count };
}

/** Double vérification : une application du téléphone donne un code, demandé à chaque connexion. */
@Component({
  selector: 'app-second-factor',
  imports: [ReactiveFormsModule, AccountFrameComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-account-frame title="Double vérification" [back]="mandatory() ? '' : '/compte'">
      <form [formGroup]="form" (ngSubmit)="submit()">
        @if (enrollment(); as key) {
          <p>Scannez ce code avec une application d’authentification, puis saisissez le nombre à 6 chiffres qu’elle affiche.</p>
          <svg [attr.viewBox]="'-2 -2 ' + (qr()!.size + 4) + ' ' + (qr()!.size + 4)" role="img" aria-label="Code à scanner avec le téléphone" shape-rendering="crispEdges">
            <path [attr.d]="qr()!.path" />
          </svg>
          <details>
            <summary>Je ne peux pas scanner</summary>
            <p>Saisissez cette clé dans l’application :</p>
            <code>{{ grouped() }}</code>
          </details>
          <label class="field"><span>Code à 6 chiffres</span><input formControlName="code" inputmode="numeric" autocomplete="one-time-code" maxlength="7" /></label>
        } @else {
          <p>
            {{ mandatory() ? 'Votre rôle l’exige : ' : '' }}en plus du mot de passe, Janus demandera un code donné par votre téléphone. Un mot de passe volé
            ne suffira plus.
          </p>
          <label class="field"><span>Votre mot de passe</span><input type="password" formControlName="password" autocomplete="current-password" maxlength="256" /></label>
        }
        @if (error()) {
          <p class="notice bad" role="alert">{{ error() }}</p>
        }
        <button class="btn btn-primary" type="submit" [disabled]="busy()">{{ enrollment() ? 'Activer' : 'Continuer' }}</button>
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
    svg {
      width: min(240px, 100%);
      fill: var(--ink);
    }
    summary {
      color: var(--link);
      cursor: pointer;
    }
    code {
      display: block;
      margin-top: 8px;
      padding: 12px 14px;
      border-radius: 12px;
      background: var(--fill);
      font-size: 16px;
    }
    .notice {
      width: 100%;
      max-width: none;
    }
  `
})
export class SecondFactorComponent {
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);
  private readonly notification = inject(NotificationService);

  readonly mandatory = computed(() => this.session.account()?.pendingStep === 'second_factor_required');
  readonly form = inject(FormBuilder).nonNullable.group({ password: '', code: '' });
  readonly enrollment = signal<SecondFactorEnrollment | null>(null);
  readonly qr = computed(() => (this.enrollment() ? qrPath(this.enrollment()!.uri) : null));
  readonly grouped = computed(() => this.enrollment()?.secret.match(/.{1,4}/g)?.join(' ') ?? '');
  readonly busy = signal(false);
  readonly error = signal('');

  submit(): void {
    if (this.busy()) return;
    const { password, code } = this.form.getRawValue();
    this.error.set('');
    if (!this.enrollment()) {
      if (!password) return this.error.set('Saisissez votre mot de passe.');
      this.busy.set(true);
      this.session.requestSecondFactor(password).subscribe({
        next: key => {
          this.busy.set(false);
          this.form.controls.password.reset('');
          this.enrollment.set(key);
        },
        error: failure => this.refuse(failure)
      });
      return;
    }
    const digits = code.replace(/\s/g, '');
    if (!/^\d{6}$/.test(digits)) return this.error.set('Le code compte 6 chiffres.');
    this.busy.set(true);
    this.session.activateSecondFactor(digits).subscribe({
      next: account => {
        this.notification.success('Double vérification active', 'Un code vous sera demandé à chaque connexion.');
        void this.router.navigateByUrl(account.pendingStep ? landingPath(account) : '/compte');
      },
      error: failure => this.refuse(failure)
    });
  }

  private refuse(failure: HttpErrorResponse): void {
    this.busy.set(false);
    this.error.set(MESSAGES[failure.error?.error as string] ?? 'Janus ne répond pas. Réessayez dans un instant.');
  }
}
