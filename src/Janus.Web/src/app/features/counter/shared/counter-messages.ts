import { HttpErrorResponse } from '@angular/common/http';

const ERRORS: Readonly<Record<string, string>> = {
  counter_simulator_unavailable: 'Le guichet ne peut pas démarrer. Prévenez votre responsable.',
  platform_unreachable: 'Le réseau manque et ce guichet n\'a pas encore les prix. Rien n\'a été enregistré. Réessayez au retour du réseau.',
  platform_refused: 'La demande de ce guichet a été refusée. Prévenez votre responsable.',
  simulator_full: 'Le guichet de démonstration contient déjà 500 cartes. Il se vide au redémarrage du serveur.',
  card_not_in_simulator: 'Cette carte de démonstration n\'existe plus : elles sont effacées au redémarrage du serveur. Créez une nouvelle carte.',
  organization_not_found: 'La société de ce guichet n\'existe pas. Prévenez votre responsable.',
  organization_suspended: 'Cette société est suspendue. Prévenez votre responsable.',
  database_busy: 'Ce dossier est momentanément verrouillé. Réessayez dans quelques instants.',
  holder_not_found: 'Ce client n\'existe pas.',
  holder_erased: 'Les données de ce client ont été effacées.',
  invalid_name: 'Le nom et le prénom ont de 1 à 64 caractères : lettres, espace, tiret et apostrophe, en commençant et en finissant par une lettre.',
  invalid_birth_date: 'La date de naissance est obligatoire et ne peut pas être dans le futur.',
  invalid_search: 'Saisissez au moins 2 lettres du nom.',
  request_id_conflict: 'Cette demande a déjà été enregistrée avec un autre contenu. Recherchez de nouveau le client.',
  request_in_progress: 'La même demande est déjà en cours. Réessayez dans un instant.',
  profile_inactive: 'Ce tarif n\'est pas proposé aujourd\'hui.',
  proof_not_required: 'Le tarif civil se donne sans document.',
  invalid_document_reference: 'Le numéro du document a de 1 à 32 caractères : lettres sans accent, chiffres, « - » et « / », en commençant par une lettre ou un chiffre.',
  invalid_issuer: 'Le nom de l\'établissement a au plus 80 caractères.',
  invalid_valid_until: 'La date de fin du document est obligatoire pour une gratuité, et elle seule.',
  card_not_found: 'Aucune carte ne porte ce numéro. Vérifiez-le avec le client.',
  replacement_card_mismatch: 'Cette carte a déjà été remplacée par une autre carte.',
  replacement_plan_not_found: 'Cette carte n\'est pas déclarée perdue ou volée : elle ne peut pas être remplacée.',
  proof_expired: 'Ce document n\'est plus valable.'
};

/** Carte bloquée : le responsable décide, et le remplacement se fait ensuite au guichet. */
export const BLOCKED_NEXT =
  'Adressez le client au responsable. Si la carte est perdue ou volée, il la déclare d\'abord ; vous pourrez ensuite la remplacer ici.';

