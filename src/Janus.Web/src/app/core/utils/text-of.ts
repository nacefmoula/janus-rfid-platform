/** Texte d'un code venu du serveur ; un code que l'écran ne connaît pas est montré tel quel. */
export const textOf = (texts: Readonly<Record<string, string>>, code: string): string => (Object.hasOwn(texts, code) ? texts[code] : code);
