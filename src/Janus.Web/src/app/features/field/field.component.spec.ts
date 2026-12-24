import { CARD } from '../../../testing/answers/back-office';
import { FIELD, REFUSED } from '../../../testing/answers/pocket';
import { Screen } from '../../../testing/screen';
import { adviceOf, likelyOffence } from './check-texts';
import { offencesFor } from '../../core/models/field.model';

describe('Contrôle', () => {
  const PLACE = 'janus.controle';
  const open = (path = '/controle/cartes', place: object | null = { line: '4', stop: 'S02' }) => {
    if (place) sessionStorage.setItem(PLACE, JSON.stringify({ login: 'nour.ayari', ...place }));
    return Screen.open('INSPECTOR', path, FIELD);
  };
  const check = async (s: Screen, text: string) => {
    await s.write('#cardUid', text);
    await s.press('#checkCard');
  };

  beforeEach(() => sessionStorage.removeItem(PLACE));
  afterEach(() => sessionStorage.removeItem(PLACE));

  it('devrait commencer le service sur une ligne et un arrêt, puis avancer avec le véhicule', async () => {
    const s = await open('/controle/cartes', null);
    expect(s.one<HTMLButtonElement>('#startDuty').disabled).toBeTrue();
    await s.press('.lines button', 0);
    await s.write('#boarding', 'S03');
    await s.press('#startDuty');
    expect(s.one('.onboard b').textContent).toBe('Bardo');
    expect(s.city.fleet).toEqual([{ id: 'moi', line: '4', at: 1400 }]);
    await s.press('#nextStop');
    expect(s.one('.onboard').textContent).toContain('Terminus');
    expect(sessionStorage.getItem(PLACE)).toContain('S04');
    await s.press('#endDuty');
    expect(s.has('#startDuty')).toBeTrue();
    expect(sessionStorage.getItem(PLACE)).toBeNull();
  });

  it('devrait dire en grand qu\'une carte est en règle, sans mettre son numéro dans une adresse', async () => {
    const s = await open();
    await check(s, '04aa bbcc-ddee ff');
    expect(s.server.bodies('POST /api/inspection/checks')).toEqual([{ requestId: jasmine.any(String), cardUid: CARD, lineCode: '4', sectionCode: 'S02', source: 'TYPED' }]);
    expect(s.one('#verdict').textContent).toContain('En règle');
    expect(s.one('dl').textContent).toContain('ligne 4, Place de Barcelone');
    expect(s.server.sent.some(({ key }) => key.includes(CARD))).toBeFalse();
    await s.press('#nextCheck');
    expect(s.has('#cardUid')).toBeTrue();
  });

  it('devrait refuser un numéro impossible sans rien envoyer', async () => {
    const s = await open();
    for (const text of ['', '04', 'pas une carte', '04AABBCCDDEEFF0011223344']) {
      await check(s, text);
      expect(s.one('#uidMistake').hidden).withContext(text).toBeFalse();
    }
    expect(s.server.bodies('POST /api/inspection/checks')).toEqual([]);
  });

  it('devrait renvoyer la même demande après une coupure, pour ne compter la carte qu\'une fois', async () => {
    const s = await open();
    s.server.refuse('POST /api/inspection/checks', 503, 'service_busy');
    await check(s, CARD);
    expect(s.one('#uidMistake').hidden).toBeFalse();
    s.server.use({ 'POST /api/inspection/checks': FIELD['POST /api/inspection/checks'] });
    await check(s, CARD);
    await s.press('#nextCheck');
    await check(s, CARD);
    const [first, again, other] = s.server.bodies('POST /api/inspection/checks').map(body => body['requestId']);
    expect(again).toBe(first);
    expect(other).not.toBe(first);
  });

  it('devrait dresser un constat, avec le motif que le contrôle montre déjà', async () => {
    const s = await open();
    s.server.use({ 'POST /api/inspection/checks': REFUSED });
    await s.press('.demo button');
    expect(s.one('#verdict').textContent).toContain('L\'abonnement ne comprend pas cette ligne.');
    await s.press('#reportOffence');
    expect(s.one<HTMLSelectElement>('app-ask [name=kind]').value).toBe('WRONG_LINE');
    await s.answer({ note: 'Descendu au Bardo' });
    expect(s.server.bodies('POST /api/inspection/reports')).toEqual([{ requestId: jasmine.any(String), checkId: 32, kind: 'WRONG_LINE', lineCode: '4', sectionCode: 'S02', note: 'Descendu au Bardo' }]);
    expect(s.has('#reportOffence')).toBeFalse();
  });

  it('devrait ne reprocher que la personne ou son document quand la carte est en règle', () => {
    expect(offencesFor(true).map(([kind]) => kind)).toEqual(['OTHER_PERSON', 'MISSING_DOCUMENT']);
    expect(offencesFor(false).length).toBe(4);
  });

  it('devrait proposer un motif et un conseil pour chaque réponse', () => {
    expect(likelyOffence({ accepted: true, reason: 'SUBSCRIPTION_VALID' })).toBe('OTHER_PERSON');
    expect(likelyOffence({ accepted: false, reason: 'NO_SUBSCRIPTION' })).toBe('NO_VALID_TICKET');
    expect(adviceOf({ accepted: false, reason: 'NOUVEAU' })).toContain('ne donne pas accès');
  });

  it('devrait montrer la journée du contrôleur', async () => {
    const s = await open('/controle/journee');
    expect(s.texts('.figures b')).toEqual(['12', '2', '1']);
    expect(s.texts('.feed small')[0]).toContain('République, carte … EE FF, constat envoyé');
    expect(s.text).toContain('Les 2 derniers contrôles sont affichés.');
    s.server.refuse('GET /api/inspection/checks', 503, 'service_busy');
    await s.go('/controle/messages');
    await s.go('/controle/journee');
    expect(s.has('[role=alert]')).toBeTrue();
  });

  it('devrait signaler un incident, avec une précision pour « Autre »', async () => {
    const s = await open('/controle/signaler', null);
    await s.write('#incidentLine', '20B');
    s.click('input[value=OTHER]');
    await s.settle();
    expect(s.one<HTMLTextAreaElement>('#incidentNote').required).toBeTrue();
    await s.write('#incidentNote', ' Porte bloquée ');
    s.server.refuse('POST /api/inspection/reports', 503, 'service_busy');
    await s.press('#sendIncident');
    expect(s.has('form [role=alert]')).toBeTrue();
    s.server.use(FIELD);
    await s.press('#sendIncident');
    const sent = s.server.bodies('POST /api/inspection/reports');
    expect(sent[1]).toEqual({ requestId: sent[0]['requestId'], checkId: null, kind: 'OTHER', lineCode: '20B', sectionCode: null, note: 'Porte bloquée' });
    expect(s.one<HTMLTextAreaElement>('#incidentNote').value).toBe('');
    expect(s.one<HTMLButtonElement>('#sendIncident').disabled).toBeTrue();
  });

  it('devrait lire les messages du responsable, ou dire qu\'il n\'y en a pas', async () => {
    const s = await open('/controle/messages');
    expect(s.texts('.feed li')[0]).toContain('Contrôle renforcé au Bardo');
    s.server.refuse('GET /api/inspection/messages', 503, 'service_busy');
    await s.go('/controle/journee');
    await s.go('/controle/messages');
    s.server.use({ 'GET /api/inspection/messages': [] });
    await s.pressText('Réessayer');
    expect(s.text).toContain('Aucun message ces 30 derniers jours.');
  });

  it('devrait ignorer le lieu gardé par un collègue sur le même téléphone', async () => {
    const s = await open('/controle/cartes', { login: 'sami.ouni', line: '4', stop: 'S02' });
    expect(s.has('#startDuty')).toBeTrue();
  });

  it('devrait oublier un lieu gardé illisible, et dire que les lignes manquent', async () => {
    sessionStorage.setItem(PLACE, '{"line":4');
    const s = await Screen.open('INSPECTOR', '/compte', FIELD);
    s.server.refuse('GET lines', 503, 'service_busy');
    await s.go('/controle/cartes');
    expect(s.has('[role=alert]')).toBeTrue();
    s.server.use(FIELD);
    await s.pressText('Réessayer');
    expect(s.all('.lines button').length).toBe(3);
  });
});
