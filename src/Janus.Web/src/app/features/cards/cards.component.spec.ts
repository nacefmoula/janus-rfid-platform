import { CARD, CARDS, HOLDER, LOST_CARD } from '../../../testing/answers/back-office';
import { NETWORK } from '../../../testing/answers/network';
import { Screen } from '../../../testing/screen';
import { searchTerm } from './cards.component';

const PAUSE = 60;

describe('Cartes', () => {
  const open = () =>
    Screen.open('MANAGER', '/exploitation/cartes', { ...NETWORK, ...CARDS, 'GET holders/7': HOLDER }).then(async s => (await s.settle(PAUSE), s));
  const edit = async (s: Screen) => {
    await s.press('#cardList button');
    await s.press('#editCard');
  };

  it("devrait lire un numéro écrit par groupes, et garder les espaces d'un libellé", () => {
    expect(searchTerm(' 04aa bbcc-ddee ff ')).toBe(CARD);
    expect(searchTerm(' Sana Trabelsi ')).toBe('Sana Trabelsi');
    expect(searchTerm('Fadel')).toBe('Fadel');
    expect(searchTerm('')).toBe('');
  });

  it('devrait chercher, filtrer et changer de page, en revenant à la première quand la recherche change', async () => {
    const s = await open();
    expect(s.texts('#cardList .status')).toEqual(['En service', 'Bloquée']);
    expect(s.one('.pager').textContent).toContain('1 à 2 sur 27');
    s.server.use({ 'GET /api/cards': { ...(CARDS['GET /api/cards'] as object), page: 2 } });
    await s.press('#nextPage');
    await s.settle(PAUSE);
    await s.pressText('Bloquées, perdues ou volées');
    await s.write('#cardSearch', '04AA BBCC');
    await s.settle(PAUSE);
    expect(s.server.asked('GET /api/cards?')).toEqual([
      'GET /api/cards?page=1&pageSize=25',
      'GET /api/cards?page=2&pageSize=25',
      'GET /api/cards?page=1&pageSize=25&q=04AABBCC&status=Revoked',
    ]);
  });

  it('devrait revenir à la dernière page qui existe', async () => {
    const s = await open();
    s.server.use({
      'GET /api/cards': request =>
        request.params.get('page') === '2' ? { items: [], page: 2, pageSize: 25, totalCount: 2, totalPages: 1 } : (CARDS['GET /api/cards'] as object),
    });
    await s.press('#nextPage');
    await s.settle(PAUSE);
    await s.settle(PAUSE);
    expect(s.texts('#cardList b').length).toBe(2);
  });

  it('devrait permettre de relire la liste, et dire quand elle est vide', async () => {
    const s = await open();
    s.server.refuse('GET /api/cards', 503, '');
    await s.write('#cardSearch', 'zzz');
    await s.settle(PAUSE);
    expect(s.text).toContain("Les cartes n'ont pas pu être lues.");
    s.server.use({ 'GET /api/cards': { items: [], page: 1, pageSize: 25, totalCount: 0, totalPages: 0 } });
    await s.pressText('Réessayer');
    expect(s.text).toContain('Aucune carte ne correspond à cette recherche.');
  });

  it("ne devrait jamais écrire le numéro de la carte dans l'adresse de la page", async () => {
    const s = await open();
    await s.press('#cardList button');
    expect(s.has('app-card-file')).toBeTrue();
    expect(s.url).toBe('/exploitation/cartes');
  });

  describe('modification', () => {
    it('devrait exiger un changement et un motif, puis enregistrer', async () => {
      const s = await open();
      s.server.use({ [`PUT /api/cards/${CARD}`]: { uid: CARD, status: 'Revoked', label: 'Sana Trabelsi' } });
      await edit(s);
      await s.press('app-card-edit [type=submit]');
      expect(s.one('app-card-edit [role=alert]').textContent).toContain('Rien n’a changé');

      await s.pressText('Bloquée', 'app-card-edit button');
      await s.press('app-card-edit [type=submit]');
      expect(s.one('app-card-edit [role=alert]').textContent).toContain('Indiquez un motif');

      await s.write('app-card-edit input', ' Vérification en cours ', 1);
      await s.press('app-card-edit [type=submit]');
      expect(s.server.bodies(`PUT /api/cards/${CARD}`)).toEqual([{ label: 'Sana Trabelsi', status: 'Revoked', reason: 'Vérification en cours' }]);
      expect(s.has('app-card-edit')).toBeFalse();
      expect(s.toasts[0]).toContain('Carte enregistrée');
    });

    it('devrait garder la saisie quand le serveur refuse, et tout laisser en place si on annule', async () => {
      const s = await open();
      s.server.refuse(`PUT /api/cards/${CARD}`, 409, 'card_declared_lost');
      await edit(s);
      await s.write('app-card-edit input', 'Autre libellé');
      await s.write('app-card-edit input', 'Correction', 1);
      await s.press('app-card-edit [type=submit]');
      expect(s.one('app-card-edit [role=alert]').textContent!.trim().length).toBeGreaterThan(10);
      expect(s.one<HTMLInputElement>('app-card-edit input').value).toBe('Autre libellé');
      await s.pressText('Annuler', 'app-card-edit button');
      expect(s.has('app-card-edit')).toBeFalse();
      expect(s.toasts).toEqual([]);
    });
  });

  it('devrait montrer une carte bloquée sans propriétaire connu', async () => {
    const s = await open();
    s.server
      .use({
        [`GET /api/cards/${LOST_CARD}`]: { ...(CARDS[`GET /api/cards/${CARD}`] as object), uid: LOST_CARD, status: 'Revoked', label: '' },
        [`GET sales?cardUid=${LOST_CARD}`]: { items: [], nextAfterId: null },
        [`GET sales?cardUid=${LOST_CARD}&type=CARD_ISSUE`]: { items: [], nextAfterId: null },
      })
      .refuse(`GET /api/cards/${LOST_CARD}/holder`, 404, 'card_holder_not_found')
      .refuse(`GET /api/cards/${LOST_CARD}/replacement-plan`, 409, 'card_not_declared');
    await s.press('#cardList button', 1);
    expect(s.one('app-card-file').textContent).toContain('Bloquée');
  });
});
