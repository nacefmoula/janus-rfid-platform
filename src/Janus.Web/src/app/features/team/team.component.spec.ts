import { TEAM, TEAMWORK } from '../../../testing/answers/back-office';
import { NETWORK } from '../../../testing/answers/network';
import { FieldReport } from '../../core/models/field.model';
import { Screen } from '../../../testing/screen';

describe('Équipe et terrain', () => {
  const open = () => Screen.open('MANAGER', '/exploitation/equipe', { ...NETWORK, ...TEAMWORK });

  it('devrait dire l\'état de chaque compte, et ne pas laisser couper le sien', async () => {
    const s = await open();
    expect(s.texts('.people .state')).toEqual(['ActifDouble vérification', 'Mot de passe à choisir', 'Accès coupé', "Trop d'essais depuis un appareil inconnu"]);
    expect(s.texts('.people li:first-child button')).toEqual([]);
    expect(s.texts('.people li:nth-child(3) button')).toEqual(['Rendre l\'accès']);
    expect(s.texts('.people h2')[3]).toBe('Client de la société');
  });

  it('devrait ajouter un agent à son guichet et donner le mot de passe provisoire', async () => {
    const s = await open();
    s.server.use({ 'POST accounts': { account: { ...TEAM[1], login: 'hela.bouzid' }, temporaryPassword: 'provisoire' } });
    await s.press('#addAccount');
    expect(s.texts('app-ask [name=counterCode] option')).toEqual(['Aucun', 'Place de Barcelone']);
    await s.answer({ displayName: 'Hela Bouzid', login: 'hela.bouzid', role: 'COUNTER_CLERK', counterCode: 'GUICHET-BARCELONE' });
    expect(s.server.bodies('POST accounts')).toEqual([{ login: 'hela.bouzid', displayName: 'Hela Bouzid', role: 'COUNTER_CLERK', counterCode: 'GUICHET-BARCELONE' }]);
    expect(s.one('app-ask').textContent).toContain('provisoire');
  });

  it('devrait refaire, couper et rendre un accès, toujours avec un motif', async () => {
    const s = await open();
    s.server.use({ 'POST accounts/2/access-reset': { account: TEAM[1], temporaryPassword: 'provisoire' }, 'POST accounts/2/disablement': TEAM[1], 'POST accounts/3/enablement': TEAM[2] });
    await s.press('.people li:nth-child(2) button', 0);
    await s.answer({ reason: 'Oubli' });
    expect(s.one('app-ask').textContent).toContain('Accès de leila.hamdi');
    await s.pressText('Fermer', 'app-ask button');
    await s.press('.people li:nth-child(2) button', 1);
    await s.answer({ reason: 'Départ' });
    await s.press('.people li:nth-child(3) button');
    await s.answer({ reason: 'Retour de congé' });
    expect(s.server.bodies('POST accounts/2/disablement')).toEqual([{ reason: 'Départ' }]);
    expect(s.server.bodies('POST accounts/3/enablement')).toEqual([{ reason: 'Retour de congé' }]);
    expect(s.toasts.length).toBe(2);
  });

  it('devrait montrer ce que les contrôleurs relèvent', async () => {
    const s = await open();
    await s.pressText('Terrain');
    expect(s.one('.huge').textContent).toBe('50');
    expect(s.texts('.reports li b')).toEqual(['Pas de titre valable', 'La borne ne répond pas']);
    expect(s.one('.reports li').textContent).toContain('Bardo, carte … EE FF');
    await s.pressText('Voir les précédents');
    expect(s.has('.field-view .btn')).toBeFalse();
    expect(s.has('.doubts')).toBeFalse();
  });

  it('devrait dire ce qui rend un constat douteux', async () => {
    const s = await open();
    const [first] = (TEAMWORK['GET field/reports'] as { items: FieldReport[] }).items;
    s.server.use({ 'GET field/reports': { items: [{ ...first, receivedAt: '2026-12-22T10:30:00Z', check: { ...first.check, source: 'TYPED', contradicted: true } }], nextAfterId: null } });
    await s.pressText('Terrain');
    expect(s.one('.doubts').textContent).toMatch(/reçu le 22\/12\/2026.*Numéro tapé, pas lu\..*la réponse contraire\./);
  });

  it('devrait écrire aux contrôleurs', async () => {
    const s = await open();
    await s.pressText('Messages');
    expect(s.texts('.messages p')).toEqual(['Contrôle renforcé au Bardo']);
    s.server.use({ 'POST field/messages': null, 'GET field/messages': [] });
    await s.press('#writeMessage');
    await s.answer({ text: 'Fin du service à 20 h' });
    expect(s.server.bodies('POST field/messages')).toEqual([{ text: 'Fin du service à 20 h' }]);
    expect(s.text).toContain('Aucun message envoyé.');
  });

  it('devrait dire ce qui n\'a pas pu être lu', async () => {
    const s = await open();
    for (const key of ['GET accounts', 'GET field/activity', 'GET field/reports', 'GET field/messages']) s.server.refuse(key, 503, 'service_busy');
    for (const [tab, count] of [['Terrain', 2], ['Messages', 1], ['Comptes', 1]] as const) {
      await s.pressText(tab);
      expect(s.all('.page [role=alert]').length).withContext(tab).toBe(count);
    }
  });
});
