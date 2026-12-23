import { formatChange, formatLongDay } from './format';

describe('Écriture des nombres et des jours', () => {
  it('devrait écrire un écart avec son signe, et sans signe quand il est nul', () => {
    expect(formatChange(110, 100)).toBe('+10,0\u00a0%');
    expect(formatChange(90, 100)).toBe('−10,0\u00a0%');
    expect(formatChange(100, 100)).toBe('0,0\u00a0%');
    expect(formatChange(9999, 10_000)).toBe('0,0\u00a0%');
    expect(formatChange(5, 0)).toBe('');
  });

  it('devrait écrire le premier du mois « 1er »', () => {
    expect(formatLongDay('2027-01-01')).toBe('Vendredi 1er janvier');
    expect(formatLongDay('2026-12-31')).toBe('Jeudi 31 décembre');
    expect(formatLongDay('2026-12-21')).toBe('Lundi 21 décembre');
  });
});
