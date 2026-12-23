import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AccountantTill, TillsOfPeriod } from '../../core/models/accounting.model';
import { AccountingApiService } from '../../core/services/accounting-api.service';
import { NetworkService } from '../../core/services/network.service';
import { NotificationService } from '../../core/services/notification.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { formatGap, formatLongDay, formatMoment, formatMoney, formatPlural } from '../../core/utils/format';
import { Reading } from '../../core/utils/reading';
import { daysOfMonth, formatDay } from '../../core/utils/service-day';
import { AskService } from '../../shared/ask/ask.service';
import { CashPiecesComponent, Pieces, readPieces, totalOf } from '../../shared/components/cash-pieces/cash-pieces.component';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { FinanceMonth } from './finance-month';
import { MonthPickerComponent } from './month-picker.component';
import { counterName } from './month-flow';

/** Un tiroir du meuble : une caisse clôturée, ou un guichet qui a vendu sans compter. */
export interface Drawer {
  readonly key: string;
  readonly name: string;
  readonly amountMillimes: number;
  readonly state: string;
  readonly tone: 'ok' | 'bad' | 'warn';
  readonly till: AccountantTill | null;
}

export function drawerOf(till: AccountantTill): Drawer {
  const gap = till.differenceMillimes;
  const said = formatGap(gap);
  return {
    key: String(till.closing.id), name: counterName(till.counterLabel), amountMillimes: till.closing.expectedCashMillimes, till,
    state: till.review ? (gap ? `${said}, validée` : 'Validée') : gap ? `${said}, à vérifier` : 'Juste, à vérifier',
    tone: till.review ? 'ok' : gap ? 'bad' : 'warn'
  };
}

