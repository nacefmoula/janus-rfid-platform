import { CARD } from '../../../testing/answers/back-office';
import { CIVIL_CARD, COUNTER, ISSUE, JOURNAL, imageOf } from '../../../testing/answers/counter';
import { Screen } from '../../../testing/screen';
import { Answers } from '../../../testing/server';
import { RULE_STEPS, failedStep } from '../../core/utils/validation-rule';

const SIM = '/api/simulator/counter';
const PASSAGE = 'POST /api/simulator/terminal/passages';
const PASSES = 'GET /api/simulator/terminal/passes';
const CONTRACT = {
  index: 0,
  productCode: 'RESEAU-30',
  firstServiceDay: '2026-12-20',
  lastServiceDay: '2027-01-18',
  saleCounterCode: 'COUNTER-DEMO-01',
  saleNumber: 2,
};
const accepted = {
  decision: 'ACCEPTED',
  reason: 'SUBSCRIPTION_VALID',
  signal: { accepted: true, reason: 'SUBSCRIPTION_VALID' },
  contractIndex: 0,
  upload: { result: 'RECORDED', anomalies: [], reason: null },
  unsent: 0,
};
const refused = (reason: string) => ({
  ...accepted,
  decision: 'REJECTED',
  reason,
  signal: { accepted: false, reason },
  contractIndex: null,
  upload: null,
  unsent: 1,
});

describe("Borne d'essai", () => {
  const open = async (answers: Answers = {}) => {
    const s = await Screen.open('MANAGER', '/exploitation/borne', { ...COUNTER, [PASSES]: [], [imageOf(CARD)]: { ...CIVIL_CARD, contracts: [CONTRACT] }, ...answers });
    await s.press('#modeCard');
    return s;
  };

  it('devrait présenter une carte et montrer les six vérifications réussies', async () => {
    const s = await open({ [PASSAGE]: accepted });
    expect(s.one('#trialCards').textContent).toContain("Réseau 30 jours, jusqu'au 18");
    expect(s.all('.rule li').length).toBe(6);
    await s.press('#present');
    expect(s.server.bodies(PASSAGE)).toEqual([{ cardUid: CARD, lineId: '4', sectionId: 'S01', sectionSource: 'GPS' }]);
    expect(s.all('.rule .passed').length).toBe(6);
    expect(s.one('#uploadState').textContent).toContain('arrivé au serveur');
  });

  it("devrait montrer la vérification qui arrête la carte, puis l'effacer quand la ligne change", async () => {
    const s = await open({ [PASSAGE]: refused('ALREADY_VALIDATED') });
    await s.press('#present');
    expect(s.one('.rule .failed').textContent).toContain('Déjà validée');
    expect(s.all('.rule .passed').length).toBe(4);
    expect(s.one('#uploadState').textContent).toContain('attend le réseau');
    await s.write('#trialLine', '20B');
    expect(s.has('.rule .failed')).toBeFalse();
    await s.write('#trialStop', 'S02');
    await s.press('#present');
    expect(s.server.bodies(PASSAGE).at(-1)).toEqual({ cardUid: CARD, lineId: '20B', sectionId: 'S02', sectionSource: 'GPS' });
  });

  it('devrait placer un motif inconnu à la dernière vérification', () => {
    expect(failedStep(false, 'CARD_NOT_AUTHENTICATED')).toBe(0);
    expect(failedStep(false, 'NOUVEAU_MOTIF')).toBe(5);
    expect(failedStep(true, 'SUBSCRIPTION_VALID')).toBe(RULE_STEPS.length);
  });

  it("devrait créer une carte d'essai avec un abonnement, au prix du devis", async () => {
    let uid = '';
    const s = await open({
      [`POST ${SIM}/cards`]: request => {
        uid = (request.body as { cardUid: string }).cardUid;
        s.server.use({
          [`GET ${SIM}/journal`]: { ...JOURNAL, entries: [ISSUE, { ...ISSUE, saleNumber: 2, cardUid: uid }] },
          [imageOf(uid)]: { ...CIVIL_CARD, cardUid: uid, contracts: [CONTRACT] },
        });
        return { succeeded: true, refusal: null, equipmentFault: false, sale: null, duplicate: false };
      },
      [`POST ${SIM}/quotes`]: {
        isAllowed: true,
        refusal: null,
        amountMillimes: 60_000,
        firstServiceDay: '2026-12-22',
        lastServiceDay: '2027-01-20',
        truncatedByProfile: false,
      },
      [`POST ${SIM}/sales`]: { succeeded: true, refusal: null, equipmentFault: false, sale: null, duplicate: false },
    });
    await s.press('#addWithSubscription');
    expect(uid).toMatch(/^04[0-9A-F]{12}$/);
    expect(s.server.bodies(`POST ${SIM}/sales`)).toEqual([
      {
        cardUid: uid,
        productCode: 'RESEAU-30',
        firstServiceDay: null,
        expectedAmountMillimes: 60_000,
        expectedLastServiceDay: '2027-01-20',
        requestId: jasmine.any(String),
      },
    ]);
    expect(s.all('#trialCards li').length).toBe(2);
    expect(s.one('#trialCards [aria-current=true] b').textContent.replace(/\s/g, '')).toBe(uid);
  });

  it("devrait dire pourquoi une carte d'essai n'est pas créée ou un passage non présenté", async () => {
    const s = await open();
    s.server.refuse(`POST ${SIM}/cards`, 503, '').refuse(PASSAGE, 503, '');
    await s.press('#addWithout');
    expect(s.has('.panel [role=alert]')).toBeTrue();
    await s.press('#present');
    expect(s.has('.panel [role=alert]')).toBeTrue();
    expect(s.has('#uploadState')).toBeFalse();
  });

  it("devrait inviter à créer une carte quand il n'y en a aucune", async () => {
    const s = await open({ [`GET ${SIM}/journal`]: { ...JOURNAL, entries: [] } });
    expect(s.one('#trialCards').textContent).toContain("Aucune carte d'essai");
    expect(s.one<HTMLButtonElement>('#present').disabled).toBeTrue();
  });

  it('devrait montrer une erreur si le guichet de démonstration ne répond pas', async () => {
    const s = await Screen.open('MANAGER', '/compte', { ...COUNTER, [PASSES]: [] });
    s.server.refuse(`GET ${SIM}/journal`, 503, '');
    await s.go('/exploitation/borne');
    await s.press('#modeCard');
    expect(s.has('.panel [role=alert]')).toBeTrue();
  });
});
