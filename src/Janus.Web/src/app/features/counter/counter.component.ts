import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { Observable, Subscription, finalize } from 'rxjs';
import { CounterApiService } from '../../core/services/counter-api.service';
import { NotificationService } from '../../core/services/notification.service';
import { SessionService } from '../../core/services/session.service';
import { formatDay } from '../../core/utils/service-day';
import { MillimesPipe } from '../../shared/pipes/millimes.pipe';
import { HolderPanelComponent } from './holder/holder-panel.component';
import { ProfileFormComponent } from './profile/profile-form.component';
import { SaleFormComponent } from './sale/sale-form.component';
import { counterErrorMessage, writeLabel } from './shared/counter-messages';
import { COUNTER_ORGANIZATION, CounterStore } from './shared/counter-store';

const UPLOAD_LABELS: Readonly<Record<string, string>> = { NotSent: 'À envoyer', Accepted: 'Reçue', Stopped: 'Refusée' };
const STATUS_LABELS: Readonly<Record<string, string>> = { Pending: 'En attente', Confirmed: 'Confirmée', Abandoned: 'Abandonnée' };
const JOURNAL_LINES = 50;

/**
 * Écran du guichet (lot 7.2e-1) : émission d'une carte, vente d'un abonnement, renouvellement de profil et envoi des ventes
 * au guichet de démonstration hébergé par l'API. Réservé à l'administrateur : sans ce rôle, aucune route n'est appelée.
 */
@Component({
  selector: 'app-counter',
  standalone: true,
  imports: [FormsModule, HolderPanelComponent, MillimesPipe, ProfileFormComponent, SaleFormComponent],
  providers: [CounterStore],
  changeDetection: ChangeDetectionStrategy.Eager,
  templateUrl: './counter.component.html',
  styleUrls: ['../referential/shared/referential.shared.css', './counter.component.css']
})
export class CounterComponent {
  private readonly api = inject(CounterApiService);
  private readonly session = inject(SessionService);
  private readonly notification = inject(NotificationService);
  readonly store = inject(CounterStore);

  readonly organization = COUNTER_ORGANIZATION;
  readonly isAdmin = computed(() => this.session.activeRole() === 'ADMIN');
  readonly commanding = signal(false);
  readonly commandError = signal<string | null>(null);
  readonly lines = computed(() => [...(this.store.journal()?.entries ?? [])].reverse().slice(0, JOURNAL_LINES));
  readonly formatDay = formatDay;
  readonly writeLabel = writeLabel;

  private readonly access = computed(() => ({ admin: this.isAdmin(), session: this.session.sessionVersion() }));
  private command?: Subscription;

  constructor() {
    toObservable(this.access).pipe(takeUntilDestroyed()).subscribe(({ admin }) => {
      this.command?.unsubscribe();
      this.commandError.set(null);
      if (admin) this.store.load();
      else this.store.clear();
    });
  }

  retry(): void {
    if (!this.store.catalog()) {
      this.store.load();
      return;
    }
    this.store.refreshJournal();
    if (!this.store.card()) this.store.selectCard(this.store.cardUid());
  }

  uploadLabel(upload: string): string {
    return UPLOAD_LABELS[upload] ?? upload;
  }

  statusLabel(status: string): string {
    return STATUS_LABELS[status] ?? status;
  }

  productName(code: string): string {
    return this.store.catalog()!.products.find(p => p.code === code)?.name ?? code;
  }

  profileName(code: string): string {
    return this.store.catalog()!.profiles.find(p => p.profileCode === code)?.name ?? code;
  }

  setOnline(online: boolean): void {
    this.run(this.api.setOnline(online), () => undefined);
  }

  sync(): void {
    this.run(this.api.sync(), result => {
      const sent = `${result.accepted} vente(s) reçue(s) par la plateforme, ${result.unsent} à envoyer.`;
      if (result.status === 'UpToDate') this.notification.success('Ventes envoyées', sent);
      else if (result.status === 'Offline') this.commandError.set(`Le guichet est hors réseau ou la plateforme ne répond pas. ${sent}`);
    });
  }

  /** Recherche l'opération dont la réponse s'est perdue. */
  verify(): void {
    this.commandError.set(null);
    this.store.verify().subscribe(result => {
      if (result.done) this.notification.success('Opération retrouvée', `La vente n° ${result.saleNumber} avait bien été enregistrée.`);
      else this.commandError.set(result.message);
    });
  }

  private run<T>(request: Observable<T>, done: (result: T) => void): void {
    if (this.commanding()) return;
    this.commanding.set(true);
    this.commandError.set(null);
    this.command = request.pipe(finalize(() => this.commanding.set(false))).subscribe({
      next: result => {
        done(result);
        this.store.refreshJournal();
      },
      error: (error: HttpErrorResponse) => this.commandError.set(counterErrorMessage(error))
    });
  }
}
