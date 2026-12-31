import { CLOSED_TILL, ISSUE, JOURNAL, OPEN_TILL, TILL } from '../../../testing/answers/counter';
import { DESK_DRAFT, DESK_READY, PERSON, deskAnswers } from '../../../testing/answers/desk';
import { TODAY } from '../../../testing/answers/network';
import { smallPicture } from '../../../testing/answers/online';
import { Screen } from '../../../testing/screen';
import { Answers } from '../../../testing/server';
import { DeskState } from '../../core/models/desk.model';

const JOURNAL_PATH = 'GET /api/simulator/counter/journal';

const equipment = (code: string, type: string, status = 'Active') => ({ code, type, label: `Guichet ${code}`, status });

describe('Guichet des titres', () => {
  const open = async (path = '/guichet', state: Partial<DeskState> = {}, answers: Answers = {}) => Screen.open('COUNTER_CLERK', path, { ...(await deskAnswers(state)), ...answers });

  /** Choisit un fichier, comme l'agent sans caméra. */
  const pick = async (s: Screen) => {
    const field = s.one<HTMLInputElement>('#photoFile');
    const files = new DataTransfer();
    files.items.add(new File([await smallPicture()], 'photo.png', { type: 'image/png' }));
    field.files = files.files;
    field.dispatchEvent(new Event('change'));
    const sent = s.server.asked('PUT holders/5/application/photo').length;
    for (let i = 0; i < 40 && s.server.asked('PUT holders/5/application/photo').length === sent; i++) await s.settle(5);
    await s.settle();
  };

  /** Coche le choix qui commence par ce texte. */
  const check = (s: Screen, text: string) => s.press('label.choice', s.texts('label.choice').findIndex(label => label.startsWith(text)));

  const chooseCivil = async (s: Screen) => {
    await check(s, 'Civil');
    await check(s, 'Réseau 30 jours');
    await s.press('#consent');
    await s.press('#saveChoice');
  };

  it('devrait vendre un titre en espèces, de la recherche à la feuille imprimée', async () => {
    const s = await open();
    expect(s.one('#till').textContent).toContain('Caisse ouverte, 2\u00a0ventes');
    await s.write('#lastName', 'Trabelsi');
    await s.press('#searchClient');
    await s.press('#matches button');
    expect(s.url).toBe('/guichet?client=5');

    await chooseCivil(s);
    expect(s.server.bodies('PUT holders/5/application')).toEqual([
      { requestId: jasmine.any(String), profileCode: 'CIVIL', productCode: 'RESEAU-30', firstServiceDay: TODAY, guardianName: null, consent: true, proofId: null }
    ]);
    expect(s.one<HTMLButtonElement>('#toPayment').disabled).toBeTrue();
    await pick(s);
    s.server.use(await deskAnswers({ application: DESK_READY }));
    expect(s.has('#photoOk')).toBeTrue();
    expect(s.one<HTMLImageElement>('.portrait img').src).toContain('blob:');
    await s.press('#toPayment');
    await s.write('#given', '50');
    expect(s.one('#change').textContent).toContain('5\u00a0DT');
    expect(s.one('#sell').textContent).toContain("J'ai encaissé 45");
    await s.press('#sell');
    expect(s.server.bodies(`POST ${TILL}/passes`)).toEqual([{ applicationId: 7, expectedAmountMillimes: 45_000, productCode: 'RESEAU-30', firstServiceDay: TODAY, photoId: 11, method: 'CASH' }]);
    expect(s.one('#doneTitle').textContent).toBe('Titre vendu');

    await s.press('#printPass');
    expect(s.one('app-pass-sheet').textContent).toContain('Sana Trabelsi');
    const print = spyOn(window, 'print');
    await s.press('#sendToPrinter');
    expect(print).toHaveBeenCalledTimes(1);
    await s.press('#closeSheet');
    await s.press('#nextClient');
    expect(s.url).toBe('/guichet');
    expect(s.has('#lastName')).toBeTrue();
  });

  it('devrait créer un dossier seulement après avoir cherché, et une seule fois', async () => {
    const s = await open('/guichet', {}, { 'POST holders/search': { items: [], totalCount: 0 }, 'POST holders': PERSON });
    await s.press('#searchClient');
    expect(s.one('#finderError').textContent).toContain('deux lettres');
    expect(s.has('#createClient')).toBeFalse();
    await s.write('#lastName', 'Trabelsi');
    await s.press('#searchClient');
    await s.press('#createClient');
    expect(s.one('#finderError').textContent).toContain('le prénom et la date de naissance');
    await s.write('#firstName', 'Sana');
    await s.write('#birthDate', '2004-05-06');
    await s.press('#searchClient');
    s.server.refuse('POST holders', 503, 'service_busy');
    await s.press('#createClient');
    s.server.use({ 'POST holders': PERSON });
    await s.press('#createClient');
    const [first, second] = s.server.bodies<{ requestId: string }>('POST holders');
    expect(first.requestId).toBe(second.requestId);
    expect(s.url).toBe('/guichet?client=5');
  });

  it("devrait demander le document d'un tarif réduit, et le parent d'un mineur", async () => {
    const proof = { id: 21, profileCode: 'ETUDIANT', documentReference: 'ET-9', issuer: null, lastValidDay: '2027-06-30', status: 'VALID' };
    const s = await open('/guichet?client=5', { minor: true }, { 'POST holders/5/proofs': proof });
    await s.press('#saveChoice');
    expect(s.one('#deskError').textContent).toContain('Choisissez le tarif');
    await check(s, 'Étudiant');
    await check(s, 'Réseau 30 jours');
    await s.press('#saveChoice');
    expect(s.one('#deskError').textContent).toContain('moins de 18 ans');
    await s.write('#guardian', 'Salma Trabelsi');
    await s.press('#saveChoice');
    expect(s.one('#deskError').textContent).toContain('Sans son accord');
    await s.press('#consent');
    await s.press('#saveChoice');
    expect(s.one('#deskError').textContent).toContain('Recopiez le numéro');
    s.server.use({ 'GET holders/5': { ...PERSON, proofs: [proof] } });
    await s.write('#reference', ' et-9 ');
    await s.press('#saveChoice');
    expect(s.server.bodies('POST holders/5/proofs')).toEqual([{ requestId: jasmine.any(String), profileCode: 'ETUDIANT', documentReference: 'ET-9', issuer: null, validUntil: null }]);
    expect(s.server.bodies<{ proofId: number; guardianName: string }>('PUT holders/5/application').map(body => [body.proofId, body.guardianName])).toEqual([[21, 'Salma Trabelsi']]);
    // De retour au choix, le document déjà vu est proposé.
    await s.press('#changeChoice');
    expect(s.texts('#document .choice')[0]).toContain('ET-9');
    expect(s.has('#reference')).toBeFalse();
  });

  it('devrait refuser une photo avec sa raison, et laisser l\'agent juger un doute', async () => {
    const s = await open('/guichet?client=5');
    await chooseCivil(s);
    s.server.use({ 'PUT holders/5/application/photo': { verdict: 'REFUSED', issues: ['NO_FACE'], application: DESK_DRAFT } });
    await pick(s);
    expect(s.one('#photoIssues').textContent).toContain('Photo refusée');
    expect(s.one<HTMLButtonElement>('#toPayment').disabled).toBeTrue();
    s.server.use({ 'PUT holders/5/application/photo': { verdict: 'TO_REVIEW', issues: ['UNCLEAR_FACE'], application: { ...DESK_READY, photo: { id: 11, verdict: 'TO_REVIEW', issues: ['UNCLEAR_FACE'] } } } });
    await pick(s);
    expect(s.has('#photoIssues')).toBeFalse();
    expect(s.has('#photoDoubt')).toBeTrue();
    expect(s.one<HTMLButtonElement>('#toPayment').disabled).toBeFalse();
  });

  it('devrait photographier avec la caméra, puis l\'éteindre', async () => {
    const s = await open('/guichet?client=5');
    await chooseCivil(s);
    const camera = spyOn(navigator.mediaDevices, 'getUserMedia').and.rejectWith(new DOMException('refusé', 'NotAllowedError'));
    await s.press('#openCamera');
    expect(s.one('#cameraProblem').textContent).toContain("La caméra ne s'ouvre pas");
    const canvas = document.createElement('canvas');
    [canvas.width, canvas.height] = [320, 240];
    canvas.getContext('2d')!.fillRect(0, 0, 320, 240);
    const stream = canvas.captureStream(10);
    camera.and.resolveTo(stream);
    await s.press('#openCamera');
    const video = s.one<HTMLVideoElement>('video');
    for (let i = 0; i < 40 && !video.videoWidth; i++) {
      canvas.getContext('2d')!.fillRect(i, 0, 10, 10);
      await s.settle(10);
    }
    await s.press('#takePhoto');
    for (let i = 0; i < 40 && !s.has('#photoOk'); i++) await s.settle(10);
    expect(s.server.asked('PUT holders/5/application/photo').length).toBe(1);
    expect(stream.getTracks().every(track => track.readyState === 'ended')).toBeTrue();
    expect(s.has('#photoOk')).toBeTrue();
  });

  it('devrait reprendre la photo du titre précédent et imprimer de nouveau un titre en cours', async () => {
    const pass = { id: 3, applicationId: 7, productName: 'Réseau 30 jours', profileName: 'Civil', firstServiceDay: TODAY, lastServiceDay: '2027-01-21', blocked: false };
    const s = await open('/guichet?client=5', { previousPhoto: true, passes: [pass, { ...pass, id: 4, blocked: true }] }, { 'POST holders/5/application/photo/previous': DESK_READY });
    expect(s.texts('#titles li')[1]).toContain('Bloqué');
    await s.press('#titles button');
    await s.answer();
    expect(s.server.asked('POST passes')).toEqual(['POST passes/3/paper']);
    await s.press('#closeSheet');
    await chooseCivil(s);
    await s.press('#previousPhoto');
    expect(s.has('#photoOk')).toBeTrue();
    expect(s.has('#previousPhoto')).toBeFalse();
  });

  it('devrait encaisser une demande faite en ligne, et renvoyer vers celle qui attend une décision', async () => {
    const s = await open('/guichet?client=5', { application: { ...DESK_READY, status: 'APPROVED', paymentStatus: 'PENDING' } });
    expect(s.has('#pendingOnline')).toBeTrue();
    expect(s.has('#changeChoice')).toBeFalse();
    await s.press('#payCard');
    expect(s.one('#sell').textContent).toContain('Payé par carte');
    await s.press('#sell');
    expect(s.server.bodies<{ method: string }>(`POST ${TILL}/passes`)[0].method).toBe('CARD');

    s.server.use(await deskAnswers({ application: { ...DESK_READY, status: 'SUBMITTED' } }));
    await s.go('/guichet');
    await s.go('/guichet?client=5');
    expect(s.one('#waitingOnline a').getAttribute('href')).toBe('/demandes?dossier=7');
    expect(s.has('#sell')).toBeFalse();
  });

  it('devrait remontrer le prix réel quand la vente est refusée, sans perdre la raison', async () => {
    const s = await open('/guichet?client=5', { application: { ...DESK_READY, status: 'APPROVED' } });
    s.server.refuse(`POST ${TILL}/passes`, 409, 'price_changed').use({ 'GET holders/5/application': (await deskAnswers({ application: { ...DESK_READY, status: 'APPROVED', priceMillimes: 50_000 } }))['GET holders/5/application'] });
    await s.press('#sell');
    expect(s.one('#deskError').textContent).toContain('Le prix a changé');
    expect(s.one('#sell').textContent).toContain('50');
    expect(s.has('#doneTitle')).toBeFalse();
  });

  it('devrait délivrer un titre gratuit sans parler d\'argent, et effacer la photo si la personne renonce', async () => {
    const free = { ...DESK_READY, priceMillimes: 0 };
    const s = await open('/guichet?client=5', { application: free }, { 'PUT holders/5/application': free, 'POST holders/5/application/cancellation': { ...free, status: 'CANCELLED' } });
    await s.press('#consent');
    await s.press('#saveChoice');
    await s.press('#toPayment');
    expect(s.has('#cash')).toBeFalse();
    await s.press('#sell');
    expect(s.server.bodies<{ method: string | null }>(`POST ${TILL}/passes`)[0].method).toBeNull();
    await s.press('#nextClient');
    await s.go('/guichet?client=5');
    await s.press('#giveUp');
    await s.answer();
    expect(s.server.asked('POST holders/5/application/cancellation').length).toBe(1);
    expect(s.url).toBe('/guichet');
  });

  it('devrait exiger une caisse ouverte, et l\'ouvrir sur sa page', async () => {
    const s = await open('/guichet?client=5', { application: { ...DESK_READY, status: 'APPROVED' } }, { [`GET ${TILL}`]: CLOSED_TILL, [`POST ${TILL}/openings`]: OPEN_TILL, [JOURNAL_PATH]: JOURNAL });
    expect(s.has('#tillClosed')).toBeTrue();
    expect(s.one<HTMLButtonElement>('#sell').disabled).toBeTrue();
    await s.press('#till');
    expect(s.url).toBe('/guichet/caisse');
    expect(s.texts('.rail [aria-current=page]')).toEqual(['Caisse']);
    s.server.use({ [`GET ${TILL}`]: OPEN_TILL });
    await s.write('#tillFloat', '50');
    await s.press('#openTill');
    expect(s.url).toBe('/guichet');
    expect(s.has('#tillClosed')).toBeFalse();
  });

  it('devrait laisser le responsable choisir le guichet', async () => {
    const answers = await deskAnswers();
    localStorage.setItem('janus.card-payments.A', '[4]');
    const s = await Screen.open('MANAGER', '/guichet', {
      ...answers, 'GET terminals': [equipment('A', 'COUNTER'), equipment('B', 'COUNTER'), equipment('C', 'COUNTER', 'Revoked'), equipment('T', 'TERMINAL')], 'GET counters/A/till': OPEN_TILL, 'GET counters/B/till': CLOSED_TILL, 'POST counters/A/till/payments': () => { throw new Error('réseau coupé'); }, 'POST counters/B/till/payments': {}
    });
    expect(s.texts('#counter option')).toEqual(['Guichet A', 'Guichet B']);
    await s.write('#counter', 'B');
    // Un paiement par carte gardé pour un guichet reste le sien.
    expect(s.server.asked('POST counters/A/till/payments').length).toBeGreaterThan(0);
    expect(s.server.asked('POST counters/B/till/payments')).toEqual([]);
    localStorage.removeItem('janus.card-payments.A');
    expect(s.has('#tillClosed')).toBeTrue();
  });

  it('devrait prévenir un agent sans guichet', async () => {
    const s = await Screen.open('COUNTER_CLERK', '/guichet', { [JOURNAL_PATH]: JOURNAL }, { counterCode: null });
    expect(s.has('#noCounter')).toBeTrue();
    await s.go('/guichet/caisse');
    expect(s.has('#noCounter')).toBeTrue();
  });

  it("devrait vérifier une vente restée sans réponse au lieu d'en refaire une", async () => {
    const s = await open('/guichet?client=5', { application: { ...DESK_READY, status: 'APPROVED' } });
    s.server.refuse(`POST ${TILL}/passes`, 503, 'service_busy');
    await s.press('#sell');
    expect(s.one('#unansweredTitle').textContent).toContain("réponse s'est perdue");
    expect(s.has('#sell') || s.has('#saveChoice') || s.has('#otherClient')).toBeFalse();
    s.server.use(await deskAnswers());
    await s.press('#verifySale');
    const [first, second] = s.server.bodies(`POST ${TILL}/passes`);
    expect(first).toEqual(second);
    expect(s.has('#doneTitle')).toBeTrue();
  });

  it("devrait demander un nouveau regard si la photo a changé avant l'encaissement", async () => {
    const s = await open('/guichet?client=5', { application: DESK_READY });
    await s.press('#consent');
    s.server.use({ 'PUT holders/5/application': DESK_READY });
    await s.press('#saveChoice');
    s.server.use({ ...(await deskAnswers({ application: { ...DESK_READY, photo: { id: 12, verdict: 'TO_REVIEW', issues: ['MAYBE_EXPLICIT'] } } })), 'GET applications/7/files/12': await smallPicture() });
    await s.press('#toPayment');
    expect(s.one('#deskError').textContent).toContain('Vérifiez de nouveau la photo');
    expect(s.one('.portrait img').classList).toContain('blurred');
    expect(s.one<HTMLButtonElement>('#toPayment').disabled).toBeTrue();
    await s.press('#showPhoto');
    await s.press('#toPayment');
    expect(s.has('#sell')).toBeTrue();
  });

  it("devrait ignorer la réponse d'une personne quand une autre est ouverte", async () => {
    const s = await open('/guichet?client=5', {}, { 'GET holders/6': { ...PERSON, id: 6, firstName: 'Olfa' }, 'GET holders/6/application': (await deskAnswers())['GET holders/5/application'] });
    await chooseCivil(s);
    const field = s.one<HTMLInputElement>('#photoFile');
    const files = new DataTransfer();
    files.items.add(new File([await smallPicture()], 'photo.png', { type: 'image/png' }));
    field.files = files.files;
    field.dispatchEvent(new Event('change'));
    await s.go('/guichet?client=6');
    await s.settle(5);
    expect(s.one('#person').textContent).toContain('Olfa');
    expect(s.has('#photoOk')).toBeFalse();
    expect(s.server.asked('PUT holders/6')).toEqual([]);
  });

  it('devrait attendre les ventes de cartes du même guichet avant de clôturer', async () => {
    const s = await open('/guichet/caisse', {}, { [JOURNAL_PATH]: { ...JOURNAL, unsent: 1, entries: [{ ...ISSUE, upload: 'NotSent', uploadResult: null }] } });
    expect(s.text).toContain("Des ventes de cartes attendent l'envoi");
    expect(s.one<HTMLButtonElement>('#closeTill').disabled).toBeTrue();
  });
});
