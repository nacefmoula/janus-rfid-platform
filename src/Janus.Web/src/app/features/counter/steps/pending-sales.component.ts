import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { CounterStore } from '../shared/counter-store';
import { IconComponent } from '../../../shared/components/icon/icon.component';

/** Carte perdue : la déclaration n'attend pas l'envoi des ventes, le remplacement si. */
@Component({
  selector: 'app-pending-sales',
  standalone: true,
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (store.waiting()) {
      <p class="note warn" id="pendingSales" role="status"><app-icon name="send"></app-icon><span>
        @if (store.journal()?.stopped) { Des ventes ne peuvent pas être envoyées : prévenez votre responsable. La carte peut être déclarée maintenant ; elle ne peut pas être remplacée ici. }
        @else if (store.sending()) { Envoi des ventes en attente… }
        @else { Des ventes ne sont pas encore envoyées. La carte peut être déclarée maintenant ; le remplacement se fera au retour du réseau. }
      </span></p>
    } @else if (store.offline()) {
      <p class="note warn" id="pendingSales" role="status"><app-icon name="offline"></app-icon><span>Le réseau manque. La carte peut être déclarée maintenant ; le remplacement se fera au retour du réseau.</span></p>
    }
  `,
  styleUrl: '../shared/counter.shared.css',
  styles: ':host { display: contents; }'
})
export class PendingSalesComponent {
  readonly store = inject(CounterStore);
}
