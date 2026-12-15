import { TestBed } from '@angular/core/testing';
import { routes } from '../../app.routes';
import { CounterJournalEntry } from '../../core/models/counter.model';
import { NotificationService } from '../../core/services/notification.service';
import { SessionService } from '../../core/services/session.service';
import { BASE, ReferentialHarness } from '../referential/shared/referential-harness.spec';
import { CounterComponent } from './counter.component';

const SIM = '/api/simulator/counter';
const CARD = '04AABBCCDDEEFF';
const OTHER = '04112233445566';
const DAY = '2026-12-15';
const UUID = /^[0-9a-f-]{36}$/;

const sale = (saleNumber: number, type: string, cardUid = CARD, change: Partial<CounterJournalEntry> = {}): CounterJournalEntry => ({
  saleNumber, type, cardUid, status: 'Confirmed', upload: 'NotSent', uploadResult: null, amountMillimes: 0, canonical: `ligne-${saleNumber}`,
  lineHash: `${type}-${saleNumber}`, signature: `sig-${saleNumber}`, abandonReason: null, ...change
});
const journal = (entries: CounterJournalEntry[] = [], change: object = {}) =>
  ({ counterCode: 'COUNTER-DEMO-01', journalPublicKey: 'k', online: true, stopped: false, unsent: entries.length, cards: 1, entries, ...change });
const ok = (entry: CounterJournalEntry) => ({ succeeded: true, refusal: null, equipmentFault: false, sale: entry, duplicate: false });
const refused = (refusal: string) => ({ succeeded: false, refusal, equipmentFault: false, sale: null, duplicate: false });
const profile = (profileCode: string, nature: string, status = 'ACTIVE') => ({ profileCode, nature, status, name: `Profil ${profileCode}` });
const image = (profileCode = 'CIVIL', cardUid = CARD) => ({
  cardUid, transactionCounter: 1, cardLastServiceDay: '2031-12-15', profile: { profileCode, lastServiceDay: null }, recentPassages: 0,
  contracts: [{ index: 0, productCode: 'R30', firstServiceDay: DAY, lastServiceDay: '2027-01-13', saleCounterCode: 'COUNTER-DEMO-01', saleNumber: 2 }]
});
const proof = (id: number, profileCode: string, lastValidDay: string, status = 'VALID') =>
  ({ id, profileCode, documentReference: `DOC-${id}`, issuer: null, lastValidDay, status });
const holder = (...proofs: object[]) =>
  ({ id: 7, erased: false, lastName: 'Trabelsi', firstName: 'Amel', birthDate: '2010-05-04', retentionEndsOn: '2027-12-15', proofs });

