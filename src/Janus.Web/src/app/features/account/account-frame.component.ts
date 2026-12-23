import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AccountMenuComponent } from '../../shared/components/account-menu/account-menu.component';
import { IconComponent } from '../../shared/components/icon/icon.component';

/** Page étroite des réglages du compte, commune à tous les rôles. */
@Component({
  selector: 'app-account-frame',
  imports: [RouterLink, IconComponent, AccountMenuComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header>
      @if (back()) {
        <a class="btn btn-sm" [routerLink]="back()"><app-icon name="previous" [size]="18" />Retour</a>
      }
      <app-account-menu />
    </header>
    <main>
      <h1>{{ title() }}</h1>
      <ng-content />
    </main>
  `,
  styles: `
    :host {
      display: block;
      max-width: 640px;
      margin: 0 auto;
      padding: 18px 16px 60px;
    }
    header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 12px;
      margin-bottom: 18px;
    }
    app-account-menu {
      max-width: 300px;
      margin-left: auto;
    }
    main {
      padding: clamp(22px, 5vw, 40px);
      border-radius: var(--radius-panel);
      background: var(--surface);
    }
    h1 {
      margin-bottom: 22px;
    }
  `
})
export class AccountFrameComponent {
  readonly title = input.required<string>();
  /** Page précédente ; vide quand une étape est obligatoire. */
  readonly back = input('');
}
