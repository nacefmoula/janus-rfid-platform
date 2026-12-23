import { Injectable, OnDestroy, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Subscription } from 'rxjs';
import { CounterApiService } from '../../../core/services/counter-api.service';
import { KnownCard, LossReason, ReplacementPlan, ReplacementResult } from '../../../core/models/counter.model';
import { CounterFlow } from './counter-flow';
import { BLOCKED_NEXT, cardNumber, counterErrorMessage, newCardUid, refusalMessage } from './counter-messages';
import { TILL_CLOSED, TillStore } from './till-store';
import { CounterStore, WriteResult } from './counter-store';

/** Remplacement fait, ou arrêté en route, à annoncer au client. */
export interface Replaced {
  lostUid: string;
  newUid: string;
  /** Carte au nom d'un client. */
  named: boolean;
  /** Frais demandés au client cette fois. */
  feeMillimes: number;
  /** Abonnements remis cette fois. */
  contracts: number;
  unreceived: number;
  /** Refus qui a arrêté le remplacement ; `null` s'il est terminé. */
  stoppedBy: string | null;
}

/**
 * Carte perdue ou volée : la déclarer, puis la remplacer. La déclaration est définitive ; le remplacement peut se faire plus
 * tard et se reprend là où il s'est arrêté. Le plan vient toujours de la plateforme.
 */
@Injectable()
export class LossFlow implements OnDestroy {
  private readonly api = inject(CounterApiService);
  private readonly store = inject(CounterStore);
  private readonly till = inject(TillStore);
  readonly flow = inject(CounterFlow);
  private readonly restarted = this.flow.restarted.subscribe(() => this.reset());
  private planReading?: Subscription;
  private declaring?: Subscription;
  /** Carte neuve posée pour ce remplacement : la même tant qu'il n'est pas fait. */
  private newUid = newCardUid();

  /** Carte choisie par l'agent. */
  readonly lost = signal<KnownCard | null>(null);
  readonly reason = signal<LossReason | null>(null);
  readonly confirmed = signal(false);
  readonly plan = signal<ReplacementPlan | null>(null);
  readonly planError = signal<string | null>(null);
  readonly result = signal<Replaced | null>(null);

  /** Carte de remplacement déjà émise : le remplacement se termine avec elle. */
  readonly issuedUid = computed(() => {
    const plan = this.plan();
    return plan ? plan.replacementCardUid ?? this.store.replacementIssuedHere(plan.cardUid) : null;
  });
  readonly fee = computed(() => this.plan()?.newCardFeeCharged ? 0 : this.plan()?.newCardFeeMillimes ?? null);
  readonly finished = computed(() => {
    const plan = this.plan();
    return !!plan && this.issuedUid() !== null && plan.newCardFeeCharged && plan.contracts.length === 0;
  });
  /** Des ventes encore ici manqueraient au plan : le remplacement attend qu'elles soient toutes reçues. */
  readonly waitsForSales = computed(() => this.store.waiting() > 0 || this.store.offline());
  /** Pourquoi cette carte ne peut pas être remplacée maintenant ; `null` si elle peut l'être. */
  readonly obstacle = computed(() => {
    const plan = this.plan();
    if (!plan || this.finished()) return null;
    if (!plan.profile && !this.issuedUid()) return refusalMessage('NO_REPLACEMENT_PROFILE');
    if (this.fee() && this.till.closed()) return TILL_CLOSED;
    return this.fee() === null ? refusalMessage('CATALOG_NOT_USABLE') : null;
  });

  ngOnDestroy(): void {
    this.restarted.unsubscribe();
    this.reset();
  }

  /** Les ventes en attente partent d'abord : le plan doit connaître tous les abonnements de la carte. */
  start(): void {
    if (this.store.locked()) return;
    this.flow.start('loss');
    this.store.send();
  }

  choose(card: KnownCard | null): void {
    this.lost.set(card);
    this.reason.set(null);
    this.confirmed.set(false);
  }

  chooseReason(reason: LossReason): void {
    this.reason.set(reason);
    this.confirmed.set(false);
  }

  declare(): void {
    const [lost, reason] = [this.lost(), this.reason()];
    if (!lost || !reason || !this.confirmed() || this.store.locked()) return;
    this.flow.error.set(null);
    this.declaring = this.store.declareLoss(lost.cardUid, reason).subscribe(result => {
      if (!result.declared) {
        this.flow.error.set(result.message);
        return;
      }
      this.flow.step.set('replacement');
      if (result.plan) this.show(result.plan);
      else this.readPlan();
    });
  }

