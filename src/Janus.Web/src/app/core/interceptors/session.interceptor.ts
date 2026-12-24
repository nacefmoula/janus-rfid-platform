import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { SessionService } from '../services/session.service';
import { apiErrorCode } from '../utils/api-errors';

const READ_METHODS = ['GET', 'HEAD', 'OPTIONS'];

/**
 * Joint à chaque écriture le secret propre à la session (protection contre les requêtes forgées, ADR-011), et ramène à la
 * connexion quand le serveur ne reconnaît plus la session, ou quand une autre personne s'est connectée dans un autre onglet.
 * Le cookie, lui, est envoyé par le navigateur.
 */
export const sessionInterceptor: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith('/api/')) return next(request);
  const session = inject(SessionService);
  const router = inject(Router);

  const token = session.account()?.csrfToken;
  const outgoing =
    token && !READ_METHODS.includes(request.method) ? request.clone({ setHeaders: { 'X-Janus-Csrf': token } }) : request;
  return next(outgoing).pipe(
    catchError((error: HttpErrorResponse) => {
      const lost = error.status === 401 || apiErrorCode(error) === 'csrf_rejected';
      if (lost && token && session.expire(apiErrorCode(error) === 'access_reset')) {
        void router.navigate(['/connexion'], { queryParams: { retour: router.url } });
      }
      return throwError(() => error);
    })
  );
};
