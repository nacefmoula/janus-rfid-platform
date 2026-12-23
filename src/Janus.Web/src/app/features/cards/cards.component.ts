import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Observable, Subject, catchError, debounceTime, map, merge, of, startWith, switchMap } from 'rxjs';
import { CardStatus, PagedResult, TransitCard } from '../../core/models/card.model';
import { CardsApiService } from '../../core/services/cards-api.service';
import { CardOpening } from '../../core/services/card-opening.service';
import { SessionService } from '../../core/services/session.service';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { cardNumber } from '../../core/utils/card-number';
import { CardEdit, CardFileComponent } from './card-file/card-file.component';
import { CardEditComponent } from './card-edit.component';

type StatusFilter = 'ALL' | CardStatus;

const PAGE_SIZE = 25;

/** Un numéro de carte se lit par groupes de quatre : les espaces ne comptent pas. Un libellé garde les siens. */
export function searchTerm(text: string): string {
  const compact = text.replace(/[\s-]/g, '');
  return /^(?=.*\d)[0-9a-f]+$/i.test(compact) ? compact.toUpperCase() : text.trim();
}

/** Cartes de la société : une recherche, une liste, et la fiche de la carte choisie à côté. */
@Component({
  selector: 'app-cards',
  imports: [CardEditComponent, CardFileComponent, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './cards.component.html'
})
export class CardsComponent {
  private readonly api = inject(CardsApiService);
  readonly session = inject(SessionService);
  readonly cardNumber = cardNumber;

  readonly filters: readonly { value: StatusFilter; label: string }[] = [
    { value: 'ALL', label: 'Toutes' },
    { value: 'Active', label: 'En service' },
    { value: 'Revoked', label: 'Bloquées, perdues ou volées' }
  ];
  readonly search = signal('');
  readonly status = signal<StatusFilter>('ALL');
  readonly page = signal(1);
  /** Carte ouverte. Le numéro reste ici, jamais dans l'adresse de la page : l'historique du navigateur ne le garde pas. */
  readonly openUid = signal(inject(CardOpening).take());
  readonly editing = signal<CardEdit | null>(null);

  private readonly reload = new Subject<void>();
  private readonly query = computed(() => ({ search: searchTerm(this.search()), status: this.status(), page: this.page() }));
  /** `undefined` pendant la lecture, `null` si elle a échoué. */
  readonly result = toSignal(
    merge(toObservable(this.query).pipe(debounceTime(250)), this.reload).pipe(
      switchMap(() => this.read()),
      takeUntilDestroyed()
    )
  );
  readonly range = computed(() => {
    const result = this.result();
    if (!result?.totalCount) return '';
    const first = (result.page - 1) * result.pageSize + 1;
    return `${first} à ${first + result.items.length - 1} sur ${result.totalCount}`;
  });

  type(search: string): void {
    this.search.set(search);
    this.page.set(1);
  }

  filter(status: StatusFilter): void {
    this.status.set(status);
    this.page.set(1);
  }

  refresh(): void {
    this.reload.next();
  }

  /** La fiche se ferme pendant la modification, puis relit la carte. */
  edit(edit: CardEdit): void {
    this.editing.set(edit);
  }

  edited(changed: boolean): void {
    this.editing.set(null);
    if (changed) this.refresh();
  }

  private read(): Observable<PagedResult<TransitCard> | null | undefined> {
    const { search, status, page } = this.query();
    return this.api.getCards(page, PAGE_SIZE, search, status === 'ALL' ? null : status).pipe(
      map(result => {
        // La dernière page a pu disparaître depuis : on revient à celle qui existe.
        if (result.totalCount > 0 && page > result.totalPages) this.page.set(result.totalPages);
        return result;
      }),
      catchError(() => of(null)),
      startWith(this.result())
    );
  }
}
