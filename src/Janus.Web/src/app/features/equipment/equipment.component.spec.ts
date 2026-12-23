import { EQUIPMENT, TEAMWORK } from '../../../testing/answers/back-office';
import { NETWORK } from '../../../testing/answers/network';
import { RIDERSHIP } from '../../../testing/answers/ridership';
import { Screen } from '../../../testing/screen';

const PATH = '/exploitation/equipements';

describe('Équipements', () => {
  const open = (path = PATH) => Screen.open('MANAGER', path, { ...NETWORK, ...RIDERSHIP, ...TEAMWORK });
  const codes = (s: Screen) => s.texts('.rows b');

  it('devrait lister les équipements, les révoqués en dernier, et filtrer', async () => {
    const s = await open();
    expect(codes(s)).toEqual(['GUICHET-BARCELONE', 'METRO-4-01', 'METRO-4-02', 'BUS-20B-01']);
    await s.pressText('Bornes');
    await s.write('input[type=search]', 'rame 2');
    expect(codes(s)).toEqual(['METRO-4-02']);
    await s.write('input[type=search]', 'zzz');
    expect(s.text).toContain('Aucun équipement ne correspond.');
  });

  it('devrait montrer une borne vue aujourd\'hui à son arrêt', async () => {
    const s = await open(`${PATH}?code=METRO-4-01`);
    expect(s.one('.view dl').textContent).toContain('Borne à bord');
    expect(s.city.state.focus).toBe('4');
    await s.pressText('Suivre en direct');
    expect(s.url).toBe('/exploitation/direct?borne=METRO-4-01');
  });

  it('devrait dire pourquoi un équipement est révoqué, puis fermer sa fiche', async () => {
    const s = await open();
    await s.press('.rows button', -1);
    expect(s.one('.view .panel').textContent).toContain('Borne volée');
    expect(s.has('#revokeEquipment')).toBeFalse();
    await s.pressText('Fermer');
    expect(s.url).toBe(PATH);
  });

  it('devrait ajouter un guichet et montrer sa clé une seule fois', async () => {
    const s = await open();
    s.server.use({ 'POST terminals': { ...EQUIPMENT[3], code: 'GUICHET-ARIANA', token: 'clé provisoire' }, 'GET terminals': [...EQUIPMENT, { ...EQUIPMENT[3], code: 'GUICHET-ARIANA' }] });
    await s.press('#addEquipment');
    await s.answer({ type: 'COUNTER', code: 'GUICHET-ARIANA', label: 'Ariana' });
    expect(s.server.bodies('POST terminals')).toEqual([{ type: 'COUNTER', code: 'GUICHET-ARIANA', label: 'Ariana', journalPublicKey: undefined }]);
    expect(s.one('app-ask').textContent).toContain('clé provisoire');
    await s.pressText('Fermer', 'app-ask button');
    expect(s.text).not.toContain('clé provisoire');
    expect(s.url).toBe(`${PATH}?code=GUICHET-ARIANA`);
  });

  it('devrait donner une nouvelle clé et la montrer une seule fois', async () => {
    const s = await open(`${PATH}?code=METRO-4-02`);
    expect(s.one('.view dl').textContent).toContain('Pas encore demandé');
    const certified = EQUIPMENT.map(item => ({ ...item, certificateExpiresAt: '2026-06-10T08:00:00Z' }));
    s.server.use({ 'POST /api/terminals/METRO-4-02/credentials': { ...EQUIPMENT[1], code: 'METRO-4-02', token: 'clé provisoire' }, 'GET terminals': certified });
    await s.press('#resetEquipment');
    await s.answer({ reason: 'Lecteur changé' });
    expect(s.server.bodies('POST /api/terminals/METRO-4-02/credentials')).toEqual([{ reason: 'Lecteur changé' }]);
    expect(s.one('app-ask').textContent).toContain('clé provisoire');
    await s.pressText('Fermer', 'app-ask button');
    expect(s.text).not.toContain('clé provisoire');
    expect(s.one('.view dl').textContent).toContain('10/06/2026');
  });

  it('devrait révoquer avec un motif', async () => {
    const s = await open(`${PATH}?code=METRO-4-02`);
    s.server.use({ 'POST /api/terminals/METRO-4-02/revocation': null });
    await s.press('#revokeEquipment');
    await s.answer({ reason: 'Remplacée' });
    expect(s.server.bodies('POST /api/terminals/METRO-4-02/revocation')).toEqual([{ reason: 'Remplacée' }]);
    expect(s.toasts).toEqual(['METRO-4-02 est révoqué : Le serveur refuse désormais sa clé.']);
  });
});
