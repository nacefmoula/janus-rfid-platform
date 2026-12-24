import { Injectable, OnDestroy, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, Subject, Subscription, finalize, map } from 'rxjs';
import { CounterApiService } from '../../../core/services/counter-api.service';
import { CounterQuote, HolderProof, ProfileRequest, SaleRequest } from '../../../core/models/counter.model';
import { Product } from '../../../core/models/referential.model';
import { addDays } from '../../../core/utils/service-day';
import { counterErrorMessage, newCardUid, refusalMessage } from './counter-messages';
import { CounterStore, WriteResult } from './counter-store';
import { TillStore } from './till-store';

/** Ce que veut le client. */
export type Journey = 'newCard' | 'renewal' | 'sale' | 'loss';
export type Step = 'tariff' | 'client' | 'agreement' | 'confirmation' | 'subscription' | 'payment' | 'lostCard' | 'declaration' | 'replacement';
export type Screen = 'home' | 'card' | 'journey' | 'done' | 'replaced' | 'till';

const STEPS: Readonly<Record<Journey, readonly Step[]>> = {
  newCard: ['tariff', 'client', 'agreement', 'subscription', 'payment'],
  renewal: ['tariff', 'client', 'confirmation'],
  sale: ['subscription', 'payment'],
  loss: ['lostCard', 'declaration', 'client', 'replacement']
};

/** Devis affiché : exactement ce que la vente enverra. */
export interface DisplayedQuote {
  sale: SaleRequest;
  firstDay: string;
  truncated: boolean;
}

/** Opération terminée, à annoncer au client. */
export interface Done {
  journey: Exclude<Journey, 'loss'>;
  saleNumber: number | null;
  /** Abonnement vendu ; absent pour une carte seule ou un renouvellement. */
  sold: { name: string; lastDay: string; amountMillimes: number } | null;
}

/** Abonnement et son prix au tarif du client. */
export interface Offer {
  product: Product;
  priceMillimes: number;
}

/**
 * Parcours du guichet : une question à la fois, et les réponses déjà données. Rien n'est écrit avant l'accord du client ;
 * la vente reprend exactement le devis affiché. Tout est effacé au client suivant.
 */
@Injectable()
export class CounterFlow implements OnDestroy {
  private readonly api = inject(CounterApiService);
  private readonly store = inject(CounterStore);
  private readonly till = inject(TillStore);
  /** Réponses effacées : le parcours de perte efface aussi les siennes. */
  readonly restarted = new Subject<void>();
  private quoteReading?: Subscription;
  private writing?: Subscription;
  /** Suite de l'opération en cours, aussi pour une réponse retrouvée plus tard. */
  private conclude: (result: WriteResult) => void = () => undefined;
  /** UID de la carte à créer : gardé tant que le journal ne contient pas son émission. */
  private uid = newCardUid();
  /** Numéro d'une vraie carte sans contact, donné à la prochaine carte émise (démonstration avec un lecteur). */
  readonly chosenUid = signal<string | null>(null);
  private issueNumber: number | null = null;

  readonly screen = signal<Screen>('home');
  readonly journey = signal<Journey>('newCard');
  readonly step = signal<Step>('tariff');
  /** Remplacement : l'ancien document n'est plus valable, l'étape du client en demande un autre. */
  readonly asksDocument = signal(false);
  readonly steps = computed(() => STEPS[this.journey()].filter(step => step !== 'client' || this.journey() !== 'loss' || this.asksDocument()));
  readonly error = signal<string | null>(null);
  readonly done = signal<Done | null>(null);
  readonly verifying = signal(false);

