import { TestBed } from '@angular/core/testing';
import { HttpClient, HttpContext, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { NotificationService } from '../services/notification.service';
import { apiErrorMessage } from '../utils/api-errors';
import { SKIP_ERROR_TOAST_CONTEXT, errorInterceptor } from './error.interceptor';

describe('errorInterceptor', () => {
  /** Message montré après ce refus ; vide si rien n'est montré. */
  const shown = (status: number, body: object, silent = false): string => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withInterceptors([errorInterceptor])), provideHttpClientTesting()] });
    let refused = false;
    TestBed.inject(HttpClient)
      .get('/api/essai', { context: new HttpContext().set(SKIP_ERROR_TOAST_CONTEXT, silent) })
      .subscribe({ error: () => (refused = true) });
    const request = TestBed.inject(HttpTestingController).expectOne('/api/essai');
    if (status) request.flush(body, { status, statusText: 'Refus' });
    else request.error(new ProgressEvent('error'));
    expect(refused).withContext('le refus arrive toujours à l\'écran').toBeTrue();
    return TestBed.inject(NotificationService).toasts().map(toast => toast.message).join('|');
  };

  const cases: [status: number, body: object, text: string][] = [
    [0, {}, 'Le serveur ne répond pas'],
    [400, { error: 'invalid_reason' }, 'Le motif est obligatoire'],
    [400, { error: 'jamais_vu' }, 'a refusé la demande (jamais_vu)'],
    [401, {}, 'Votre session est terminée'],
    [403, {}, 'n\'a pas le droit'],
    [409, { error: 'month_already_closed' }, 'déjà clôturé'],
    [418, {}, 'a refusé la demande (418)'],
    [429, { error: 'rate_limit_exceeded' }, 'Trop de demandes'],
    [500, { error: 'boum', message: 'SELECT secret' }, 'Le serveur']
  ];
  for (const [status, body, text] of cases) {
    it(`devrait dire en français pourquoi la demande a échoué (${status} ${JSON.stringify(body)})`, () => {
      expect(shown(status, body)).toContain(text);
    });
  }

  it('devrait se taire quand l\'écran montre lui-même son erreur', () => {
    expect(shown(500, {}, true)).toBe('');
  });

  it('devrait reconnaître une panne de la page', () => {
    expect(apiErrorMessage(new TypeError('x is undefined'))).toContain('Rechargez-la');
  });
});
