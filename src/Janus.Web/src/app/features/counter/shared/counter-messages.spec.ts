import { HttpErrorResponse } from '@angular/common/http';
import { cardNumber, counterErrorMessage, isOutcomeUnknown, newCardUid, refusalMessage, shortCardNumber, writeLabel } from './counter-messages';

const error = (status: number, body: unknown = null) => new HttpErrorResponse({ status, error: body });

describe('messages du guichet', () => {
  it('devrait traduire les erreurs connues, et jamais montrer le message technique du serveur', () => {
    expect(counterErrorMessage(error(409, { error: 'simulator_full' }))).toContain('500 cartes');
    expect(counterErrorMessage(error(403))).toContain('pas le droit');
    expect(counterErrorMessage(error(429))).toContain('Trop de demandes');
    expect(counterErrorMessage(error(400, { error: 'toString', message: 'Technical' }))).toBe('Le serveur a refusé la demande (toString).');
    expect(counterErrorMessage(error(500))).toContain('Le serveur a rencontré un problème');
  });

  it('devrait traduire les refus et les opérations, et citer un code inconnu', () => {
    expect(refusalMessage('CARD_EXPIRED')).toContain('n\'est plus valable');
    expect(refusalMessage('CARD_DECLARED_LOST')).toContain('carte de remplacement');
    expect(refusalMessage('CARD_BLOCKED')).toContain('bloquée par le responsable');
    expect(refusalMessage('CARD_BLOCKED')).toContain('il la déclare d\'abord ; vous pourrez ensuite la remplacer ici');
    expect(refusalMessage('NOUVEAU')).toContain('responsable : NOUVEAU');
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

  it('devrait écrire un numéro de carte facile à recopier', () => {
    expect(cardNumber('04E5D8EB8A8B7A')).toBe('04E5 D8EB 8A8B 7A');
    expect(cardNumber('04E5D8EB')).toBe('04E5 D8EB');
    expect(shortCardNumber('04E5D8EB8A8B7A')).toBe('… 8B7A');
  });
});