  readonly profileCode = signal<string | null>(null);
  readonly profile = computed(() => this.store.catalog()?.profiles.find(p => p.profileCode === this.profileCode()) ?? null);
  readonly needsProof = computed(() => this.profile() !== null && this.profile()!.nature !== 'CIVIL');
  /** Tarif civil : la carte est-elle au nom du client ? `null` tant qu'il n'a pas répondu. */
  readonly named = signal<boolean | null>(null);
  readonly chosenProof = signal<number | null>(null);
  /** Documents du client, valables aujourd'hui pour ce tarif : celui qui dure le plus longtemps en premier. */
  readonly proofs = computed(() => (this.store.holder()?.proofs ?? [])
    .filter(p => p.status === 'VALID' && p.profileCode === this.profileCode())
    .sort((a, b) => b.lastValidDay.localeCompare(a.lastValidDay)));
  readonly proof = computed<HolderProof | null>(() => this.needsProof()
    ? this.proofs().find(p => p.id === this.chosenProof()) ?? this.proofs().at(0) ?? null
    : null);
  /** La carte du lecteur, ou la carte perdue, a déjà son client : il ne change plus. */
  readonly holderFixed = computed(() => this.journey() === 'loss' || (this.journey() === 'renewal' && !!this.store.cardHolderId()));
  /** Même tarif sans date de fin, et client déjà connu : il n'y a rien à renouveler. */
  readonly nothingToRenew = computed(() => this.journey() === 'renewal' && this.profile()?.nature === 'CIVIL'
    && this.holderFixed() && this.store.card()?.profile.profileCode === this.profileCode());
  readonly clientReady = computed(() => this.needsProof() ? this.proof() !== null
    : this.holderFixed() || (this.named() ? this.store.holder() !== null : this.named() === false));

  /** Abonnement voulu : `undefined` sans réponse, `null` pour la carte seule. */
  readonly productCode = signal<string | null | undefined>(undefined);
  readonly agreed = signal(false);
  readonly firstDay = signal('');
  readonly minDay = computed(() => this.store.catalog()!.serviceDay);
  readonly maxDay = computed(() => addDays(this.minDay(), 30));
  /** Abonnements vendus au tarif du client, avec le prix de la grille du jour. */
  readonly offers = computed<Offer[]>(() => {
    const catalog = this.store.catalog();
    return (catalog?.products ?? []).flatMap(product => {
      const price = catalog?.grid?.prices.find(p => p.productCode === product.code && p.profileCode === this.profileCode());
      return price ? [{ product, priceMillimes: price.priceMillimes }] : [];
    });
  });
  readonly offer = computed(() => this.offers().find(o => o.product.code === this.productCode()) ?? null);
  readonly quoting = signal(false);
  readonly quote = signal<DisplayedQuote | null>(null);
  /** Le devis ne vaut plus le prix montré au client. */
  readonly priceChanged = computed(() => this.quote() !== null && this.quote()!.sale.expectedAmountMillimes !== this.offer()?.priceMillimes);

  ngOnDestroy(): void {
    this.clear();
  }

  /** Client suivant : toutes les réponses et l'identité du client sont effacées, la carte quitte le lecteur. */
  home(): void {
    if (this.store.locked()) return;
    this.clear();
    this.store.selectCard(null);
  }

  /** Fin de la session : rien ne reste à l'écran, même au milieu d'une opération. */
  clear(): void {
    this.writing?.unsubscribe();
    this.reset();
    this.screen.set('home');
  }

  /** Montre la carte du lecteur, ou attend que le client la pose. */
  showCard(): void {
    this.reset();
    this.screen.set('card');
  }

  /** Ouvre la caisse à l'écran. */
  showTill(): void {
    if (this.store.locked()) return;
    this.clear();
    this.store.selectCard(null);
    this.screen.set('till');
  }

  /** Une carte se pose avant de commencer : la changer au milieu d'une vente vendrait sur une autre carte. */
  readonly canPresentCard = computed(() => !this.store.locked() && (this.screen() === 'home' || this.screen() === 'card'));

  presentCard(uid: string | null): void {
    if (!this.canPresentCard()) return;
    this.showCard();
    this.store.selectCard(uid);
  }

