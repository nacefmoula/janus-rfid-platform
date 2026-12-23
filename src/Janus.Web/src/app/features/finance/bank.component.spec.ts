import { FINANCE, RECONCILIATION } from '../../../testing/answers/finance';
import { Screen } from '../../../testing/screen';
import { decodeStatement, readStatement } from './bank-statement';

const TODAY = '2026-12-31';

describe('Banque', () => {
  const open = (role: 'ACCOUNTANT' | 'MANAGER' = 'ACCOUNTANT') => Screen.open(role, '/finance/banque', FINANCE);
  const states = (s: Screen) => s.all('.threads li').map(row => Array.from(row.querySelectorAll('i'), thread => thread.className));
  const give = async (s: Screen, content: string) => {
    const files = new DataTransfer();
    files.items.add(new File([content], 'releve.csv'));
    const input = s.one<HTMLInputElement>('#statementFile');
    input.files = files.files;
    input.dispatchEvent(new Event('change'));
    // La lecture d'un fichier ne passe pas par les réponses simulées : elle prend le temps du disque.
    await s.settle(10);
  };

  it('devrait suivre chaque journée des ventes à la banque', async () => {
    const s = await open();
    expect(states(s)).toEqual([['whole', 'whole'], ['mended', 'mended'], ['cut', 'cut'], ['cut', 'none'], ['none', 'none']]);
    expect(s.one('.threads li:nth-child(3) .visually-hidden').textContent).toContain('2 caisse(s) à vérifier');
    expect(s.one('.knots h2').textContent).toBe('4 fils à renouer');
  });

  it('devrait rapprocher en un geste un montant exact', async () => {
    const s = await open();
    s.server.use({ 'POST accounting/bank-matches': null });
    await s.press('.knots li button', 0);
    expect(s.server.bodies('POST accounting/bank-matches')).toEqual([{ kind: 'CARDS', cardDay: '2026-12-16', bankLineId: 2 }]);
  });

  it('devrait rapprocher ensemble tous les montants exacts', async () => {
    const s = await open();
    s.server.use({
      'POST accounting/bank-matches': null, 'GET accounting/months/2026-11/reconciliation': {
        ...RECONCILIATION, expected: RECONCILIATION.expected.map((settlement, index) => ({ ...settlement, suggestedBankLineId: [2, 4][index] }))
      }
    });
    await s.press('app-month-picker button');
    await s.press('#matchCertain');
    expect(s.server.bodies('POST accounting/bank-matches').length).toBe(2);
    expect(s.toasts.length).toBe(1);
    s.server.refuse('POST accounting/bank-matches', 409, 'bank_line_already_matched');
    await s.press('#matchCertain');
    expect(s.has('.page > .notice')).toBeTrue();
  });

  it('devrait demander une explication quand le montant diffère, et pour une opération inconnue', async () => {
    const s = await open();
    s.server.use({ 'POST accounting/bank-matches': null });
    await s.press('.knots li button', 1);
    expect(s.all('app-ask [name=line] option').length).toBe(2);
    await s.answer({ line: '4', note: 'Un billet refusé' });
    await s.press('.knots li button', 2);
    await s.answer({ note: 'Frais du mois' });
    expect(s.server.bodies('POST accounting/bank-matches')).toEqual([
      { kind: 'DEPOSIT', depositId: 5, bankLineId: 4, note: 'Un billet refusé' }, { bankLineId: 3, kind: 'OTHER', note: 'Frais du mois' }
    ]);
  });

  it('devrait montrer le relevé et défaire un rapprochement avec un motif', async () => {
    const s = await open();
    await s.press('#toggleStatement');
    expect(s.texts('.statement tbody tr')[0]).toContain('Une remise en banque −2 DTBillet refusé');
    expect(s.texts('.statement tbody tr')[4]).toContain('Les cartes du 14/12/2026');
    s.server.use({ 'POST accounting/bank-matches/9/cancellation': null });
    await s.press('.statement tbody button');
    await s.answer({ reason: 'Mauvaise ligne' });
    expect(s.server.bodies('POST accounting/bank-matches/9/cancellation')).toEqual([{ reason: 'Mauvaise ligne' }]);
    expect(s.server.asked('GET accounting/bank-lines').length).toBe(2);
  });

  it('devrait importer un relevé lisible et refuser les autres', async () => {
    const s = await open();
    await give(s, '');
    expect(s.one('.page > .notice').textContent).toContain('Ce fichier ne contient aucune ligne.');
    await give(s, 'Jour;Libellé;Référence;Montant\n17/12/2026;VERSEMENT;REF-1;cent');
    expect(s.one('.page > .notice').textContent).toContain('Ligne 2 illisible');
    s.server.use({ 'POST accounting/bank-lines': { added: 1, alreadyKnown: 1 } });
    await give(s, 'Jour;Libellé;Référence;Montant\r\n17/12/2026;"VERSEMENT ""A""";REF-1;1 234,500\r\n2026-12-18;FRAIS;REF-2;-12');
    await s.answer();
    expect(s.server.bodies('POST accounting/bank-lines')).toEqual([{
      lines: [
        { day: '2026-12-17', label: 'VERSEMENT "A"', reference: 'REF-1', amountMillimes: 1_234_500 }, { day: '2026-12-18', label: 'FRAIS', reference: 'REF-2', amountMillimes: -12_000 }
      ]
    }]);
    expect(s.toasts[0]).toContain('1\u00a0ligne ajoutée');
  });

  it('devrait laisser le responsable lire seulement, et dire une lecture ratée', async () => {
    const s = await open('MANAGER');
    expect(s.has('.knots button') || s.has('#statementFile')).toBeFalse();
    s.server.refuse('GET accounting/months/2026-11/reconciliation', 503, 'service_busy');
    await s.press('app-month-picker button');
    expect(s.one('.page > .notice').textContent).toContain('Relire');
  });

  it('devrait lire les tabulations et refuser un jour qui n\'existe pas ou un montant nul', () => {
    expect(readStatement('2026-12-01\tA\tB\t5', TODAY).lines.length).toBe(1);
    expect(readStatement('31/02/2026;A;B;5', TODAY).unreadable).toBe(1);
    expect(readStatement('01/12/2026;A;B;5\n2026-02-31;A;B;5', TODAY).unreadable).toBe(2);
    expect(readStatement('01/12/2026;A;B;0', TODAY).unreadable).toBe(1);
    expect(readStatement('01/12/2026;A;B', TODAY).unreadable).toBe(1);
  });

  it("devrait dire quelle ligne est datée d'un jour à venir, sans rien envoyer", async () => {
    const s = await open();
    await give(s, '01/12/2026;VERSEMENT;R1;5\n31/12/2099;VERSEMENT;R2;5');
    expect(s.one('.page > .notice').textContent).toContain('Ligne 2 : le jour est dans le futur');
    expect(s.server.bodies('POST accounting/bank-lines')).toEqual([]);
  });

  it('devrait garder les accents, quel que soit le codage du fichier', () => {
    const bytes = (...values: number[]) => new Uint8Array(values).buffer;
    expect(decodeStatement(new TextEncoder().encode('RÉGIE').buffer as ArrayBuffer)).toBe('RÉGIE');
    expect(decodeStatement(bytes(0x52, 0xc9, 0x47, 0x49, 0x45))).toBe('RÉGIE');
    expect(decodeStatement(bytes(0xff, 0xfe, 0xc9, 0x00))).toBe('É');
    expect(decodeStatement(bytes(0xfe, 0xff, 0x00, 0xc9))).toBe('É');
    expect(decodeStatement(bytes())).toBe('');
  });
});
