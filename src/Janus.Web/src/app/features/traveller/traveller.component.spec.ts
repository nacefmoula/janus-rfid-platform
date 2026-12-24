import { TestBed } from '@angular/core/testing';
import { CARD } from '../../../testing/answers/back-office';
import { TODAY } from '../../../testing/answers/network';
import { LOST, MY_CARD, MY_CARDS, MY_NETWORK, TRAVELLER } from '../../../testing/answers/pocket';
import { Screen } from '../../../testing/screen';
import { TravellerCard } from '../../core/models/traveller.model';
import { remindersOf } from './reminders';

describe('Voyageur', () => {
  const open = (path = '/voyageur/carte', cards: object = MY_CARDS) => Screen.open('TRAVELLER', path, { ...TRAVELLER, 'GET /api/traveller/cards': cards });
  const withCard = (change: Partial<TravellerCard>) => ({ ...MY_CARDS, cards: [{ ...MY_CARD, ...change }] });

  it('devrait montrer la carte qui sert et les jours restants', async () => {
    const s = await open();
    expect(s.one('h1').textContent).toBe('Bonjour Sana');
    expect(s.one('#daysLeft').textContent).toBe('18');
    expect(s.texts('.contract small')).toEqual(['Jusqu\'au 08/01/2027', 'Fini depuis le 30/11/2026']);
    expect(s.text).toContain('Bloquée pour toujours');
    await s.press('#flipCard');
    expect(s.one('#flipCard').getAttribute('aria-pressed')).toBe('true');
  });

  it('devrait bloquer une carte perdue après confirmation, une seule fois', async () => {
    const s = await open();
    s.server.use({ 'POST /api/traveller/loss-declarations': null });
    await s.press('#lostCard');
    expect(s.server.asked('POST')).toEqual([]);
    s.server.use({ 'GET /api/traveller/cards': withCard({ state: 'STOLEN', declaredAt: `${TODAY}T09:00:00Z` }) });
    await s.answer({ reason: 'STOLEN' });
    expect(s.server.bodies('POST /api/traveller/loss-declarations')).toEqual([{ cardUid: CARD, reason: 'STOLEN', requestId: jasmine.any(String) }]);
    expect(s.text).toContain('Carte bloquée pour toujours.');
    expect(s.has('#lostCard') || s.has('#daysLeft')).toBeFalse();
  });

  it('devrait expliquer une carte arrêtée, une carte sans abonnement et un client sans carte', async () => {
    const s = await open('/voyageur/carte', withCard({ state: 'BLOCKED' }));
    expect(s.text).toContain('Votre carte est arrêtée.');
    const later = { ...MY_CARD.contracts[0], firstServiceDay: '2027-01-02', lastServiceDay: '2027-01-31' };
    TestBed.resetTestingModule();
    for (const [cards, text] of [
      [withCard({ contracts: [later] }), 'Commence le 02/01/2027'], [withCard({ contracts: [] }), 'Aucun abonnement en cours.'], [{ ...MY_CARDS, firstName: null, cards: [] }, 'Aucune carte n\'est à votre nom.']
    ] as const) {
      expect((await open('/voyageur/carte', cards)).text).toContain(text);
      TestBed.resetTestingModule();
    }
  });

  it('devrait dire pourquoi des trajets manquent après un accès refait', async () => {
    const s = await Screen.open('TRAVELLER', '/voyageur/trajets', { ...TRAVELLER, 'GET /api/traveller/trips': { asOf: '2026-12-23T09:00:00Z', since: '2026-12-22T08:00:00Z', trips: [] } });
    expect(s.text).toContain('a été refait le mardi 22 décembre');
  });

  it('devrait ranger les trajets par jour et montrer l\'arrêt dans la ville', async () => {
    const s = await open('/voyageur/trajets');
    expect(s.texts('h2')).toEqual(['Aujourd\'hui', 'Lundi 21 décembre']);
    expect(s.city.state.focus).toBe('4');
    await s.press('section:nth-of-type(2) button', 0);
    expect(s.city.state.focus).toBe('TGM');
  });

  it('devrait ouvrir une ligne et ses arrêts', async () => {
    const s = await open('/voyageur/lignes');
    expect(s.text).toContain('Prochain jour férié : Jour de l\'An');
    await s.press('ul > li > button', 1);
    expect(s.texts('ol button')).toEqual(['Tunis Marine', 'La Goulette', 'Sidi Bou Saïd', 'La Marsa']);
    await s.press('ol button', 2);
    expect(s.one('ol [aria-pressed=true]').textContent).toBe('Sidi Bou Saïd');
    await s.press('ul > li > button', 1);
    expect(s.has('ol')).toBeFalse();
  });

  it('devrait dire ce qui n\'a pas pu être lu, puis réessayer', async () => {
    for (const path of ['carte', 'trajets', 'lignes', 'rappels']) {
      TestBed.resetTestingModule();
      const s = await Screen.open('TRAVELLER', '/compte', TRAVELLER);
      for (const route of ['cards', 'trips', 'network']) s.server.refuse(`GET /api/traveller/${route}`, 503, 'service_busy');
      await s.go(`/voyageur/${path}`);
      expect(s.has('[role=alert]')).withContext(path).toBeTrue();
      s.server.use(TRAVELLER);
      await s.pressText('Réessayer');
      if (path === 'carte') expect(s.one('h1').textContent).toContain('Sana');
      if (path === 'rappels') expect(s.text).toContain('Jour férié dans 10 jours');
    }
  });

  describe('les rappels', () => {
    const today = (change: Partial<TravellerCard>) => remindersOf(withCard(change), null).map(reminder => reminder.key.split('-').at(-1));
    const until = (lastServiceDay: string, firstServiceDay = '2026-12-01') => [{ ...MY_CARD.contracts[0], firstServiceDay, lastServiceDay }];

    it('devraient rester vides quand tout va bien', () => {
      expect(today({})).toEqual([]);
      expect(remindersOf(null, null)).toEqual([]);
    });

    it('devraient prévenir avant chaque fin, au bon jour', () => {
      expect(today({ contracts: until('2027-01-04') })).toEqual(['ending']);
      expect(today({ contracts: until('2027-01-05') })).toEqual([]);
      expect(today({ contracts: [...until('2026-12-25'), ...until('2027-01-25', '2026-12-26')] })).toEqual([]);
      expect(today({ contracts: [] })).toEqual(['none']);
      expect(today({ profileLastServiceDay: '2027-02-20' })).toEqual(['profile']);
      expect(today({ profileLastServiceDay: '2027-02-21' })).toEqual([]);
      expect(today({ cardLastServiceDay: '2027-03-22' })).toEqual(['card']);
    });

    it('devraient parler d\'aujourd\'hui, de demain et d\'un tarif fini', () => {
      const title = (change: Partial<TravellerCard>) => remindersOf(withCard(change), null)[0].title;
      expect(title({ contracts: until(TODAY) })).toBe('Votre abonnement finit aujourd\'hui');
      expect(title({ contracts: until('2026-12-23') })).toBe('Votre abonnement finit demain');
      expect(title({ profileLastServiceDay: '2026-12-01' })).toBe('Votre tarif réduit est fini');
    });

    it('devraient mettre une carte bloquée avant tout le reste', () => {
      const cards = { ...MY_CARDS, cards: [{ ...MY_CARD, contracts: [] }, { ...LOST, replacedBy: null }, { ...MY_CARD, cardUid: 'AUTRE', state: 'BLOCKED' as const }] };
      expect(remindersOf(cards, MY_NETWORK).map(reminder => reminder.tone)).toEqual(['bad', 'bad', 'warn', 'ok']);
      expect(remindersOf(null, { ...MY_NETWORK, nextHoliday: { day: '2027-01-13', name: 'Loin' } })).toEqual([]);
    });
  });
});
