import { DRAFT, PASS, PROOF, READY, SHOP, smallPicture } from '../../../testing/answers/online';
import { TODAY } from '../../../testing/answers/network';
import { MY_CARDS, TRAVELLER } from '../../../testing/answers/pocket';
import { Screen } from '../../../testing/screen';
import { SubscriptionApplication } from '../../core/models/online.model';

const APPLICATION = '/api/traveller/application';

describe('Abonnement en ligne du voyageur', () => {
  const open = async (application: SubscriptionApplication | null, passes: object = [], address = '') =>
    Screen.open('TRAVELLER', `/voyageur/abonnement${address}`, {
      ...TRAVELLER, 'GET /api/traveller/cards': MY_CARDS, 'GET /api/online/catalog': SHOP, [`GET ${APPLICATION}`]: application, 'GET /api/traveller/passes': passes, [`GET ${APPLICATION}/photo`]: await smallPicture()
    });
  /** Met un fichier dans un champ, comme la personne qui choisit une image. */
  const put = async (s: Screen, selector: string, file: Blob) => {
    const field = s.one<HTMLInputElement>(selector);
    const files = new DataTransfer();
    files.items.add(new File([file], 'image', { type: file.type }));
    field.files = files.files;
    field.dispatchEvent(new Event('change'));
    await s.settle();
    // Le navigateur décode l'image à part, à son rythme : la page écrit « Vérification… » ou « Envoi… » jusqu'au bout.
    for (let wait = 0; wait < 200 && s.has('label.waiting'); wait++) await s.settle(15);
    expect(s.has('label.waiting')).withContext('La page attend encore son image').toBeFalse();
  };

  it('devrait vendre un abonnement : tarif, produit à son prix, accord', async () => {
    const s = await open(null);
    await s.press('#newApplication');
    await s.press('#saveChoice');
    expect(s.one('#applicationError').textContent).toContain('Choisissez votre tarif');
    await s.pressText('Étudiant');
    expect(s.texts('.choice b')).toEqual(['12 DT']);
    await s.pressText('Réseau 30 jours');
    await s.press('#saveChoice');
    expect(s.one('#applicationError').textContent).toContain('Sans votre accord');
    expect(s.server.asked('PUT')).toEqual([]);
    s.server.use({ [`PUT ${APPLICATION}`]: DRAFT });
    await s.press('#consent');
    await s.press('#saveChoice');
    expect(s.server.bodies(`PUT ${APPLICATION}`)).toEqual([{ requestId: jasmine.any(String), profileCode: 'ETUDIANT', productCode: 'RESEAU-30', firstServiceDay: TODAY, guardianName: null, consent: true }]);
    expect(s.one('#photoTitle').textContent).toBe('Votre photo');
    expect(s.one<HTMLButtonElement>('#submitApplication').disabled).toBeTrue();
  });

  it("devrait refuser une photo d'animal en disant pourquoi, puis garder la bonne", async () => {
    const s = await open(DRAFT);
    await put(s, '#photoField', new Blob(['pas une image'], { type: 'text/plain' }));
    expect(s.one('#applicationError').textContent).toContain("n'est pas une image");
    expect(s.server.asked('PUT')).toEqual([]);
    s.server.use({ [`PUT ${APPLICATION}/photo`]: { verdict: 'REFUSED', issues: ['NO_FACE'], application: { ...DRAFT, photosLeft: 3 } } });
    await put(s, '#photoField', await smallPicture());
    expect(s.server.bodies(`PUT ${APPLICATION}/photo`)).toEqual([jasmine.any(Blob)]);
    expect(s.one('#photoIssues').textContent).toContain("pas d'un animal");
    expect(s.text).toContain("Encore 3 essais aujourd'hui.");
    expect(s.has('.portrait img')).toBeFalse();
    s.server.use({ [`PUT ${APPLICATION}/photo`]: { verdict: 'ACCEPTED', issues: [], application: { ...READY, proofs: [] } } });
    await put(s, '#photoField', await smallPicture());
    expect(s.text).toContain('Photo acceptée');
    expect(s.has('#photoIssues')).toBeFalse();
    expect(s.one<HTMLImageElement>('.portrait img').src).toContain('blob:');
  });

  it('devrait envoyer et retirer un document, puis le dossier', async () => {
    const s = await open({ ...READY, proofs: [], missing: 'proof_required' });
    s.server.use({ [`POST ${APPLICATION}/proofs`]: READY, [`POST ${APPLICATION}/proofs/${PROOF.id}/removal`]: { ...READY, proofs: [], missing: 'proof_required' } });
    await s.write('#documentType', 'STUDENT_CARD');
    await put(s, '#proofField', await smallPicture());
    expect(s.server.asked(`POST ${APPLICATION}/proofs`)).toEqual([`POST ${APPLICATION}/proofs?documentType=STUDENT_CARD`]);
    expect(s.texts('.proofs span')).toEqual(["Carte d'étudiant"]);
    await s.press('.proofs button');
    expect(s.texts('.proofs span')).toEqual([]);
    await put(s, '#proofField', await smallPicture());
    s.server.use({ [`POST ${APPLICATION}/submission`]: { ...READY, status: 'SUBMITTED' } });
    await s.press('#submitApplication');
    expect(s.one('#waiting').textContent).toContain("vous ne payez qu'après son accord");
    expect(s.has('#photoField')).toBeFalse();
  });

  it('devrait dire quoi corriger, et demander le nom du parent à un mineur', async () => {
    const s = await open({ ...READY, status: 'TO_FIX', decisionReason: 'DOCUMENT_UNREADABLE', minor: true, missing: 'guardian_required' });
    expect(s.one('#toFix').textContent).toContain('illisible ou coupé');
    await s.pressText("L'ajouter");
    s.server.use({ [`PUT ${APPLICATION}`]: { ...READY, status: 'TO_FIX', minor: true, guardianName: 'Mounir Trabelsi' } });
    await s.write('#guardian', 'Mounir Trabelsi');
    await s.press('#saveChoice');
    expect(s.server.bodies(`PUT ${APPLICATION}`)).toEqual([jasmine.objectContaining({ guardianName: 'Mounir Trabelsi', productCode: 'RESEAU-30' })]);
    expect(s.one<HTMLButtonElement>('#submitApplication').disabled).toBeFalse();
  });

  it('devrait mener à la page du prestataire pour payer, puis montrer le titre au retour', async () => {
    const approved: SubscriptionApplication = { ...READY, status: 'APPROVED', proofs: [], paymentStatus: 'FAILED' };
    const s = await open(approved);
    expect(s.text).toContain("Le dernier paiement n'a pas abouti");
    s.server.use({
      [`POST ${APPLICATION}/payment`]: { paymentUrl: '/paiement-essai/SIM-1' }, 'GET /api/simulated-payments/SIM-1': { amountMillimes: 12_000, status: 'PENDING' }, 'POST /api/simulated-payments/SIM-1': null,
      [`POST ${APPLICATION}/payment/check`]: { ...READY, status: 'ISSUED', passId: PASS.id }, 'GET /api/traveller/passes': [PASS]
    });
    await s.press('#pay');
    expect(s.loaded[0]).toMatch(/\/paiement-essai\/SIM-1$/);
    await s.press('#payCard');
    expect(s.one('.pass').textContent).toContain('Réseau 30 jours');
    expect(s.one('.pass').textContent).toContain('Janus Voyageur');
    expect(s.has('#pay')).toBeFalse();
  });

  it('devrait annuler un dossier et retirer le titre d\'un téléphone perdu, après confirmation', async () => {
    const s = await open({ ...READY, status: 'SUBMITTED' }, [{ ...PASS, phoneSince: `${TODAY}T08:00:00Z` }, { ...PASS, id: 4, blocked: true }]);
    expect(s.texts('.pass')[1]).toContain('Ce titre est bloqué.');
    s.server.use({ [`POST ${APPLICATION}/cancellation`]: { ...READY, status: 'CANCELLED', photo: null, proofs: [] }, 'POST /api/traveller/passes/3/release': null });
    await s.press('#cancelApplication');
    expect(s.server.asked('POST')).toEqual([]);
    await s.answer();
    expect(s.text).toContain('Dossier annulé.');
    await s.pressText('Téléphone perdu ou changé');
    await s.answer();
    expect(s.server.asked('POST /api/traveller/passes')).toEqual(['POST /api/traveller/passes/3/release']);
    expect(s.toasts.join()).toContain('Titre retiré');
  });

  it('devrait dire le motif d\'un refus, et repartir avec un nouveau dossier', async () => {
    const s = await open({ ...READY, status: 'REJECTED', decisionReason: 'IDENTITY_MISMATCH' });
    expect(s.one('#rejected').textContent).toContain('ne correspond pas au document');
    await s.press('#newApplication');
    expect(s.one<HTMLInputElement>('#consent').checked).toBeFalse();
    s.server.refuse(`GET ${APPLICATION}`, 500, 'internal');
    await s.go('/voyageur/carte');
    await s.go('/voyageur/abonnement');
    await s.pressText('Réessayer');
    expect(s.has('[role=alert]')).toBeTrue();
  });
});
