import { Injectable, NgZone, OnDestroy, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import {
  EMPTY, Observable, Subject, Subscription, catchError, defer, expand, finalize, forkJoin, map, of, reduce, retry, switchMap, takeUntil, tap, throwError, timer
} from 'rxjs';
import { CounterApiService } from '../../../core/services/counter-api.service';
import { ReferentialApiService } from '../../../core/services/referential-api.service';
import {
  CardCheck, CardImage, CounterCatalog, CounterJournal, CounterJournalEntry, CounterOutcome, CounterWriteType, Holder, Identified, IncompleteReplacement,
  IncompleteReplacementPage, LossReason, ReplacementPlan, ReplacementRequest, ReplacementResult
} from '../../../core/models/counter.model';
import { counterErrorMessage, isCounterMissing, isOutcomeUnknown, refusalMessage, replacementErrorMessage } from './counter-messages';
import { LOSS_UNANSWERED } from './loss-texts';
import { apiErrorCode } from '../../../core/utils/api-errors';

/** Le guichet de démonstration est enrôlé dans cette organisation, et dans elle seule. */
export const COUNTER_ORGANIZATION = 'DEMO-TRANSIT';

/** Attente avant de renvoyer les ventes quand le réseau manque. */
export const RETRY_MS = 30_000;

/** Attente avant de relire une page de la liste refusée pour trop de requêtes, et nombre d'essais. */
export const PAGE_RETRY_MS = 1_000;
const PAGE_RETRIES = 5;

/** États qui interdisent toute vente sur la carte. */
const BLOCKING_STATES: ReadonlySet<string> = new Set(['BLOCKED', 'LOST', 'STOLEN']);
/** Refus du guichet qui viennent de l'état de la carte : il est relu. */
const CARD_REFUSALS: ReadonlySet<string> = new Set(['CARD_DECLARED_LOST', 'CARD_BLOCKED', 'REPLACEMENT_INCOMPLETE']);

/** Positions du client et de la carte remplacée dans la ligne signée `JANUS-SALE/1` (format figé, ADR-010 §6). */
const HOLDER_FIELD = 7;
const REPLACED_CARD_FIELD = 18;

const NOT_VERIFIED = 'La vérification n\'a pas abouti. Réessayez dans un instant.';

/** Remplacement commencé que l'agent peut terminer. */
export type ReadyReplacement = Pick<IncompleteReplacement, 'lostCardUid' | 'replacementCardUid'>;

/** Opération dont la réponse s'est perdue : elle est recherchée dans le journal après la vente `afterSale`. */
export interface UnverifiedWrite {
  type: CounterWriteType | 'REPLACEMENT';
  cardUid: string;
  afterSale: number;
  /** Contenu de la demande, clé de `pending`. */
  content: string;
  /** Client de la demande ; absent pour un abonnement. */
  holderId?: number | null;
  /** Remplacement : le renvoyer rend le même remplacement, au lieu de le chercher dans le journal. */
  replacement?: ReplacementRequest;
}

/** Demande à laquelle le guichet n'a pas encore répondu : un nouvel essai identique garde son identifiant. */
interface PendingRequest {
  requestId: string;
  afterSale: number | null;
}

/** Issue d'une opération : faite (avec son numéro de vente), ou non faite avec le message à afficher (`refused` : refus du guichet). */
export type WriteResult =
  | { done: true; saleNumber: number | null; replacement?: ReplacementResult }
  | { done: false; refused: boolean; message: string };

/** Déclaration enregistrée (`plan` nul si une autre demande l'avait déjà faite), ou message à afficher. */
export type DeclarationResult = { declared: true; plan: ReplacementPlan | null } | { declared: false; message: string };

const unsentNumbers = (journal: CounterJournal | null): number[] =>
  (journal?.entries ?? []).filter(entry => entry.status === 'Confirmed' && entry.upload !== 'Accepted').map(entry => entry.saleNumber);

/** Ventes confirmées du journal que la plateforme n'a pas encore reçues. */
export const unsentSales = (journal: CounterJournal | null): number => unsentNumbers(journal).length;

/**
 * État de l'écran du guichet, en mémoire seulement et propre à la page : il disparaît avec elle et à chaque changement de
 * session, données du porteur comprises.
 */
@Injectable()
export class CounterStore implements OnDestroy {
  private readonly api = inject(CounterApiService);
  private readonly referential = inject(ReferentialApiService);
  private readonly zone = inject(NgZone);
  private readonly cleared = new Subject<void>();
  private cardReading?: Subscription;
  private cardHolderReading?: Subscription;
  private cardChecking?: Subscription;
  private holderReading?: Subscription;
  private incompleteReading?: Subscription;
  private retry?: ReturnType<typeof setTimeout>;
  private journalAsked = 0;
  private journalShown = 0;
  /** Demandes sans réponse du guichet, par contenu. */
  private readonly pending = new Map<string, PendingRequest>();

  readonly journal = signal<CounterJournal | null>(null);
  readonly counterCode = computed(() => this.journal()?.counterCode ?? '');
  readonly catalog = signal<CounterCatalog | null>(null);
  readonly missing = signal(false);
  readonly error = signal<string | null>(null);

  readonly cardUid = signal<string | null>(null);
  readonly card = signal<CardImage | null>(null);
  readonly cardError = signal<string | null>(null);
  /** Client lié à la carte du lecteur : `undefined` tant qu'il n'est pas lu, `null` pour une carte sans nom. */
  readonly cardHolderId = signal<number | null | undefined>(undefined);
  /** État de la carte du lecteur lu par le guichet : `null` tant qu'il n'est pas lu (guichet guidé 1b-1). */
  readonly cardCheck = signal<CardCheck | null>(null);
  /** Carte perdue, volée ou en opposition : aucune vente dessus. */
  readonly cardBlocked = computed(() => BLOCKING_STATES.has(this.cardCheck()?.state ?? 'USABLE'));

  /** Ventes perdues avec un redémarrage du guichet de démonstration, tant que l'agent n'a pas lu l'avertissement. */
  readonly lostSales = signal(0);
  /** Remplacements commencés connus de la plateforme ; `null` tant que la liste n'est pas lue en entier. */
  private readonly incomplete = signal<IncompleteReplacement[] | null>(null);
  readonly incompleteError = signal<string | null>(null);
  /**
   * Remplacements que l'agent peut terminer : ceux de la plateforme, complétés par le journal du guichet, qui connaît aussi
   * ce qui n'est pas encore envoyé. Les frais sont la dernière étape : une fois au journal, tout est fait.
   */
  readonly readyReplacements = computed<ReadyReplacement[]>(() => {
    const sales = (this.journal()?.entries ?? []).filter(e => e.status === 'Confirmed');
    const fees = sales.filter(e => e.type === 'NEW_CARD_FEE');
    const finishedHere = new Set(fees.filter(e => e.upload !== 'Accepted').map(replacedCard));
    const known = (this.incomplete() ?? []).filter(r => r.state === 'READY' && !finishedHere.has(r.lostCardUid));
    const seen = new Set([...known.map(r => r.lostCardUid), ...fees.map(replacedCard)]);
    const started = sales.filter(e => e.type === 'CARD_ISSUE' && replacedCard(e) && !seen.has(replacedCard(e)));
    return [...known, ...started.map(e => ({ lostCardUid: replacedCard(e), replacementCardUid: e.cardUid }))];
  });
  /** Remplacements qui attendent une vente d'un autre guichet : rien à faire ici. */
  readonly waitingReplacements = computed(() => (this.incomplete() ?? []).filter(r => r.state === 'WAITING').length);

  readonly holder = signal<Holder | null>(null);
  readonly holderError = signal<string | null>(null);

  readonly busy = signal(false);
  readonly unverified = signal<UnverifiedWrite | null>(null);
  /** Aucune écriture tant qu'une opération est en cours ou que l'issue de la précédente est inconnue. */
  readonly locked = computed(() => this.busy() || this.unverified() !== null);

  /** Ventes faites ici et pas encore reçues par la plateforme. */
  readonly waiting = computed(() => unsentSales(this.journal()));
  readonly sending = signal(false);
  private readonly unreachable = signal(false);
  readonly offline = computed(() => this.journal()?.online === false || this.unreachable());

  /** Ventes reçues avec une anomalie (par exemple sur une carte déjà bloquée) : le responsable les verra. */
  readonly flagged = computed(() => (this.journal()?.entries ?? [])
    .filter(entry => entry.status === 'Confirmed' && entry.uploadResult === 'ANOMALY').length);

  /** Cartes émises depuis le démarrage de l'API, la plus récente en premier. */
  readonly cards = computed(() => (this.journal()?.entries ?? [])
    .filter(entry => entry.type === 'CARD_ISSUE' && entry.status === 'Confirmed')
    .map(entry => entry.cardUid)
    .reverse());

  profileName(code: string): string {
    return this.catalog()?.profiles.find(p => p.profileCode === code)?.name ?? code;
  }

  productName(code: string): string {
    return this.catalog()?.products.find(p => p.code === code)?.name ?? code;
  }

  ngOnDestroy(): void {
    this.clear();
  }

  clear(): void {
    this.cleared.next();
    clearTimeout(this.retry);
    this.unreachable.set(false);
    this.selectCard(null);
    this.incompleteReading?.unsubscribe();
    this.incomplete.set(null);
    this.incompleteError.set(null);
    this.lostSales.set(0);
    this.journal.set(null);
    this.catalog.set(null);
    this.missing.set(false);
    this.error.set(null);
    this.unverified.set(null);
    this.pending.clear();
  }

  /** Lit le journal, reprend l'envoi des ventes restées ici, puis lit le référentiel. Un guichet absent (404) n'est pas une erreur. */
  load(): void {
    this.clear();
    this.readJournal().pipe(
      tap(() => this.send()),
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
      next: () => {
        this.error.set(null);
        this.send();
      },
      error: (error: HttpErrorResponse) => this.error.set(counterErrorMessage(error))
    });
  }

  /**
   * Envoie les ventes en attente, puis relit le journal. Sans réseau, un nouvel essai part toutes les 30 secondes tant que
   * l'écran est ouvert. Une vente refusée par la plateforme arrête l'envoi : le guichet n'en saute jamais une seul.
   */
  send(): void {
    if (this.sending() || this.waiting() === 0 || this.journal()!.stopped) return;
    clearTimeout(this.retry);
    this.sending.set(true);
    const before = unsentNumbers(this.journal()).join();
    this.api.sync().pipe(
      switchMap(result => this.readJournal().pipe(map(() => result.status !== 'Offline'))),
      catchError(() => of(false)),
      finalize(() => this.sending.set(false)),
      takeUntil(this.cleared)
    ).subscribe(reached => {
      this.sending.set(false);
      this.unreachable.set(!reached);
      // Une vente a pu être faite pendant l'envoi : elle part tout de suite. Mais si rien n'est passé, on attend : sinon le guichet
      // appellerait le serveur sans fin.
      if (reached && unsentNumbers(this.journal()).join() !== before) this.send();
      else this.zone.runOutsideAngular(() => { this.retry = setTimeout(() => this.zone.run(() => this.send()), RETRY_MS); });
    });
  }

  /**
   * Lit les remplacements à terminer, page après page jusqu'à la dernière : une page peut être vide et avoir une suite. La
   * liste précédente reste affichée jusque-là.
   */
  readIncompleteReplacements(): void {
    this.incompleteReading?.unsubscribe();
    this.incompleteError.set(null);
    const page = (after: number | null): Observable<IncompleteReplacementPage> => this.api.getIncompleteReplacements(COUNTER_ORGANIZATION, after).pipe(
      retry({ count: PAGE_RETRIES, delay: (error: HttpErrorResponse) => error.status === 429 ? timer(PAGE_RETRY_MS) : throwError(() => error) })
    );
    this.incompleteReading = page(null).pipe(
      expand(({ nextAfter }) => nextAfter === null ? EMPTY : page(nextAfter)),
      reduce((all, { items }) => [...all, ...items], [] as IncompleteReplacement[])
    ).subscribe({
      next: all => this.incomplete.set(all),
      error: (error: HttpErrorResponse) => this.incompleteError.set(counterErrorMessage(error))
    });
  }

  /** Carte de remplacement émise ici pour cette carte perdue, même pas encore envoyée. */
  replacementIssuedHere(lostUid: string): string | null {
    return (this.journal()?.entries ?? [])
      .find(e => e.status === 'Confirmed' && e.type === 'CARD_ISSUE' && replacedCard(e) === lostUid)?.cardUid ?? null;
  }

  setOnline(online: boolean): Observable<unknown> {
    return this.api.setOnline(online).pipe(
      switchMap(() => this.readJournal()),
      tap(() => {
        this.unreachable.set(false);
        this.send();
        // Le réseau change ce que le guichet sait de la carte posée.
        const uid = this.cardUid();
        if (uid) this.checkCard(uid);
      }),
      takeUntil(this.cleared)
    );
  }

  /** Pose une carte sur le lecteur (ou la retire) : son contenu est lu, puis son client. */
  selectCard(uid: string | null): void {
    this.cardHolderReading?.unsubscribe();
    this.closeHolder();
    this.cardHolderId.set(undefined);
    this.readCard(uid);
    this.checkCard(uid);
    if (!uid) return;
    // Une vente pas encore envoyée n'est connue que du journal du guichet.
    const known = holderInJournal(this.journal(), uid);
    this.cardHolderReading = (known ? of(known) : this.api.getCardHolder(uid).pipe(
      map(link => link.holderId),
      catchError((error: HttpErrorResponse) => error.status === 404 ? of(null) : throwError(() => error))
    )).subscribe({
      next: id => {
        this.cardHolderId.set(id);
        if (id) this.openHolder(id);
      },
      error: (error: HttpErrorResponse) => this.holderError.set(counterErrorMessage(error))
    });
  }

  /**
   * Lit l'état de la carte par le guichet (guichet guidé 1b-1). Si la lecture échoue, l'état reste inconnu, comme hors
   * réseau : la vente reste possible et le guichet la refusera lui-même s'il apprend que la carte est bloquée.
   */
  private checkCard(uid: string | null): void {
    this.cardChecking?.unsubscribe();
    this.cardCheck.set(null);
    if (!uid) return;
    this.cardChecking = this.api.checkCard(uid).pipe(
      catchError(() => of<CardCheck>({ cardUid: uid, state: null, checked: false, replacementOf: null, replacementIncomplete: false }))
    ).subscribe(check => this.cardCheck.set(check));
  }

  private readCard(uid: string | null): void {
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

  /** Ouvre le dossier d'un client ; relire celui qui est ouvert le garde à l'écran. */
  openHolder(id: number): void {
    if (this.holder()?.id !== id) this.closeHolder();
    this.holderReading?.unsubscribe();
    this.holderError.set(null);
    this.holderReading = this.api.getHolder(COUNTER_ORGANIZATION, id).subscribe({
      next: holder => this.holder.set(holder),
      error: (error: HttpErrorResponse) => this.holderError.set(counterErrorMessage(error))
    });
  }

  closeHolder(): void {
    this.holderReading?.unsubscribe();
    this.holder.set(null);
    this.holderError.set(null);
  }

  /**
   * Exécute une écriture du guichet. Le journal est relu juste avant : si la réponse se perd, une vente plus récente dans le
   * journal prouve que l'opération a eu lieu. L'écran ne renvoie rien de lui-même, mais le navigateur peut le faire, et une
   * première demande peut arriver en retard : la même demande garde son `requestId` jusqu'à la réponse du guichet, qui rend
   * alors la vente déjà faite.
   */
  write<T extends { cardUid: string; holderId?: number | null }>(type: CounterWriteType, request: T, send: (request: Identified<T>) => Observable<CounterOutcome>): Observable<WriteResult> {
    if (this.locked()) return EMPTY;
    this.busy.set(true);
    const { cardUid, holderId } = request;
    const content = JSON.stringify([type, request]);
    const pending = this.pending.get(content) ?? { requestId: crypto.randomUUID(), afterSale: null };
    this.pending.set(content, pending);
    let sent: UnverifiedWrite | null = null;
    return this.readJournal().pipe(
      switchMap(journal => {
        // Un UID n'est émis qu'une fois : toute émission du journal compte, même arrivée en retard.
        pending.afterSale ??= type === 'CARD_ISSUE' ? 0 : lastSaleNumber(journal);
        sent = { type, cardUid, afterSale: pending.afterSale, content, holderId };
        return send({ ...request, requestId: pending.requestId });
      }),
      switchMap(outcome => {
        this.pending.delete(content);
        if (outcome.succeeded) {
          return of<WriteResult>({ done: true, saleNumber: outcome.sale?.saleNumber ?? null });
        }
        // Le guichet a appris que la carte est bloquée : l'écran le montre aussi sur la carte.
        if (outcome.refusal && CARD_REFUSALS.has(outcome.refusal) && this.cardUid() === cardUid) this.checkCard(cardUid);
        return type === 'CARD_ISSUE' && outcome.refusal === 'CARD_NOT_BLANK'
          ? this.check(sent!, refusalMessage(outcome.refusal))
          : of<WriteResult>({ done: false, refused: true, message: refusalMessage(outcome.refusal) });
      }),
      catchError((error: HttpErrorResponse) => sent && isOutcomeUnknown(error)
        ? this.check(sent)
        : of<WriteResult>({ done: false, refused: false, message: counterErrorMessage(error) })),
      tap(result => {
        if (result.done) this.afterWrite(sent!);
      }),
      finalize(() => this.busy.set(false)),
      takeUntil(this.cleared)
    );
  }

  /**
   * Déclare une carte perdue ou volée. Sans réponse, un nouvel essai garde son `requestId` : la plateforme rend la
   * déclaration déjà faite.
   */
  declareLoss(cardUid: string, reason: LossReason): Observable<DeclarationResult> {
    if (this.locked()) return EMPTY;
    this.busy.set(true);
    const content = JSON.stringify(['LOSS', cardUid, reason]);
    const { requestId } = this.pending.get(content) ?? { requestId: crypto.randomUUID() };
    this.pending.set(content, { requestId, afterSale: null });
    return this.api.declareLoss(cardUid, { reason, requestId }).pipe(
      map((response): DeclarationResult => {
        this.pending.delete(content);
        return { declared: true, plan: response.plan };
      }),
      catchError((error: HttpErrorResponse) => of<DeclarationResult>(apiErrorCode(error) === 'card_already_declared'
        ? { declared: true, plan: null }
        : {
          declared: false,
          message: isOutcomeUnknown(error)
            ? LOSS_UNANSWERED
            : counterErrorMessage(error)
        })),
      finalize(() => this.busy.set(false)),
      takeUntil(this.cleared)
    );
  }

  /**
   * Remplace une carte perdue, ou termine son remplacement. Une carte perdue n'a qu'une carte de remplacement : si la réponse
   * se perd, la même demande est renvoyée et le guichet reprend le remplacement déjà fait, sans jamais en faire un second.
   */
  replaceCard(request: ReplacementRequest): Observable<WriteResult> {
    return this.locked() ? EMPTY : this.sendReplacement(request, false);
  }

  private sendReplacement(request: ReplacementRequest, verifying: boolean): Observable<WriteResult> {
    this.busy.set(true);
    return this.postReplacement(request, verifying).pipe(
      tap(() => {
        // Aussi après un échec : le guichet a pu redémarrer.
        if (!this.unverified()) this.refreshJournal();
      }),
      finalize(() => this.busy.set(false)),
      takeUntil(this.cleared)
    );
  }

  private postReplacement(request: ReplacementRequest, verifying: boolean): Observable<WriteResult> {
    return this.api.replaceCard(request).pipe(
      map((replacement): WriteResult => {
        this.unverified.set(null);
        return { done: true, saleNumber: null, replacement };
      }),
      catchError((error: HttpErrorResponse) => {
        if (!verifying && isOutcomeUnknown(error)) {
          this.unverified.set({ type: 'REPLACEMENT', cardUid: request.newCardUid, afterSale: 0, content: '', replacement: request });
          return this.postReplacement(request, true);
        }
        // Pendant la vérification, seule une réponse du guichet sur ce remplacement lève le doute.
        if (verifying && error.status !== 404 && error.status !== 409) return of<WriteResult>({ done: false, refused: false, message: NOT_VERIFIED });
        this.unverified.set(null);
        return of<WriteResult>({ done: false, refused: false, message: replacementErrorMessage(error) });
      })
    );
  }

  /** Recherche de nouveau l'opération dont l'issue est inconnue. */
  verify(): Observable<WriteResult> {
    const write = this.unverified();
    if (!write || this.busy()) return EMPTY;
    if (write.replacement) return this.sendReplacement(write.replacement, true);
    this.busy.set(true);
    return this.check(write).pipe(
      tap(result => {
        if (result.done) this.afterWrite(write);
      }),
      finalize(() => this.busy.set(false)),
      takeUntil(this.cleared)
    );
  }

  private check(write: UnverifiedWrite, notFound = 'La connexion s\'est coupée et rien n\'a été enregistré. Vous pouvez valider de nouveau : l\'opération ne sera pas faite deux fois.'): Observable<WriteResult> {
    this.unverified.set(write);
    return this.readJournal().pipe(
      map((journal): WriteResult => {
        this.unverified.set(null);
        const entry = recordedSince(journal, write);
        if (entry) this.pending.delete(write.content);
        return entry ? { done: true, saleNumber: entry.saleNumber } : { done: false, refused: false, message: notFound };
      }),
      catchError(() => of<WriteResult>({ done: false, refused: false, message: NOT_VERIFIED }))
    );
  }

  private afterWrite(write: UnverifiedWrite): void {
    // Une carte garde son premier client : seule une demande qui en porte un, ou l'émission, le fait connaître.
    if (write.type === 'CARD_ISSUE' || write.holderId) this.cardHolderId.set(write.holderId);
    this.readCard(write.cardUid);
    this.refreshJournal();
  }

  /** Lit le journal ; une réponse arrivée après celle d'une demande plus récente n'est pas affichée. */
  private readJournal(): Observable<CounterJournal> {
    return defer(() => {
      const asked = ++this.journalAsked;
      return this.api.getJournal().pipe(tap(journal => {
        if (asked < this.journalShown) return;
        this.journalShown = asked;
        // Le guichet de démonstration a redémarré : son journal et ses cartes sont vides.
        const previous = this.journal();
        if (previous && previous.startedAt !== journal.startedAt) this.lostSales.update(lost => lost + this.waiting());
        this.journal.set(journal);
      }));
    });
  }

  private readCatalog(): Observable<CounterCatalog> {
    return this.referential.getLines(COUNTER_ORGANIZATION).pipe(switchMap(({ serviceDay, lines }) => forkJoin({
      serviceDay: of(serviceDay),
      lines: of(lines),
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

/** Carte perdue citée par une émission de remplacement ou ses frais ; vide sinon. */
function replacedCard(entry: CounterJournalEntry): string {
  return entry.canonical.split('|')[REPLACED_CARD_FIELD] ?? '';
}

/** Client inscrit dans une vente confirmée de cette carte. */
function holderInJournal(journal: CounterJournal | null, uid: string): number | null {
  const holders = (journal?.entries ?? [])
    .filter(e => e.status === 'Confirmed' && e.cardUid === uid)
    .map(e => Number(e.canonical.split('|')[HOLDER_FIELD]));
  return holders.find(id => id > 0) ?? null;
}

function lastSaleNumber(journal: CounterJournal): number {
  return Math.max(0, ...journal.entries.filter(e => e.status === 'Confirmed').map(e => e.saleNumber));
}
