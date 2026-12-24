import { CARD, CLIENTS, HOLDER } from '../../../testing/answers/back-office';
import { NETWORK } from '../../../testing/answers/network';
import { Screen } from '../../../testing/screen';
import { qrPath } from '../../shared/components/qr/qr.component';

const PATH = '/exploitation/clients';

describe('Clients', () => {
  const open = (path = `${PATH}?client=7`) => Screen.open('MANAGER', path, { ...NETWORK, ...CLIENTS });

  it('devrait chercher à partir de deux lettres, sans mettre le nom dans une adresse', async () => {
    const s = await open(PATH);
    expect(s.one('#purge').textContent).toContain('1 dossier sera effacé cette nuit. Un dossier inutile est gardé 365 jours.');
    await s.write('#clientName', 'T');
    await s.settle(60);
    expect(s.server.bodies('POST holders/search')).toEqual([]);
    await s.write('#clientName', ' trab ');
    await s.write('#clientBirth', '2008-04-12');
    await s.settle(60);
    expect(s.server.bodies('POST holders/search')).toEqual([{ lastName: 'trab', birthDate: '2008-04-12' }]);
    expect(s.text).toContain('1 personnes sur 12. Ajoutez la date de naissance.');
    await s.press('#clientList button');
    expect(s.url).toBe(`${PATH}?client=7`);
    expect(s.one('#clientTitle').textContent).toBe('Sana Trabelsi');
    expect(s.server.sent.some(({ key }) => /trab/i.test(key))).toBeFalse();
  });

  it('devrait montrer les cartes et les documents, et ouvrir une carte', async () => {
    const s = await open();
    expect(s.texts('.sheet li')).toEqual([
      'Carte … EEFFEn service', 'Carte … 5566Perdue', 'ScolaireATT-2026-118, Lycée Bourguiba, jusqu\'au 30/06/2027ValableRetirer', 'ScolaireRéférence effacée, jusqu\'au 30/06/2026Expiré'
    ]);
    await s.press('.sheet li .btn-link');
    expect(s.url).toBe('/exploitation/cartes');
    expect(s.server.asked(`GET /api/cards/${CARD}`).length).toBeGreaterThan(0);
  });

  it('devrait corriger l\'identité sur la version lue', async () => {
    const s = await open();
    s.server.use({ 'PUT holders/7/identity': { ...HOLDER, revision: 4 } });
    await s.press('#correctClient');
    await s.answer({ lastName: 'Trabelsi Ayari', reasonCode: 'HOLDER_REQUEST' });
    expect(s.server.bodies('PUT holders/7/identity')).toEqual([
      { expectedRevision: 3, lastName: 'Trabelsi Ayari', firstName: 'Sana', birthDate: '2008-04-12', reasonCode: 'HOLDER_REQUEST' }
    ]);
    expect(s.toasts[0]).toContain('Dossier corrigé');
  });

  it('devrait garder la question ouverte quand le serveur refuse', async () => {
    const s = await open();
    s.server.refuse('PUT holders/7/identity', 409, 'stale_version');
    await s.press('#correctClient');
    await s.answer({ lastName: 'Autre' });
    expect(s.has('app-ask [role=alert]')).toBeTrue();
    expect(s.one<HTMLInputElement>('app-ask [name=lastName]').value).toBe('Autre');
  });

  it('devrait ajouter puis retirer un document', async () => {
    const s = await open();
    s.server.use({ 'POST holders/7/proofs': HOLDER.proofs[0], 'POST holders/7/proofs/1/withdrawal': HOLDER.proofs[0] });
    await s.press('#addProof');
    expect(s.texts('app-ask [name=profileCode] option')).toEqual(['Scolaire', 'Universitaire', 'Gratuité handicap']);
    await s.answer({ profileCode: 'UNIVERSITAIRE', documentReference: ' att-9 ' });
    expect(s.server.bodies('POST holders/7/proofs')[0]).toEqual(
      { requestId: jasmine.any(String), profileCode: 'UNIVERSITAIRE', documentReference: 'ATT-9', issuer: null, validUntil: null }
    );
    await s.pressText('Retirer');
    await s.answer({ reasonCode: 'FRAUD_SUSPECTED' });
    expect(s.server.bodies('POST holders/7/proofs/1/withdrawal')).toEqual([{ reasonCode: 'FRAUD_SUSPECTED' }]);
  });

  it('devrait donner un accès et ne montrer le mot de passe provisoire qu\'une fois', async () => {
    const s = await open();
    s.server.use({ 'POST holders/7/account': { login: 'sana.trabelsi', temporaryPassword: 'provisoire' } });
    await s.press('#giveAccess');
    await s.answer({ reason: 'FORGOTTEN_PASSWORD' });
    expect(s.server.bodies('POST holders/7/account')).toEqual([{ reason: 'FORGOTTEN_PASSWORD' }]);
    expect(s.one('app-ask').textContent).toContain('provisoire');
    expect(s.one('app-ask app-qr svg').getAttribute('aria-label')).toBe("Accès à scanner avec l'application Janus Voyageur");
    expect(s.one('app-ask app-qr path').getAttribute('d')).toBe(qrPath('JANUS1:sana.trabelsi\nprovisoire').path);
    await s.pressText('Fermer', 'app-ask button');
    expect(s.text).not.toContain('provisoire');
  });

  it('devrait effacer un dossier après confirmation, puis le montrer vide', async () => {
    const s = await open();
    s.server.use({
      'POST holders/7/erasure': null, 'GET holders/7': { ...HOLDER, erased: true, lastName: null, firstName: null, birthDate: null, retentionEndsOn: null }
    });
    await s.press('#eraseClient');
    expect(s.server.bodies('POST holders/7/erasure')).toEqual([]);
    await s.answer({ reasonCode: 'PURPOSE_ENDED' });
    expect(s.one('#clientTitle').textContent).toBe('Client effacé');
    expect(s.has('#eraseClient')).toBeFalse();
    await s.press('.sheet .close');
    expect(s.url).toBe(PATH);
  });

  it('devrait dire ce qui n\'a pas pu être lu', async () => {
    const s = await open(PATH);
    s.server.refuse('GET holders/9', 404, 'holder_not_found').refuse('GET holders/9/cards', 404, 'holder_not_found').refuse('POST holders/search', 503, 'service_busy');
    await s.go(`${PATH}?client=9`);
    expect(s.has('.sheet [role=alert]')).toBeTrue();
    await s.pressText('Fermer');
    await s.write('#clientName', 'ben');
    await s.settle(60);
    expect(s.has('[aria-label="Rechercher un client"] [role=alert]')).toBeTrue();
  });
});