  start(journey: Journey): void {
    if (this.store.locked()) return;
    // L'argent d'une vente faite caisse fermée irait dans la caisse suivante. Bloquer une carte perdue, en revanche, n'attend pas.
    if (journey !== 'loss' && this.till.closed()) {
      this.showTill();
      return;
    }
    this.till.load();
    this.reset();
    this.journey.set(journey);
    if (journey === 'newCard' || journey === 'loss') this.store.selectCard(null);
    else this.profileCode.set(this.store.card()?.profile.profileCode ?? null);
    this.step.set(this.steps()[0]);
    this.screen.set('journey');
  }

  next(): void {
    this.go(1);
  }

  /** Revient à la question précédente : le client devra redire son accord. */
  back(): void {
    if (this.store.locked()) return;
    // Une carte créée ne se défait pas : on ne revient plus aux questions d'avant.
    if (this.journey() === 'newCard' && this.step() === 'subscription') {
      this.stopAtCard();
      return;
    }
    // Une déclaration est définitive : la carte reste à remplacer, maintenant ou plus tard.
    if (this.step() === 'replacement' || (this.journey() === 'loss' && this.step() === 'client')) {
      this.home();
      return;
    }
    this.agreed.set(false);
    if (this.step() !== this.steps()[0]) this.go(-1);
    else if (this.journey() === 'newCard' || this.journey() === 'loss') this.home();
    else this.showCard();
  }

  chooseProfile(code: string): void {
    if (code === this.profileCode()) return;
    this.profileCode.set(code);
    this.chosenProof.set(null);
    this.chooseProduct(undefined);
  }

  chooseNamed(named: boolean): void {
    this.named.set(named);
    if (!named) this.store.closeHolder();
  }

  /** Ouvre le dossier d'un client, ou le ferme pour en chercher un autre. */
  chooseHolder(id: number | null): void {
    this.chosenProof.set(null);
    if (id) this.store.openHolder(id);
    else this.store.closeHolder();
  }

  chooseProduct(code: string | null | undefined): void {
    this.productCode.set(code);
    this.agreed.set(false);
    this.error.set(null);
    this.dropQuote();
  }

  chooseDay(day: string): void {
    this.firstDay.set(day);
    this.error.set(null);
    this.askQuote();
  }

  /** Réserve un numéro lu sur une vraie carte ; faux s'il n'est pas valable ou déjà pris. */
  chooseCardNumber(text: string): boolean {
    const uid = text.replace(/[\s:-]/g, '').toUpperCase();
    if (!/^(?:[0-9A-F]{2}){4,10}$/.test(uid) || this.store.cards().includes(uid) || this.store.locked()) return false;
    this.uid = uid;
    this.chosenUid.set(uid);
    return true;
  }

  issue(): void {
    const profile = this.profile();
    if (!profile || !this.clientReady() || this.productCode() === undefined || !this.agreed() || this.store.locked()) return;
    if (this.store.cards().includes(this.uid)) this.uid = newCardUid();
    const send$ = this.store.write('CARD_ISSUE', this.attribution(this.uid, profile.profileCode),
      request => this.api.issueCard(request).pipe(map(result => result.outcome)));
    this.run(send$, result => {
      if (!result.done) {
        this.error.set(result.message);
        return;
      }
      this.issueNumber = result.saleNumber;
      this.chosenUid.set(null);
      if (this.productCode() === null) {
        this.stopAtCard();
        return;
      }
      this.step.set('subscription');
      this.askQuote();
    });
  }

  renew(): void {
    const profile = this.profile();
    const uid = this.store.cardUid();
    if (!uid || !profile || !this.clientReady() || this.nothingToRenew() || this.store.locked()) return;
    this.run(this.store.write('PROFILE_RENEWAL', this.attribution(uid, profile.profileCode), request => this.api.renewProfile(request)), result => {
      if (result.done) this.finish({ journey: 'renewal', saleNumber: result.saleNumber, sold: null });
      else this.error.set(result.message);
    });
  }

