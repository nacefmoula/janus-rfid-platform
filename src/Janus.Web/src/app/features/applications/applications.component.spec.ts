import { READY, REVIEW, smallPicture } from '../../../testing/answers/online';
import { NETWORK, TODAY } from '../../../testing/answers/network';
import { Screen } from '../../../testing/screen';
import { ApplicationReview } from '../../core/models/online.model';

describe('Demandes en ligne', () => {
  const item = { id: 7, status: 'SUBMITTED', lastName: 'Trabelsi', firstName: 'Sana', profileName: 'Étudiant', profileNature: 'UNIVERSITY', productName: 'Réseau 30 jours', submittedAt: `${TODAY}T08:05:00Z`, createdAt: `${TODAY}T08:00:00Z`, decidedBy: null, photoVerdict: 'ACCEPTED' };
  const open = async (review: ApplicationReview = REVIEW, role: 'MANAGER' | 'COUNTER_CLERK' = 'MANAGER') => {
    const picture = await smallPicture();
    return Screen.open(role, `${role === 'MANAGER' ? '/exploitation' : ''}/demandes`, {
      ...NETWORK, 'GET applications': { waiting: 1, toRefund: 1, items: [item] }, 'GET applications/7': review, 'GET applications/7/files/11': picture, 'GET applications/7/files/12': picture, 'POST applications/7/decision': review
    });
  };

  it('devrait lister les dossiers, montrer la photo et le document, puis accorder avec la référence lue', async () => {
    const s = await open();
    expect(s.server.asked('GET applications')).toEqual(['GET applications?status=SUBMITTED']);
    expect(s.texts('#toRefund')[0]).toContain('1 paiement à rembourser');
    await s.press('#applicationList button');
    expect(s.url).toBe('/exploitation/demandes?dossier=7');
    expect(s.texts('figcaption')).toEqual(['Photo acceptée par le contrôle automatique', "Carte d'étudiant"]);
    expect(s.all<HTMLImageElement>('.pictures img').every(image => image.src.startsWith('blob:'))).toBeTrue();
    expect(s.texts('.history li span')).toEqual(['Dossier envoyé', "Image ouverte : carte d'étudiant"]);
    await s.press('#approve');
    await s.answer({ documentReference: ' ET-2026-114 ', issuer: 'Faculté des sciences', same: 'oui' });
    expect(s.server.bodies('POST applications/7/decision')).toEqual([{ action: 'APPROVE', documentReference: 'ET-2026-114', issuer: 'Faculté des sciences', validUntil: undefined }]);
    expect(s.url).toBe('/exploitation/demandes');
    expect(s.toasts.join()).toContain('Le voyageur peut payer.');
  });

  it("devrait flouter une photo douteuse, et n'envoyer au voyageur que le code du motif", async () => {
    const s = await open({ ...REVIEW, sameIdentity: 2, application: { ...REVIEW.application, photo: { id: 11, verdict: 'TO_REVIEW', issues: ['MAYBE_EXPLICIT'] } } }, 'COUNTER_CLERK');
    await s.go('/demandes?dossier=7');
    expect(s.texts('#sameIdentity')[0]).toContain('2 autres clients');
    expect(s.one('.face img').classList).toContain('blurred');
    await s.press('#showPhoto');
    expect(s.one('.face img').classList).not.toContain('blurred');
    await s.press('#askFix');
    await s.answer({ reason: 'PHOTO_UNUSABLE' });
    await s.go('/demandes?dossier=7');
    await s.press('#reject');
    await s.answer({ reason: 'SUSPECTED_FORGERY' });
    expect(s.server.bodies('POST applications/7/decision')).toEqual([{ action: 'FIX', reason: 'PHOTO_UNUSABLE' }, { action: 'REJECT', reason: 'SUSPECTED_FORGERY' }]);
  });

  it('devrait imprimer un titre signé et bloquer un titre volé', async () => {
    const issued: ApplicationReview = {
      ...REVIEW, application: { ...READY, status: 'ISSUED', passId: 3, proofs: [{ ...READY.proofs[0], erased: true }] },
      payments: [{ id: 1, status: 'TO_REFUND', amountMillimes: 12_000, providerPaymentId: 'SIM-9', method: 'CARD', createdAt: `${TODAY}T08:00:00Z`, refundedAt: null, refundedBy: null }]
    };
    const s = await open(issued);
    await s.go('/exploitation/demandes?dossier=7');
    expect(s.text).toContain('Référence du prestataire : SIM-9');
    expect(s.server.asked('GET applications/7/files')).toEqual(['GET applications/7/files/11']);
    s.server.use({ 'POST applications/7/payments/1/refund': issued });
    await s.press('#refund');
    await s.answer({ done: 'oui' });
    expect(s.server.asked('POST applications/7/payments')).toEqual(['POST applications/7/payments/1/refund']);
    await s.press('#toRefund');
    expect(s.server.asked('GET applications').at(-1)).toBe('GET applications?toRefund=true');
    s.server.use({ 'POST passes/3/paper': { ticket: 'JP1|DEMO|سناء', expiresAt: `${TODAY}T08:00:00Z` }, 'POST passes/3/block': null });
    const print = spyOn(window, 'print');
    await s.press('#printPass');
    await s.answer();
    expect(s.has('.paper app-qr svg')).toBeTrue();
    await s.press('#sendToPrinter');
    expect(print).toHaveBeenCalledTimes(1);
    await s.press('#blockPass');
    await s.answer({ reason: 'Téléphone volé' });
    expect(s.server.bodies('POST passes/3/block')).toEqual([{ reason: 'Téléphone volé' }]);
    expect(s.has('.paper')).toBeFalse();
  });

  it("devrait refuser d'imprimer un titre sans sa photo, et retirer un accord pas encore payé", async () => {
    const s = await open({ ...REVIEW, application: { ...READY, status: 'ISSUED', passId: 3, photo: null, proofs: [] } });
    await s.go('/exploitation/demandes?dossier=7');
    await s.press('#printPass');
    expect(s.toasts.join()).toContain("ne s'imprime pas sans la photo");
    expect(s.server.asked('POST passes')).toEqual([]);
    s.server.use({ 'GET applications/7': { ...REVIEW, application: { ...READY, status: 'APPROVED', proofs: [] } } });
    await s.go('/exploitation/demandes');
    await s.go('/exploitation/demandes?dossier=7');
    expect(s.has('#approve')).toBeFalse();
    await s.press('#reject');
    await s.answer({ reason: 'SUSPECTED_FORGERY' });
    expect(s.server.bodies('POST applications/7/decision')).toEqual([{ action: 'REJECT', reason: 'SUSPECTED_FORGERY' }]);
  });

  it("devrait dire qu'une image est effacée ou qu'un dossier n'existe pas", async () => {
    const s = await open();
    s.server.refuse('GET applications/7/files/11', 404, 'file_not_found');
    await s.go('/exploitation/demandes?dossier=7');
    expect(s.text).toContain("Cette image n'existe plus");
    // Une image manquante n'emporte pas les autres.
    expect(s.all('.pictures img').length).toBe(1);
    s.server.refuse('GET applications/8', 404, 'application_not_found');
    await s.go('/exploitation/demandes?dossier=8');
    expect(s.text).toContain("Ce dossier n'existe pas.");
    s.server.use({ 'GET applications': { waiting: 0, toRefund: 0, items: [] } });
    await s.pressText('Tous');
    expect(s.server.asked('GET applications').at(-1)).toBe('GET applications');
    expect(s.text).toContain('Aucune demande.');
  });
});
