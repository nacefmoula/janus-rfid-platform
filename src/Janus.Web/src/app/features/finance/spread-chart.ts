import { Spread } from '../../core/models/accounting.model';
import { addDays, daysBetween } from '../../core/utils/service-day';
import { PRODUCT_COLORS } from './month-flow';

export interface SpreadBar {
  readonly key: string;
  readonly x: number;
  readonly y: number;
  readonly width: number;
  readonly height: number;
  readonly color: string;
  readonly caption: string;
}

export interface SpreadRow {
  readonly code: string;
  readonly name: string;
  readonly y: number;
  readonly total: number;
  readonly bars: readonly SpreadBar[];
}

export interface SpreadChart {
  readonly rows: readonly SpreadRow[];
  readonly months: readonly { readonly x: number; readonly month: string }[];
  readonly left: number;
  /** Abscisse de la fin d'une journée, comptée depuis la première. */
  readonly at: (dayIndex: number) => number;
}

const TOP = 28;
const RIGHT = 12;
const BAR_GAP = 3;

/** Une ligne par produit, une barre par semaine de vente : elle commence quand l'abonnement commence et finit avec lui. */
export function drawSpread(spread: Spread, width: number, height: number, caption: (name: string, week: Spread['weeks'][number]) => string): SpreadChart {
  const days = spread.earnedNetMillimes.length;
  const left = width < 620 ? 96 : 190;
  const at = (index: number): number => left + (Math.min(days, Math.max(0, index)) / days) * (width - left - RIGHT);
  const products = [...new Set(spread.weeks.map(week => week.productCode))]
    .map(code => {
      const weeks = spread.weeks.filter(week => week.productCode === code);
      return { code, name: weeks[0].productName, weeks, total: weeks.reduce((sum, week) => sum + week.netMillimes, 0) };
    })
    .sort((a, b) => b.total - a.total);
  const highest = Math.max(1, ...spread.weeks.map(week => week.netMillimes));
  const most = Math.max(1, ...products.map(product => product.weeks.length));
  const rowHeight = (height - TOP - 6) / Math.max(1, products.length);
  const tallest = Math.max(3, (rowHeight - 14) / most - BAR_GAP);

  const rows = products.map((product, rank) => {
    let y = TOP + rank * rowHeight + 6;
    const bars = product.weeks.map(week => {
      const thickness = Math.max(3, (week.netMillimes / highest) ** 0.55 * tallest);
      const start = at(daysBetween(spread.from, week.firstDay));
      const bar = {
        key: week.week, x: start, y, height: thickness, width: Math.max(2, at(daysBetween(spread.from, week.lastDay) + 1) - start), color: PRODUCT_COLORS[rank] ?? '#64708a',
        caption: caption(product.name, week)
      };
      y += thickness + BAR_GAP;
      return bar;
    });
    return { code: product.code, name: product.name, total: product.total, y: TOP + rank * rowHeight + 6, bars };
  });

  const months: { x: number; month: string }[] = [];
  for (let index = 0; index < days; index++) {
    const day = addDays(spread.from, index);
    if (day.endsWith('-01')) months.push({ x: at(index), month: day.slice(0, 7) });
  }
  return { rows, months, left, at };
}
