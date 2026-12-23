/**
 * Journées de service `yyyy-MM-dd`. Les calculs se font en UTC sur le texte de la journée : le fuseau du navigateur n'entre
 * jamais en jeu, et l'ordre alphabétique est l'ordre du calendrier.
 */
const DAY_PATTERN = /^\d{4}-\d{2}-\d{2}$/;

/** Indique si le texte est une journée qui existe. */
export function isServiceDay(text: string | null | undefined): text is string {
  if (!text || !DAY_PATTERN.test(text)) return false;
  const time = Date.parse(`${text}T00:00:00Z`);
  return !Number.isNaN(time) && new Date(time).toISOString().startsWith(text);
}

/** Ajoute un nombre de jours à une journée. */
export function addDays(day: string, count: number): string {
  const date = new Date(`${day}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + count);
  return date.toISOString().slice(0, 10);
}

/** Écrit une journée au format français : 2026-12-15 donne 15/12/2026. */
export function formatDay(day: string): string {
  return day.split('-').reverse().join('/');
}

/** Indique si le texte est une fin d'année `MM-dd` qui existe chaque année (le 29 février est refusé). */
export function isEndOfYear(text: string): boolean {
  return isServiceDay(`2001-${text}`);
}

const TUNIS = new Intl.DateTimeFormat('en-CA', { timeZone: 'Africa/Tunis' });

/** Journée de service d'un instant : elle commence à 3 h du matin, à l'heure de Tunis. */
export const serviceDayAt = (instant: Date): string => TUNIS.format(new Date(instant.getTime() - 3 * 3_600_000));

/** Premier et dernier jour d'un mois `2026-12`. */
export function daysOfMonth(month: string): { from: string; to: string } {
  const [year, number] = month.split('-').map(Number);
  return { from: `${month}-01`, to: new Date(Date.UTC(year, number, 0)).toISOString().slice(0, 10) };
}

/** Nombre de jours de `from` à `to`. */
export const daysBetween = (from: string, to: string): number => Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / 86_400_000);
