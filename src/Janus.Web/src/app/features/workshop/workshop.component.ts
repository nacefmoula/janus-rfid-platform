import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { CardImage } from '../../core/models/counter.model';
import { Product, ProfileVersion } from '../../core/models/referential.model';
import { TrialPassageResult } from '../../core/models/terminal-simulator.model';
import { CounterApiService } from '../../core/services/counter-api.service';
import { NetworkService } from '../../core/services/network.service';
import { ReferentialApiService } from '../../core/services/referential-api.service';
import { SessionService } from '../../core/services/session.service';
import { WorkshopApiService } from '../../core/services/workshop-api.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { cardNumber } from '../../core/utils/card-number';
import { refusalName } from '../../core/utils/refusals';
import { formatDay } from '../../core/utils/service-day';
import { RULE_STEPS, failedStep } from '../../core/utils/validation-rule';
import { cardFace } from '../../objects/card-face';
import { TerminalStageComponent } from '../../objects/terminal-stage.component';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { PassTrialComponent } from './pass-trial.component';

/** Les dernières cartes suffisent pour un essai. */
const SHOWN_CARDS = 8;

/** La borne : une vraie décision, prise par le vrai logiciel de borne, sur un titre QR ou une carte d'essai. */
@Component({
  selector: 'app-workshop',
  imports: [IconComponent, PassTrialComponent, TerminalStageComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './workshop.component.html',
  styleUrl: './workshop.component.css'
})
export class WorkshopComponent implements OnInit {
  readonly network = inject(NetworkService);
  private readonly api = inject(WorkshopApiService);
  private readonly counter = inject(CounterApiService);
  private readonly referential = inject(ReferentialApiService);
  private readonly session = inject(SessionService);
  private readonly stage = viewChild.required(TerminalStageComponent);

  /** Les cartes sont suspendues : le titre QR s'ouvre en premier. */
  readonly mode = signal<'pass' | 'card'>('pass');
  readonly cards = signal<readonly CardImage[] | null>(null);
  readonly chosen = signal<string | null>(null);
  readonly lineCode = signal('');
  readonly stopCode = signal('');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly result = signal<TrialPassageResult | null>(null);

  private readonly products = signal<readonly Product[]>([]);
  private readonly profiles = signal<readonly ProfileVersion[]>([]);

  readonly rule = RULE_STEPS;
  readonly cardNumber = cardNumber;
  readonly refusalName = refusalName;
  readonly line = computed(() => this.network.line(this.lineCode()));
  readonly shownLine = computed(() => {
    const line = this.line();
    return line && { code: line.lineCode, color: line.color };
  });
  readonly card = computed(() => this.cards()?.find(card => card.cardUid === this.chosen()));
  readonly face = computed(() => {
    const card = this.card();
    return card && this.faceOf(card);
  });
  /** Rang de la vérification qui a arrêté la carte ; nul avant le premier passage. */
  readonly stoppedAt = computed(() => {
    const result = this.result();
    return result && failedStep(result.signal.accepted, result.signal.reason);
  });

  ngOnInit(): void {
    void this.open();
  }

  chooseLine(code: string): void {
    this.lineCode.set(code);
    this.stopCode.set(this.network.line(code)?.sections[0]?.code ?? '');
    this.result.set(null);
  }

  chooseCard(uid: string): void {
    this.chosen.set(uid);
    this.result.set(null);
  }

  describe(card: CardImage): string {
    const contract = card.contracts.at(-1);
    return contract ? `${this.productName(contract.productCode)}, jusqu'au ${formatDay(contract.lastServiceDay)}` : 'Sans abonnement';
  }

  profileName(card: CardImage): string {
    return this.profiles().find(profile => profile.profileCode === card.profile.profileCode)?.name ?? card.profile.profileCode;
  }

  async present(): Promise<void> {
    const card = this.card();
    if (!card || this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.result.set(null);
    try {
      const result = await firstValueFrom(this.api.present({ cardUid: card.cardUid, lineId: this.lineCode(), sectionId: this.stopCode(), sectionSource: 'GPS' }));
      const contract = card.contracts.find(item => item.index === result.contractIndex);
      const text = result.signal.accepted && contract ? `${this.productName(contract.productCode)}, jusqu'au ${formatDay(contract.lastServiceDay)}` : refusalName(result.signal.reason);
      await this.stage().present(this.faceOf(card), { accepted: result.signal.accepted, text });
      this.result.set(result);
    } catch (error) {
      this.error.set(apiErrorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  /** Carte d'essai, émise par le guichet de démonstration comme au vrai guichet, avec ou sans abonnement. */
  async addCard(withSubscription: boolean): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const profile = this.profiles().find(item => item.nature === 'CIVIL');
      const uid = trialCardNumber();
      await firstValueFrom(this.counter.issueCard({ cardUid: uid, profileCode: profile?.profileCode ?? 'CIVIL', holderId: null, proofId: null, proofLastValidDay: null, requestId: crypto.randomUUID() }));
      if (withSubscription) await this.subscribe(uid);
      await this.readCards();
      this.chooseCard(uid);
    } catch (error) {
      this.error.set(apiErrorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  private async subscribe(cardUid: string): Promise<void> {
    const product = this.products().find(item => item.wholeNetwork && item.variant === 'ALL_DAYS');
    if (!product) return;
    const request = { cardUid, productCode: product.code, firstServiceDay: null };
    const quote = await firstValueFrom(this.counter.quote(request));
    if (!quote.isAllowed) return;
    await firstValueFrom(this.counter.sell({ ...request, expectedAmountMillimes: quote.amountMillimes!, expectedLastServiceDay: quote.lastServiceDay!, requestId: crypto.randomUUID() }));
  }

  private async open(): Promise<void> {
    await this.network.load();
    this.chooseLine(this.network.lines()[0]?.lineCode ?? '');
    const organization = this.session.organization();
    try {
      const [products, { profiles }] = await Promise.all([
        firstValueFrom(this.referential.getProducts(organization)), firstValueFrom(this.referential.getProfiles(organization, this.network.serviceDay()))
      ]);
      this.products.set(products);
      this.profiles.set(profiles);
      await this.readCards();
    } catch (error) {
      this.cards.set([]);
      this.error.set(apiErrorMessage(error));
    }
  }

  private async readCards(): Promise<void> {
    const { entries } = await firstValueFrom(this.counter.getJournal());
    const numbers = [...new Set(entries.map(entry => entry.cardUid).reverse())].slice(0, SHOWN_CARDS);
    const cards = await Promise.all(numbers.map(uid => firstValueFrom(this.counter.getCard(uid)).catch(() => null)));
    this.cards.set(cards.filter(card => card !== null));
    if (!this.card()) this.chosen.set(this.cards()?.[0]?.cardUid ?? null);
  }

  private faceOf(card: CardImage) {
    return cardFace(card.cardUid, this.profiles().find(profile => profile.profileCode === card.profile.profileCode)?.nature, this.profileName(card));
  }

  private productName(code: string): string {
    return this.products().find(product => product.code === code)?.name ?? code;
  }
}

/** Numéro de carte au hasard, de 7 octets comme sur une vraie carte. */
function trialCardNumber(): string {
  return ['04', ...[...crypto.getRandomValues(new Uint8Array(6))].map(byte => byte.toString(16).padStart(2, '0'))].join('').toUpperCase();
}
