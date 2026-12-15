import { HttpErrorResponse } from '@angular/common/http';

const MESSAGES: Readonly<Record<string, string>> = {
  stale_version: 'Une autre version a été publiée entre-temps. Rechargez la liste avant de republier.',
  organization_not_found: 'Cette organisation n\'existe pas.',
  organization_suspended: 'Cette organisation est suspendue : son référentiel ne peut pas changer.',
  database_busy: 'Le référentiel est momentanément verrouillé. Réessayez dans quelques instants.',
  invalid_reason: 'Le motif est obligatoire (1 à 256 caractères).',
  invalid_name: 'Le nom est obligatoire (1 à 120 caractères).',
  invalid_day: 'La journée est absente ou invalide.',
  invalid_effective_from: 'La journée d\'effet est absente ou invalide.',
  effective_from_too_early: 'La prise d\'effet est au plus tôt le lendemain de la journée de service en cours. Si la journée a changé depuis, rouvrez cet écran.',
  line_code_taken: 'Ce code de ligne est déjà utilisé ; un code de ligne n\'est jamais réutilisé.',
  line_not_found: 'Cette ligne n\'existe pas.',
  invalid_sections: 'Une ligne active a de 1 à 64 sections ; une ligne inactive n\'en a aucune.',
  duplicate_section_code: 'Un code de section apparaît deux fois dans la ligne.',
  holiday_exists: 'Cette journée est déjà fériée.',
  holiday_not_found: 'Cette journée n\'est plus fériée. Rechargez le calendrier.',
  holiday_change_too_late: 'Un jour férié ne change que jusqu\'à la veille.',
  invalid_move: 'Le jour férié doit être déplacé vers une autre journée.',
  profile_code_taken: 'Ce code de profil est déjà utilisé.',
  profile_not_found: 'Ce profil n\'existe pas.',
  profile_not_active: 'Un profil de la grille n\'est pas actif à la journée d\'effet.',
  invalid_end_of_year: 'La fin d\'année (MM-jj) doit exister chaque année ; seuls les profils scolaires et universitaires en ont une.',
  product_code_taken: 'Ce code de produit est déjà utilisé ; un code de produit n\'est jamais réutilisé.',
  product_not_found: 'Un produit de la grille n\'existe pas.',
  invalid_perimeter: 'Le produit couvre tout le réseau ou de 1 à 64 lignes.',
  perimeter_line_not_found: 'Une ligne du périmètre n\'existe pas.',
  perimeter_line_inactive: 'Une ligne du périmètre est inactive dans sa dernière version publiée.',
  perimeter_section_not_found: 'Une section du périmètre n\'est plus dans la dernière version publiée de sa ligne.',
  invalid_card_fee: 'Les frais de nouvelle carte vont de 0 à 1 000 TND.',
  invalid_price: 'Un prix va de 0 à 1 000 TND.',
  invalid_prices: 'La grille doit contenir au moins un prix.',
  free_profile_price: 'Le prix d\'un profil à gratuité est toujours 0.'
};

/** Message français d'une erreur du référentiel ; à défaut de code connu, le message du serveur. */
export function referentialErrorMessage(error: HttpErrorResponse): string {
  const code: unknown = error.error?.error;
  if (typeof code === 'string' && Object.hasOwn(MESSAGES, code)) return MESSAGES[code];
  if (error.status === 0) {
    return 'Serveur injoignable. Si vous publiez une modification, rechargez la liste avant de réessayer : elle a peut-être été enregistrée.';
  }
  if (error.status === 401 || error.status === 403) return 'Cette action demande une session administrateur valide.';
  if (error.status === 429) return 'Trop de requêtes. Patientez un instant avant de réessayer.';
  return error.error?.message ?? `Le serveur a refusé la demande (HTTP ${error.status}).`;
}

/** Indique si la publication a été refusée parce que sa version de base est dépassée. */
export function isStaleVersion(error: HttpErrorResponse): boolean {
  return error.status === 409 && error.error?.error === 'stale_version';
}
