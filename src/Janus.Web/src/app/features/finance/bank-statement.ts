import { BankLineDraft } from '../../core/models/accounting.model';
import { readAmount } from '../../core/utils/millimes-input';
import { isServiceDay } from '../../core/utils/service-day';

export interface Statement {
  readonly lines: readonly BankLineDraft[];
  /** Première ligne illisible, à partir de 1, ou null. */
  readonly unreadable: number | null;
  /** Première ligne d'un jour qui n'est pas encore arrivé, à partir de 1, ou null. */
  readonly future: number | null;
}

/**
 * Texte d'un relevé. Les banques et Excel écrivent souvent en Windows-1252 : lu comme de l'UTF-8, un accent serait perdu pour
 * toujours, car un libellé importé ne change plus.
 */
export function decodeStatement(content: ArrayBuffer): string {
  const [first, second] = new Uint8Array(content, 0, Math.min(2, content.byteLength));
  if (first === 0xff && second === 0xfe) return new TextDecoder('utf-16le').decode(content);
  if (first === 0xfe && second === 0xff) return new TextDecoder('utf-16be').decode(content);
  try {
    return new TextDecoder('utf-8', { fatal: true }).decode(content);
  } catch {
    return new TextDecoder('windows-1252').decode(content);
  }
}

const FRENCH_DAY = /^(\d{2})\/(\d{2})\/(\d{4})$/;

function readDay(text: string): string | null {
  const french = FRENCH_DAY.exec(text);
  const day = french ? `${french[3]}-${french[2]}-${french[1]}` : text;
  return isServiceDay(day) ? day : null;
}

const unquote = (cell: string): string => cell.trim().replace(/^"(.*)"$/, '$1').replaceAll('""', '"').trim();

/** Lit un relevé de banque : une opération par ligne, « jour ; libellé ; référence ; montant ». Une première ligne de titres est passée. */
export function readStatement(text: string, today: string): Statement {
  const rows = text.replace(/^\ufeff/, '').split(/\r?\n/);
  const lines: BankLineDraft[] = [];
  let future: number | null = null;
  for (const [index, row] of rows.entries()) {
    if (!row.trim()) continue;
    const [day, label, reference, amount] = row.split(row.includes('\t') ? '\t' : ';').map(unquote);
    const readableDay = readDay(day);
    const millimes = readAmount(amount ?? '');
    if (readableDay && label && reference && millimes) {
      lines.push({ day: readableDay, label, reference, amountMillimes: millimes });
      if (readableDay > today) future ??= index + 1;
    } else if (index > 0 || readableDay || millimes !== null) return { lines, unreadable: index + 1, future };
  }
  return { lines, unreadable: null, future };
}
