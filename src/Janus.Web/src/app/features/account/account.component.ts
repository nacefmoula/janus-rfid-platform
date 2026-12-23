import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ROLE_NAMES } from '../../core/models/session.model';
import { HOME_PATHS } from '../../core/navigation';
import { SessionService } from '../../core/services/session.service';
import { AccountFrameComponent } from './account-frame.component';
import { DevicesComponent } from './devices.component';

/** Mon compte : qui je suis pour Janus, et les deux réglages de sécurité. */
@Component({
  selector: 'app-account',
  imports: [RouterLink, AccountFrameComponent, DevicesComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (session.account(); as account) {
      <app-account-frame title="Mon compte" [back]="home[account.role]">
        <dl>
          <dt>Nom</dt>
          <dd>{{ account.displayName }}</dd>
          <dt>Identifiant</dt>
          <dd>{{ account.login }}</dd>
          <dt>Rôle</dt>
          <dd>{{ roles[account.role] }}</dd>
          @if (account.organizationName) {
            <dt>Société</dt>
            <dd>{{ account.organizationName }}</dd>
          }
          @if (account.counterCode) {
            <dt>Guichet</dt>
            <dd>{{ account.counterCode }}</dd>
          }
        </dl>
        <div class="settings">
          <a class="btn" routerLink="/compte/mot-de-passe">Changer le mot de passe</a>
          @if (account.secondFactorEnabled) {
            <p class="status ok">Double vérification active</p>
          } @else {
            <a class="btn btn-primary" routerLink="/compte/double-verification">Activer la double vérification</a>
          }
        </div>
        <app-devices />
      </app-account-frame>
    }
  `,
  styles: `
    dl {
      display: grid;
      grid-template-columns: auto 1fr;
      gap: 12px 28px;
    }
    dt {
      color: var(--ink-3);
    }
    dd {
      font-weight: 600;
      overflow-wrap: anywhere;
    }
    .settings {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 10px;
      margin-top: 28px;
    }
  `
})
export class AccountComponent {
  readonly session = inject(SessionService);
  readonly roles = ROLE_NAMES;
  readonly home = HOME_PATHS;
}
