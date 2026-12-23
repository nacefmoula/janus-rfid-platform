import { addDays } from './service-day';

export type PeriodKey = 'today' | 'yesterday' | 'week' | 'month' | 'year' | 'day';
export type ComparisonKey = 'week' | 'before' | 'year';

export interface Period {
  readonly from: string;
  readonly to: string;
}

export const PERIOD_NAMES: Readonly<Record<PeriodKey, string>> = {
  today: "aujourd'hui",
  yesterday: 'hier',
  week: 'les 7 derniers jours',
  month: 'les 30 derniers jours',
  year: 'les 12 derniers mois',
  day: 'le jour choisi'
};

export const COMPARISON_NAMES: Readonly<Record<ComparisonKey, string>> = {
  week: 'une semaine avant',
  before: "la période juste avant",
  year: 'un an avant'
};

const length = ({ from, to }: Period): number => Math.round((Date.parse(to) - Date.parse(from)) / 86_400_000) + 1;

export function periodOf(key: PeriodKey, today: string, day: string): Period {
  switch (key) {
    case 'today':
      return { from: today, to: today };
    case 'yesterday':
      return { from: addDays(today, -1), to: addDays(today, -1) };
    case 'week':
      return { from: addDays(today, -6), to: today };
    case 'month':
      return { from: addDays(today, -29), to: today };
    case 'year':
      return { from: addDays(today, -364), to: today };
    case 'day':
      return { from: day, to: day };
  }
}

/** Période comparée. Un an avant recule de 364 jours : le même jour de la semaine se compare à lui-même. */
export function comparedWith(period: Period, comparison: ComparisonKey): Period {
  const shift = comparison === 'year' ? 364 : comparison === 'week' ? Math.max(7, Math.ceil(length(period) / 7) * 7) : length(period);
  return { from: addDays(period.from, -shift), to: addDays(period.to, -shift) };
}
