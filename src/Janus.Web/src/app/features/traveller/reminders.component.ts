import { ChangeDetectionStrategy, Component, effect, inject } from '@angular/core';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { PocketStage } from '../../shell/pocket-stage.service';
import { TravellerStore } from './traveller.store';

const ICONS = { bad: 'lock', warn: 'calendar', ok: 'day' } as const;

/** Ce que le voyageur doit savoir ou faire bientôt. */
@Component({
  selector: 'app-traveller-reminders',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1>Rappels</h1>
    @if (store.cards.error() || store.network.error()) {
      <p class="notice bad" role="alert">{{ store.cards.error() || store.network.error() }} <button type="button" class="btn-link" (click)="store.readCards(); store.readNetwork()">Réessayer</button></p>
    }
    <ul class="feed">
      @for (reminder of store.reminders(); track reminder.key) {
        <li [class]="reminder.tone"><span><app-icon [name]="icons[reminder.tone]" [size]="22" /></span><div><b>{{ reminder.title }}</b><p>{{ reminder.text }}</p></div></li>
      } @empty {
        <li>{{ store.cards.busy() ? 'Lecture de vos cartes…' : 'Rien à faire pour le moment.' }}</li>
      }
    </ul>
  `,
  styleUrl: '../field/field.shared.css',
  styles: `
    li:has(span) { display: flex; gap: 14px; padding: 16px; }
    span { display: grid; place-items: center; flex: none; width: 44px; height: 44px; border-radius: 14px; }
    .bad span { background: var(--bad-ground); color: var(--bad); }
    .warn span { background: var(--warn-ground); color: var(--warn); }
    .ok span { background: var(--ok-ground); color: var(--ok); }
    b { display: block; margin-bottom: 2px; font-weight: 650; line-height: 1.3; }
  `
})
export class TravellerRemindersComponent {
  readonly store = inject(TravellerStore);
  readonly icons = ICONS;

  constructor() {
    const stage = inject(PocketStage);
    effect(() => stage.show(this.store.scene(null, 17.4)));
  }
}
