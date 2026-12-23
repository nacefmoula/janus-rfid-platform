import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AccountingSettings, LedgerEntries, LedgerEntry } from '../../core/models/accounting.model';
import { AccountingApiService } from '../../core/services/accounting-api.service';
import { NotificationService } from '../../core/services/notification.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { capitalize, formatCount, formatMoney, formatMonth, formatPlural, inSentence, ofMonth } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { saveFile } from '../../core/utils/save-file';
import { formatDay } from '../../core/utils/service-day';
import { AskService } from '../../shared/ask/ask.service';
import { FinanceMonth } from './finance-month';
import { MonthPickerComponent } from './month-picker.component';

type AccountKey = 'cashAccount' | 'cardAccount' | 'bankAccount' | 'salesAccount' | 'deferredAccount' | 'vatAccount' | 'differenceAccount';

/** Comptes du réglage, dans l'ordre où l'argent les traverse. */
export const ACCOUNTS: readonly (readonly [AccountKey, string])[] = [
  ['cashAccount', 'Caisses'], ['cardAccount', 'Cartes à recevoir'], ['bankAccount', 'Banque'], ['salesAccount', 'Ventes de titres'], ['deferredAccount', "Produits constatés d'avance"],
  ['vatAccount', 'TVA collectée'], ['differenceAccount', 'Écarts de caisse']
];

export const JOURNAL_NAMES: Readonly<Record<LedgerEntry['journal'], string>> = { VT: 'Ventes', BQ: 'Banque', OD: 'Opérations diverses' };

export interface AccountBalance {
  readonly account: string;
  readonly debit: number;
  readonly credit: number;
  readonly count: number;
}

/** Total de chaque compte, dans l'ordre de leurs numéros. */
export function balances(entries: readonly LedgerEntry[]): AccountBalance[] {
  const accounts = new Map<string, AccountBalance>();
  for (const { account, debitMillimes, creditMillimes } of entries) {
    const { debit = 0, credit = 0, count = 0 } = accounts.get(account) ?? {};
    accounts.set(account, { account, debit: debit + debitMillimes, credit: credit + creditMillimes, count: count + 1 });
  }
  return [...accounts.values()].sort((a, b) => a.account.localeCompare(b.account));
}

/** Les écritures du mois, toujours équilibrées, et les comptes où elles vont. */
@Component({
  selector: 'app-finance-entries',
  imports: [MonthPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './entries.component.html',
  styleUrl: './entries.component.css'
})
export class FinanceEntriesComponent {
  readonly finance = inject(FinanceMonth);
  private readonly api = inject(AccountingApiService);
  private readonly notifications = inject(NotificationService);
  private readonly ask = inject(AskService);

  readonly money = formatMoney;
  readonly plural = formatPlural;
  readonly count = formatCount;
  readonly formatDay = formatDay;
  readonly inSentence = inSentence;
  readonly journalName = (journal: LedgerEntry['journal']): string => JOURNAL_NAMES[journal];
  readonly accounts = ACCOUNTS;
  readonly reading = new Reading<LedgerEntries>();
  readonly settings = new Reading<AccountingSettings>();
  readonly account = signal('');
  readonly error = signal('');

  readonly title = computed(() => (this.finance.month() ? `Écritures ${ofMonth(this.finance.month())}` : 'Écritures'));
  readonly balanced = computed(() => this.reading.value()?.debitMillimes === this.reading.value()?.creditMillimes);
  readonly balances = computed(() => balances(this.reading.value()?.entries ?? []));
  readonly shown = computed(() => (this.reading.value()?.entries ?? []).filter(entry => !this.account() || entry.account === this.account()));
  private readonly names = computed(() => {
    const settings = this.settings.value();
    return new Map(settings ? ACCOUNTS.map(([key, name]) => [settings[key], name]) : []);
  });
  readonly vat = computed(() => (this.settings.value()?.vatPermille ?? 0) / 10);

  constructor() {
    this.loadSettings();
    effect(() => {
      if (this.finance.month()) untracked(() => this.load());
    });
  }

  load(): void {
    this.account.set('');
    void this.reading.load(this.api.entries(this.finance.month()));
  }

  accountName(account: string): string {
    return this.names().get(account) ?? '';
  }

  async save(): Promise<void> {
    const month = this.finance.month();
    this.error.set('');
    try {
      saveFile(await firstValueFrom(this.api.entriesFile(month)), `ecritures-${month}${this.finance.closed() ? '' : '-provisoires'}.csv`);
    } catch (error) {
      this.error.set(apiErrorMessage(error));
    }
  }

  async change(): Promise<void> {
    const settings = this.settings.value();
    if (!settings) return;
    const answer = await this.ask.open({
      title: 'Comptes et TVA',
      text: 'Les nouveaux réglages servent aux mois encore ouverts. Un mois fermé garde les siens.',
      fields: [
        ...ACCOUNTS.map(([key, name]) => ({ id: key, label: name, value: settings[key], maxLength: 12, pattern: '[0-9]{2,12}' })),
        { id: 'vat', label: 'Taux de TVA, en %', value: String(settings.vatPermille / 10).replace('.', ','), maxLength: 4, pattern: '[0-9]{1,2}([,.][0-9])?' },
        { id: 'reason', label: 'Motif', maxLength: 200 }
      ],
      action: 'Enregistrer',
      run: values =>
        this.api.publishSettings({
          cashAccount: values['cashAccount'], cardAccount: values['cardAccount'], bankAccount: values['bankAccount'], salesAccount: values['salesAccount'], deferredAccount: values['deferredAccount'],
          vatAccount: values['vatAccount'], differenceAccount: values['differenceAccount'], vatPermille: Math.round(Number(values['vat'].replace(',', '.')) * 10), reason: values['reason']
        })
    });
    if (!answer) return;
    this.notifications.success('Réglages enregistrés', `${capitalize(formatMonth(this.finance.month()))} est recalculé.`);
    this.loadSettings();
    this.load();
  }

  private loadSettings(): void {
    void this.settings.load(this.api.settings());
  }
}
