import { CounterCatalog, Holder } from '../../../core/models/counter.model';
import { Product } from '../../../core/models/referential.model';
import { usualPayments } from '../steps/payment-step.component';
import { coverage, fullName, longDay } from './labels';

describe('textes du guichet', () => {
  const lines = [{ lineCode: '3', name: 'Bab Jdid', sections: [{ code: 'S1' }, { code: 'S2' }] }];
  const catalog = { lines } as unknown as CounterCatalog;
  const product = (change: object) => ({ variant: 'ALL_DAYS', wholeNetwork: false, lines: [], ...change }) as unknown as Product;

  it('devrait dire où et quand un abonnement est valable', () => {
    expect(coverage(product({ wholeNetwork: true }), catalog)).toBe('Toutes les lignes');
    expect(coverage(product({ lines: [{ lineCode: '3', sectionCodes: ['S1', 'S2'] }, { lineCode: '9', sectionCodes: ['S1'] }] }), catalog)).toBe('Bab Jdid, Ligne 9');
    expect(coverage(product({ variant: 'SUNDAYS_AND_HOLIDAYS', lines: [{ lineCode: '3', sectionCodes: ['S1'] }] }), catalog))
      .toBe('Bab Jdid (une partie de la ligne). Dimanches et jours fériés seulement');
  });

  it('devrait écrire la journée en toutes lettres, sans le fuseau du navigateur', () => {
    expect(longDay('2026-12-21')).toBe('lundi 21 décembre 2026');
    expect(longDay('2027-01-01')).toBe('vendredi 1 janvier 2027');
  });

  it('ne devrait jamais afficher un nom effacé', () => {
    expect(fullName({ erased: false, firstName: 'Amel', lastName: 'Trabelsi' } as Holder)).toBe('Amel Trabelsi');
    expect(fullName({ erased: true, firstName: null, lastName: null } as Holder)).toBe('Client effacé');
  });

  it('devrait proposer le compte exact, puis l\'arrondi à chaque billet', () => {
    expect(usualPayments(12_500)).toEqual([12_500, 15_000, 20_000, 50_000]);
    expect(usualPayments(20_000)).toEqual([20_000, 50_000]);
    expect(usualPayments(600_000)).toEqual([600_000]);
  });
});
