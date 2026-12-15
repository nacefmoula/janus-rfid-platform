import { Injectable, OnDestroy, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { EMPTY, Observable, Subject, Subscription, catchError, finalize, forkJoin, map, of, switchMap, takeUntil, tap } from 'rxjs';
import { CounterApiService } from '../../../core/services/counter-api.service';
import { ReferentialApiService } from '../../../core/services/referential-api.service';
import {
  CardImage, CounterCatalog, CounterJournal, CounterJournalEntry, CounterOutcome, CounterWriteType, Holder, HolderCard, Identified
} from '../../../core/models/counter.model';
import { counterErrorMessage, isCounterMissing, isOutcomeUnknown, refusalMessage } from './counter-messages';

/** Le guichet de démonstration est enrôlé dans cette organisation, et dans elle seule. */
export const COUNTER_ORGANIZATION = 'DEMO-TRANSIT';

/** Opération dont la réponse s'est perdue : elle est recherchée dans le journal après la vente `afterSale`. */
export interface UnverifiedWrite {
  type: CounterWriteType;
  cardUid: string;
  afterSale: number;
  /** Contenu de la demande, clé de `pending`. */
  content: string;
}

/** Demande à laquelle le guichet n'a pas encore répondu : un nouvel essai identique garde son identifiant. */
interface PendingRequest {
  requestId: string;
  afterSale: number | null;
}

/** Issue d'une opération : faite (avec son numéro de vente), ou non faite avec le message à afficher. */
export type WriteResult =
  | { done: true; saleNumber: number | null }
  | { done: false; message: string };

/**
 * État de l'écran du guichet, en mémoire seulement et propre à la page : il disparaît avec elle et à chaque changement de
 * session, données du porteur comprises.
 */
@Injectable()
export class CounterStore implements OnDestroy {
  private readonly api = inject(CounterApiService);
  private readonly referential = inject(ReferentialApiService);
  private readonly cleared = new Subject<void>();
  private cardReading?: Subscription;
  private holderReading?: Subscription;
  /** Demandes sans réponse du guichet, par contenu. */
  private readonly pending = new Map<string, PendingRequest>();

  readonly journal = signal<CounterJournal | null>(null);
  readonly catalog = signal<CounterCatalog | null>(null);
  readonly missing = signal(false);
  readonly error = signal<string | null>(null);

  readonly cardUid = signal<string | null>(null);
  readonly card = signal<CardImage | null>(null);
  readonly cardError = signal<string | null>(null);

  readonly holder = signal<Holder | null>(null);
  readonly holderCards = signal<HolderCard[]>([]);
  readonly holderError = signal<string | null>(null);

  readonly busy = signal(false);
  readonly unverified = signal<UnverifiedWrite | null>(null);
  /** Aucune écriture tant qu'une opération est en cours ou que l'issue de la précédente est inconnue. */
  readonly locked = computed(() => this.busy() || this.unverified() !== null);

  /** Cartes émises depuis le démarrage de l'API, la plus récente en premier. */
  readonly cards = computed(() => (this.journal()?.entries ?? [])
    .filter(entry => entry.type === 'CARD_ISSUE' && entry.status === 'Confirmed')
    .map(entry => entry.cardUid)
    .reverse());

  ngOnDestroy(): void {
    this.clear();
  }

  clear(): void {
    this.cleared.next();
    this.closeHolder();
    this.selectCard(null);
    this.journal.set(null);
    this.catalog.set(null);
    this.missing.set(false);
    this.error.set(null);
    this.unverified.set(null);
    this.pending.clear();
  }

  /** Lit le journal, puis le référentiel de la journée. Un guichet absent (404) n'est pas une erreur. */
  load(): void {
    this.clear();
    this.readJournal().pipe(
      catchError((error: HttpErrorResponse) => {
        if (isCounterMissing(error)) this.missing.set(true);
        else this.error.set(counterErrorMessage(error));
        return EMPTY;
      }),
      switchMap(() => this.readCatalog().pipe(catchError((error: HttpErrorResponse) => {
        this.error.set(counterErrorMessage(error));
        return EMPTY;
      }))),
      takeUntil(this.cleared)
    ).subscribe(catalog => this.catalog.set(catalog));
  }

  refreshJournal(): void {
    this.readJournal().pipe(takeUntil(this.cleared)).subscribe({
      next: () => this.error.set(null),
      error: (error: HttpErrorResponse) => this.error.set(counterErrorMessage(error))
    });
  }

  selectCard(uid: string | null): void {
    this.cardReading?.unsubscribe();
    this.cardUid.set(uid);
    this.card.set(null);
    this.cardError.set(null);
    if (!uid) return;
    this.cardReading = this.api.getCard(uid).subscribe({
      next: card => this.card.set(card),
      error: (error: HttpErrorResponse) => this.cardError.set(counterErrorMessage(error))
    });
  }

  openHolder(id: number): void {
    this.closeHolder();
    this.holderReading = forkJoin({
      holder: this.api.getHolder(COUNTER_ORGANIZATION, id),
      cards: this.api.getHolderCards(COUNTER_ORGANIZATION, id)
    }).subscribe({
      next: ({ holder, cards }) => {
        this.holder.set(holder);
        this.holderCards.set(cards);
      },
      error: (error: HttpErrorResponse) => this.holderError.set(counterErrorMessage(error))
    });
  }

  closeHolder(): void {
    this.holderReading?.unsubscribe();
    this.holder.set(null);
    this.holderCards.set([]);
    this.holderError.set(null);
  }

  /**
   * Exécute une écriture du guichet. Le journal est relu juste avant : si la réponse se perd, une vente plus récente dans le
   * journal prouve que l'opération a eu lieu. L'écran ne renvoie rien de lui-même, mais le navigateur peut le faire, et une
   * première demande peut arriver en retard : la même demande garde son `requestId` jusqu'à la réponse du guichet, qui rend
   * alors la vente déjà faite.
   */
  write<T extends { cardUid: string }>(type: CounterWriteType, request: T, send: (request: Identified<T>) => Observable<CounterOutcome>): Observable<WriteResult> {
    if (this.locked()) return EMPTY;
    this.busy.set(true);
    const { cardUid } = request;
    const content = JSON.stringify([type, request]);
    const pending = this.pending.get(content) ?? { requestId: crypto.randomUUID(), afterSale: null };
    this.pending.set(content, pending);
    let sent: UnverifiedWrite | null = null;
    return this.readJournal().pipe(
      switchMap(journal => {
        // Un UID n'est émis qu'une fois : toute émission du journal compte, même arrivée en retard.
        pending.afterSale ??= type === 'CARD_ISSUE' ? 0 : lastSaleNumber(journal);
        sent = { type, cardUid, afterSale: pending.afterSale, content };
        return send({ ...request, requestId: pending.requestId });
      }),
      switchMap(outcome => {
        this.pending.delete(content);
        if (outcome.succeeded) {
          return of<WriteResult>({ done: true, saleNumber: outcome.sale?.saleNumber ?? null });
        }
        return type === 'CARD_ISSUE' && outcome.refusal === 'CARD_NOT_BLANK'
          ? this.check(sent!, refusalMessage(outcome.refusal))
          : of<WriteResult>({ done: false, message: refusalMessage(outcome.refusal) });
      }),
      catchError((error: HttpErrorResponse) => sent && isOutcomeUnknown(error)
        ? this.check(sent)
        : of<WriteResult>({ done: false, message: counterErrorMessage(error) })),
      tap(result => {
        if (result.done) this.afterWrite(sent!);
      }),
      finalize(() => this.busy.set(false)),
      takeUntil(this.cleared)
    );
  }

  /** Recherche de nouveau dans le journal l'opération dont l'issue est inconnue. */
  verify(): Observable<WriteResult> {
    const write = this.unverified();
    if (!write || this.busy()) return EMPTY;
    this.busy.set(true);
    return this.check(write).pipe(
      tap(result => {
        if (result.done) this.afterWrite(write);
      }),
      finalize(() => this.busy.set(false)),
      takeUntil(this.cleared)
    );
  }

  private check(write: UnverifiedWrite, notFound = 'La réponse du guichet s\'est perdue, et son journal ne contient pas l\'opération : rien n\'a été vendu. Vous pouvez recommencer.'): Observable<WriteResult> {
    this.unverified.set(write);
    return this.readJournal().pipe(
      map((journal): WriteResult => {
        this.unverified.set(null);
        const entry = recordedSince(journal, write);
        if (entry) this.pending.delete(write.content);
        return entry ? { done: true, saleNumber: entry.saleNumber } : { done: false, message: notFound };
      }),
      catchError(() => of<WriteResult>({ done: false, message: 'La réponse du guichet s\'est perdue et son journal est illisible.' }))
    );
  }

  private afterWrite(write: UnverifiedWrite): void {
    this.refreshJournal();
    this.selectCard(write.cardUid);
  }

  private readJournal(): Observable<CounterJournal> {
    return this.api.getJournal().pipe(tap(journal => this.journal.set(journal)));
  }

  private readCatalog(): Observable<CounterCatalog> {
    return this.referential.getLines(COUNTER_ORGANIZATION).pipe(switchMap(({ serviceDay }) => forkJoin({
      serviceDay: of(serviceDay),
      profiles: this.referential.getProfiles(COUNTER_ORGANIZATION, serviceDay).pipe(map(r => r.profiles.filter(p => p.status === 'ACTIVE'))),
      products: this.referential.getProducts(COUNTER_ORGANIZATION),
      grid: this.referential.getPriceGridInEffect(COUNTER_ORGANIZATION, serviceDay)
    })));
  }
}

/** Première opération confirmée du journal qui correspond à la demande et la suit. */
function recordedSince(journal: CounterJournal, write: UnverifiedWrite): CounterJournalEntry | undefined {
  return journal.entries.find(e => e.status === 'Confirmed' && e.type === write.type && e.cardUid === write.cardUid
    && e.saleNumber > write.afterSale);
}

function lastSaleNumber(journal: CounterJournal): number {
  return Math.max(0, ...journal.entries.filter(e => e.status === 'Confirmed').map(e => e.saleNumber));
}