const REFUSALS: Readonly<Record<string, string>> = {
  CARD_EXPIRED: 'Cette carte n\'est plus valable. Le client a besoin d\'une nouvelle carte.',
  CARD_FULL: 'La carte contient déjà quatre abonnements en cours ou à venir : elle est pleine.',
  CARD_NOT_BLANK: 'Cette carte a déjà servi. Prenez une carte neuve.',
  CARD_BLOCKED: `Cette carte est bloquée par le responsable : rien n'a été vendu. ${BLOCKED_NEXT}`,
  CARD_DECLARED_LOST: 'Cette carte a été déclarée perdue ou volée : rien n\'a été vendu. Le client a besoin d\'une carte de remplacement.',
  ALREADY_REPLACED: 'Cette carte a déjà été remplacée.',
  CARD_AUTHENTICATION_FAILED: 'Cette carte n\'est pas reconnue. Ne vendez rien dessus.',
  CARD_DATA_INVALID: 'Le contenu de cette carte est illisible. Ne vendez rien dessus.',
  CARD_KEY_VERSION_UNSUPPORTED: 'Ce guichet ne sait pas lire cette carte. Prévenez votre responsable.',
  CARD_WRITE_INTERRUPTED: 'La carte a été retirée trop tôt. Reposez-la et prévenez votre responsable : la vente reste en attente.',
  CATALOG_NOT_USABLE: 'Aucun prix n\'est en vigueur aujourd\'hui. Prévenez votre responsable.',
  CONTRACT_ENDED: 'Un abonnement à remettre vient de se terminer. Recommencez.',
  DURATION_NOT_ALLOWED: 'La durée de cet abonnement n\'est pas autorisée.',
  INVALID_CARD_LAST_SERVICE_DAY: 'La date de fin de la carte est invalide. Prévenez votre responsable.',
  JOURNAL_UNAVAILABLE: 'Ce guichet ne peut plus enregistrer : rien n\'a été vendu. Prévenez votre responsable.',
  NO_REPLACEMENT_PROFILE: 'La vente de l\'ancienne carte n\'est pas encore reçue : elle ne peut pas être remplacée pour l\'instant.',
  NOT_IN_GRID: 'Cet abonnement n\'est pas vendu au tarif de cette carte.',
  PENDING_SALE: 'Une vente précédente n\'est pas terminée sur ce guichet. Prévenez votre responsable.',
  PROFILE_EXPIRED_AT_START: 'Le tarif de la carte sera terminé au premier jour choisi : renouvelez-le d\'abord.',
  PROFILE_NOT_SOLD: 'Ce tarif n\'est pas proposé aujourd\'hui.',
  PROOF_REQUIRED: 'Ce tarif demande un document en cours de validité.',
  QUOTE_CHANGED: 'Le prix ou la date de fin a changé : rien n\'a été vendu. Montrez le nouveau prix au client avant d\'encaisser.',
  SECURE_MODULE_UNAVAILABLE: 'Le module de sécurité du guichet ne répond pas. Prévenez votre responsable.',
  REPLACEMENT_INCOMPLETE: 'Le remplacement de cette carte n\'est pas terminé : rien n\'a été vendu. Terminez-le avant de vendre un abonnement.',
  START_BEFORE_SALE_DAY: 'Le premier jour est déjà passé.',
  START_OUT_OF_RANGE: 'Le premier jour est au plus tard dans 30 jours.',
  WRONG_CARD: 'Ce n\'est pas la nouvelle carte de ce client.'
};

const WRITE_LABELS: Readonly<Record<string, string>> = {
  CARD_ISSUE: 'Émission de carte',
  SUBSCRIPTION: 'Abonnement',
  PROFILE_RENEWAL: 'Renouvellement de tarif',
  RECONSTITUTION: 'Reconstitution',
  NEW_CARD_FEE: 'Frais de nouvelle carte',
  REPLACEMENT: 'Remplacement de carte'
};

/** Codes renvoyés avant toute vente : l'issue est connue, même avec un statut 5xx. */
const BEFORE_ANY_SALE: readonly string[] = ['counter_simulator_unavailable', 'platform_unreachable', 'platform_refused'];

function codeOf(error: HttpErrorResponse): string {
  const code: unknown = error.error?.error;
  return typeof code === 'string' ? code : '';
}

/** Message d'une erreur du guichet, sans mot technique : l'agent le lit tel quel. */
export function counterErrorMessage(error: HttpErrorResponse): string {
  const code = codeOf(error);
  if (Object.hasOwn(ERRORS, code)) return ERRORS[code];
  if (error.status === 0) return 'Serveur injoignable. Réessayez.';
  if (error.status === 401 || error.status === 403) return 'Cette action demande une session administrateur valide.';
  if (error.status === 429) return 'Trop de requêtes. Patientez un instant avant de réessayer.';
  return error.error?.message ?? `Le serveur a refusé la demande (HTTP ${error.status}).`;
}

/** Erreur d'un remplacement : la nouvelle carte virtuelle a pu disparaître avec le redémarrage de l'API. */
export function replacementErrorMessage(error: HttpErrorResponse): string {
  return codeOf(error) === 'card_not_in_simulator'
    ? 'La nouvelle carte n\'existe plus dans la démonstration (API redémarrée). Ce remplacement ne peut pas être terminé ici.'
    : counterErrorMessage(error);
}

export function refusalMessage(refusal: string | null): string {
  if (!refusal) return 'Le guichet a refusé l\'opération.';
  return Object.hasOwn(REFUSALS, refusal) ? REFUSALS[refusal] : `Le guichet a refusé l'opération. Code à donner au responsable : ${refusal}.`;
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
