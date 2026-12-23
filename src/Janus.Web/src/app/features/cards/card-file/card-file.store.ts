import { Injectable, OnDestroy, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, Subject, Subscription, forkJoin, map, of, switchMap } from 'rxjs';
import { CardDetail, CardLedgerResponse } from '../../../core/models/card.model';
import { Holder, LossReason, ReplacementPlan } from '../../../core/models/counter.model';
import { Sale } from '../../../core/models/sale.model';
import { CardFileApiService } from '../../../core/services/card-file-api.service';
import { counterErrorMessage, isOutcomeUnknown } from '../../counter/shared/counter-messages';
import { LOSS_UNANSWERED } from '../../counter/shared/loss-texts';
import { canDeclare, cardState } from './card-file.rules';
import { ALREADY_DECLARED } from './card-file.texts';
import { apiErrorCode } from '../../../core/utils/api-errors';

/** Une partie de la fiche : lue, en cours de lecture (`value` indéfinie) ou illisible. */
export interface Part<T> {
  value?: T;
  error?: string;
}

/** Ventes affichées, et la carte que celle-ci remplace. */
export interface CardSales {
  items: Sale[];
  nextAfterId: number | null;
  replacedUid: string | null;
}

/**
 * Fiche d'une carte, sans rien savoir de l'écran. Une partie illisible n'empêche pas de lire les autres, et une erreur
 * n'est jamais présentée comme un état : sans l'état réel, la fiche n'affiche que l'erreur.
 */
@Injectable()
export class CardFileStore implements OnDestroy {
  private readonly api = inject(CardFileApiService);
  /** Lectures de la carte affichée : elles s'arrêtent dès qu'une autre carte est ouverte. */
  private reading = new Subscription();
  private sending?: Subscription;
  /** Déclarations sans réponse : un nouvel essai garde son identifiant, jamais deux déclarations. */
  private readonly unanswered = new Map<string, string>();

  readonly file = signal<Part<{ card: CardDetail; declaration: ReplacementPlan | null }>>({});
  readonly holder = signal<Part<Holder | null>>({});
  readonly sales = signal<Part<CardSales>>({});
  readonly loadingMore = signal(false);
  readonly ledger = signal<Part<CardLedgerResponse>>({});

  readonly card = computed(() => this.file().value?.card ?? null);
  readonly declaration = computed(() => this.file().value?.declaration ?? null);
  readonly state = computed(() => {
    const file = this.file().value;
    return file ? cardState(file.card.status, file.declaration) : null;
  });
  readonly declarable = computed(() => canDeclare(this.state()));

  readonly declaring = signal(false);
  readonly declareError = signal<string | null>(null);
  /** Ce qui vient de se passer, au-dessus de l'état relu. */
  readonly notice = signal<string | null>(null);
  /** La carte vient d'être déclarée, ici ou ailleurs. */
  readonly declared = new Subject<void>();

  ngOnDestroy(): void {
    this.reading.unsubscribe();
    this.sending?.unsubscribe();
  }

  open(uid: string): void {
    this.notice.set(null);
    this.declareError.set(null);
    this.read(uid);
  }

  readHolder(): void {
    const card = this.card();
    if (card) this.fill(this.holder, this.api.getHolder(card.organizationCode, card.uid));
  }

  readSales(): void {
    const card = this.card();
    if (!card) return;
    this.fill(this.sales, forkJoin({
      page: this.api.getSales(card.organizationCode, card.uid),
      replacedUid: this.api.getReplacedCard(card.organizationCode, card.uid)
    }).pipe(map(({ page, replacedUid }) => ({ items: page.items, nextAfterId: page.nextAfterId, replacedUid }))));
  }

  readMoreSales(): void {
    const [card, sales] = [this.card(), this.sales().value];
    if (!card || !sales?.nextAfterId || this.loadingMore()) return;
    this.loadingMore.set(true);
    this.reading.add(this.api.getSales(card.organizationCode, card.uid, { afterId: sales.nextAfterId }).subscribe({
      next: page => {
        this.loadingMore.set(false);
        this.sales.set({ value: { ...sales, items: [...sales.items, ...page.items], nextAfterId: page.nextAfterId } });
      },
      // Les ventes déjà lues restent affichées.
      error: (error: HttpErrorResponse) => {
        this.loadingMore.set(false);
        this.sales.set({ value: sales, error: counterErrorMessage(error) });
      }
    }));
  }

  /** L'ancien porte-monnaie n'est lu que si le responsable l'ouvre. */
  readLedger(): void {
    const card = this.card();
    if (card && !this.ledger().value) this.fill(this.ledger, this.api.getLedger(card.uid));
  }

  declare(reason: LossReason): void {
    const card = this.card();
    if (!card || !this.declarable() || this.declaring()) return;
    const key = `${card.uid} ${reason}`;
    const requestId = this.unanswered.get(key) ?? crypto.randomUUID();
    this.unanswered.set(key, requestId);
    this.declareError.set(null);
    this.declaring.set(true);
    this.sending = this.api.declareLoss(card.uid, reason, requestId).subscribe({
      next: () => this.showDeclared(card.uid, null),
      error: (error: HttpErrorResponse) => {
        // Déclarée entre-temps ailleurs : ce n'est pas une erreur, la fiche montre son état.
        if (apiErrorCode(error) === 'card_already_declared') {
          this.showDeclared(card.uid, ALREADY_DECLARED);
          return;
        }
        this.declaring.set(false);
        this.declareError.set(isOutcomeUnknown(error) ? LOSS_UNANSWERED : counterErrorMessage(error));
      }
    });
  }

  private showDeclared(uid: string, notice: string | null): void {
    this.unanswered.clear();
    this.declaring.set(false);
    this.open(uid);
    this.notice.set(notice);
    this.declared.next();
  }

  private read(uid: string): void {
    this.reading.unsubscribe();
    this.reading = new Subscription();
    this.loadingMore.set(false);
    for (const part of [this.holder, this.sales, this.ledger]) part.set({});
    this.fill(this.file, this.api.getCard(uid).pipe(switchMap(card =>
      (card.status === 'Active' ? of(null) : this.api.getDeclaration(uid)).pipe(map(declaration => ({ card, declaration })))
    )), () => {
      this.readHolder();
      this.readSales();
    });
  }

  private fill<T>(part: { set: (value: Part<T>) => void }, request: Observable<T>, done?: () => void): void {
    part.set({});
    this.reading.add(request.subscribe({
      next: value => {
        part.set({ value });
        done?.();
      },
      error: (error: HttpErrorResponse) => part.set({ error: counterErrorMessage(error) })
    }));
  }
}
