import { HttpErrorResponse } from '@angular/common/http';
import { ERROR_TEXTS } from './error-texts';

/** Raison d'un refus, écrite pour une personne : celle du serveur, sinon ce que l'on sait de la panne. */
export function apiErrorMessage(error: unknown): string {
  if (!(error instanceof HttpErrorResponse)) return 'Une erreur est survenue dans la page. Rechargez-la, puis recommencez.';
  if (error.status === 0) return 'Le serveur ne répond pas. Vérifiez le réseau, puis recommencez.';
  const code = apiErrorCode(error);
  if (error.status === 429 && code !== 'too_many_photos' && code !== 'too_many_documents') return 'Trop de demandes en même temps. Attendez un instant, puis recommencez.';
  if (code && Object.hasOwn(ERROR_TEXTS, code)) return ERROR_TEXTS[code];
  if (error.status === 401) return 'Votre session est terminée. Connectez-vous de nouveau.';
  if (error.status === 403) return "Votre compte n'a pas le droit de faire cette action.";
  return error.status >= 500 ? ERROR_TEXTS['internal_error'] : `Le serveur a refusé la demande (${code ?? error.status}).`;
}

/** Code stable d'un refus du serveur. */
export function apiErrorCode(error: unknown): string | null {
  const code: unknown = error instanceof HttpErrorResponse ? (error.error as { error?: unknown } | null)?.error : null;
  return typeof code === 'string' ? code : null;
}
