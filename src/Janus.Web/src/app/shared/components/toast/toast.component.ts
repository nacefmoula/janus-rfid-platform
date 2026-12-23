import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { NotificationService } from '../../../core/services/notification.service';
import { IconComponent, IconName } from '../icon/icon.component';

const ICONS: Readonly<Record<string, IconName>> = { success: 'check', error: 'close', warning: 'warning', info: 'bell' };

/** Messages brefs, en haut au centre : jamais sur le bouton principal d'un écran. */
@Component({
  selector: 'app-toast',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="stack" aria-live="polite">
      @for (toast of notification.toasts(); track toast.id) {
        <div class="toast" [class]="toast.type">
          <app-icon [name]="icons[toast.type]" [size]="20" />
          <div>
            <b>{{ toast.title }}</b>
            <p>{{ toast.message }}</p>
          </div>
          <button type="button" (click)="notification.dismiss(toast.id)" aria-label="Fermer le message"><app-icon name="close" [size]="16" /></button>
        </div>
      }
    </div>
  `,
  styles: `
    .stack {
      position: fixed;
      z-index: 60;
      top: 14px;
      left: 50%;
      display: grid;
      gap: 8px;
      width: min(460px, calc(100vw - 24px));
      transform: translateX(-50%);
      pointer-events: none;
    }
    .toast {
      display: flex;
      align-items: flex-start;
      gap: 12px;
      padding: 13px 10px 13px 16px;
      border-radius: 16px;
      background: var(--night);
      color: #fff;
      box-shadow: 0 18px 40px -18px rgba(9, 18, 42, 0.9);
      pointer-events: auto;
      animation: arrive 0.35s var(--ease);
    }
    .toast.error {
      background: #8f1818;
    }
    div > div {
      flex: 1;
      min-width: 0;
    }
    p {
      color: #dfe5f3;
      font-size: 15px;
    }
    .error p {
      color: #ffe3e1;
    }
    button {
      display: grid;
      place-items: center;
      width: 36px;
      height: 36px;
      margin: -6px 0;
      border: 0;
      border-radius: 10px;
      background: none;
    }
    button:hover {
      background: rgba(255, 255, 255, 0.14);
    }
    @keyframes arrive {
      from {
        transform: translateY(-16px);
        opacity: 0;
      }
    }
  `
})
export class ToastComponent {
  readonly notification = inject(NotificationService);
  readonly icons = ICONS;
}
