import { BankLineDraft } from '../../core/models/accounting.model';
import { readAmount } from '../../core/utils/millimes-input';
import { isServiceDay } from '../../core/utils/service-day';

export interface Statement {
  readonly lines: readonly BankLineDraft[];
  /** Première ligne illisible, à partir de 1, ou null. */
  readonly unreadable: number | null;
}

const FRENCH_DAY = /^(\d{2})\/(\d{2})\/(\d{4})$/;

function readDay(text: string): string | null {
  const french = FRENCH_DAY.exec(text);
  const day = french ? `${french[3]}-${french[2]}-${french[1]}` : text;
  return isServiceDay(day) ? day : null;
}

const unquote = (cell: string): string => cell.trim().replace(/^"(.*)"$/, '$1').replaceAll('""', '"').trim();

/** Lit un relevé de banque : une opération par ligne, « jour ; libellé ; référence ; montant ». Une première ligne de titres est passée. */
export function readStatement(text: string): Statement {
  const rows = text.replace(/^\ufeff/, '').split(/\r?\n/);
  const lines: BankLineDraft[] = [];
  for (const [index, row] of rows.entries()) {
    if (!row.trim()) continue;
    const [day, label, reference, amount] = row.split(row.includes('\t') ? '\t' : ';').map(unquote);
    const readableDay = readDay(day);
    const millimes = readAmount(amount ?? '');
    if (readableDay && label && reference && millimes) lines.push({ day: readableDay, label, reference, amountMillimes: millimes });
    else if (index > 0 || readableDay || millimes !== null) return { lines, unreadable: index + 1 };
  }
  return { lines, unreadable: null };
}
