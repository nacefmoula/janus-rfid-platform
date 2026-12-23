import { ANOMALIES, CARDS, HOLDER } from '../../../testing/answers/back-office';
import { NETWORK } from '../../../testing/answers/network';
import { Screen } from '../../../testing/screen';
import { anomalyText } from '../../core/utils/anomaly-texts';

describe('Anomalies', () => {
  const open = () => Screen.open('MANAGER', '/exploitation/anomalies', { ...NETWORK, ...ANOMALIES, ...CARDS, 'GET holders/7': HOLDER });

  it('devrait ranger les anomalies par ce qu\'il y a à faire, une fiche par type', async () => {
    const s = await open();
    expect(s.one('.page-head .status').textContent).toContain('2 à faire');
    expect(s.texts('.groups > li .status')).toEqual(['À faire', 'À surveiller']);
    expect(s.texts('.groups > li:first-child .cases li').length).toBe(2);
    expect(s.one('.groups h2').textContent).toBe(anomalyText('SALE_PROOF_MISSING').what);
    await s.pressText('Voir les anomalies précédentes');
    expect(s.all('.groups > li').length).toBe(3);
  });

  it('devrait lire aussi celles des bornes, et ouvrir la carte en cause', async () => {
    const s = await open();
    await s.pressText('Bornes');
    expect(s.texts('.cases li')).toEqual([jasmine.stringContaining('METRO-4-01')]);
    await s.press('.cases button');
    expect(s.url).toBe('/exploitation/cartes');
  });

  it('devrait distinguer une liste vide d\'une lecture ratée', async () => {
    const s = await open();
    s.server.use({ 'GET /api/edge-anomalies': { items: [], nextAfterId: null } });
    await s.pressText('Bornes');
    expect(s.text).toContain('Aucune borne ne pose problème.');
    s.server.refuse('GET sale-anomalies', 503, 'service_busy');
    await s.pressText('Ventes');
    expect(s.has('[role=alert]')).toBeTrue();
    expect(s.text).not.toContain('Aucune vente ne pose problème.');
  });

  it('devrait montrer aussi une anomalie que cet écran ne connaît pas', () => {
    expect(anomalyText('NOUVELLE')).toEqual({ level: 'do', what: jasmine.stringContaining('NOUVELLE'), todo: jasmine.stringContaining('support') });
    expect(anomalyText('toString').level).toBe('do');
  });
});
