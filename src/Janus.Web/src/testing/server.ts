import { HttpErrorResponse, HttpInterceptorFn, HttpRequest, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, of, throwError } from 'rxjs';

/** Réponse d'une route : un contenu, ou ce qu'elle calcule de la demande. */
export type Answer = object | null | ((request: HttpRequest<unknown>) => object | null);
export type Answers = Readonly<Record<string, Answer>>;

const COMPANY = '/api/organizations/DEMO-TRANSIT/';

class Refusal {
  constructor(readonly status: number, readonly error: string) {}
}

/**
 * Un serveur pour les tests d'écran : il répond tout de suite, garde ce qu'on lui envoie, et refuse une demande inattendue.
 * Une route s'écrit `GET lines` pour la société, `GET /api/cards` ailleurs. Avec ses paramètres (`GET lines?day=…`) elle passe avant.
 */
@Injectable({ providedIn: 'root' })
export class FakeServer {
  private readonly answers = new Map<string, Answer | Refusal>();
  readonly sent: { readonly key: string; readonly body: unknown }[] = [];

  use(answers: Answers): this {
    for (const [key, answer] of Object.entries(answers)) this.answers.set(key, answer);
    return this;
  }

  refuse(key: string, status: number, error: string): this {
    this.answers.set(key, new Refusal(status, error));
    return this;
  }

  /** Contenus envoyés à cette route, du premier au dernier. */
  bodies<T = Record<string, unknown>>(key: string): T[] {
    return this.sent.filter(item => item.key === key).map(item => item.body as T);
  }

  /** Adresses demandées qui commencent ainsi. */
  asked(start: string): string[] {
    return this.sent.map(item => item.key).filter(key => key.startsWith(start));
  }

  reply(request: HttpRequest<unknown>): Observable<HttpResponse<unknown>> {
    const address = decodeURIComponent(request.urlWithParams);
    const key = `${request.method} ${address.startsWith(COMPANY) ? address.slice(COMPANY.length) : address}`;
    this.sent.push({ key, body: request.body });
    const answer = this.answers.has(key) ? this.answers.get(key) : this.answers.get(key.split('?')[0]);
    if (answer === undefined) {
      fail(`Demande inattendue : ${key}`);
      return throwError(() => new HttpErrorResponse({ status: 404, url: request.url }));
    }
    if (answer instanceof Refusal) return throwError(() => new HttpErrorResponse({ status: answer.status, error: { error: answer.error }, url: request.url }));
    const body = typeof answer === 'function' ? answer(request) : answer;
    return of(new HttpResponse({ status: 200, body: body instanceof Blob ? body : structuredClone(body), url: request.url }));
  }
}

export const fakeServer: HttpInterceptorFn = request => inject(FakeServer).reply(request);
