import { CARD } from '../../../testing/answers/back-office';
import { CLOSED_TILL, CLOSING, COUNTER, ISSUE, JOURNAL, OPEN_TILL, TILL } from '../../../testing/answers/counter';
import { Screen } from '../../../testing/screen';
import { Answers } from '../../../testing/server';

const SIM = '/api/simulator/counter';

describe('Caisse du guichet', () => {
  const open = async (answers: Answers = {}) => Screen.open('COUNTER_CLERK', '/guichet/cartes', { ...COUNTER, ...answers });
  const till = async (answers: Answers = {}) => {
    const s = await open(answers);
    await s.press('#till');
    return s;
  };

  it("devrait montrer l'état de la caisse à l'accueil", async () => {
    const s = await open();
    expect(s.one('#till').textContent).toContain('Caisse ouverte');
    expect(s.one('#till').textContent).toContain('2 ventes');
  });

  it('devrait ouvrir la caisse avec le fond compté, et refuser une somme illisible', async () => {
    const s = await till({ [`GET ${TILL}`]: { ...CLOSED_TILL, lastClosing: CLOSING }, [`POST ${TILL}/openings`]: OPEN_TILL });
    expect(s.one('h1').textContent).toBe('Ouvrir la caisse');
    expect(s.text).toContain('Dernière clôture');

    await s.write('#tillFloat', 'cinquante');
    await s.press('#openTill');
    expect(s.one('#tillError').textContent).toContain('Écrivez une somme comme 50');
    expect(s.server.bodies(`POST ${TILL}/openings`)).toEqual([]);

    s.server.use({ [`GET ${TILL}`]: OPEN_TILL });
    await s.write('#tillFloat', '50');
    await s.press('#openTill');
    expect(s.server.bodies(`POST ${TILL}/openings`)).toEqual([{ requestId: jasmine.any(String), floatMillimes: 50_000 }]);
    expect(s.one('#till').textContent).toContain('Caisse ouverte');
    expect(s.has('#newCard')).toBeTrue();
  });

  it("devrait compter les billets et les pièces, puis montrer l'écart une fois la caisse clôturée", async () => {
    const s = await till({ [`POST ${TILL}/closings`]: CLOSING });
    expect(s.text).not.toContain('85,500');

    await s.write('#tillCard', '12');
    await s.press('[aria-label^="Un de plus"]', 0);
    await s.press('[aria-label^="Un de plus"]', 0);
    await s.press('[aria-label^="Un de moins"]', 0);
    const coin = s.one<HTMLInputElement>('#piece-500');
    coin.value = '-4';
    coin.dispatchEvent(new Event('change'));
    await s.settle();
    const note = s.one<HTMLInputElement>('#piece-5000');
    note.value = '7';
    note.dispatchEvent(new Event('change'));
    await s.settle();
    expect(s.texts('#tillTotal')).toEqual(['85 DT']);

    await s.write('#tillNote', ' Une pièce tombée ');
    await s.press('#closeTill');
    expect(s.server.bodies(`POST ${TILL}/closings`)).toEqual([
      { requestId: jasmine.any(String), pieces: { 50000: 1, 5000: 7 }, cardMillimes: 12_000, note: 'Une pièce tombée' },
    ]);
    expect(s.one('h1').textContent).toBe('Caisse clôturée');
    expect(s.one('#tillResult').textContent).toContain('85,500');
    await s.press('#tillHome');
    expect(s.one('h1').textContent).toContain('Que veut le client');
  });

  it('devrait garder le même identifiant quand la réponse se perd, et refuser un total de cartes illisible', async () => {
    const s = await till();
    await s.write('#tillCard', '12,5,0');
    await s.press('#closeTill');
    expect(s.one('#tillError').textContent).toContain('Total des cartes');

    s.server.refuse(`POST ${TILL}/closings`, 503, '');
    await s.write('#tillCard', '');
    await s.press('#closeTill');
    s.server.use({ [`POST ${TILL}/closings`]: CLOSING });
    await s.press('#closeTill');
    const [first, second] = s.server.bodies<{ requestId: string; cardMillimes: number }>(`POST ${TILL}/closings`);
    expect(second.requestId).toBe(first.requestId);
    expect(second.cardMillimes).toBe(0);
  });

  it("ne devrait pas clôturer tant que des ventes attendent l'envoi", async () => {
    const s = await till({
      [`GET ${SIM}/journal`]: { ...JOURNAL, unsent: 1, entries: [{ ...ISSUE, upload: 'NotSent', uploadResult: null }] },
      [`POST ${SIM}/sync`]: { sent: 0, unsent: 1, stopped: false },
    });
    expect(s.one<HTMLButtonElement>('#closeTill').disabled).toBeTrue();
    expect(s.text).toContain("Des ventes de cartes attendent l'envoi");
    await s.press('#tillBack');
    expect(s.has('#till')).toBeTrue();
  });

  it('devrait permettre de relire une caisse illisible', async () => {
    const s = await Screen.open('COUNTER_CLERK', '/compte', COUNTER);
    s.server.refuse(`GET ${TILL}`, 503, '');
    await s.go('/guichet/cartes');
    await s.press('#till');
    expect(s.has('[role=alert]')).toBeTrue();
    s.server.use({ [`GET ${TILL}`]: OPEN_TILL });
    await s.pressText('Réessayer');
    expect(s.has('#closeTill')).toBeTrue();
  });

  it('devrait faire ouvrir la caisse avant de vendre, mais laisser bloquer une carte perdue', async () => {
    const s = await open({ [`GET ${TILL}`]: CLOSED_TILL });
    expect(s.has('#tillClosed')).toBeTrue();
    await s.press('#newCard');
    expect(s.one('h1').textContent).toBe('Ouvrir la caisse');
    await s.press('#tillBack');
    await s.press('#lostCard');
    expect(s.has('#openTill')).toBeFalse();
    expect(s.has('#primary')).toBeTrue();
  });

  it("devrait montrer l'état réel quand la caisse a été clôturée depuis un autre écran", async () => {
    const s = await till();
    s.server.refuse(`POST ${TILL}/closings`, 409, 'till_not_open');
    s.server.use({ [`GET ${TILL}`]: CLOSED_TILL });
    await s.press('#closeTill');
    expect(s.has('#tillError')).toBeTrue();
    expect(s.has('#openTill')).toBeTrue();
  });

  it("ne devrait pas répondre à l'étape suivante avec un second clic parti trop tôt", async () => {
    const s = await open();
    await s.press('#newCard');
    await s.press('app-choice button');
    const button = s.one<HTMLButtonElement>('#primary');
    const heading = s.one('h1').textContent;
    button.click();
    button.click();
    await s.settle();
    expect(s.one('h1').textContent).not.toBe(heading);
    expect(s.one('li[aria-current]').textContent).toContain('Client');
  });

  describe('paiement par carte bancaire', () => {
    afterEach(() => localStorage.clear());

    const sold = { ...ISSUE, saleNumber: 2, type: 'SUBSCRIPTION_SALE', amountMillimes: 60_000, lineHash: 'ligne-2' };
    const sell = async (s: Screen) => {
      await s.press('#subscription');
      await s.write('#cardSelect', s.all<HTMLOptionElement>('#cardSelect option')[1].value);
      await s.press('#sell');
      await s.pressText('Réseau 30 jours', 'app-choice button');
      await s.press('#primary');
      await s.press('#payCard');
      expect(s.one('#primary').textContent).toContain('Payé par carte');
      s.server.use({ [`GET ${SIM}/journal`]: { ...JOURNAL, entries: [ISSUE, sold] } });
      await s.press('#primary');
    };
    const answers: Answers = {
      [`GET /api/cards/${CARD}/holder`]: { holderId: null },
      [`POST ${SIM}/quotes`]: {
        isAllowed: true,
        refusal: null,
        amountMillimes: 60_000,
        firstServiceDay: '2026-12-23',
        lastServiceDay: '2027-01-21',
        truncatedByProfile: false,
      },
      [`POST ${SIM}/sales`]: { succeeded: true, refusal: null, equipmentFault: false, sale: sold, duplicate: false },
    };

    it('devrait dire au serveur que la vente est payée par carte, sans envoyer de montant', async () => {
      const s = await open({ ...answers, [`POST ${TILL}/payments`]: null });
      await sell(s);
      expect(s.server.bodies(`POST ${TILL}/payments`)).toEqual([{ saleNumber: 2, method: 'CARD' }]);
    });

    it('devrait garder un paiement non enregistré et interdire la clôture jusque-là', async () => {
      const s = await open(answers);
      s.server.refuse(`POST ${TILL}/payments`, 503, '');
      await sell(s);
      await s.press('#nextClient');
      expect(s.one('#unrecorded').textContent).toContain('pas encore enregistrés : 1');
      await s.press('#till');
      expect(s.one<HTMLButtonElement>('#closeTill').disabled).toBeTrue();
      await s.press('#tillBack');

      s.server.use({ [`POST ${TILL}/payments`]: null });
      await s.press('#unrecorded button');
      expect(s.has('#unrecorded')).toBeFalse();
    });

    it('devrait envoyer après un rechargement de la page un paiement gardé avant', async () => {
      localStorage.setItem('janus.card-payments.COUNTER-DEMO-01', '[7, "x", -1]');
      const s = await open({ [`POST ${TILL}/payments`]: null });
      expect(s.server.bodies(`POST ${TILL}/payments`)).toEqual([{ saleNumber: 7, method: 'CARD' }]);
      expect(s.has('#unrecorded')).toBeFalse();
      expect(localStorage.getItem('janus.card-payments.COUNTER-DEMO-01')).toBeNull();
    });

    it('devrait ignorer un reste illisible', async () => {
      localStorage.setItem('janus.card-payments.COUNTER-DEMO-01', '{');
      const s = await open();
      expect(s.has('#unrecorded')).toBeFalse();
    });

    it('devrait refuser de valider une vente si la caisse vient de fermer', async () => {
      const s = await open(answers);
      await s.press('#subscription');
      await s.write('#cardSelect', s.all<HTMLOptionElement>('#cardSelect option')[1].value);
      s.server.use({ [`GET ${TILL}`]: CLOSED_TILL });
      await s.press('#sell');
      await s.pressText('Réseau 30 jours', 'app-choice button');
      await s.press('#primary');
      expect(s.one('#stepError').textContent).toContain('La caisse est fermée');
      expect(s.one<HTMLButtonElement>('#primary').disabled).toBeTrue();
    });

    it('devrait abandonner un paiement que le serveur refuse pour de bon', async () => {
      const s = await open(answers);
      s.server.refuse(`POST ${TILL}/payments`, 409, 'till_closed');
      await sell(s);
      await s.press('#nextClient');
      expect(s.has('#unrecorded')).toBeFalse();
    });
  });
});
