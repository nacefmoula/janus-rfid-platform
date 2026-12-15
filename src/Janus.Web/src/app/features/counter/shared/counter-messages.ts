import { HttpErrorResponse } from '@angular/common/http';

const ERRORS: Readonly<Record<string, string>> = {
  counter_simulator_unavailable: 'Le guichet de démonstration ne peut pas démarrer. Vérifiez sa configuration dans les journaux de l\'API.',
  platform_unreachable: 'Le guichet est hors réseau et n\'a pas encore de catalogue, ou la plateforme ne répond pas. Rien n\'a été vendu.',
  platform_refused: 'La plateforme a refusé la demande du guichet.',
  simulator_full: 'Le guichet de démonstration contient déjà 500 cartes. Redémarrez l\'API pour le vider.',
  card_not_in_simulator: 'Cette carte virtuelle n\'existe plus : elles sont perdues au redémarrage de l\'API. Émettez une nouvelle carte.',
  organization_not_found: 'L\'organisation du guichet de démonstration n\'existe pas.',
  organization_suspended: 'Cette organisation est suspendue.',
  database_busy: 'Ce dossier est momentanément verrouillé. Réessayez dans quelques instants.',
  holder_not_found: 'Ce porteur n\'existe pas.',
  holder_erased: 'Les données de ce porteur ont été effacées.',
  invalid_name: 'Le nom et le prénom ont de 1 à 64 caractères : lettres, espace, tiret et apostrophe, en commençant et en finissant par une lettre.',
  invalid_birth_date: 'La date de naissance est obligatoire et ne peut pas être dans le futur.',
  invalid_search: 'Saisissez au moins 2 lettres du nom.',
  request_id_conflict: 'La première demande a déjà été enregistrée avec un autre contenu. Annulez, puis recherchez le porteur.',
  request_in_progress: 'La même demande est déjà en cours. Réessayez dans un instant.',
  profile_inactive: 'Ce profil n\'est pas actif aujourd\'hui.',
  proof_not_required: 'Un profil civil n\'a pas de justificatif.',
  invalid_document_reference: 'La référence a de 1 à 32 caractères : lettres sans accent, chiffres, « - » et « / », en commençant par une lettre ou un chiffre.',
  invalid_issuer: 'L\'émetteur a au plus 80 caractères.',
  invalid_valid_until: 'La fin du document est obligatoire pour une gratuité, et elle seule.',
  proof_expired: 'Ce document a déjà expiré.'
};

const REFUSALS: Readonly<Record<string, string>> = {
  CARD_EXPIRED: 'La carte a expiré.',
  CARD_FULL: 'Les emplacements de la carte sont tous occupés par des abonnements en cours ou à venir.',
  CARD_NOT_BLANK: 'Cette carte est déjà personnalisée.',
  CARD_AUTHENTICATION_FAILED: 'La carte n\'a pas pu être authentifiée.',
  CARD_DATA_INVALID: 'Les données de la carte sont invalides.',
  CARD_KEY_VERSION_UNSUPPORTED: 'La version des clés de la carte n\'est pas prise en charge.',
  CARD_WRITE_INTERRUPTED: 'L\'écriture de la carte a été interrompue : la vente reste en attente.',
  CATALOG_NOT_USABLE: 'Le catalogue du guichet n\'est pas utilisable : aucune grille de prix en vigueur.',
  DURATION_NOT_ALLOWED: 'La durée de ce produit n\'est pas autorisée.',
  INVALID_CARD_LAST_SERVICE_DAY: 'La fin de vie de la carte est invalide.',
  JOURNAL_UNAVAILABLE: 'Le journal du guichet est indisponible : rien n\'a été vendu.',
  NOT_IN_GRID: 'Ce produit n\'est pas vendu pour le profil de la carte.',
  PENDING_SALE: 'Une vente précédente est restée en attente au guichet.',
  PROFILE_EXPIRED_AT_START: 'Le profil de la carte sera expiré à la première journée : renouvelez-le d\'abord.',
  PROFILE_NOT_SOLD: 'Ce profil ne peut pas être attribué aujourd\'hui.',
  PROOF_REQUIRED: 'Ce profil exige un justificatif en cours de validité.',
  QUOTE_CHANGED: 'Le prix ou la fin de l\'abonnement a changé depuis le devis : rien n\'a été vendu. Demandez un nouveau devis.',
  SECURE_MODULE_UNAVAILABLE: 'Le module de sécurité du guichet ne répond pas.',
  SLOT_IN_USE: 'L\'emplacement de la carte est déjà occupé.',
  START_BEFORE_SALE_DAY: 'La première journée est déjà passée.',
  START_OUT_OF_RANGE: 'La première journée est au plus tard 30 jours après la vente.'
};

const WRITE_LABELS: Readonly<Record<string, string>> = {
  CARD_ISSUE: 'Émission de carte',
  SUBSCRIPTION: 'Abonnement',
  PROFILE_RENEWAL: 'Renouvellement de profil',
  RECONSTITUTION: 'Reconstitution',
  NEW_CARD_FEE: 'Frais de nouvelle carte'
};

/** Codes renvoyés avant toute vente : l'issue est connue, même avec un statut 5xx. */
const BEFORE_ANY_SALE: readonly string[] = ['counter_simulator_unavailable', 'platform_unreachable', 'platform_refused'];

function codeOf(error: HttpErrorResponse): string {
  const code: unknown = error.error?.error;
  return typeof code === 'string' ? code : '';
}

/** Message français d'une erreur du guichet ou des porteurs. */
export function counterErrorMessage(error: HttpErrorResponse): string {
  const code = codeOf(error);
  if (Object.hasOwn(ERRORS, code)) return ERRORS[code];
  if (error.status === 0) return 'Serveur injoignable. Réessayez.';
  if (error.status === 401 || error.status === 403) return 'Cette action demande une session administrateur valide.';
  if (error.status === 429) return 'Trop de requêtes. Patientez un instant avant de réessayer.';
  return error.error?.message ?? `Le serveur a refusé la demande (HTTP ${error.status}).`;
}

export function refusalMessage(refusal: string | null): string {
  if (!refusal) return 'Le guichet a refusé l\'opération.';
  return Object.hasOwn(REFUSALS, refusal) ? REFUSALS[refusal] : `Le guichet a refusé l'opération (${refusal}).`;
}

export function writeLabel(type: string): string {
  return Object.hasOwn(WRITE_LABELS, type) ? WRITE_LABELS[type] : type;
}

/** La réponse est perdue : la demande a pu être exécutée. */
export function isOutcomeUnknown(error: HttpErrorResponse): boolean {
  return (error.status === 0 || error.status >= 500) && !BEFORE_ANY_SALE.includes(codeOf(error));
}

/** Le guichet de démonstration n'est pas monté (hors Development, ou clés réelles). */
export function isCounterMissing(error: HttpErrorResponse): boolean {
  return error.status === 404;
}

/** UID simulé de 7 octets, choisi par l'écran : il reste le même si l'émission est renvoyée. */
export function newCardUid(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(6));
  return '04' + Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join('').toUpperCase();
}
