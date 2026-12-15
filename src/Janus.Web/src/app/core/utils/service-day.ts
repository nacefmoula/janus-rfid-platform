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
