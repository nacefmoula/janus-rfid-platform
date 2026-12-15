import { HttpErrorResponse } from '@angular/common/http';
import { isStaleVersion, referentialErrorMessage } from './referential-errors';

describe('referential-errors', () => {
  const failure = (status: number, error: unknown = null) => new HttpErrorResponse({ status, error });

  it('devrait traduire un code connu', () => {
    expect(referentialErrorMessage(failure(409, { error: 'line_code_taken', message: 'English' }))).toContain('code de ligne est déjà utilisé');
    expect(referentialErrorMessage(failure(503, { error: 'database_busy' }))).toContain('verrouillé');
  });

  it('devrait garder le message du serveur pour un code inconnu, même hérité d\'Object', () => {
    expect(referentialErrorMessage(failure(400, { error: 'new_code', message: 'Server text' }))).toBe('Server text');
    expect(referentialErrorMessage(failure(400, { error: 'toString', message: 'Server text' }))).toBe('Server text');
    expect(referentialErrorMessage(failure(500))).toContain('HTTP 500');
  });

  it('devrait prévenir qu\'une publication sans réponse a peut-être été enregistrée', () => {
    expect(referentialErrorMessage(failure(0))).toContain('peut-être été enregistrée');
  });

  it('devrait expliquer une session refusée et un quota dépassé', () => {
    expect(referentialErrorMessage(failure(401))).toContain('session administrateur');
    expect(referentialErrorMessage(failure(403))).toContain('session administrateur');
    expect(referentialErrorMessage(failure(429))).toContain('Trop de requêtes');
  });

  it('devrait reconnaître seulement un 409 stale_version', () => {
    expect(isStaleVersion(failure(409, { error: 'stale_version' }))).toBeTrue();
    expect(isStaleVersion(failure(409, { error: 'line_code_taken' }))).toBeFalse();
    expect(isStaleVersion(failure(400, { error: 'stale_version' }))).toBeFalse();
  });
});
