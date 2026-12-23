import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, finalize } from 'rxjs';
import { CounterApiService } from '../../../core/services/counter-api.service';
import { HolderSearchResult } from '../../../core/models/counter.model';
import { formatDay } from '../../../core/utils/service-day';
import { ChoiceComponent } from '../shared/choice.component';
import { counterErrorMessage } from '../shared/counter-messages';
import { CounterFlow } from '../shared/counter-flow';
import { COUNTER_ORGANIZATION, CounterStore } from '../shared/counter-store';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { fullName } from '../shared/labels';
import { StepComponent } from '../shared/step.component';

/** Ce que fait le bouton principal, selon ce qui manque encore. */
type Task = 'search' | 'create' | 'pick' | 'document' | 'next';

const TASKS: Readonly<Record<Task, string>> = {
  search: 'Chercher le client', create: 'Créer son dossier', pick: 'Continuer', document: 'Enregistrer le document', next: 'Continuer'
};

/**
 * Le client et son document : chercher d'abord, créer seulement s'il est inconnu. Une demande garde son `requestId` tant que
 * la saisie ne change pas : la renvoyer ne crée jamais un doublon.
 */
@Component({
  selector: 'app-client-step',
  standalone: true,
  imports: [ChoiceComponent, FormsModule, IconComponent, StepComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './client-step.component.html',
  styleUrl: '../shared/counter.shared.css'
})
export class ClientStepComponent {
  private readonly api = inject(CounterApiService);
  private readonly destroyRef = inject(DestroyRef);
  readonly flow = inject(CounterFlow);
  readonly store = inject(CounterStore);

  readonly lastName = signal('');
  readonly firstName = signal('');
  readonly birthDate = signal('');
  readonly results = signal<HolderSearchResult | null>(null);
  readonly reference = signal('');
  readonly issuer = signal('');
  readonly validUntil = signal('');
  readonly addingDocument = signal(false);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly formatDay = formatDay;
  readonly fullName = fullName;

  readonly asksName = computed(() => !this.flow.needsProof() && !this.flow.holderFixed());
  readonly asksClient = computed(() => this.flow.needsProof() || this.flow.holderFixed() || this.flow.named() === true);
  /** Seule une gratuité a une date de fin de document ; les autres documents valent jusqu'à la fin d'année du tarif. */
  readonly needsEnd = computed(() => this.flow.profile()?.nature === 'FREE');
  readonly writesDocument = computed(() => this.flow.needsProof() && !!this.store.holder() && (this.addingDocument() || !this.flow.proof()));
  readonly task = computed<Task>(() => {
    if (this.asksClient() && !this.store.holder()) {
      const results = this.results();
      if (!results) return 'search';
      return results.totalCount === 0 ? 'create' : 'pick';
    }
    return this.writesDocument() ? 'document' : 'next';
  });
  readonly primary = computed(() => TASKS[this.task()]);
  /** Le client de la carte est imposé, mais son dossier n'est pas encore lu : il ne se cherche pas. */
  readonly readingHolder = computed(() => this.flow.holderFixed() && !this.store.holder());
  readonly replacing = computed(() => this.flow.journey() === 'loss');
  readonly blocked = computed(() => this.busy() || this.readingHolder() || this.task() === 'pick' || (this.task() === 'next' && !this.flow.clientReady()));

  private holderRequest = crypto.randomUUID();
  private documentRequest = crypto.randomUUID();

  /** Une saisie modifiée est une autre demande : il faut chercher de nouveau. */
  identityChanged(): void {
    this.holderRequest = crypto.randomUUID();
    this.results.set(null);
    this.error.set(null);
  }

  documentChanged(): void {
    this.documentRequest = crypto.randomUUID();
    this.error.set(null);
  }

  act(): void {
    switch (this.task()) {
      case 'search': return this.search();
      case 'create': return this.create();
      case 'document': return this.saveDocument();
      case 'next': return this.flow.next();
    }
  }

  create(): void {
    const [lastName, firstName, birthDate] = [this.lastName().trim(), this.firstName().trim(), this.birthDate()];
    if (!lastName || !firstName || !birthDate) {
      this.error.set('Pour créer le dossier, il faut le nom, le prénom et la date de naissance.');
      return;
    }
    this.send(this.api.createHolder(COUNTER_ORGANIZATION, { requestId: this.holderRequest, lastName, firstName, birthDate }), holder => this.choose(holder.id));
  }

  choose(id: number | null): void {
    this.results.set(null);
    this.error.set(null);
    this.addingDocument.set(false);
    this.flow.chooseHolder(id);
  }

  chooseDocument(id: number): void {
    this.addingDocument.set(false);
    this.flow.chosenProof.set(id);
  }

  private search(): void {
    const name = this.lastName().trim();
    if (name.length < 2) {
      this.error.set('Saisissez au moins 2 lettres du nom.');
      return;
    }
    this.send(this.api.searchHolders(COUNTER_ORGANIZATION, name, this.birthDate() || null), results => this.results.set(results));
  }

  private saveDocument(): void {
    const reference = this.reference().trim();
    const validUntil = this.needsEnd() ? this.validUntil() : null;
    if (!reference || validUntil === '') {
      this.error.set(this.needsEnd() ? 'Il faut le numéro du document et sa date de fin.' : 'Il faut le numéro du document.');
      return;
    }
    const holderId = this.store.holder()!.id;
    this.send(this.api.addProof(COUNTER_ORGANIZATION, holderId, {
      requestId: this.documentRequest, profileCode: this.flow.profileCode()!, documentReference: reference, issuer: this.issuer().trim() || null, validUntil
    }), proof => {
      this.choose(holderId);
      this.chooseDocument(proof.id);
      for (const field of [this.reference, this.issuer, this.validUntil]) field.set('');
      this.documentChanged();
    });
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
