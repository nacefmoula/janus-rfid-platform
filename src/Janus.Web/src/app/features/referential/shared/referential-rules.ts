import { addDays, isServiceDay } from '../../../core/utils/service-day';
import { ProfileNature } from '../../../core/models/referential.model';

/**
 * Contrôles de saisie du référentiel. Ils évitent un aller-retour inutile ; l'API applique les vraies règles
 * (`Janus.Domain`). Chaque fonction renvoie le message à afficher, ou null si la valeur convient.
 */
const CODE_PATTERN = /^[A-Z0-9][A-Z0-9-]{0,15}$/;

export const NATURE_LABELS: Readonly<Record<ProfileNature, string>> = {
  CIVIL: 'Civil',
  SCHOOL: 'Scolaire',
  UNIVERSITY: 'Universitaire',
  FREE: 'Gratuité'
};

export function normalizeCode(code: string): string {
  return code.trim().toUpperCase();
}

export function checkCode(code: string, label: string): string | null {
  return CODE_PATTERN.test(normalizeCode(code))
    ? null
    : `${label} : 1 à 16 caractères (lettres sans accent, chiffres, tiret), en commençant par une lettre ou un chiffre.`;
}

export function checkName(name: string, label: string): string | null {
  const length = name.trim().length;
  return length >= 1 && length <= 120 ? null : `${label} : de 1 à 120 caractères.`;
}

export function checkReason(reason: string): string | null {
  const length = reason.trim().length;
  return length >= 1 && length <= 256 ? null : 'Le motif est obligatoire (1 à 256 caractères).';
}

/** Première journée modifiable : le lendemain de la journée de service en cours. */
export function firstOpenDay(serviceDay: string): string {
  return addDays(serviceDay, 1);
}

export function checkOpenDay(day: string, serviceDay: string): string | null {
  if (!isServiceDay(day)) return 'La journée est absente ou invalide.';
  return day >= firstOpenDay(serviceDay) ? null : 'La journée choisie est au plus tôt le lendemain de la journée de service en cours.';
}

export function hasEndOfYear(nature: ProfileNature): boolean {
  return nature === 'SCHOOL' || nature === 'UNIVERSITY';
}

/** Premier message d'erreur d'une suite de contrôles. */
export function firstError(...checks: (string | null)[]): string | null {
  return checks.find(check => check !== null) ?? null;
}