  /** Demande le prix exact et la vraie date de fin pour la carte du lecteur. */
  askQuote(): void {
    this.dropQuote();
    const cardUid = this.store.cardUid();
    const offer = this.offer();
    if (!cardUid || !offer) return;
    this.quoting.set(true);
    const request = { cardUid, productCode: offer.product.code, firstServiceDay: this.firstDay() || null };
    this.quoteReading = this.api.quote(request).subscribe({
      next: quote => {
        this.quoting.set(false);
        if (isSellable(quote)) {
          this.quote.set({
            sale: { ...request, expectedAmountMillimes: quote.amountMillimes, expectedLastServiceDay: quote.lastServiceDay },
            firstDay: quote.firstServiceDay,
            truncated: quote.truncatedByProfile
          });
        } else {
          this.error.set(refusalMessage(quote.refusal));
        }
      },
      error: (error: HttpErrorResponse) => {
        this.quoting.set(false);
        this.error.set(counterErrorMessage(error));
      }
    });
  }

  /** Vend aux valeurs du devis. Après un refus, le client doit voir un nouveau prix avant de payer. */
  sell(): void {
    const quote = this.quote();
    const offer = this.offer();
    if (!quote || !offer || this.store.locked()) return;
    const { sale } = quote;
    this.run(this.store.write('SUBSCRIPTION', sale, request => this.api.sell(request)), result => {
      if (result.done) {
        if (sale.expectedAmountMillimes) this.till.record(result.saleNumber);
        this.finish({
          journey: this.journey() === 'newCard' ? 'newCard' : 'sale', saleNumber: result.saleNumber,
          sold: { name: offer.product.name, lastDay: sale.expectedLastServiceDay, amountMillimes: sale.expectedAmountMillimes }
        });
        return;
      }
      this.error.set(result.message);
      if (!result.refused) return;
      this.step.set('subscription');
      this.askQuote();
    });
  }

  /** Recherche dans le journal l'opération dont la réponse s'est perdue, puis reprend le parcours où il en était. */
  verify(): void {
    this.error.set(null);
    this.verifying.set(true);
    this.writing = this.store.verify().pipe(finalize(() => this.verifying.set(false))).subscribe(result => this.conclude(result));
  }

  /** Lance une opération ; `conclude` reçoit aussi sa réponse retrouvée plus tard. */
  run(operation: Observable<WriteResult>, conclude: (result: WriteResult) => void): void {
    this.error.set(null);
    this.conclude = conclude;
    this.writing = operation.subscribe(result => conclude(result));
  }

  private stopAtCard(): void {
    this.finish({ journey: 'newCard', saleNumber: this.issueNumber, sold: null });
  }

  private finish(done: Done): void {
    this.dropQuote();
    this.done.set(done);
    this.screen.set('done');
  }

  private attribution(cardUid: string, profileCode: string): ProfileRequest {
    const proof = this.proof();
    const holder = this.store.holder();
    return { cardUid, profileCode, holderId: holder?.id ?? null, proofId: proof?.id ?? null, proofLastValidDay: proof?.lastValidDay ?? null };
  }

  private go(move: 1 | -1): void {
    this.error.set(null);
    this.step.set(this.steps()[this.steps().indexOf(this.step()) + move]);
  }

  private reset(): void {
    this.restarted.next();
    this.till.method.set('CASH');
    this.asksDocument.set(false);
    this.dropQuote();
    this.error.set(null);
    this.done.set(null);
    this.profileCode.set(null);
    this.named.set(null);
    this.chosenProof.set(null);
    this.productCode.set(undefined);
    this.agreed.set(false);
    this.firstDay.set('');
  }

  private dropQuote(): void {
    this.quoteReading?.unsubscribe();
    this.quoting.set(false);
    this.quote.set(null);
  }
}

type SellableQuote = CounterQuote & { amountMillimes: number; firstServiceDay: string; lastServiceDay: string };

function isSellable(quote: CounterQuote): quote is SellableQuote {
  return quote.isAllowed && quote.amountMillimes !== null && !!quote.firstServiceDay && !!quote.lastServiceDay;
}
