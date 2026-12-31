import { LINES, NETWORK } from '../../../testing/answers/network';
import { LIVE, LIVE_WITH_SCANS, RIDERSHIP } from '../../../testing/answers/ridership';
import { Screen } from '../../../testing/screen';

describe('En direct', () => {
  const open = (path = '/exploitation/direct') => Screen.open('MANAGER', path, { ...NETWORK, ...RIDERSHIP, 'GET lines/20B/versions': LINES.slice(-1) });

  it('devrait compter les passages du jour, par ligne, et les comparer à la semaine dernière', async () => {
    const s = await open();
    expect(s.one('.total .big').textContent).toBe('200');
    expect(s.one('.total').textContent).toContain('+25,0');
    expect(s.texts('.lines button')).toEqual(['4Kheireddine112', 'TGMLa Marsa66', '20BAouina22']);
    expect(s.texts('.fact')[0]).toContain('10');
    expect(s.texts('.fact')[1]).toContain('4');
  });

  it('devrait poser chaque borne à l\'arrêt de son dernier passage, l\'une derrière l\'autre au même arrêt', async () => {
    const s = await open();
    expect(s.city.fleet.map(vehicle => [vehicle.id, vehicle.at])).toEqual([['METRO-4-01', 1400], ['METRO-4-02', 1455], ['TGM-01', 2100], ['BUS-20B-01', 0]]);
    expect(s.city.state.hour).toBe(17.5);
  });

  it('devrait suivre une borne depuis la ville, montrer ses arrêts voisins, puis revenir au réseau', async () => {
    const s = await open();
    s.city.onClick!(1, 1);
    await s.settle();
    expect(s.one('.followed').textContent).toContain('METRO-4-01');
    expect(s.texts('.stops li')).toEqual(['Place de Barcelone', 'République', 'Bardo', 'Kheireddine']);
    expect(s.one('.stops .here').textContent).toBe('Bardo');
    expect(s.city.flights.at(-1)).toEqual(jasmine.objectContaining({ x: 1400, y: 0, d: 900 }));
    await s.pressText('Tout le réseau');
    expect(s.has('.followed')).toBeFalse();
  });

  it('devrait ouvrir directement la borne demandée dans l\'adresse', async () => {
    const s = await open('/exploitation/direct?borne=TGM-01');
    expect(s.one('.followed dl').textContent).toContain('60');
  });

  it('devrait ne garder qu\'un mode de transport, puis qu\'une ligne', async () => {
    const s = await open();
    await s.pressText('Bus');
    expect(s.texts('.lines b')).toEqual(['22']);
    expect(s.city.state.hidden).toEqual(['4', 'TGM']);
    expect(s.city.fleet.map(vehicle => vehicle.id)).toEqual(['BUS-20B-01']);
    await s.press('.lines button');
    expect(s.city.state.focus).toBe('20B');
    await s.pressText('Ouvrir la ligne 20B');
    expect(s.url).toBe('/exploitation/lignes?ligne=20B');
  });

  it('devrait lire une heure de la journée', async () => {
    const s = await open();
    s.one('.ribbon').querySelectorAll('button')[2].dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await s.settle();
    expect(s.one('.total').textContent).toContain('passages de 7 h à 8 h');
    expect(s.one('.total .big').textContent).toBe('95');
  });

  it('devrait montrer l\'affluence en relief à la place des véhicules', async () => {
    const s = await open();
    await s.pressText('Affluence');
    expect([s.city.state.curtain, s.city.state.vehicles]).toEqual([true, false]);
    const flow = s.city.state.flow!;
    expect(flow('4', 0, 12)).toBeGreaterThan(flow('4', 1, 12));
    expect(flow('4', 3, 12)).toBe(0);
    await s.pressText('Véhicules');
    expect(s.city.state.flow).toBeNull();
  });

  it('devrait lister les derniers passages et dire pourquoi une carte est refusée', async () => {
    const s = await open();
    await s.pressText('Derniers passages');
    expect(s.texts('.recent li')[0]).toContain('La Goulette');
    expect(s.texts('.recent .bad').length).toBe(1);
    expect(s.text).not.toContain('SUBSCRIPTION_');
    await s.press('.recent button', 1);
    expect(s.one('.followed').textContent).toContain('METRO-4-01');
  });

  it('devrait compter les autocollants scannés, sans dessiner leur bus ni inventer leur arrêt', async () => {
    const s = await Screen.open('MANAGER', '/exploitation/direct', { ...NETWORK, ...RIDERSHIP, 'GET passages/live': LIVE_WITH_SCANS });
    expect(s.one('.total .big').textContent).toBe('250');
    // 200 cartes contre 160 : les cinquante scans, tout nouveaux, ne sont pas une hausse.
    expect(s.one('.total').textContent).toContain('+25,0\u00a0% aux bornes');
    expect(s.texts('.lines button').at(-1)).toBe('?Bus sans ligne4');
    expect(s.texts('.fact')[0]).toContain('5,0');
    expect(s.texts('.fact')[2]).toBe('Autocollants scannés503 bus');
    expect(s.city.fleet.length).toBe(4);
    await s.pressText('Bus');
    expect(s.one('.total .big').textContent).toBe('72');
    await s.pressText('Tout');
    await s.pressText('Affluence');
    expect(s.one('.side .notice').textContent).toContain('ne connaît pas son arrêt');
    await s.pressText('Derniers passages');
    expect(s.texts('.recent li').length).toBe(3);
    expect(s.texts('.recent li')[0]).toContain('BUS-20B-Q1');
    expect(s.texts('.recent li')[0]).toContain('titre numérique');
    expect(s.texts('.recent li')[0]).toContain('Scanné');
    await s.press('.recent button');
    expect(s.city.state.focus).toBe('20B');
    expect(s.has('.followed')).toBeFalse();
  });

  it("devrait montrer un titre QR lu par une borne, sans rien dire de son voyageur", async () => {
    const reading = { ...LIVE.recent[1], id: 9, reason: 'ALREADY_USED', accepted: false, productCode: null, cardEnd: null, source: 'READER' as const };
    const s = await Screen.open('MANAGER', '/exploitation/direct', { ...NETWORK, ...RIDERSHIP, 'GET passages/live': { ...LIVE, recent: [reading, ...LIVE.recent] } });
    await s.pressText('Derniers passages');
    expect(s.texts('.recent li')[0]).toContain('titre QR');
    expect(s.texts('.recent li')[0]).toContain('Déjà validé dans ce bus');
    await s.press('.recent button');
    expect(s.one('.followed').textContent).toContain('METRO-4-01');
  });

  it('devrait garder l\'écran et prévenir quand le serveur ne répond plus', async () => {
    const s = await open('/compte');
    s.server.refuse('GET passages/live', 503, 'service_busy').refuse('GET lines', 503, 'service_busy');
    await s.go('/exploitation/direct');
    expect(s.text).toContain('Les lignes n\'ont pas pu être lues.');
    expect(s.one('.notice').textContent).toContain('Nouvel essai');
  });
});
