import { HttpTestingController } from '@angular/common/http/testing';

/** Laisse sans réponse les lectures de la caisse, pour les tests qui parlent d'autre chose. */
export function forgetTill(from: { readonly http: HttpTestingController }): void {
  from.http.match(request => request.method === 'GET' && request.url.endsWith('/till'));
}