/** Les caisses, jour par jour : recompter, expliquer l'écart, valider, puis remettre les espèces en banque. */
@Component({
  selector: 'app-finance-tills',
  imports: [CashPiecesComponent, IconComponent, MonthPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './tills.component.html',
  styleUrl: './tills.component.css'
})
export class FinanceTillsComponent {
  readonly finance = inject(FinanceMonth);
  private readonly api = inject(AccountingApiService);
  private readonly network = inject(NetworkService);
  private readonly notifications = inject(NotificationService);
  private readonly ask = inject(AskService);

  readonly money = formatMoney;
  readonly plural = formatPlural;
  readonly gap = formatGap;
  readonly moment = formatMoment;
  readonly longDay = formatLongDay;
  readonly shortDay = (day: string): number => Number(day.slice(8));

  readonly reading = new Reading<TillsOfPeriod>();
  private readonly chosenDay = signal('');
  private readonly chosenKey = signal('');
  readonly pieces = signal<Pieces>({});
  readonly recounting = signal(false);
  readonly note = signal('');
  readonly busy = signal(false);
  readonly error = signal('');

  /** Une entrée par journée qui a une caisse, avec ce qui reste à y faire. */
  readonly days = computed(() => {
    const { items = [], notClosed = [] } = this.reading.value() ?? {};
    const days = [...new Set([...items.map(till => till.closing.serviceDay), ...notClosed.map(counter => counter.serviceDay)])].sort((a, b) => a.localeCompare(b));
    return days.map(day => ({
      day,
      waiting: items.filter(till => till.closing.serviceDay === day && !till.review).length,
      open: notClosed.filter(counter => counter.serviceDay === day).length
    }));
  });
  /** Jour choisi, sinon le premier qui attend une vérification, sinon le dernier. */
  readonly day = computed(() => {
    const days = this.days();
    return (days.find(({ day }) => day === this.chosenDay()) ?? days.find(({ waiting }) => waiting) ?? days.at(-1))?.day ?? '';
  });
  readonly drawers = computed<readonly Drawer[]>(() => {
    const { items = [], notClosed = [] } = this.reading.value() ?? {};
    return [
      ...items.filter(till => till.closing.serviceDay === this.day()).map(drawerOf),
      ...notClosed.filter(counter => counter.serviceDay === this.day()).map<Drawer>(counter => ({
        key: `open-${counter.counterCode}`, name: counterName(counter.counterLabel ?? counter.counterCode), amountMillimes: counter.amountMillimes, state: 'Pas encore clôturée', tone: 'warn', till: null
      }))
    ];
  });
  readonly drawer = computed(() => {
    const drawers = this.drawers();
    return drawers.find(drawer => drawer.key === this.chosenKey()) ?? drawers.find(drawer => drawer.tone === 'bad') ?? drawers[0] ?? null;
  });
  readonly waiting = computed(() => this.days().reduce((sum, day) => sum + day.waiting, 0));

  readonly counted = computed(() => {
    const till = this.drawer()?.till;
    if (!till) return 0;
    return this.recounting() ? totalOf(this.pieces()) : (till.review?.recountedCashMillimes ?? till.closing.countedCashMillimes);
  });
  readonly cashGap = computed(() => this.counted() - (this.drawer()?.till?.closing.expectedCashMillimes ?? 0));
  readonly cardGap = computed(() => this.drawer()?.till?.closing.cardDifferenceMillimes ?? 0);

  /** Caisses validées dont les espèces ne sont pas encore parties à la banque. */
  readonly toDeposit = computed(() => (this.reading.value()?.items ?? []).filter(till => till.review && !till.depositReference && till.toDepositMillimes > 0));

  constructor() {
    void this.network.load();
    effect(() => {
      if (this.finance.month()) untracked(() => this.open());
    });
    // Les billets suivent la caisse choisie.
    effect(() => {
      const till = this.drawer()?.till;
      untracked(() => {
        this.pieces.set(readPieces(till?.closing.denominations ?? ''));
        this.recounting.set(false);
        this.note.set('');
        this.error.set('');
      });
    });
  }

  chooseDay(day: string): void {
    this.chosenDay.set(day);
    this.chosenKey.set('');
  }

  choose(key: string): void {
    this.chosenKey.set(key);
  }

  load(): Promise<TillsOfPeriod | null> {
    const { from, to } = daysOfMonth(this.finance.month());
    return this.reading.load(this.api.tills(from, to));
  }

  async validate(): Promise<void> {
    const till = this.drawer()?.till;
    if (!till || this.busy()) return;
    const note = this.note().trim();
    if (!note && (this.cashGap() || this.cardGap())) {
      this.error.set("Écrivez d'où vient l'écart avant de valider.");
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.api.reviewTill(till.closing.id, this.recounting() ? this.counted() : null, note || null));
      this.notifications.success('Caisse validée', `${counterName(till.counterLabel)}, ${formatDay(till.closing.serviceDay)}.`);
      // La caisse suivante à vérifier s'ouvre d'elle-même.
      const day = this.day();
      this.chosenKey.set('');
      const next = await this.load();
      if (next?.items.some(item => item.closing.serviceDay === day && !item.review)) {
        this.chosenDay.set(day);
        this.chosenKey.set(String(next.items.find(item => item.closing.serviceDay === day && !item.review)!.closing.id));
      } else this.chosenDay.set('');
    } catch (error) {
      this.error.set(apiErrorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  async deposit(): Promise<void> {
    const tills = this.toDeposit();
    const today = this.network.serviceDay();
    const last = tills.reduce((day, till) => (till.closing.serviceDay > day ? till.closing.serviceDay : day), '');
    const day = today > last ? today : last;
    const requestId = crypto.randomUUID();
    const answer = await this.ask.open({
      title: 'Remise en banque',
      text: `${formatPlural(tills.length, 'caisse')}, ${formatMoney(tills.reduce((sum, till) => sum + till.toDepositMillimes, 0))} en espèces. Les fonds de caisse restent aux guichets.`,
      fields: [
        { id: 'reference', label: 'Numéro du bordereau', value: `REM-${day.replaceAll('-', '')}`, maxLength: 40 },
        { id: 'day', label: 'Jour de la remise', type: 'date', value: day, min: last }
      ],
      action: 'Enregistrer la remise',
      run: values => this.api.deposit({ requestId, reference: values['reference'], day: values['day'], closingIds: tills.map(till => till.closing.id) })
    });
    if (!answer) return;
    this.notifications.success('Remise enregistrée', 'Elle attend maintenant la ligne de la banque.');
    void this.load();
  }

  private open(): void {
    this.chooseDay('');
    void this.load();
  }
}
