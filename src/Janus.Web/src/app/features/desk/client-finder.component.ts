import { ChangeDetectionStrategy, Component, inject, output, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { HolderSearchResult } from '../../core/models/counter.model';
import { HoldersApiService } from '../../core/services/holders-api.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { Reading } from '../../core/utils/reading';
import { formatDay } from '../../core/utils/service-day';

/** Chercher d'abord, créer ensuite : la même personne n'a qu'un dossier. */
@Component({
  selector: 'app-client-finder',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form class="finder" (submit)="$event.preventDefault(); search()">
      <label class="field"><span>Nom</span><input id="lastName" maxlength="64" autocomplete="off" [value]="lastName()" (input)="lastName.set($any($event.target).value); changed()" /></label>
      <label class="field"><span>Prénom</span><input id="firstName" maxlength="64" autocomplete="off" [value]="firstName()" (input)="firstName.set($any($event.target).value); changed()" /></label>
      <label class="field"><span>Date de naissance</span><input id="birthDate" type="date" autocomplete="off" [value]="birthDate()" (input)="birthDate.set($any($event.target).value); changed()" /></label>
      <button type="submit" class="btn btn-primary btn-lg" id="searchClient" [disabled]="results.busy()">{{ results.busy() ? 'Recherche…' : 'Chercher' }}</button>
    </form>
    @if (error() || results.error()) {
      <p class="notice bad" role="alert" id="finderError">{{ error() || results.error() }}</p>
    }
    @if (results.value(); as found) {
      <p role="status" id="found">{{ found.items.length ? "Est-ce l'une de ces personnes ?" : 'Personne à ce nom. Vérifiez l\\'orthographe, puis créez son dossier.' }}</p>
      <ul class="rows" id="matches">
        @for (person of found.items; track person.id) {
          <li>
            <button type="button" (click)="chosen.emit(person.id)">
              <span class="main"><b>{{ person.lastName }} {{ person.firstName }}</b><small>Date de naissance : {{ day(person.birthDate) }}</small></span>
            </button>
          </li>
        }
      </ul>
      @if (found.totalCount > found.items.length) {
        <p class="text-muted">{{ found.items.length }} personnes sur {{ found.totalCount }}. Ajoutez la date de naissance.</p>
      }
      <button type="button" class="btn" id="createClient" [disabled]="busy()" (click)="create()">{{ found.items.length ? "Non, c'est une autre personne : créer son dossier" : 'Créer son dossier' }}</button>
    }
  `,
  styles: `
    :host { display: grid; gap: 14px; justify-items: start; }
    .finder { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 14px; width: 100%; }
    .field { flex: 1 1 180px; }
    .rows { width: 100%; }
    p { margin: 0; }
  `
})
export class ClientFinderComponent {
  private readonly api = inject(HoldersApiService);
  readonly chosen = output<number>();

  readonly lastName = signal('');
  readonly firstName = signal('');
  readonly birthDate = signal('');
  readonly results = new Reading<HolderSearchResult>();
  readonly busy = signal(false);
  readonly error = signal('');
  readonly day = formatDay;
  /** Gardée tant que la saisie ne change pas : une réponse perdue ne crée pas deux dossiers. */
  private request = crypto.randomUUID();

  changed(): void {
    this.request = crypto.randomUUID();
    this.results.clear();
    this.error.set('');
  }

  search(): void {
    const name = this.lastName().trim();
    if (name.length < 2) this.error.set('Écrivez au moins deux lettres du nom.');
    else void this.results.load(this.api.search(name, this.birthDate() || null));
  }

  async create(): Promise<void> {
    const [lastName, firstName, birthDate] = [this.lastName().trim(), this.firstName().trim(), this.birthDate()];
    if (!firstName || !birthDate) {
      this.error.set('Pour créer le dossier, il faut aussi le prénom et la date de naissance.');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      const { id } = await firstValueFrom(this.api.create({ requestId: this.request, lastName, firstName, birthDate }));
      this.chosen.emit(id);
    } catch (error) {
      this.error.set(apiErrorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
