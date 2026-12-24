import { ChangeDetectionStrategy, Component, OnDestroy, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { Subscription, finalize } from 'rxjs';
import { MillimesPipe } from '../../../shared/pipes/millimes.pipe';
import { CounterFlow } from '../shared/counter-flow';
import { counterErrorMessage, writeLabel } from '../shared/counter-messages';
import { CounterStore } from '../shared/counter-store';
import { textOf } from '../../../core/utils/text-of';

const UPLOAD_LABELS: Readonly<Record<string, string>> = { NotSent: 'À envoyer', Accepted: 'Reçue', Stopped: 'Refusée' };
const RESULT_LABELS: Readonly<Record<string, string>> = { DUPLICATE: 'déjà connue', CONFLICT: 'en conflit', ANOMALY: 'avec une anomalie', INVALID: 'illisible' };
const STATUS_LABELS: Readonly<Record<string, string>> = { Pending: 'En attente', Confirmed: 'Confirmée', Abandoned: 'Abandonnée' };
const JOURNAL_LINES = 50;

/** Ce qui n'existe qu'en démonstration : poser une carte virtuelle, couper le réseau, lire le journal signé. */
@Component({
  selector: 'app-demo-tools',
  standalone: true,
  imports: [FormsModule, MillimesPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './demo-tools.component.html',
  styleUrls: ['../../referential/shared/referential.shared.css', './demo-tools.component.css']
})
export class DemoToolsComponent implements OnDestroy {
  readonly flow = inject(CounterFlow);
  readonly store = inject(CounterStore);
  private command?: Subscription;

  readonly commanding = signal(false);
  readonly error = signal<string | null>(null);
  readonly lines = computed(() => [...(this.store.journal()?.entries ?? [])].reverse().slice(0, JOURNAL_LINES));
  readonly writeLabel = writeLabel;
  /** Numéro lu par « janus-terminal card » sur une carte posée sur un vrai lecteur. */
  realCard = '';
  readonly refused = signal(false);

  ngOnDestroy(): void {
    this.command?.unsubscribe();
  }

  useRealCard(): void {
    const accepted = this.flow.chooseCardNumber(this.realCard);
    this.refused.set(!accepted);
    if (accepted) this.realCard = '';
  }

  setOnline(online: boolean): void {
    if (this.commanding()) return;
    this.commanding.set(true);
    this.error.set(null);
    this.command = this.store.setOnline(online).pipe(finalize(() => this.commanding.set(false))).subscribe({
      error: (error: HttpErrorResponse) => this.error.set(counterErrorMessage(error))
    });
  }

  uploadLabel(upload: string, result?: string | null): string {
    const detail = RESULT_LABELS[result ?? ''];
    return textOf(UPLOAD_LABELS, upload) + (detail ? `, ${detail}` : '');
  }

  statusLabel(status: string): string {
    return textOf(STATUS_LABELS, status);
  }
}
