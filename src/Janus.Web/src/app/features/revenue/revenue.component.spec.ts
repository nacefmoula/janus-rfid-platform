import { CARDS, HOLDER, REVENUE } from '../../../testing/answers/back-office';
import { NETWORK } from '../../../testing/answers/network';
import { Screen } from '../../../testing/screen';

describe('Recette', () => {
  const open = () => Screen.open('MANAGER', '/exploitation/recette', { ...NETWORK, ...REVENUE, ...CARDS, 'GET holders/7': HOLDER });
  const listed = (s: Screen) => s.server.asked('GET sales?').at(-1);

  it('devrait donner le total signé, ce qui a été vendu et où', async () => {
    const s = await open();
    expect(s.one('.huge').textContent).toContain('125');
    expect(s.one('.under').textContent).toContain('3\u00a0ventes');
    expect(s.texts('.side .panel:first-child li')).toEqual(['Abonnement 2120 DT', 'Frais de nouvelle carte 15 DT']);
    expect(s.texts('.data-table tbody tr')[1]).toContain('À vérifier');
  });

  it('devrait filtrer les ventes par jour, guichet et type', async () => {
    const s = await open();
    await s.press('app-day-bars button', -1);
    expect(listed(s)).toBe('GET sales?from=2026-12-22&to=2026-12-22');
    expect(s.text).toContain('Ventes de cartes du mardi 22 décembre');
    await s.pressText('GUICHET-REPUBLIQUE');
    expect(listed(s)).toBe('GET sales?from=2026-12-22&to=2026-12-22&counter=GUICHET-REPUBLIQUE');
    await s.write('select[aria-label="Type de vente"]', 'SUBSCRIPTION');
    expect(listed(s)).toContain('type=SUBSCRIPTION');
    await s.pressText('GUICHET-REPUBLIQUE, retirer le filtre');
    await s.pressText('Voir toute la période');
    expect(listed(s)).toBe('GET sales?from=2026-11-23&to=2026-12-22&type=SUBSCRIPTION');
    s.server.use({ 'GET sales': { items: [], nextAfterId: null } });
    await s.pressText('Voir les ventes précédentes');
    expect(listed(s)).toContain('afterId=2');
  });

  it('devrait changer de période et relire la période juste avant', async () => {
    const s = await open();
    expect(s.server.asked('GET sales/summary').at(-1)).toBe('GET sales/summary?from=2026-10-24&to=2026-11-22&untilNow=true');
    expect(s.one('.under').textContent).toContain('à la même heure');
    s.server.use({ 'GET sales': { items: [], nextAfterId: null }, 'GET sales/summary': { from: '', to: '', totalCount: 0, totalAmountMillimes: 0, types: [], days: [], counters: [] } });
    await s.pressText('Hier');
    expect(s.server.asked('GET sales/summary').slice(-2)).toEqual(['GET sales/summary?from=2026-12-21&to=2026-12-21', 'GET sales/summary?from=2026-12-20&to=2026-12-20']);
    expect(s.text).toContain('Aucune vente sur cette période.');
    expect(s.text).toContain('Aucune vente ne correspond.');
    expect(s.has('app-day-bars')).toBeFalse();
  });

  it('devrait ouvrir la carte d\'une vente sans la mettre dans l\'adresse', async () => {
    const s = await open();
    await s.press('.data-table tbody .btn-link');
    expect(s.url).toBe('/exploitation/cartes');
    expect(s.one('.sheet').textContent).toContain('04AA BBCC DDEE FF');
  });

  it('devrait dire que la recette n\'a pas pu être lue', async () => {
    const s = await open();
    s.server.refuse('GET sales/summary', 503, 'service_busy').refuse('GET sales', 503, 'service_busy');
    await s.pressText('7 jours');
    expect(s.all('[role=alert]').length).toBe(2);
  });
});
