import { formatMillimesInput, parseMillimes } from './millimes-input';
import { addDays, formatDay, isEndOfYear, isServiceDay } from './service-day';

describe('millimes-input', () => {
  const valid: [string, number][] = [
    ['0', 0], ['0,001', 1], ['3,5', 3500], ['3.500', 3500], ['1,005', 1005], ['4,35', 4350], ['0,07', 70], [' 12 ', 12000], ['1000', 1_000_000], ['1000,000', 1_000_000]
  ];
  for (const [text, millimes] of valid) {
    it(`devrait convertir « ${text} » en ${millimes} millimes`, () => expect(parseMillimes(text)).toBe(millimes));
  }

  for (const text of ['', '  ', 'abc', '-1', '+1', '1,2345', '1000,001', '1001', '1 000', '1e3', ',5', '5,', '1,2,3', '0x10', 'NaN']) {
    it(`devrait refuser « ${text} »`, () => expect(parseMillimes(text)).toBeNull());
  }

  it('devrait réécrire chaque montant dans un format qui se relit à l\'identique', () => {
    expect(formatMillimesInput(0)).toBe('0,000');
    expect(formatMillimesInput(70)).toBe('0,070');
    expect(formatMillimesInput(3500)).toBe('3,500');
    for (let millimes = 0; millimes <= 1_000_000; millimes += 997) {
      expect(parseMillimes(formatMillimesInput(millimes))).toBe(millimes);
    }
  });
});

describe('service-day', () => {
  it('devrait ajouter des jours sans dépendre du fuseau du navigateur', () => {
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01');
    expect(addDays('2028-02-28', 1)).toBe('2028-02-29');
    expect(addDays('2026-03-29', 1)).toBe('2026-03-30');
    expect(addDays('2026-10-25', 1)).toBe('2026-10-26');
  });

  it('devrait reconnaître une journée qui existe', () => {
    expect(isServiceDay('2026-12-15')).toBeTrue();
    for (const text of ['', null, undefined, '2026-02-30', '2026-13-01', '12026-01-01', '15/12/2026']) {
      expect(isServiceDay(text)).withContext(String(text)).toBeFalse();
    }
  });

  it('devrait écrire une journée au format français', () => expect(formatDay('2026-12-15')).toBe('15/12/2026'));

  it('devrait refuser une fin d\'année qui n\'existe pas chaque année', () => {
    expect(isEndOfYear('06-30')).toBeTrue();
    for (const text of ['02-29', '13-01', '30-06', '6-30', '']) expect(isEndOfYear(text)).withContext(text).toBeFalse();
  });
});
