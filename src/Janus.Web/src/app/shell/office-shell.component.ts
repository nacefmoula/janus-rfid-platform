import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ActivatedRoute, IsActiveMatchOptions, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { menuOf } from '../core/navigation';
import { SessionService } from '../core/services/session.service';
import { AccountMenuComponent } from '../shared/components/account-menu/account-menu.component';
import { IconComponent } from '../shared/components/icon/icon.component';
import { MarkComponent } from '../shared/components/mark/mark.component';

/** Cadre des métiers de bureau : le menu du rôle à gauche, l'écran à droite. Sur un petit écran, le menu passe en haut. */
@Component({
  selector: 'app-office-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, AccountMenuComponent, IconComponent, MarkComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './office-shell.component.html',
  styleUrl: './office-shell.component.css'
})
export class OfficeShellComponent {
  private readonly session = inject(SessionService);
  private readonly section = inject(ActivatedRoute).snapshot.routeConfig?.path;
  /** Une page qui en contient d'autres ne reste pas marquée quand l'une d'elles est ouverte. */
  readonly EXACT: IsActiveMatchOptions = { paths: 'exact', queryParams: 'ignored', matrixParams: 'ignored', fragment: 'ignored' };
  readonly WITHIN: IsActiveMatchOptions = { ...this.EXACT, paths: 'subset' };
  readonly groups = computed(() => menuOf(this.session.account()?.role, this.section));

  /** Sur un petit écran, le menu défile : la page ouverte y reste visible. */
  reveal(link: HTMLElement, active: boolean): void {
    if (active) link.scrollIntoView({ block: 'nearest', inline: 'center' });
  }
}
