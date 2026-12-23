/** Plafond d'un prix ou des frais de carte : 1 000 TND (même limite que `PriceGridRules.MaxAmountMillimes`). */
export const MAX_AMOUNT_MILLIMES = 1_000_000;

const AMOUNT_PATTERN = /^(\d{1,4})(?:[.,](\d{1,3}))?$/;

/**
 * Convertit un montant saisi en TND (« 3,500 ») en millimes entiers. La conversion se fait sur le texte : aucun nombre à
 * virgule n'est utilisé. Renvoie null si le format est invalide ou si le montant dépasse 1 000 TND.
 */
export function parseMillimes(text: string): number | null {
  const match = AMOUNT_PATTERN.exec(text.trim());
  if (!match) return null;
  const millimes = Number.parseInt(match[1], 10) * 1000 + Number.parseInt((match[2] ?? '').padEnd(3, '0'), 10);
  return millimes <= MAX_AMOUNT_MILLIMES ? millimes : null;
}

/** Écrit un montant en millimes dans le format de saisie : 3500 donne « 3,500 ». */
export function formatMillimesInput(millimes: number): string {
  const digits = millimes.toString().padStart(4, '0');
  return `${digits.slice(0, -3)},${digits.slice(-3)}`;
}

const SIGNED_AMOUNT = /^([+-]?)(\d{1,9})(?:[.,](\d{1,3}))?$/;

/** Total de caisse ou de relevé, sans plafond de prix : « 1 234,500 » ou « -12.5 ». Rend des millimes. */
export function readAmount(text: string): number | null {
  const found = SIGNED_AMOUNT.exec(text.replace(/[\s\u00a0\u202f]/g, ''));
  if (!found) return null;
  const millimes = Number(found[2]) * 1000 + Number((found[3] ?? '').padEnd(3, '0'));
  return found[1] === '-' ? -millimes : millimes;
}
