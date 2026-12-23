import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { ConnectedDevice } from '../../core/models/session.model';
import { SessionService } from '../../core/services/session.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { formatMoment } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';

const APPLICATIONS = { WEB: 'Navigateur web', CONTROLE: 'Application Janus Contrôle', VOYAGEUR: 'Application Janus Voyageur' };

/** Appareils connectés au compte. Un téléphone perdu se déconnecte d'ici : sa session s'arrête aussitôt. */
@Component({
  selector: 'app-devices',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 id="devices">Appareils connectés</h2>
    @if (devices.error()) {
      <p class="notice bad" role="alert">{{ devices.error() }} <button type="button" class="btn-link" (click)="load()">Réessayer</button></p>
    } @else if (devices.value(); as items) {
      <ul aria-labelledby="devices">
        @for (device of items; track device.id) {
          <li>
            <span>
              <strong>{{ nameOf(device) }}</strong>
              <small>{{ device.current ? 'Cet appareil' : applications[device.client] + ', vu le ' + moment(device.lastSeenAt) }}</small>
            </span>
            @if (!device.current) {
              <button type="button" class="btn btn-sm" [disabled]="busy()" [attr.aria-label]="'Déconnecter ' + nameOf(device)" (click)="disconnect(device)">Déconnecter</button>
            }
          </li>
        }
      </ul>
    } @else {
      <p role="status">Lecture des appareils…</p>
    }
    <p class="said" role="status">{{ said() }}</p>
  `,
  styles: `
    :host {
      display: block;
      margin-top: 34px;
    }
    h2 {
      margin-bottom: 12px;
      font-size: 1.15rem;
    }
    ul {
      display: grid;
      gap: 8px;
      list-style: none;
      padding: 0;
    }
    li {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 14px;
      padding: 12px 14px;
      border-radius: var(--radius);
      background: var(--ground);
    }
    span {
      display: grid;
      min-width: 0;
    }
    strong {
      overflow-wrap: anywhere;
    }
    small,
    .said {
      color: var(--ink-3);
    }
    .said:not(:empty) {
      margin-top: 10px;
    }
  `
})
export class DevicesComponent {
  private readonly session = inject(SessionService);
  readonly devices = new Reading<ConnectedDevice[]>();
  readonly busy = signal(false);
  readonly said = signal('');
  readonly applications = APPLICATIONS;
  readonly moment = formatMoment;

  constructor() {
    this.load();
  }

  load(): void {
    void this.devices.load(this.session.devices());
  }

  nameOf(device: ConnectedDevice): string {
    return device.deviceName ?? APPLICATIONS[device.client];
  }

  disconnect(device: ConnectedDevice): void {
    this.busy.set(true);
    const done = (text: string): void => {
      this.busy.set(false);
      this.said.set(text);
      this.load();
    };
    this.session.disconnect(device.id).subscribe({
      next: () => done(`${this.nameOf(device)} est déconnecté.`),
      error: error => done(apiErrorMessage(error))
    });
  }
}
