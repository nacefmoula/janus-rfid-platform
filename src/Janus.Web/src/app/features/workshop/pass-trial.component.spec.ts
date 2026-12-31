import { COUNTER } from '../../../testing/answers/counter';
import { Screen } from '../../../testing/screen';
import { Answers } from '../../../testing/server';
import { PASS_RULE_STEPS, failedPassStep } from '../../core/utils/validation-rule';

const PASSES = 'GET /api/simulator/terminal/passes';
const SCAN = 'POST /api/simulator/terminal/pass-passages';
const TRAVELLERS = [
  { passId: 7, displayName: 'Sami T.', productName: 'Réseau 30 jours', lastServiceDay: '2027-01-18' },
  { passId: 8, displayName: 'Leïla B.', productName: 'Réseau 30 jours', lastServiceDay: '2027-01-15' },
];
const answer = (reason: string, checkPhoto = false, received = true) => ({ signal: { accepted: reason === 'VALID', reason, checkPhoto }, received, unsent: received ? 0 : 1 });

describe('Titre QR devant la borne', () => {
  const open = (answers: Answers = {}) => Screen.open('MANAGER', '/exploitation/borne', { ...COUNTER, [PASSES]: TRAVELLERS, ...answers });

  it('devrait allumer le feu vert pour un téléphone valable', async () => {
    const s = await open({ [SCAN]: answer('VALID') });
    expect(s.one('#trialPasses').textContent).toContain('Sami T.');
    expect(s.one('#light').textContent).toContain('Présentez votre code');
    await s.press('#scan');
    expect(s.server.bodies(SCAN)).toEqual([{ passId: 7, presentation: 'PHONE', lineId: '4', sectionId: 'S01' }]);
    expect(s.one('#light').className).toContain('green');
    expect(s.one('#light').textContent).toContain('Montez');
    expect(s.one('#light').textContent).not.toContain('Sami');
    expect(s.has('#checkPhoto')).toBeFalse();
    expect(s.all('.rule .passed').length).toBe(6);
    expect(s.one('#passUpload').textContent).toContain('arrivé au serveur');
  });

  it('devrait demander de regarder la photo pour une feuille', async () => {
    const s = await open({ [SCAN]: answer('VALID', true) });
    await s.write('#presentation', 'PAPER');
    await s.press('#scan');
    expect(s.server.bodies(SCAN)).toEqual([{ passId: 7, presentation: 'PAPER', lineId: '4', sectionId: 'S01' }]);
    expect(s.one('#checkPhoto').textContent).toContain('regardez la photo');
  });

  it('devrait dire pourquoi le feu est rouge, puis tout effacer pour un autre voyageur', async () => {
    const s = await open({ [SCAN]: answer('ALREADY_USED', false, false) });
    await s.press('#scan');
    expect(s.one('#light').className).toContain('red');
    expect(s.one('#light').textContent).toContain('Déjà validé dans ce bus');
    expect(s.one('.rule .failed').textContent).toContain('Pas déjà passé');
    expect(s.one('#passUpload').textContent).toContain('attend le réseau');
    await s.press('#trialPasses li:last-child button');
    expect(s.has('.rule .failed')).toBeFalse();
    await s.write('#passLine', '20B');
    await s.write('#passStop', 'S02');
    await s.press('#scan');
    expect(s.server.bodies(SCAN).at(-1)).toEqual({ passId: 8, presentation: 'PHONE', lineId: '20B', sectionId: 'S02' });
  });

  it('devrait placer chaque refus à sa vérification', () => {
    expect(['FORGED', 'BLOCKED', 'STALE', 'EXPIRED', 'PLACE_NOT_COVERED', 'ALREADY_USED'].map(reason => failedPassStep(false, reason))).toEqual([0, 1, 2, 3, 4, 5]);
    expect(failedPassStep(true, 'VALID')).toBe(PASS_RULE_STEPS.length);
  });

  it("devrait le dire quand il n'y a aucun titre, ou quand la borne ne répond pas", async () => {
    const empty = await open({ [PASSES]: [] });
    expect(empty.one('#trialPasses').textContent).toContain('Aucun voyageur fictif');
    expect(empty.one<HTMLButtonElement>('#scan').disabled).toBeTrue();
  });

  it('devrait montrer une panne sans allumer le feu', async () => {
    const s = await open();
    s.server.refuse(SCAN, 503, '');
    await s.press('#scan');
    expect(s.has('.panel [role=alert]')).toBeTrue();
    expect(s.one('#light').className).not.toMatch(/green|red/);
  });
});
