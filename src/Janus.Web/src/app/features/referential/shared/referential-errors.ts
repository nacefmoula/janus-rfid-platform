import { HttpErrorResponse } from '@angular/common/http';
import { apiErrorCode, apiErrorMessage } from '../../../core/utils/api-errors';

/** Raison d'un refus du référentiel. Sans réponse du serveur, la modification a pu être enregistrée : il faut relire avant de recommencer. */
export function referentialErrorMessage(error: HttpErrorResponse): string {
  return error.status === 0
    ? 'Serveur injoignable. Si vous publiez une modification, rechargez la liste avant de réessayer : elle a peut-être été enregistrée.'
    : apiErrorMessage(error);
}

/** Vrai si la publication a été refusée parce que sa version de base est dépassée. */
export const isStaleVersion = (error: HttpErrorResponse): boolean => error.status === 409 && apiErrorCode(error) === 'stale_version';
