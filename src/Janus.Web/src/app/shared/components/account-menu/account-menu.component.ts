import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ROLE_NAMES } from '../../../core/models/session.model';
import { SessionService } from '../../../core/services/session.service';
import { IconComponent } from '../icon/icon.component';

/** Qui est connecté, l'accès à son compte et la déconnexion : le même bloc dans chaque interface. */
@Component({
  selector: 'app-account-menu',
  imports: [RouterLink, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (session.account(); as account) {
      <a class="who" routerLink="/compte" title="Mon compte">
        <i aria-hidden="true">{{ initials(account.displayName) }}</i>
        <b>{{ account.displayName }}</b>
        <span>{{ account.organizationName ?? roleNames[account.role] }}</span>
      </a>
      <a class="exit" routerLink="/deconnexion" aria-label="Se déconnecter" title="Se déconnecter"><app-icon name="exit" [size]="20" /></a>
    }
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      gap: 6px;
      min-width: 0;
    }
    .who {
      flex: 1;
      min-width: 0;
      padding: 6px 10px;
      border-radius: 11px;
      color: inherit;
      font-size: 14.5px;
      line-height: 1.3;
    }
    .who:hover {
      background: var(--menu-hover, var(--fill));
      text-decoration: none;
    }
    b,
    span {
      display: block;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    span {
      opacity: 0.78;
      font-size: 13.5px;
    }
    i {
      display: none;
      place-items: center;
      width: 34px;
      height: 34px;
      border-radius: 50%;
      box-shadow: inset 0 0 0 1.5px currentColor;
      font-size: 14px;
      font-style: normal;
      font-weight: 650;
    }
    .exit {
      display: grid;
      place-items: center;
      width: 44px;
      height: 44px;
      flex: none;
      border-radius: 11px;
      color: inherit;
    }
    .exit:hover {
      background: var(--menu-hover, var(--fill));
    }
    /* Sur un téléphone, le nom entier ne laisserait plus de place au menu. */
    @media (max-width: 700px) {
      .who {
        flex: none;
        padding: 5px;
      }
      .who :is(b, span) {
        position: absolute;
        width: 1px;
        height: 1px;
        clip-path: inset(50%);
      }
      i {
        display: grid;
      }
    }
  `
})
export class AccountMenuComponent {
  readonly session = inject(SessionService);
  readonly roleNames = ROLE_NAMES;

  initials(name: string): string {
    return name.split(/\s+/).slice(0, 2).map(word => word.charAt(0).toUpperCase()).join('');
  }
}
