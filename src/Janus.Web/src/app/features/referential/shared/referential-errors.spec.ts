import { HttpErrorResponse } from '@angular/common/http';
import { isStaleVersion, referentialErrorMessage } from './referential-errors';

describe('referential-errors', () => {
  const failure = (status: number, error: unknown = null) => new HttpErrorResponse({ status, error });

  it('devrait donner la raison du refus dans les mots de l\'application', () => {
    expect(referentialErrorMessage(failure(409, { error: 'line_code_taken', message: 'English' }))).toContain('Ce numéro de ligne existe déjà');
    expect(referentialErrorMessage(failure(400, { error: 'toString', message: 'English' }))).toBe('Le serveur a refusé la demande (toString).');
  });

  it('devrait prévenir qu\'une publication sans réponse a peut-être été enregistrée', () => {
    expect(referentialErrorMessage(failure(0))).toContain('peut-être été enregistrée');
  });

  it('devrait reconnaître seulement un 409 stale_version', () => {
    expect(isStaleVersion(failure(409, { error: 'stale_version' }))).toBeTrue();
    expect(isStaleVersion(failure(409, { error: 'line_code_taken' }))).toBeFalse();
    expect(isStaleVersion(failure(400, { error: 'stale_version' }))).toBeFalse();
  });
});
