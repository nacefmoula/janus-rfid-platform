import { FINANCE, TILLS } from '../../../testing/answers/finance';
import { Screen } from '../../../testing/screen';

describe('Caisses', () => {
  const open = (role: 'ACCOUNTANT' | 'MANAGER' = 'ACCOUNTANT') => Screen.open(role, '/finance/caisses', FINANCE);
  const values = (s: Screen) => s.texts('.three dd');

  it('devrait ouvrir la journée à vérifier, sur la caisse qui a un écart', async () => {
    const s = await open();
    expect(s.texts('.days button[aria-pressed=true]')).toEqual(['16']);
    expect(s.one('.days p').textContent).toBe('2 caisses à vérifier');
    expect(s.one('.count h2').textContent).toBe('Place de Barcelone');
    expect(values(s)).toEqual(['370 DT', '365 DT', '−5 DT']);
    expect(s.texts('app-cash-pieces .filled strong')).toEqual(['7', '1', '1']);
  });

  it('devrait demander d\'où vient l\'écart avant de valider, puis ouvrir la caisse suivante', async () => {
    const s = await open();
    await s.press('#validateTill');
    expect(s.one('.count [role=alert]').textContent).toContain('d\'où vient l\'écart');
    await s.write('#reviewNote', ' Pièce tombée ');
    s.server.use({ 'POST accounting/tills/2/review': null, 'GET accounting/tills': { ...TILLS, items: TILLS.items.map(till => (till.closing.id === 2 ? { ...till, review: TILLS.items[0].review } : till)) } });
    await s.press('#validateTill');
    expect(s.server.bodies('POST accounting/tills/2/review')).toEqual([{ recountedCashMillimes: null, note: 'Pièce tombée' }]);
    expect(s.one('.count h2').textContent).toBe('République');
  });

  it('devrait recompter les billets et envoyer le nouveau total', async () => {
    const s = await open();
    await s.press('#recount');
    await s.press('[aria-label="Un de plus, 5 DT"], [aria-label="Un de plus, 5\u00a0DT"]');
    expect(values(s)).toEqual(['370 DT', '370 DT', 'Juste']);
    s.server.refuse('POST accounting/tills/2/review', 409, 'till_already_reviewed');
    await s.press('#validateTill');
    expect(s.server.bodies('POST accounting/tills/2/review')).toEqual([{ recountedCashMillimes: 370_000, note: null }]);
    expect(s.has('.count [role=alert]')).toBeTrue();
  });

  it('devrait préparer la remise des caisses validées, sans les fonds de caisse', async () => {
    const s = await open();
    s.server.use({ 'POST accounting/deposits': null });
    await s.press('#deposit');
    expect(s.one('app-ask').textContent).toContain('1\u00a0caisse, 270\u00a0DT en espèces');
    await s.answer({ reference: 'REM-9' });
    expect(s.server.bodies('POST accounting/deposits')).toEqual([{ requestId: jasmine.any(String), reference: 'REM-9', day: '2026-12-22', closingIds: [4] }]);
  });

  it('devrait montrer une caisse validée et un guichet pas encore clôturé', async () => {
    const s = await open();
    await s.pressText('15', '.days button');
    expect(s.one('.count .notice').textContent).toContain('Validée le');
    expect(s.has('#validateTill')).toBeFalse();
    await s.pressText('22', '.days button');
    expect(s.one('.count').textContent).toContain('95\u00a0DT vendus et pas encore comptés');
  });

  it('devrait laisser le responsable lire seulement', async () => {
    const s = await open('MANAGER');
    expect(s.has('#validateTill') || s.has('#deposit') || s.has('#recount')).toBeFalse();
    s.server.refuse('GET accounting/tills', 503, 'service_busy');
    await s.press('app-month-picker button');
    expect(s.one('.page > .notice').textContent).toContain('Réessayer');
    s.server.use({ 'GET accounting/tills': { items: [], notClosed: [] } });
    await s.pressText('Réessayer');
    expect(s.text).toContain('Aucune caisse ce mois.');
  });
});
