import { MonthFlow, MonthSummary } from '../../core/models/accounting.model';
import { capitalize, formatMoney, formatMonth, formatMonthName, formatShare, inSentence, ofMonth } from '../../core/utils/format';
import { saleTypeName } from '../../core/utils/sale-names';
import { FlowLink, FlowNode, FlowPlan, gather } from './money-flow';

/** Deux lectures du même argent : les mois où il est gagné, ou l'endroit où il se trouve. */
export type FlowView = 'months' | 'places';

export const PRODUCT_COLORS = ['#1f52b5', '#d08a10', '#0f8f7e', '#c25a2e', '#7a5cc9'] as const;
const OTHER_COLOR = '#64708a';
const DEEP = '#0e1f4d';
const REST = 'OTHER';
const MOST_COUNTERS = 8;
const MOST_PRODUCTS = 6;

const paid = (flow: MonthFlow): number => flow.cashMillimes + flow.cardMillimes;
const productOf = (flow: MonthFlow): string => flow.productCode ?? flow.type;
const productName = (flow: MonthFlow): string => flow.productName ?? (flow.productCode || saleTypeName(flow.type));

export function nextMonth(month: string): string {
  const [year, number] = month.split('-').map(Number);
  return new Date(Date.UTC(year, number, 1)).toISOString().slice(0, 7);
}

/** Montants de `flows` réunis par une clé, du plus gros au plus petit. */
function totals(flows: readonly MonthFlow[], keyOf: (flow: MonthFlow) => string, valueOf = paid): [string, number][] {
  const sums = new Map<string, number>();
  for (const flow of flows) sums.set(keyOf(flow), (sums.get(keyOf(flow)) ?? 0) + valueOf(flow));
  return [...sums].sort(([, a], [, b]) => b - a);
}

const TARGETS: readonly (readonly [string, (flow: MonthFlow) => number])[] = [
  ['THIS', flow => flow.thisMonthMillimes],
  ['NEXT', flow => flow.nextMonthMillimes],
  ['LATER', flow => flow.laterMillimes],
  ['VAT', flow => flow.vatMillimes]
];

/** Le mois en trois colonnes : le guichet, ce qui est acheté ou le moyen de paiement, puis la destination. */
export function monthPlan(summary: MonthSummary, view: FlowView): FlowPlan {
  const flows = summary.flows.filter(flow => paid(flow) > 0);
  const counterOf = gather(flows, flow => flow.counterCode, paid, MOST_COUNTERS, REST);
  const labels = new Map(summary.counters.map(counter => [counter.counterCode, counterName(counter.label)]));
  const counters: FlowNode[] = totals(flows, counterOf).map(([key, value]) => ({ key, value, color: DEEP, name: labels.get(key) ?? 'Autres guichets' }));

  return view === 'months' ? byMonth(summary, flows, counters, counterOf) : byPlace(summary, flows, counters, counterOf);
}

function byMonth(summary: MonthSummary, flows: readonly MonthFlow[], counters: FlowNode[], counterOf: (flow: MonthFlow) => string): FlowPlan {
  const keyOf = gather(flows, productOf, paid, MOST_PRODUCTS, REST);
  const names = new Map(flows.map(flow => [productOf(flow), productName(flow)]));
  const products = totals(flows, keyOf).map<FlowNode>(([key, value], index) => ({
    key, value, name: key === REST ? 'Autres ventes' : names.get(key)!, color: key === REST ? OTHER_COLOR : (PRODUCT_COLORS[index] ?? OTHER_COLOR)
  }));
  const month = summary.month.month;
  const targets: FlowNode[] = [
    { key: 'THIS', name: `Gagné en ${formatMonthName(month)}`, color: DEEP, value: 0 },
    { key: 'NEXT', name: capitalize(formatMonth(nextMonth(month))), color: '#4b6cb0', value: 0 },
    { key: 'LATER', name: 'Les mois suivants', color: '#a9bbdd', value: 0 },
    { key: 'VAT', name: 'TVA à reverser', color: OTHER_COLOR, value: 0 }
  ];
  const links = targets.flatMap((target, index) => totals(flows, keyOf, TARGETS[index][1]).map<FlowLink>(([from, value]) => ({ from, to: target.key, value })));
  return {
    columns: [counters, products, targets.map(target => ({ ...target, value: into(links, target.key) }))],
    links: [between(flows, counterOf, keyOf), links]
  };
}

