import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { BankLine, BankMatchRequest, ExpectedSettlement, Reconciliation, ReconciliationDay } from '../../core/models/accounting.model';
import { AccountingApiService } from '../../core/services/accounting-api.service';
import { NotificationService } from '../../core/services/notification.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { CLOCK } from '../../core/utils/clock';
import { formatCount, formatGap, formatMoney, formatPlural } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { daysOfMonth, formatDay, serviceDayAt } from '../../core/utils/service-day';
import { AskService } from '../../shared/ask/ask.service';
import { decodeStatement, readStatement } from './bank-statement';
import { FinanceMonth } from './finance-month';
import { MonthPickerComponent } from './month-picker.component';

/** `whole` : l'argent est passé. `cut` : il manque quelque chose à faire. `mended` : passé avec un écart expliqué. */
export type ThreadState = 'none' | 'whole' | 'cut' | 'mended';

export interface DayThreads {
  readonly day: ReconciliationDay;
  readonly toTill: ThreadState;
  readonly toBank: ThreadState;
  readonly said: string;
}

const thread = (from: number, to: number, waiting: boolean): ThreadState => {
  if (!from && !to) return 'none';
  if (waiting) return 'cut';
  return from === to ? 'whole' : 'mended';
};

const BANK_WORDS: Readonly<Record<ThreadState, string>> = { none: '', whole: 'en banque', cut: 'pas encore toute en banque', mended: 'en banque avec un écart' };

/** Les deux fils d'une journée : des ventes aux caisses, puis des caisses à la banque. */
export function threadsOf(day: ReconciliationDay): DayThreads {
  const toTill = thread(day.salesMillimes, day.countedMillimes, day.countersNotClosed + day.tillsToReview > 0);
  const toBank = thread(day.countedMillimes, day.bankedMillimes, day.expectedBankMillimes < day.countedMillimes);
  const tills = day.countersNotClosed ? `${day.countersNotClosed} guichet(s) pas clôturés` : day.tillsToReview ? `${day.tillsToReview} caisse(s) à vérifier` : 'caisses vérifiées';
  return { day, toTill, toBank, said: `${tills}, ${BANK_WORDS[toBank]}` };
}

const LARGEST_IMPORT = 1000;

