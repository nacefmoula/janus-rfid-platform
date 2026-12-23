/** Numéro de carte à lire ou à recopier, par groupes de quatre : `04E5 D8EB 8A8B 7A`. */
export function cardNumber(uid: string): string {
  return uid.replace(/(.{4})(?=.)/g, '$1 ');
}

/** Numéro saisi par l'agent, sans espaces ni tirets, en majuscules ; `null` s'il ne peut pas être un numéro de carte. */
export function parseCardNumber(text: string): string | null {
  const uid = text.replace(/[\s-]/g, '').toUpperCase();
  return /^([0-9A-F]{2}){4,10}$/.test(uid) ? uid : null;
}

/** Fin du numéro de carte, pour la reconnaître à l'écran. */
export function shortCardNumber(uid: string): string {
  return `… ${uid.slice(-4)}`;
}
