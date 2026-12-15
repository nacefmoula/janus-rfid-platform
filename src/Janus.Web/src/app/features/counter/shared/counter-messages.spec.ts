import { HttpErrorResponse } from '@angular/common/http';
import { counterErrorMessage, isOutcomeUnknown, newCardUid, refusalMessage, writeLabel } from './counter-messages';

const error = (status: number, body: unknown = null) => new HttpErrorResponse({ status, error: body });

describe('messages du guichet', () => {
  it('devrait traduire les erreurs connues et garder le message du serveur sinon', () => {
    expect(counterErrorMessage(error(409, { error: 'simulator_full' }))).toContain('500 cartes');
    expect(counterErrorMessage(error(403))).toContain('session administrateur');
    expect(counterErrorMessage(error(429))).toContain('Trop de requêtes');
    expect(counterErrorMessage(error(400, { error: 'toString', message: 'Détail' }))).toBe('Détail');
    expect(counterErrorMessage(error(500))).toContain('HTTP 500');
  });

  it('devrait traduire les refus et les opérations, et citer un code inconnu', () => {
    expect(refusalMessage('CARD_EXPIRED')).toBe('La carte a expiré.');
    expect(refusalMessage('NOUVEAU')).toContain('(NOUVEAU)');
    expect(refusalMessage(null)).toContain('a refusé');
    expect(writeLabel('NEW_CARD_FEE')).toBe('Frais de nouvelle carte');
    expect(writeLabel('NOUVEAU')).toBe('NOUVEAU');
  });

  it('devrait distinguer une réponse perdue d\'un échec certain', () => {
    expect([error(0), error(500), error(504, 'proxy')].every(isOutcomeUnknown)).toBeTrue();
    expect([error(400), error(409), error(503, { error: 'platform_unreachable' }), error(502, { error: 'platform_refused' })].some(isOutcomeUnknown)).toBeFalse();
  });

  it('devrait produire des UID de 7 octets différents', () => {
    const uids = new Set(Array.from({ length: 50 }, newCardUid));
    expect(uids.size).toBe(50);
    expect([...uids].every(uid => /^04[0-9A-F]{12}$/.test(uid))).toBeTrue();
  });
});
