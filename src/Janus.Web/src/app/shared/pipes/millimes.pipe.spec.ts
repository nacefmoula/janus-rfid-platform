import { MillimesPipe } from './millimes.pipe';

describe('MillimesPipe', () => {
  const show = (value: number | null | undefined) => new MillimesPipe().transform(value).replace(/\s/g, ' ');

  it('devrait écrire les millimes seulement quand il y en a', () => {
    expect(show(1500)).toBe('1,500 DT');
    expect(show(10_000)).toBe('10 DT');
    expect(show(1_234_005)).toBe('1 234,005 DT');
  });

  it('devrait écrire 0 DT sans montant', () => {
    expect(show(0)).toBe('0 DT');
    expect(show(null)).toBe('0 DT');
    expect(show(undefined)).toBe('0 DT');
  });
});
