import { SHOP } from '../../../testing/answers/online';
import { MY_CARDS, TRAVELLER } from '../../../testing/answers/pocket';
import { Screen } from '../../../testing/screen';
import { sessionOf } from '../../../testing/session';

describe('Inscription en ligne', () => {
  const DOOR = { 'GET /api/session/demo-accounts': [] };
  const PASSWORD = 'trois petits bus jaunes';
  const fill = async (s: Screen, password = PASSWORD) => {
    for (const [id, value] of [['firstName', ' Sana '], ['lastName', 'Trabelsi'], ['birthDate', '2004-05-06'], ['password', password]]) await s.write(`#${id}`, value);
  };

  it("devrait proposer l'inscription à la connexion seulement quand la vente est ouverte", async () => {
    const s = await Screen.open(null, '/connexion', { ...DOOR, 'GET /api/online/catalog': SHOP });
    await s.press('#goSignUp');
    expect(s.url).toBe('/inscription');
    expect(s.text).toContain('Réseau de démonstration');
  });

  it('devrait donner un identifiant à noter, puis ouvrir le choix de l\'abonnement', async () => {
    const s = await Screen.open(null, '/inscription', { ...TRAVELLER, 'GET /api/traveller/cards': MY_CARDS, 'GET /api/online/catalog': SHOP, 'POST /api/online/accounts': { login: 'v-7k2mq9' }, 'GET /api/traveller/application': null, 'GET /api/traveller/passes': [] });
    await s.press('#signUp');
    expect(s.text).toContain('Remplissez chaque champ.');
    await fill(s, 'court');
    await s.press('#signUp');
    expect(s.text).toContain('15 caractères au moins');
    expect(s.server.asked('POST')).toEqual([]);
    await fill(s);
    await s.press('#signUp');
    expect(s.server.bodies('POST /api/online/accounts')).toEqual([{ requestId: jasmine.any(String), firstName: 'Sana', lastName: 'Trabelsi', birthDate: '2004-05-06', password: PASSWORD }]);
    expect(s.one('#newLogin').textContent).toBe('v-7k2mq9');
    s.server.use({ 'POST /api/session': sessionOf('TRAVELLER'), 'GET /api/session': sessionOf('TRAVELLER') });
    await s.press('#startApplication');
    expect(s.server.bodies('POST /api/session')).toEqual([jasmine.objectContaining({ login: 'v-7k2mq9', password: PASSWORD })]);
    expect(s.url).toBe('/voyageur/abonnement');
  });

  it('devrait dire que la vente est fermée, et montrer un refus du serveur', async () => {
    const closed = await Screen.open(null, '/inscription', DOOR);
    expect(closed.text).toContain("La vente en ligne n'est pas ouverte ici.");
    expect(closed.has('form')).toBeFalse();
    closed.server.use({ 'GET /api/online/catalog': SHOP }).refuse('POST /api/online/accounts', 409, 'already_registered');
    await closed.go('/connexion');
    await closed.go('/inscription');
    await fill(closed);
    await closed.press('#signUp');
    expect(closed.text).toContain('déjà enregistrée');
  });

  it("devrait ramener chez elle une personne déjà connectée", async () => {
    const s = await Screen.open('TRAVELLER', '/inscription', { ...TRAVELLER, 'GET /api/traveller/cards': MY_CARDS });
    expect(s.url).toBe('/voyageur/carte');
  });

  it('devrait simuler le paiement sans jamais demander un numéro de carte', async () => {
    const s = await Screen.open('TRAVELLER', '/paiement-essai/SIM-1', {
      ...TRAVELLER, 'GET /api/traveller/cards': MY_CARDS, 'GET /api/online/catalog': SHOP, 'GET /api/simulated-payments/SIM-1': { amountMillimes: 12_000, status: 'PENDING' }, 'POST /api/simulated-payments/SIM-1': null,
      'POST /api/traveller/application/payment/check': null, 'GET /api/traveller/passes': []
    });
    expect(s.one('#amount').textContent).toContain('12');
    expect(s.has('input')).toBeFalse();
    s.server.refuse('POST /api/simulated-payments/SIM-1', 404, 'payment_not_found');
    await s.press('#payRefuse');
    expect(s.text).toContain("Ce paiement d'essai est inconnu");
    s.server.use({ 'POST /api/simulated-payments/SIM-1': null });
    await s.press('#payMobile');
    expect(s.server.bodies('POST /api/simulated-payments/SIM-1')).toEqual([{ paid: false, method: 'UNKNOWN' }, { paid: true, method: 'MOBILE' }]);
    expect(s.server.asked('POST /api/traveller')).toEqual(['POST /api/traveller/application/payment/check']);
    expect(s.url).toBe('/voyageur/abonnement');
  });
});