/** Rapprochement : chaque dinar vendu doit se retrouver dans une caisse, puis à la banque. */
@Component({
  selector: 'app-finance-bank',
  imports: [MonthPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './bank.component.html',
  styleUrl: './bank.component.css'
})
export class FinanceBankComponent {
  readonly finance = inject(FinanceMonth);
  private readonly api = inject(AccountingApiService);
  private readonly notifications = inject(NotificationService);
  private readonly ask = inject(AskService);
  private readonly now = inject(CLOCK);

  readonly money = formatMoney;
  readonly gap = formatGap;
  readonly count = formatCount;
  readonly formatDay = formatDay;
  readonly reading = new Reading<Reconciliation>();
  readonly statement = new Reading<{ items: BankLine[] }>();
  readonly showsStatement = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');

  readonly days = computed(() => (this.reading.value()?.days ?? []).map(threadsOf));
  readonly highest = computed(() => Math.max(1, ...this.days().map(({ day }) => day.salesMillimes)));
  readonly totals = computed(() => {
    const days = this.reading.value()?.days ?? [];
    const sum = (valueOf: (day: ReconciliationDay) => number): number => days.reduce((all, day) => all + valueOf(day), 0);
    return { sales: sum(day => day.salesMillimes), counted: sum(day => day.countedMillimes), banked: sum(day => day.bankedMillimes) };
  });
  readonly expected = computed(() => this.reading.value()?.expected ?? []);
  readonly certain = computed(() => this.expected().filter(settlement => settlement.suggestedBankLineId));
  /** Lignes de la banque que rien n'explique encore. */
  readonly strangers = computed(() => {
    const suggested = new Set(this.certain().map(settlement => settlement.suggestedBankLineId));
    return (this.reading.value()?.unmatchedLines ?? []).filter(line => !suggested.has(line.id));
  });
  readonly left = computed(() => this.expected().length + this.strangers().length);

  constructor() {
    effect(() => {
      if (this.finance.month()) untracked(() => this.load());
    });
  }

  load(): void {
    const month = this.finance.month();
    void this.reading.load(this.api.reconciliation(month));
    if (this.showsStatement()) this.loadStatement();
  }

  weekday(day: string): string {
    return ['di', 'lu', 'ma', 'me', 'je', 've', 'sa'][new Date(`${day}T00:00:00Z`).getUTCDay()];
  }

  /** Épaisseur d'un fil, en pixels, selon la recette. */
  thickness(amount: number): number {
    return 2 + (amount / this.highest()) * 9;
  }

  title(settlement: ExpectedSettlement): string {
    return settlement.kind === 'DEPOSIT' ? `Remise ${settlement.label}` : `Cartes bancaires du ${formatDay(settlement.cardDay!)}`;
  }

  line(id: number | null): BankLine | undefined {
    return this.reading.value()?.unmatchedLines.find(line => line.id === id);
  }

  toggleStatement(): void {
    this.showsStatement.update(shown => !shown);
    if (this.showsStatement()) this.loadStatement();
  }

  /** Rapproche tout ce dont le montant et la date tombent juste. */
  async matchCertain(): Promise<void> {
    const done = await this.send(async () => {
      for (const settlement of this.certain()) await firstValueFrom(this.api.match({ ...requestOf(settlement), bankLineId: settlement.suggestedBankLineId! }));
    });
    if (done) this.notifications.success('Rapprochement', 'Chaque montant exact a retrouvé sa ligne de banque.');
  }

  async match(settlement: ExpectedSettlement): Promise<void> {
    if (settlement.suggestedBankLineId) {
      await this.send(() => firstValueFrom(this.api.match({ ...requestOf(settlement), bankLineId: settlement.suggestedBankLineId! })));
      return;
    }
    const lines = this.strangers();
    const answer = await this.ask.open({
      title: this.title(settlement),
      text: `${formatMoney(settlement.expectedMillimes)} attendus. Aucune ligne de la banque n'a ce montant : choisissez la bonne et expliquez la différence.`,
      fields: [
        { id: 'line', label: 'Ligne de la banque', type: 'select', options: lines.map(line => [String(line.id), `${formatDay(line.day)}, ${line.label}, ${formatMoney(line.amountMillimes)}`]) },
        { id: 'note', label: "D'où vient la différence", maxLength: 240 }
      ],
      action: 'Rapprocher',
      run: values => this.api.match({ ...requestOf(settlement), bankLineId: Number(values['line']), note: values['note'] })
    });
    if (answer) this.load();
  }

  async explain(line: BankLine): Promise<void> {
    const answer = await this.ask.open({
      title: 'Autre opération de la banque',
      text: `${line.label}, ${formatMoney(line.amountMillimes)}, le ${formatDay(line.day)}. Elle ira dans les écritures avec votre explication.`,
      fields: [{ id: 'note', label: 'Explication, par exemple « Frais du mois »', maxLength: 240 }],
      action: 'Enregistrer',
      run: values => this.api.match({ bankLineId: line.id, kind: 'OTHER', note: values['note'] })
    });
    if (answer) this.load();
  }

  async undo(line: BankLine): Promise<void> {
    const answer = await this.ask.open({
      title: 'Défaire ce rapprochement',
      text: `${line.label}, ${formatMoney(line.amountMillimes)}. La trace du premier rapprochement reste gardée.`,
      fields: [{ id: 'reason', label: 'Motif', maxLength: 240 }],
      action: 'Défaire',
      danger: true,
      run: values => this.api.cancelMatch(line.match!.id, values['reason'])
    });
    if (answer) this.load();
  }

  async import(input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    const text = decodeStatement(await file.arrayBuffer());
    const { lines, unreadable, future } = readStatement(text, serviceDayAt(this.now()));
    if (future !== null) {
      this.error.set(`Ligne ${future} : le jour est dans le futur. Un relevé ne contient que des opérations déjà passées.`);
      return;
    }
    if (unreadable !== null || !lines.length || lines.length > LARGEST_IMPORT) {
      this.error.set(
        unreadable !== null ? `Ligne ${unreadable} illisible. Chaque ligne doit contenir : jour ; libellé ; référence ; montant différent de zéro.` : lines.length ? `Un relevé a au plus ${LARGEST_IMPORT} lignes.` : 'Ce fichier ne contient aucune ligne.'
      );
      return;
    }
    const days = lines.map(line => line.day).sort((a, b) => a.localeCompare(b));
    const answer = await this.ask.open({
      title: 'Importer le relevé',
      text: `${formatPlural(lines.length, 'ligne')}, du ${formatDay(days[0])} au ${formatDay(days.at(-1)!)}. Une ligne déjà importée n'est jamais ajoutée deux fois.`,
      action: 'Importer',
      run: () => this.api.importBankLines(lines)
    });
    if (!answer) return;
    const { added, alreadyKnown } = answer.result as { added: number; alreadyKnown: number };
    this.notifications.success('Relevé importé', `${formatPlural(added, 'ligne ajoutée', 'lignes ajoutées')}, ${formatPlural(alreadyKnown, 'déjà connue', 'déjà connues')}.`);
    this.load();
  }

  private loadStatement(): void {
    const { from, to } = daysOfMonth(this.finance.month());
    void this.statement.load(this.api.bankLines(from, to));
  }

  private async send(work: () => Promise<unknown>): Promise<boolean> {
    if (this.busy()) return false;
    this.busy.set(true);
    this.error.set('');
    try {
      await work();
      return true;
    } catch (error) {
      this.error.set(apiErrorMessage(error));
      return false;
    } finally {
      this.busy.set(false);
      this.load();
    }
  }
}

const requestOf = ({ kind, depositId, cardDay }: ExpectedSettlement): Omit<BankMatchRequest, 'bankLineId'> => (kind === 'DEPOSIT' ? { kind, depositId } : { kind, cardDay });
