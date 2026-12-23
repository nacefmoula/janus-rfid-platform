import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { NotificationService } from '../services/notification.service';
import { apiErrorMessage } from '../utils/api-errors';

/** Demande dont l'écran affiche lui-même les erreurs. */
export const SKIP_ERROR_TOAST_CONTEXT = new HttpContextToken<boolean>(() => false);

/** Une erreur que personne n'affiche est notifiée une fois, dans les mêmes mots que partout ailleurs. */
export const errorInterceptor: HttpInterceptorFn = (request, next) => {
  const notifications = inject(NotificationService);
  return next(request).pipe(
    catchError((error: HttpErrorResponse) => {
      if (!request.context.get(SKIP_ERROR_TOAST_CONTEXT)) notifications.error('La demande n’a pas abouti', apiErrorMessage(error));
      return throwError(() => error);
    })
  );
};
