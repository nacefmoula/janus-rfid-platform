import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { JournalVerification, MonthSummary } from '../../core/models/accounting.model';
import { AccountingApiService } from '../../core/services/accounting-api.service';
import { formatCount, formatMoment, formatMoney, formatPlural } from '../../core/utils/format';
import { formatMillimesInput, readAmount } from '../../core/utils/millimes-input';
import { Reading } from '../../core/utils/reading';
import { saleTypeName } from '../../core/utils/sale-names';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { FinanceMonth } from './finance-month';
import { MonthPickerComponent } from './month-picker.component';
import { counterName } from './month-flow';
import { ChainLink, Forgery, canCheckHere, checkChain } from './sale-chain';

/** Ventes montrées : ce qui tient dans la largeur d'un écran. */
const SHOWN = 7;

/** Montrer qu'une vente ne s'efface pas : le navigateur refait les empreintes et les signatures, et laisse essayer de tricher. */
@Component({
  selector: 'app-finance-chain',
  imports: [IconComponent, MonthPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './chain.component.html',
  styleUrl: './chain.component.css'
})
export class FinanceChainComponent {
  readonly finance = inject(FinanceMonth);
  private readonly api = inject(AccountingApiService);

  readonly money = formatMoney;
  readonly count = formatCount;
  readonly plural = formatPlural;
  readonly moment = formatMoment;
  readonly typeName = saleTypeName;
  readonly nameOf = counterName;

  readonly month = new Reading<MonthSummary>();
  readonly journal = new Reading<JournalVerification>();
  readonly counters = computed(() => this.month.value()?.counters ?? []);
  private readonly chosenCounter = signal('');
  readonly counter = computed(() => (this.counters().find(({ counterCode }) => counterCode === this.chosenCounter()) ?? this.counters()[0])?.counterCode ?? '');

  readonly links = signal<readonly ChainLink[]>([]);
  readonly forgery = signal<Forgery | null>(null);
  readonly chosen = signal(0);
  readonly error = signal('');
  readonly checksHere = computed(() => canCheckHere(this.journal.value()?.publicKey ?? null));

  readonly link = computed(() => this.links().find(({ saleNumber }) => saleNumber === this.chosen()) ?? this.links()[0] ?? null);
  readonly soldAt = computed(() => this.journal.value()?.latest.find(({ saleNumber }) => saleNumber === this.link()?.saleNumber)?.soldAt ?? '');
  readonly broken = computed(() => this.links().filter(link => !link.linked || !link.signed));
  readonly unsigned = computed(() => this.links().filter(link => !link.signed).length);
  private work = 0;

  constructor() {
    effect(() => {
      const month = this.finance.month();
      if (month) untracked(() => void this.month.load(this.api.month(month)));
    });
    effect(() => {
      const counter = this.counter();
      if (counter) untracked(() => void this.open(counter));
    });
  }

  chooseCounter(code: string): void {
    this.chosenCounter.set(code);
  }

  amountOf(link: ChainLink): string {
    return formatMillimesInput(link.amountMillimes);
  }

  async open(counter: string): Promise<void> {
    this.links.set([]);
    this.forgery.set(null);
    const journal = await this.journal.load(this.api.journal(counter));
    if (!journal) return;
    this.chosen.set(journal.latest.slice(-SHOWN)[2]?.saleNumber ?? 0);
    await this.check(null);
  }

  async forge(text: string, event?: Event): Promise<void> {
    event?.preventDefault();
    const amount = readAmount(text);
    const link = this.link();
    if (!link || amount === null || amount < 0) {
      this.error.set('Écrivez une somme comme 50 ou 12,500.');
      return;
    }
    await this.check({ saleNumber: link.saleNumber, amountMillimes: amount, rehash: false });
  }

  async rehash(): Promise<void> {
    const forgery = this.forgery();
    if (forgery) await this.check({ ...forgery, rehash: true });
  }

  restore(): Promise<void> {
    return this.check(null);
  }

  private async check(forgery: Forgery | null): Promise<void> {
    const journal = this.journal.value();
    const rank = ++this.work;
    this.error.set('');
    if (!journal) return;
    const key = journal.publicKey;
    const sales = journal.latest.slice(-SHOWN);
    // Sans connexion sûre, l'écran montre ce que le serveur a vérifié.
    const links = canCheckHere(key)
      ? await checkChain(sales, key, forgery)
      : sales.map<ChainLink>(sale => ({ ...sale, hash: sale.lineHash, linked: sale.linkValid && sale.hashValid, signed: sale.signatureValid }));
    if (rank !== this.work) return;
    this.links.set(links);
    this.forgery.set(forgery);
  }
}
