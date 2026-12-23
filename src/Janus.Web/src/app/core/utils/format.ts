const WHOLE = new Intl.NumberFormat('fr-FR', { maximumFractionDigits: 0 });
const DECIMAL = new Intl.NumberFormat('fr-FR', { minimumFractionDigits: 1, maximumFractionDigits: 1 });
const TIME = new Intl.DateTimeFormat('fr-FR', { hour: '2-digit', minute: '2-digit', timeZone: 'Africa/Tunis' });
const LONG_DAY = new Intl.DateTimeFormat('fr-FR', { weekday: 'long', day: 'numeric', month: 'long', timeZone: 'UTC' });
const MOMENT = new Intl.DateTimeFormat('fr-FR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'Africa/Tunis' });

export const formatCount = (value: number): string => WHOLE.format(value);

/** Part de 0 à 1, écrite en pourcentage. */
export const formatShare = (share: number): string => `${DECIMAL.format(share * 100)}\u00a0%`;

/** Écart signé, en pourcentage ; vide quand il n'y a rien à comparer. */
export function formatChange(value: number, reference: number): string {
  if (!reference) return '';
  const change = Math.round(((value - reference) / reference) * 1000) / 10;
  const sign = change < 0 ? '−' : '+';
  return `${change ? sign : ''}${DECIMAL.format(Math.abs(change))}\u00a0%`;
}

/** Heure du réseau, quel que soit le fuseau de l'ordinateur. */
export const formatTime = (instant: string): string => TIME.format(new Date(instant));

export const formatMoment = (instant: string): string => MOMENT.format(new Date(instant));

export function formatLongDay(day: string): string {
  const text = LONG_DAY.format(new Date(`${day}T00:00:00Z`)).replace(' 1 ', ' 1er ');
  return text[0].toUpperCase() + text.slice(1);
}

const DINARS = new Intl.NumberFormat('fr-FR', { maximumFractionDigits: 0 });

/** Montant rond en dinars, pour un grand chiffre ; les listes gardent les millimes. */
export const formatDinars = (millimes: number): string => `${DINARS.format(Math.round(millimes / 1000))}\u00a0DT`;

const MILLIMES = new Intl.NumberFormat('fr-FR', { minimumFractionDigits: 3, maximumFractionDigits: 3 });

/** Montant exact : les trois décimales ne s'écrivent que s'il y a des millimes. */
export const formatMoney = (millimes: number): string => `${(millimes % 1000 ? MILLIMES : DINARS).format(millimes / 1000)}\u00a0DT`;

/** Écart signé ; « Juste » quand il est nul. */
export const formatGap = (millimes: number): string => (millimes === 0 ? 'Juste' : `${millimes < 0 ? '−' : '+'}${formatMoney(Math.abs(millimes))}`);

const MONTH_AND_YEAR = new Intl.DateTimeFormat('fr-FR', { month: 'long', year: 'numeric', timeZone: 'UTC' });
const MONTH_ONLY = new Intl.DateTimeFormat('fr-FR', { month: 'long', timeZone: 'UTC' });

/** Mois `2026-12`, écrit « décembre 2026 ». */
export const formatMonth = (month: string): string => MONTH_AND_YEAR.format(new Date(`${month}-01T00:00:00Z`));

/** Mois `2026-12`, écrit « décembre ». */
export const formatMonthName = (month: string): string => (month ? MONTH_ONLY.format(new Date(`${month}-01T00:00:00Z`)) : '');

export const capitalize = (text: string): string => text.slice(0, 1).toUpperCase() + text.slice(1);

/** « de décembre », « d'octobre ». */
export const ofMonth = (month: string): string => (/^[aeiouhéâ]/.test(formatMonthName(month)) ? `d'${formatMonthName(month)}` : `de ${formatMonthName(month)}`);

/** « 1 vente », « 2 ventes » : zéro et un sont au singulier. */
export function formatPlural(count: number, one: string, many = `${one}s`): string {
  return `${formatCount(count)}\u00a0${count > 1 ? many : one}`;
}

/** Un nom au milieu d'une phrase perd sa majuscule, mais un sigle comme TVA la garde. */
export const inSentence = (name: string): string => (/^\p{Lu}{2}/u.test(name) ? name : name.charAt(0).toLowerCase() + name.slice(1));
