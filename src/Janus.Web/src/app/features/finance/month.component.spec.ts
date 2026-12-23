import { FINANCE, MONTH, MONTHS } from '../../../testing/answers/finance';
import { Screen } from '../../../testing/screen';
import { monthPlan, dinarStory, nextMonth, readableLinks } from './month-flow';
import { FlowPlan, alongRibbon, drawFlow, gather } from './money-flow';

describe('Le mois', () => {
  const open = (role: 'ACCOUNTANT' | 'MANAGER' = 'ACCOUNTANT') => Screen.open(role, '/finance/mois', FINANCE);

  it('devrait donner ce qui est encaissé, gagné et encore dû, puis dessiner l\'argent', async () => {
    const s = await open();
    expect(s.one('h1').textContent).toBe('Décembre 2026');
    expect(s.texts('.keys b')).toEqual(['1 070 DT', '640 DT', '360 DT', '−5 DT']);
    expect(s.one('.keys .main small').textContent).toContain('dont 2');
    expect(s.texts('.node span')).toEqual(['République', 'Place de Barcelone', 'Frais de nouvelle carte', 'Réseau 30 jours', 'Gagné en décembre', 'Janvier 2027', 'Les mois suivants', 'TVA à reverser']);
    expect(s.city.state.flow!('4', 1, 0)).toBe(3600);
    expect(s.city.state.flow!('TGM', 0, 0)).toBe(0);
  });

  it('devrait suivre un dinar, puis dire où est l\'argent', async () => {
    const s = await open();
    await s.press('#followDinar');
    expect(s.one('app-money-flow .said').textContent).toContain('Un dinar payé au guichet République, au mois de décembre.');
    expect(s.one('app-money-flow .said').textContent).toContain('millimes : TVA à reverser');
    await s.press('#followDinar');
    expect(s.one('app-money-flow .said').textContent).toContain('Place de Barcelone');
    await s.pressText('Où est l\'argent');
    expect(s.one('app-money-flow .said').textContent).toBe('Du guichet où il est payé au compte en banque.');
    expect(s.texts('.node span').slice(-3)).toEqual(['Sur le compte en banque', 'En route vers la banque', 'Encore en caisse']);
    s.one('app-money-flow path').dispatchEvent(new PointerEvent('pointerenter'));
    await s.settle();
    expect(s.one('app-money-flow .said').textContent).toContain(' : ');
  });

  it('devrait dire ce qui manque avant de fermer le mois', async () => {
    const s = await open();
    expect(s.texts('.closing li')).toEqual([
      'Le mois n\'est pas terminé.', '1 caisse est encore ouverte au guichet. Voir', '2 caisses attendent votre vérification. Voir'
    ]);
    expect(s.has('#closeMonth')).toBeFalse();
    await s.press('.closing a');
    expect(s.url).toBe('/finance/caisses');
  });

  it('devrait fermer un mois prêt, après confirmation', async () => {
    const s = await open();
    s.server.use({ 'GET accounting/months/2026-12': { ...MONTH, blockers: [] }, 'POST accounting/months/2026-12/closing': MONTHS[1] });
    await s.write('app-month-picker select', '2026-11');
    expect(s.one('.closing').textContent).toContain('240 écritures figées');
    expect(s.one('app-month-picker .status').textContent).toBe('Mois fermé');
    await s.press('app-month-picker button', 1);
    await s.press('#closeMonth');
    expect(s.server.asked('POST accounting')).toEqual([]);
    await s.answer();
    expect(s.server.asked('POST accounting')).toEqual(['POST accounting/months/2026-12/closing']);
    expect(s.server.asked('GET accounting/months').filter(key => key === 'GET accounting/months').length).toBe(2);
  });

  it('devrait laisser le responsable lire sans fermer', async () => {
    const s = await open('MANAGER');
    s.server.use({ 'GET accounting/months/2026-11': { ...MONTH, blockers: [] } });
    await s.press('app-month-picker button', 0);
    expect(s.text).toContain('Tout est prêt');
    expect(s.has('#closeMonth')).toBeFalse();
  });

  it('devrait dire qu\'un mois ou la liste des mois n\'a pas pu être lu', async () => {
    const s = await Screen.open('ACCOUNTANT', '/compte', FINANCE);
    s.server.refuse('GET accounting/months', 503, 'service_busy');
    await s.go('/finance/mois');
    s.server.use({ 'GET accounting/months': { items: MONTHS } }).refuse('GET accounting/months/2026-12', 503, 'service_busy');
    await s.pressText('Réessayer');
    expect(s.one('.page > .notice').textContent).toContain('Réessayer');
    s.server.use(FINANCE);
    await s.pressText('Réessayer');
    expect(s.has('.page > .notice')).toBeFalse();
  });
});

describe('le dessin de l\'argent', () => {
  const total = (plan: FlowPlan, column: number) => plan.columns[column].reduce((sum, node) => sum + node.value, 0);
  const across = (plan: FlowPlan, step: number) => plan.links[step].reduce((sum, link) => sum + link.value, 0);

  it('devrait garder le total d\'une colonne à l\'autre dans les deux lectures', () => {
    for (const view of ['months', 'places'] as const) {
      const plan = monthPlan(MONTH, view);
      for (const value of [total(plan, 0), total(plan, 1), total(plan, 2), across(plan, 0), across(plan, 1)]) expect(value).toBeCloseTo(1_070_000, 3);
      expect(readableLinks(plan)[0]).toMatch(/ : .+\sDT$/);
    }
  });

  it('devrait réunir les petits points et garder chaque ruban dans son bloc', () => {
    const flows = Array.from({ length: 30 }, (_, index) => ({ ...MONTH.flows[0], counterCode: `G-${index}`, productCode: `P-${index % 9}`, productName: `Produit ${index % 9}` }));
    const plan = monthPlan({ ...MONTH, flows, counters: [] }, 'months');
    expect([plan.columns[0].length, plan.columns[1].length]).toEqual([8, 6]);
    for (const [width, height] of [[1200, 500], [360, 420]]) {
      const { nodes, ribbons } = drawFlow(plan, width, height, String);
      expect(nodes.every(node => node.y >= 0 && node.y + node.height <= height + 1 && node.x + node.width <= width + 1)).toBeTrue();
      expect(ribbons.flat().every(({ start, end }) => start[0] < end[0])).toBeTrue();
      expect(alongRibbon(ribbons[0][0], 0)).toEqual([...ribbons[0][0].start]);
      expect(alongRibbon(ribbons[0][0], 1)).toEqual([...ribbons[0][0].end]);
    }
  });

  it('devrait rester vide sans vente, sans place ou sans dinar à suivre', () => {
    const empty = monthPlan({ ...MONTH, flows: [] }, 'months');
    expect(drawFlow(empty, 800, 400, String)).toEqual({ nodes: [], ribbons: [] });
    expect(drawFlow(monthPlan(MONTH, 'months'), 0, 0, String).nodes).toEqual([]);
    expect(dinarStory(empty, 0, 'months', '2026-12')).toBeNull();
    expect(gather([1, 2, 3], String, Number, 2, 'reste')(1)).toBe('reste');
    expect([nextMonth('2026-12'), nextMonth('2027-01')]).toEqual(['2027-01', '2027-02']);
  });
});