  /** Remplace une carte déjà déclarée, ou reprend son remplacement. */
  open(lostUid: string): void {
    if (this.store.locked()) return;
    this.flow.start('loss');
    this.lost.set({ cardUid: lostUid, state: 'LOST', replacementCardUid: null });
    this.flow.step.set('replacement');
    this.store.send();
    this.readPlan();
  }

  readPlan(): void {
    const lost = this.lost();
    if (!lost) return;
    this.planReading?.unsubscribe();
    this.planError.set(null);
    this.planReading = this.api.getReplacementPlan(lost.cardUid).subscribe({
      next: plan => this.show(plan),
      error: (error: HttpErrorResponse) => this.planError.set(counterErrorMessage(error))
    });
  }

  replace(): void {
    const plan = this.plan();
    const fee = this.fee();
    if (!plan || fee === null || this.obstacle() || this.finished() || this.waitsForSales() || !this.flow.agreed() || this.store.locked()) return;
    const proof = this.needsDocument(plan) ? this.flow.proof() : null;
    const request = {
      lostCardUid: plan.cardUid, newCardUid: this.issuedUid() ?? this.newUid,
      holderId: proof ? plan.profile!.holderId : null, proofId: proof?.id ?? null, proofLastValidDay: proof?.lastValidDay ?? null
    };
    this.flow.run(this.store.replaceCard(request), result => this.conclude(plan, fee, result));
  }

  private conclude(plan: ReplacementPlan, feeMillimes: number, result: WriteResult): void {
    if (!result.done) {
      this.flow.error.set(result.message);
      // Tant que l'issue est inconnue, seul « Vérifier » est possible.
      if (!this.store.unverified()) this.readPlan();
      return;
    }
    const { newCardUid: newUid, unreceivedContracts: unreceived, outcomes } = result.replacement as ReplacementResult;
    const refusal = outcomes.find(o => !o.succeeded)?.refusal ?? null;
    if (!newUid) {
      this.flow.error.set(refusalMessage(refusal));
      this.flow.agreed.set(false);
      // Le document a pu prendre fin entre-temps : le dossier est relu et l'étape du client en demande un autre.
      if (refusal === 'PROOF_REQUIRED' && plan.profile?.holderId) {
        this.flow.asksDocument.set(false);
        this.store.openHolder(plan.profile.holderId);
      }
      this.readPlan();
      return;
    }
    const fee = outcomes.find(o => o.succeeded && o.sale?.type === 'NEW_CARD_FEE' && o.sale.amountMillimes > 0);
    this.till.record(fee?.sale?.saleNumber);
    const stopped = outcomes.some(o => !o.succeeded);
    this.result.set({
      lostUid: plan.cardUid, newUid, feeMillimes, unreceived, contracts: plan.contracts.length, named: !!plan.profile?.holderId,
      stoppedBy: stopped ? refusal ?? '' : null
    });
    this.flow.screen.set('replaced');
  }

  private show(plan: ReplacementPlan): void {
    // Un autre prix demande un nouvel accord du client.
    if (this.plan() && this.plan()!.newCardFeeMillimes !== plan.newCardFeeMillimes) this.flow.agreed.set(false);
    this.plan.set(plan);
    const profile = plan.profile;
    if (!profile) return;
    this.flow.profileCode.set(profile.profileCode);
    this.flow.chosenProof.set(profile.proofId ?? this.flow.chosenProof());
    if (profile.holderId && this.store.holder()?.id !== profile.holderId) this.store.openHolder(profile.holderId);
    if (this.needsDocument(plan) && !(this.flow.asksDocument() && this.flow.proof())) {
      this.flow.asksDocument.set(true);
      this.flow.step.set('client');
    }
  }

  /** Le document de l'ancienne carte n'est plus valable, et la nouvelle carte n'est pas encore émise. */
  private needsDocument(plan: ReplacementPlan): boolean {
    return this.flow.needsProof() && plan.profile?.proofId === null && this.issuedUid() === null;
  }

  private reset(): void {
    this.planReading?.unsubscribe();
    this.declaring?.unsubscribe();
    this.newUid = newCardUid();
    this.choose(null);
    this.plan.set(null);
    this.planError.set(null);
    this.result.set(null);
  }
}

/** Carte déjà remplacée ou en opposition, avec les mots de l'agent. */
export function lostCardDetail(card: KnownCard, ready: boolean): string {
  if (card.state === 'USABLE') return 'En service';
  if (card.state === 'BLOCKED') return `Bloquée par le responsable. ${BLOCKED_NEXT}`;
  if (ready) return 'Remplacement à terminer';
  return card.replacementCardUid ? `Remplacée par la carte n° ${cardNumber(card.replacementCardUid)}` : 'Carte bloquée, à remplacer';
}
