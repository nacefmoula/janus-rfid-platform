import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ActivatedRoute, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { CityStageComponent } from '../city/city-stage.component';
import { POCKET_MENUS } from '../core/navigation';
import { SessionService } from '../core/services/session.service';
import { mediaSignal } from '../core/utils/media';
import { AccountMenuComponent } from '../shared/components/account-menu/account-menu.component';
import { IconComponent } from '../shared/components/icon/icon.component';
import { MarkComponent } from '../shared/components/mark/mark.component';
import { PocketStage } from './pocket-stage.service';

/** Cadre des métiers qui travaillent debout : un écran de téléphone, ses onglets en bas. Un grand écran ajoute la ville à côté. */
@Component({
  selector: 'app-pocket-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, AccountMenuComponent, CityStageComponent, IconComponent, MarkComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './pocket-shell.component.html',
  styleUrl: './pocket-shell.component.css'
})
export class PocketShellComponent {
  private readonly session = inject(SessionService);
  readonly stage = inject(PocketStage);
  readonly wide = mediaSignal('(min-width: 1000px)');
  readonly menu = POCKET_MENUS[inject(ActivatedRoute).snapshot.routeConfig?.path ?? ''];
  readonly scene = computed(() => (this.wide() || this.stage.onPhone() ? this.stage.scene() : null));
  readonly organization = computed(() => this.session.account()?.organizationName ?? '');
}