describe('CounterComponent', () => {
  let h: ReferentialHarness<CounterComponent>;
  let session: SessionService;
  let success: jasmine.Spy;

  const signIn = () => {
    session.setAdminToken('jeton-admin');
    h.refresh();
  };
  const readJournal = (entries: CounterJournalEntry[] = [], change: object = {}) => h.reply('GET', `${SIM}/journal`, journal(entries, change));
  const loseJournal = () => h.fail('GET', `${SIM}/journal`, 0, {});
  const readCard = (uid = CARD, profileCode = 'CIVIL') => h.reply('GET', `/api/simulator/cards/${uid}/image`, image(profileCode, uid));
  const catalog = (grid = true) => {
    h.reply('GET', `${BASE}/lines`, { serviceDay: DAY, lines: [] });
    h.reply('GET', `${BASE}/profiles?day=${DAY}`, {
      profiles: [profile('CIVIL', 'CIVIL'), profile('ECOLE', 'SCHOOL'), profile('GRATUIT', 'FREE'), profile('ANCIEN', 'CIVIL', 'INACTIVE')]
    });
    h.reply('GET', `${BASE}/products`, [{ code: 'R30', name: 'Réseau 30' }, { code: 'L3', name: 'Ligne 3' }, { code: 'X', name: 'Jamais vendu' }]);
    if (grid) {
      h.reply('GET', `${BASE}/price-grids?day=${DAY}`, {
        prices: [['R30', 'CIVIL'], ['L3', 'CIVIL'], ['R30', 'ECOLE']].map(([productCode, profileCode]) => ({ productCode, profileCode, priceMillimes: 1 }))
      });
    } else {
      h.fail('GET', `${BASE}/price-grids?day=${DAY}`, 404, { error: 'price_grid_not_found' });
    }
  };
  const ready = async (entries: CounterJournalEntry[] = [], change: object = {}) => {
    signIn();
    readJournal(entries, change);
    catalog();
    await h.settle();
  };
  const putCard = async (profileCode = 'CIVIL') => {
    await ready([sale(1, 'CARD_ISSUE')]);
    h.component.store.selectCard(CARD);
    readCard(CARD, profileCode);
    await h.settle();
  };
  const openHolder = async (...proofs: object[]) => {
    h.component.store.openHolder(7);
    h.reply('GET', `${BASE}/holders/7`, holder(...proofs));
    h.reply('GET', `${BASE}/holders/7/cards`, [{ cardUid: OTHER }]);
    await h.settle();
  };
  const quote = (change: object = {}) => {
    h.click('#saleQuote');
    return h.reply('POST', `${SIM}/quotes`, {
      isAllowed: true, refusal: null, amountMillimes: 35500, firstServiceDay: '2026-12-16', lastServiceDay: '2027-01-14', truncatedByProfile: false, ...change
    });
  };
  const errors = () => h.all('.form-error').map(e => e.textContent ?? '').join('|');

  beforeEach(() => {
    ReferentialHarness.configure();
    session = TestBed.inject(SessionService);
    success = spyOn(TestBed.inject(NotificationService), 'success');
    h = ReferentialHarness.create(CounterComponent);
  });

  afterEach(() => h.http.verify());

  describe('accès et état', () => {
    it('devrait être servi par la route /counter', async () => {
      expect(await routes.find(r => r.path === 'counter')!.loadComponent!()).toBe(CounterComponent);
    });

    it('ne devrait appeler aucune route sans session administrateur', () => {
      session.setTerminalToken('jeton-borne');
      h.refresh();
      expect(h.all('#adminRequired').length).toBe(1);
    });

    it('devrait expliquer l\'absence du guichet hors démonstration, sans lire le référentiel', () => {
      signIn();
      h.fail('GET', `${SIM}/journal`, 404, {});
      expect(h.all('#counterMissing').length).toBe(1);
      expect(errors()).toBe('');
    });

    it('devrait afficher une erreur de chargement dans l\'écran et permettre de réessayer', async () => {
      const toast = spyOn(TestBed.inject(NotificationService), 'error');
      signIn();
      h.fail('GET', `${SIM}/journal`, 503, { error: 'counter_simulator_unavailable' });
      expect(errors()).toContain('ne peut pas démarrer');
      h.click('#counterRetry');
      readJournal();
      h.fail('GET', `${BASE}/lines`, 500, { message: 'Panne' });
      expect(errors()).toContain('Panne');
      h.click('#counterRetry');
      readJournal();
      catalog(false);
      expect(errors()).toBe('');
      expect(toast).not.toHaveBeenCalled();
    });

    it('devrait couper puis rétablir le réseau', async () => {
      await ready();
      expect(h.text).toContain('journée du 15/12/2026');
      h.click('#networkToggle');
      expect(h.reply('PUT', `${SIM}/network`, { online: false }).request.body).toEqual({ online: false });
      readJournal([], { online: false });
      expect(h.one('#counterStatus').textContent).toContain('Hors réseau');
      h.click('#networkToggle');
      expect(h.reply('PUT', `${SIM}/network`, { online: true }).request.body).toEqual({ online: true });
      readJournal();
    });

    it('devrait envoyer les ventes et dire ce qui reste', async () => {
      await ready([sale(1, 'CARD_ISSUE')]);
      h.click('#syncButton');
      expect(h.one<HTMLButtonElement>('#syncButton').disabled).toBeTrue();
      h.reply('POST', `${SIM}/sync`, { status: 'UpToDate', accepted: 1, unsent: 0 });
      readJournal([sale(1, 'CARD_ISSUE', CARD, { upload: 'Accepted', uploadResult: 'RECORDED' })], { unsent: 0 });
      expect(success).toHaveBeenCalledWith('Ventes envoyées', '1 vente(s) reçue(s) par la plateforme, 0 à envoyer.');
      expect(h.one('#journalTable').textContent).toContain('Reçue (RECORDED)');

      h.click('#syncButton');
      h.reply('POST', `${SIM}/sync`, { status: 'Offline', accepted: 0, unsent: 3 });
      readJournal();
      expect(h.one('#commandError').textContent).toContain('3 à envoyer');
      h.click('#syncButton');
      h.fail('POST', `${SIM}/sync`, 502, { error: 'platform_refused' });
      expect(h.one('#commandError').textContent).toContain('a refusé la demande');
      h.click('#syncButton');
      h.reply('POST', `${SIM}/sync`, { status: 'Stopped', accepted: 0, unsent: 2 });
      readJournal([], { stopped: true });
      expect(h.one('#stopped').textContent).toContain('arrêté');
      expect(success).toHaveBeenCalledTimes(1);
    });

    it('devrait montrer les 50 dernières lignes du journal, la plus récente en premier', async () => {
      await ready([...Array.from({ length: 51 }, (_, i) => sale(i + 1, 'SUBSCRIPTION')), sale(52, 'AUTRE', CARD, { status: 'Abandoned' })]);
      const rows = h.all('#journalTable tbody tr');
      expect(rows.length).toBe(50);
      expect(rows[0].textContent).toContain('Abandonnée');
      expect(rows[0].textContent).not.toContain('À envoyer');
      expect(rows[1].textContent).toContain('ligne-51');
      expect(h.text).toContain('50 dernières lignes sur 52');
    });
  });

  describe('émission d\'une carte', () => {
    const issue = () => {
      h.click('#issueSubmit');
      readJournal();
      return h.expect('POST', `${SIM}/cards`);
    };

    it('devrait émettre une carte civile, puis la placer sur le lecteur', async () => {
      await ready();
      expect(h.all('#issueProfile option').length).toBe(3);
      const request = issue();
      const uid: string = request.request.body.cardUid;
      expect(uid).toMatch(/^04[0-9A-F]{12}$/);
      expect(request.request.body).toEqual({ requestId: jasmine.stringMatching(UUID), cardUid: uid, profileCode: 'CIVIL', holderId: null, proofId: null, proofLastValidDay: null });
      expect(h.one<HTMLButtonElement>('#issueSubmit').disabled).toBeTrue();
      request.flush({ cardUid: uid, outcome: ok(sale(1, 'CARD_ISSUE', uid)) });
      readJournal([sale(1, 'CARD_ISSUE', uid)]);
      readCard(uid);
      expect(h.one('#cardProfile').textContent).toContain('Profil CIVIL');
      expect(h.one('#contractsTable').textContent).toContain('Réseau 30');

      // La carte suivante a un autre UID.
      const next = issue().request.body;
      expect(next.cardUid).not.toBe(uid);
      expect(next.requestId).not.toBe(request.request.body.requestId);
    });

    it('devrait garder l\'UID quand la réponse se perd et que rien n\'est dans le journal', async () => {
      await ready();
      const first = issue();
      first.flush({}, { status: 504, statusText: 'Timeout' });
      readJournal();
      expect(errors()).toContain('rien n\'a été vendu');
      expect(issue().request.body).toEqual(first.request.body);
    });

    it('devrait retrouver dans le journal la carte dont la réponse s\'est perdue, sans la renvoyer', async () => {
      await ready();
      const request = issue();
      const uid = request.request.body.cardUid;
      request.flush({}, { status: 0, statusText: 'Réseau' });
      const entries = [sale(1, 'CARD_ISSUE', uid)];
      readJournal(entries);
      readJournal(entries);
      readCard(uid);
      expect(success).toHaveBeenCalledWith('Carte émise', jasmine.stringContaining(uid));
      expect(h.component.store.cardUid()).toBe(uid);
    });

    it('devrait reconnaître sa carte sur CARD_NOT_BLANK si une première demande est arrivée en retard', async () => {
      await ready();
      const request = issue();
      const uid = request.request.body.cardUid;
      request.flush({ cardUid: uid, outcome: refused('CARD_NOT_BLANK') });
      readJournal([sale(4, 'CARD_ISSUE', uid)]);
      readJournal([sale(4, 'CARD_ISSUE', uid)]);
      readCard(uid);
      expect(success).toHaveBeenCalledTimes(1);

      h.click('#issueSubmit');
      readJournal();
      h.reply('POST', `${SIM}/cards`, { cardUid: uid, outcome: refused('CARD_NOT_BLANK') });
      readJournal();
      expect(errors()).toContain('déjà personnalisée');
    });

    it('devrait exiger un justificatif valable du bon profil et l\'envoyer', async () => {
      await ready();
      h.type('#issueProfile', 'ECOLE');
      h.click('#issueSubmit');
      expect(errors()).toContain('exige un justificatif');
      await openHolder(proof(1, 'ECOLE', '2026-12-01', 'EXPIRED'), proof(2, 'ECOLE', '2027-08-31', 'WITHDRAWN'), proof(3, 'GRATUIT', '2027-08-31'));
      h.click('#issueSubmit');
      expect(h.all('#issueProof').length).toBe(0);
      await openHolder(proof(4, 'ECOLE', '2027-01-31'), proof(5, 'ECOLE', '2027-08-31'), proof(6, 'ECOLE', '2026-12-31'));
      expect(issue().request.body).toEqual(jasmine.objectContaining({ profileCode: 'ECOLE', holderId: 7, proofId: 5, proofLastValidDay: '2027-08-31' }));
    });

    it('devrait envoyer le justificatif choisi', async () => {
      await ready();
      h.type('#issueProfile', 'ECOLE');
      await openHolder(proof(4, 'ECOLE', '2027-01-31'), proof(5, 'ECOLE', '2027-08-31'));
      const select = h.one<HTMLSelectElement>('#issueProof');
      h.type('#issueProof', select.options[1].value);
      expect(issue().request.body.proofId).toBe(4);
    });

    it('ne devrait rattacher une carte civile au porteur ouvert que sur demande', async () => {
      await ready();
      await openHolder();
      const request = issue();
      expect(request.request.body.holderId).toBeNull();
      request.flush({ cardUid: CARD, outcome: refused('PROFILE_NOT_SOLD') });
      h.refresh();
      expect(errors()).toContain('ne peut pas être attribué');
      h.click('#issueLink');
      expect(issue().request.body).toEqual(jasmine.objectContaining({ holderId: 7, proofId: null, proofLastValidDay: null }));
    });
  });

  describe('vente d\'un abonnement', () => {
    it('devrait vendre exactement aux valeurs du devis', async () => {
      await putCard();
      expect(h.all<HTMLOptionElement>('#saleProduct option').map(o => o.value)).toEqual(['R30', 'L3']);
      expect(h.one('#saleDay').getAttribute('max')).toBe('2027-01-14');
      h.type('#saleProduct', 'L3');
      h.type('#saleDay', '2026-12-16');
      expect(quote({ truncatedByProfile: true }).request.body).toEqual({ cardUid: CARD, productCode: 'L3', firstServiceDay: '2026-12-16' });
      expect(h.one('#quote').textContent).toContain('35,500 TND');
      expect(h.one('#quote').textContent).toContain('du 16/12/2026 au 14/01/2027');
      expect(h.one('#quote').textContent).toContain('ramenée');
      h.click('#saleConfirm');
      readJournal([sale(1, 'CARD_ISSUE')]);
      const request = h.reply('POST', `${SIM}/sales`, ok(sale(2, 'SUBSCRIPTION')));
      expect(request.request.body).toEqual({
        requestId: jasmine.stringMatching(UUID), cardUid: CARD, productCode: 'L3', firstServiceDay: '2026-12-16', expectedAmountMillimes: 35500, expectedLastServiceDay: '2027-01-14'
      });
      readJournal([sale(1, 'CARD_ISSUE'), sale(2, 'SUBSCRIPTION')]);
      readCard();
      expect(success).toHaveBeenCalledWith('Abonnement vendu', `Vente n° 2, carte ${CARD}.`);
      expect(h.all('#saleConfirm').length).toBe(0);
    });

    it('devrait afficher un refus de devis ou une erreur, sans proposer la vente', async () => {
      await putCard();
      expect(quote({ isAllowed: false, refusal: 'CARD_FULL', amountMillimes: null }).request.body.firstServiceDay).toBeNull();
      expect(errors()).toContain('tous occupés');
      h.click('#saleQuote');
      h.fail('POST', `${SIM}/quotes`, 404, { error: 'card_not_in_simulator' });
      expect(errors()).toContain('n\'existe plus');
      expect(h.all('#saleConfirm').length).toBe(0);
    });

    it('devrait effacer le devis si le produit, la journée ou la carte change, et abandonner un devis en cours', async () => {
      await putCard();
      quote();
      h.type('#saleProduct', 'L3');
      expect(h.all('#quote').length).toBe(0);
      quote();
      h.type('#saleDay', '2026-12-20');
      expect(h.all('#quote').length).toBe(0);
      h.click('#saleQuote');
      const late = h.expect('POST', `${SIM}/quotes`);
      h.component.store.selectCard(OTHER);
      readCard(OTHER);
      expect(late.cancelled).toBeTrue();
      quote();
      h.component.store.selectCard(CARD);
      readCard();
      expect(h.all('#quote').length).toBe(0);
    });

    it('devrait exiger un nouveau devis après QUOTE_CHANGED, sans revendre seul', async () => {
      await putCard();
      quote();
      h.click('#saleConfirm');
      readJournal([sale(1, 'CARD_ISSUE')]);
      h.reply('POST', `${SIM}/sales`, refused('QUOTE_CHANGED'));
      expect(errors()).toContain('nouveau devis');
      expect(h.all('#saleConfirm').length).toBe(0);
      expect(success).not.toHaveBeenCalled();
    });

    it('ne devrait rien envoyer si le journal est illisible avant la vente', async () => {
      await putCard();
      quote();
      h.click('#saleConfirm');
      loseJournal();
      expect(errors()).toContain('Serveur injoignable');
      expect(h.component.store.unverified()).toBeNull();
    });

    it('devrait dire que rien n\'est vendu quand le guichet n\'a pas pu lire son catalogue', async () => {
      await putCard();
      quote();
      h.click('#saleConfirm');
      readJournal([sale(1, 'CARD_ISSUE')]);
      h.fail('POST', `${SIM}/sales`, 503, { error: 'platform_unreachable' });
      expect(errors()).toContain('Rien n\'a été vendu');
      expect(h.component.store.unverified()).toBeNull();
    });

    it('devrait bloquer toute écriture tant que l\'issue est inconnue, puis retrouver la vente', async () => {
      await putCard();
      quote();
      h.click('#saleConfirm');
      const before = [sale(1, 'CARD_ISSUE'), sale(2, 'SUBSCRIPTION')];
      readJournal(before);
      h.fail('POST', `${SIM}/sales`, 0, {});
      loseJournal();
      await h.settle();
      expect(h.one('#unverified').textContent).toContain('Abonnement');
      for (const button of ['#issueSubmit', '#renewSubmit', '#saleQuote', '#cardSelect']) {
        expect(h.one<HTMLButtonElement>(button).disabled).withContext(button).toBeTrue();
      }
      h.component.store.write('SUBSCRIPTION', { cardUid: CARD }, () => fail('aucun envoi attendu')!).subscribe(() => fail('aucune écriture attendue'));
      h.click('#verify');
      loseJournal();
      expect(h.all('#unverified').length).toBe(1);

      h.click('#verify');
      const after = [...before, sale(3, 'SUBSCRIPTION')];
      readJournal(after);
      readJournal(after);
      readCard();
      expect(success).toHaveBeenCalledWith('Opération retrouvée', 'La vente n° 3 avait bien été enregistrée.');
      expect(h.all('#unverified').length).toBe(0);
    });

    it('ne devrait pas prendre une vente ancienne, d\'une autre carte, d\'un autre type ou abandonnée pour la vente perdue', async () => {
      await putCard();
      quote();
      h.click('#saleConfirm');
      const before = [sale(1, 'CARD_ISSUE'), sale(2, 'SUBSCRIPTION')];
      readJournal(before);
      h.fail('POST', `${SIM}/sales`, 502, {});
      readJournal([...before, sale(3, 'SUBSCRIPTION', OTHER), sale(4, 'PROFILE_RENEWAL'), sale(5, 'SUBSCRIPTION', CARD, { status: 'Abandoned' })]);
      expect(errors()).toContain('rien n\'a été vendu');
      expect(success).not.toHaveBeenCalled();
      expect(h.one<HTMLButtonElement>('#saleQuote').disabled).toBeFalse();
    });

    it('devrait garder le requestId d\'une vente sans réponse jusqu\'à celle du guichet, même après un nouveau devis', async () => {
      await putCard();
      const sell = (entries: CounterJournalEntry[]) => {
        quote();
        h.click('#saleConfirm');
        readJournal(entries);
        return h.expect('POST', `${SIM}/sales`);
      };
      const issued = [sale(1, 'CARD_ISSUE')];
      const first = sell(issued);
      const id = first.request.body.requestId;
      first.flush({}, { status: 504, statusText: 'Timeout' });
      readJournal(issued);
      expect(errors()).toContain('rien n\'a été vendu');

      // La première demande arrive en retard (vente n° 2), puis la seconde réponse se perd aussi : la vente est retrouvée.
      const late = [...issued, sale(2, 'SUBSCRIPTION')];
      const second = sell(late);
      expect(second.request.body.requestId).toBe(id);
      second.flush({}, { status: 504, statusText: 'Timeout' });
      readJournal(late);
      readJournal(late);
      readCard();
      expect(success).toHaveBeenCalledWith('Abonnement vendu', `Vente n° 2, carte ${CARD}.`);

      // Retrouvée, refusée ou vendue : la demande est close, la suivante est une autre vente.
      const third = sell(late);
      const thirdId = third.request.body.requestId;
      expect(thirdId).not.toBe(id);
      third.flush(refused('QUOTE_CHANGED'));
      h.refresh();
      const fourth = sell(late);
      const fourthId = fourth.request.body.requestId;
      expect(fourthId).not.toBe(thirdId);
      fourth.flush({ ...ok(sale(3, 'SUBSCRIPTION')), duplicate: true });
      readJournal(late);
      readCard();
      expect(success).toHaveBeenCalledTimes(2);
      expect(sell(late).request.body.requestId).not.toBe(fourthId);
    });

    it('devrait donner un autre requestId à une demande différente ou après la fin de la session', async () => {
      await putCard();
      const lose = () => {
        h.click('#saleConfirm');
        readJournal();
        const request = h.fail('POST', `${SIM}/sales`, 504, {});
        readJournal();
        return request.request.body.requestId;
      };
      quote();
      const first = lose();
      quote({ amountMillimes: 40000 });
      expect(lose()).not.toBe(first);
      quote();
      expect(lose()).toBe(first);
      session.clearTokens();
      h.refresh();
      await putCard();
      quote();
      expect(lose()).not.toBe(first);
    });

    it('devrait dire qu\'aucun abonnement n\'est vendu à ce profil', async () => {
      await putCard('GRATUIT');
      expect(h.all('#saleProduct').length).toBe(0);
      expect(h.text).toContain('Aucun abonnement n\'est vendu');
    });
  });

  it('devrait proposer au renouvellement le profil de la carte, pas un autre', async () => {
    await putCard('ECOLE');
    expect(h.one<HTMLSelectElement>('#renewProfile').value).toBe('ECOLE');
    expect(h.one<HTMLSelectElement>('#issueProfile').value).toBe('CIVIL');
  });

  it('devrait renouveler le profil de la carte choisie', async () => {
    await putCard();
    await openHolder(proof(3, 'GRATUIT', '2027-03-01'));
    h.type('#renewProfile', 'GRATUIT');
    await h.settle();
    h.click('#renewSubmit');
    readJournal([sale(1, 'CARD_ISSUE')]);
    const request = h.reply('POST', `${SIM}/profile-renewals`, ok(sale(2, 'PROFILE_RENEWAL')));
    expect(request.request.body).toEqual({ requestId: jasmine.stringMatching(UUID), cardUid: CARD, profileCode: 'GRATUIT', holderId: 7, proofId: 3, proofLastValidDay: '2027-03-01' });
    readJournal([sale(1, 'CARD_ISSUE'), sale(2, 'PROFILE_RENEWAL')]);
    readCard(CARD, 'GRATUIT');
    expect(success).toHaveBeenCalledWith('Profil renouvelé', jasmine.stringContaining('Profil GRATUIT'));
  });

  it('devrait choisir une carte dans la liste, la plus récente en premier, et dire si elle n\'existe plus', async () => {
    await ready([sale(1, 'CARD_ISSUE'), sale(2, 'CARD_ISSUE', OTHER), sale(3, 'CARD_ISSUE', '04FF', { status: 'Abandoned' })]);
    const options = h.all<HTMLOptionElement>('#cardSelect option');
    expect(options.map(o => o.textContent)).toEqual(['Aucune carte', OTHER, CARD]);
    h.type('#cardSelect', options[2].value);
    h.fail('GET', `/api/simulator/cards/${CARD}/image`, 404, { error: 'card_not_in_simulator' });
    expect(errors()).toContain('Émettez une nouvelle carte');
  });

  it('devrait relire le journal et la carte après une limite de débit', async () => {
    await putCard();
    h.component.store.refreshJournal();
    h.fail('GET', `${SIM}/journal`, 429, {});
    h.component.store.selectCard(CARD);
    h.fail('GET', `/api/simulator/cards/${CARD}/image`, 429, {});
    expect(errors()).toContain('Trop de requêtes');
    h.click('#counterRetry');
    readJournal([sale(1, 'CARD_ISSUE')]);
    readCard();
    expect(errors()).toBe('');
    h.component.retry();
    readJournal([sale(1, 'CARD_ISSUE')]);
  });

  describe('porteurs', () => {
    it('devrait chercher un porteur avec le nom dans le corps, jamais dans l\'URL', async () => {
      await ready();
      h.type('#searchName', ' T ');
      h.click('#searchSubmit');
      expect(errors()).toContain('au moins 2 lettres');
      h.type('#searchName', ' Trab ');
      h.type('#searchBirthDate', '2010-05-04');
      h.click('#searchSubmit');
      const request = h.reply('POST', `${BASE}/holders/search`, { items: [{ ...holder(), id: 7 }], totalCount: 30 });
      expect(request.request.body).toEqual({ lastName: 'Trab', birthDate: '2010-05-04' });
      expect(h.one('#searchCount').textContent).toContain('1 porteurs affichés sur 30');
      h.click('.search-result');
      h.reply('GET', `${BASE}/holders/7`, holder(proof(1, 'ECOLE', '2027-08-31'), proof(2, 'ECOLE', '2025-08-31', 'EXPIRED')));
      h.reply('GET', `${BASE}/holders/7/cards`, [{ cardUid: OTHER }]);
      expect(h.one('#holderIdentity').textContent).toContain('Trabelsi Amel');
      expect(h.one('#holderCards').textContent).toContain(OTHER);
      expect(h.one('#proofsTable').textContent).toContain('Expiré');
      h.click('#holderClose');
      expect(h.text).not.toContain('Trabelsi');
      expect(h.all('#searchCount').length).toBe(0);
    });

    it('devrait dire qu\'aucun porteur ne correspond', async () => {
      await ready();
      h.type('#searchName', 'Zz');
      h.click('#searchSubmit');
      expect(h.reply('POST', `${BASE}/holders/search`, { items: [], totalCount: 0 }).request.body.birthDate).toBeNull();
      expect(h.one('#searchCount').textContent).toContain('Aucun porteur');
    });

    it('devrait créer un porteur et garder le même requestId au nouvel essai', async () => {
      await ready();
      h.click('#holderNew');
      await h.settle();
      h.click('#holderSave');
      expect(errors()).toContain('obligatoires');
      h.type('#holderLastName', 'Trabelsi');
      h.type('#holderFirstName', 'Amel');
      h.type('#holderBirthDate', '2010-05-04');
      h.click('#holderSave');
      const first = h.fail('POST', `${BASE}/holders`, 0, {});
      expect(errors()).toContain('Serveur injoignable');
      h.click('#holderSave');
      const second = h.reply('POST', `${BASE}/holders`, holder());
      expect(second.request.body).toEqual({ requestId: first.request.body.requestId, lastName: 'Trabelsi', firstName: 'Amel', birthDate: '2010-05-04' });
      h.reply('GET', `${BASE}/holders/7`, holder());
      h.reply('GET', `${BASE}/holders/7/cards`, []);
      expect(h.one('#holderCards').textContent).toContain('aucune vente reçue');

      h.click('#holderClose');
      h.click('#holderNew');
      expect(h.component.store.holder()).toBeNull();
      h.click('#holderCancel');
      expect(h.all('#holderForm').length).toBe(0);
    });

    it('devrait demander la fin du document pour une gratuité seulement', async () => {
      await ready();
      await openHolder();
      h.click('#proofNew');
      await h.settle();
      h.click('#proofSave');
      expect(errors()).toContain('la référence du document sont obligatoires');
      h.type('#proofProfile', 'GRATUIT');
      await h.settle();
      h.type('#proofReference', 'AB-1');
      h.click('#proofSave');
      expect(errors()).toContain('fin du document');
      h.type('#proofEnd', '2027-03-01');
      h.click('#proofSave');
      const first = h.fail('POST', `${BASE}/holders/7/proofs`, 400, { error: 'proof_expired' });
      expect(first.request.body).toEqual(jasmine.objectContaining({ profileCode: 'GRATUIT', documentReference: 'AB-1', issuer: null, validUntil: '2027-03-01' }));
      expect(errors()).toContain('déjà expiré');

      // Une fin saisie puis rendue inutile par un changement de profil n'est pas envoyée.
      h.type('#proofProfile', 'ECOLE');
      h.type('#proofIssuer', ' Lycée ');
      h.click('#proofSave');
      const second = h.reply('POST', `${BASE}/holders/7/proofs`, proof(9, 'ECOLE', '2027-08-31'));
      expect(second.request.body).toEqual({
        requestId: first.request.body.requestId, profileCode: 'ECOLE', documentReference: 'AB-1', issuer: 'Lycée', validUntil: null
      });
      h.reply('GET', `${BASE}/holders/7`, holder(proof(9, 'ECOLE', '2027-08-31')));
      h.reply('GET', `${BASE}/holders/7/cards`, []);
      expect(h.one('#proofsTable').textContent).toContain('DOC-9');
      expect(h.all('#proofForm').length).toBe(0);
    });

    it('devrait afficher l\'erreur d\'un dossier illisible', async () => {
      await ready();
      h.component.store.openHolder(8);
      h.fail('GET', `${BASE}/holders/8`, 404, { error: 'holder_not_found' });
      expect(h.expect('GET', `${BASE}/holders/8/cards`).cancelled).toBeTrue();
      expect(errors()).toContain('n\'existe pas');
    });

    it('devrait effacer toute donnée personnelle et abandonner les lectures à la fin de la session', async () => {
      await ready();
      await openHolder();
      expect(h.text).toContain('Trabelsi');
      h.component.store.selectCard(CARD);
      const reading = h.expect('GET', `/api/simulator/cards/${CARD}/image`);
      session.clearTokens();
      h.refresh();
      expect(reading.cancelled).toBeTrue();
      expect(h.component.store.holder()).toBeNull();
      expect(h.component.store.holderCards()).toEqual([]);
      signIn();
      readJournal();
      catalog();
      expect(h.text).not.toContain('Trabelsi');
    });

    it('devrait abandonner la lecture d\'un dossier en quittant la page', async () => {
      await ready();
      h.component.store.openHolder(7);
      const reading = [h.expect('GET', `${BASE}/holders/7`), h.expect('GET', `${BASE}/holders/7/cards`)];
      h.fixture.destroy();
      expect(reading.every(r => r.cancelled)).toBeTrue();
    });
  });
});
