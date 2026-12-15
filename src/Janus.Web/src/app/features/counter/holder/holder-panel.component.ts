import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, finalize } from 'rxjs';
import { CounterApiService } from '../../../core/services/counter-api.service';
import { HolderCreateRequest, HolderProofRequest, HolderSearchResult } from '../../../core/models/counter.model';
import { formatDay } from '../../../core/utils/service-day';
import { counterErrorMessage } from '../shared/counter-messages';
import { COUNTER_ORGANIZATION, CounterStore } from '../shared/counter-store';

const PROOF_STATUS: Readonly<Record<string, string>> = { VALID: 'Valable', EXPIRED: 'Expiré', WITHDRAWN: 'Retiré' };

/**
 * Porteurs au guichet : recherche, création et ajout d'un justificatif. Le `requestId` naît avec le formulaire et reste le
 * même tant qu'il est ouvert : renvoyer la demande ne crée jamais un doublon.
 */
@Component({
  selector: 'app-holder-panel',
  standalone: true,
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.Eager,
  templateUrl: './holder-panel.component.html',
  styleUrls: ['../../referential/shared/referential.shared.css'],
  styles: '.data-table th, .data-table td { padding-left: 10px; padding-right: 10px; }'
})
export class HolderPanelComponent {
  private readonly api = inject(CounterApiService);
  private readonly destroyRef = inject(DestroyRef);
  readonly store = inject(CounterStore);

  searchName = '';
  searchBirthDate = '';
  readonly results = signal<HolderSearchResult | null>(null);
  readonly newHolder = signal<HolderCreateRequest | null>(null);
  readonly newProof = signal<HolderProofRequest | null>(null);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly formatDay = formatDay;

  /** Profils qui exigent un justificatif. */
  readonly proofProfiles = computed(() => this.store.catalog()!.profiles.filter(p => p.nature !== 'CIVIL'));

  proofStatus(status: string): string {
    return PROOF_STATUS[status] ?? status;
  }

  /** Seule une gratuité a une fin de document ; les autres justificatifs valent jusqu'à la fin d'année du profil. */
  needsEnd(profileCode: string): boolean {
    return this.proofProfiles().some(p => p.profileCode === profileCode && p.nature === 'FREE');
  }

  search(): void {
    this.results.set(null);
    const name = this.searchName.trim();
    if (name.length < 2) {
      this.error.set('Saisissez au moins 2 lettres du nom.');
      return;
    }
    this.send(this.api.searchHolders(COUNTER_ORGANIZATION, name, this.searchBirthDate || null), result => this.results.set(result));
  }

  open(id: number): void {
    this.reset();
    this.store.openHolder(id);
  }

  close(): void {
    this.reset();
    this.store.closeHolder();
  }

  startHolder(): void {
    this.close();
    this.newHolder.set({ requestId: crypto.randomUUID(), lastName: '', firstName: '', birthDate: '' });
  }

  saveHolder(): void {
    const draft = this.newHolder();
    if (!draft) return;
    if (!draft.lastName.trim() || !draft.firstName.trim() || !draft.birthDate) {
      this.error.set('Le nom, le prénom et la date de naissance sont obligatoires.');
      return;
    }
    this.send(this.api.createHolder(COUNTER_ORGANIZATION, { ...draft }), holder => this.open(holder.id));
  }

  startProof(): void {
    this.error.set(null);
    this.newProof.set({
      requestId: crypto.randomUUID(), profileCode: this.proofProfiles().at(0)?.profileCode ?? '', documentReference: '', issuer: '', validUntil: ''
    });
  }

  saveProof(holderId: number): void {
    const draft = this.newProof();
    if (!draft) return;
    const needsEnd = this.needsEnd(draft.profileCode);
    if (!draft.profileCode || !draft.documentReference.trim() || (needsEnd && !draft.validUntil)) {
      this.error.set(needsEnd ? 'Le profil, la référence et la fin du document sont obligatoires.' : 'Le profil et la référence du document sont obligatoires.');
      return;
    }
    const request = { ...draft, issuer: draft.issuer?.trim() || null, validUntil: needsEnd ? draft.validUntil : null };
    this.send(this.api.addProof(COUNTER_ORGANIZATION, holderId, request), () => this.open(holderId));
  }

  cancel(): void {
    this.error.set(null);
    this.newHolder.set(null);
    this.newProof.set(null);
  }

  private reset(): void {
    this.cancel();
    this.results.set(null);
    this.searchName = '';
    this.searchBirthDate = '';
  }

  private send<T>(request: Observable<T>, done: (result: T) => void): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    request.pipe(finalize(() => this.busy.set(false)), takeUntilDestroyed(this.destroyRef)).subscribe({
      next: done,
      error: (error: HttpErrorResponse) => this.error.set(counterErrorMessage(error))
    });
  }
}