function byPlace(summary: MonthSummary, flows: readonly MonthFlow[], counters: FlowNode[], counterOf: (flow: MonthFlow) => string): FlowPlan {
  const { money } = summary;
  const cash = flows.reduce((sum, flow) => sum + flow.cashMillimes, 0);
  const card = flows.reduce((sum, flow) => sum + flow.cardMillimes, 0);
  // Ce qui est compté en caisse peut différer un peu de ce qui est vendu : les rubans gardent la part de chaque endroit.
  const share = (parts: readonly (readonly [string, number])[], from: string, total: number): FlowLink[] => {
    const whole = parts.reduce((sum, [, value]) => sum + value, 0) || 1;
    return parts.map(([to, value]) => ({ from, to, value: (value / whole) * total }));
  };
  const links = [
    ...share([['BANK', money.cashBankedMillimes], ['WAY', money.cashOnTheWayMillimes], ['TILL', money.cashInTillsMillimes + money.cashNotCountedMillimes]], 'CASH', cash),
    ...share([['BANK', money.cardBankedMillimes], ['WAY', money.cardWaitingMillimes]], 'CARD', card)
  ];
  const targets: FlowNode[] = [
    { key: 'BANK', name: 'Sur le compte en banque', color: DEEP, value: into(links, 'BANK') },
    { key: 'WAY', name: 'En route vers la banque', color: '#c98a12', value: into(links, 'WAY') },
    { key: 'TILL', name: 'Encore en caisse', color: OTHER_COLOR, value: into(links, 'TILL') }
  ];
  const counterLinks = (key: string, valueOf: (flow: MonthFlow) => number): FlowLink[] => totals(flows, counterOf, valueOf).map(([from, value]) => ({ from, to: key, value }));
  return {
    columns: [counters, [{ key: 'CASH', name: 'Espèces', color: PRODUCT_COLORS[2], value: cash }, { key: 'CARD', name: 'Cartes bancaires', color: PRODUCT_COLORS[0], value: card }], targets],
    links: [[...counterLinks('CASH', flow => flow.cashMillimes), ...counterLinks('CARD', flow => flow.cardMillimes)], links]
  };
}

const into = (links: readonly FlowLink[], key: string): number => links.filter(link => link.to === key).reduce((sum, link) => sum + link.value, 0);

function between(flows: readonly MonthFlow[], fromOf: (flow: MonthFlow) => string, toOf: (flow: MonthFlow) => string): FlowLink[] {
  return totals(flows, flow => JSON.stringify([fromOf(flow), toOf(flow)])).map(([pair, value]) => {
    const [from, to] = JSON.parse(pair) as [string, string];
    return { from, to, value };
  });
}

/** « Guichet République » se lit « République » dans une liste de guichets. */
export const counterName = (label: string): string => label.replace(/^guichet (de |du )?/i, '').replace(/^./, first => first.toUpperCase());

/** Le trajet d'un dinar : les points par lesquels il passe, et ce qu'on en dit à chaque étape. */
export interface DinarStory {
  readonly from: string;
  readonly through: string;
  readonly to: string;
  readonly sentences: readonly [string, string, string];
}

/** Suit un dinar du flux `rank`, tiré des montants du mois. */
export function dinarStory(plan: FlowPlan, rank: number, view: FlowView, month: string): DinarStory | null {
  const first = plan.links[0].filter(link => link.value > 0);
  if (!first.length) return null;
  const link = [...first].sort((a, b) => b.value - a.value)[rank % first.length];
  const name = (column: number, key: string): string => plan.columns[column].find(node => node.key === key)?.name ?? key;
  const parts = plan.links[1].filter(part => part.from === link.to && part.value > 0).sort((a, b) => b.value - a.value);
  const whole = parts.reduce((sum, part) => sum + part.value, 0);
  const thousandths = parts.map(part => `${Math.round((part.value / whole) * 1000)} millimes : ${inSentence(name(2, part.to))}`);
  const shares = parts.map(part => `${formatShare(part.value / whole)} ${inSentence(name(2, part.to))}`);
  return {
    from: link.from,
    through: link.to,
    to: parts[0].to,
    sentences: [
      `Un dinar payé au guichet ${name(0, link.from)}, au mois ${ofMonth(month)}.`,
      view === 'months' ? `Il achète un morceau de « ${name(1, link.to)} ».` : link.to === 'CASH' ? 'Il est payé en espèces.' : 'Il est payé par carte bancaire.',
      view === 'months' ? `Sur ce dinar, ${thousandths.join(' ; ')}.` : `Où il est maintenant : ${shares.join(' ; ')}.`
    ]
  };
}

/** Le même contenu en liste, pour qui ne voit pas le dessin. */
export const readableLinks = (plan: FlowPlan): string[] =>
  plan.links.flatMap((links, index) =>
    links.filter(link => link.value > 0).map(link => {
      const name = (column: number, key: string): string => plan.columns[column].find(node => node.key === key)?.name ?? key;
      return `${name(index, link.from)}, ${name(index + 1, link.to)} : ${formatMoney(Math.round(link.value))}`;
    })
  );
