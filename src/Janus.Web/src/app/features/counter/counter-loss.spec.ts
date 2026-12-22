import { TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CounterJournalEntry } from '../../core/models/counter.model';
import { PermissionService } from '../../core/services/permission.service';
import { SessionService } from '../../core/services/session.service';
import { BASE, ReferentialHarness } from '../referential/shared/referential-harness.spec';
import { CounterComponent } from './counter.component';
import { PAGE_RETRY_MS } from './shared/counter-store';
import { LossFlow } from './shared/loss-flow';

const SIM = '/api/simulator/counter';
const LOST = '04AABBCCDDEEFF';
const NEW = '04112233445566';
const LIST = `${BASE}/replacements/incomplete`;
const DAY = '2026-12-15';

/** Vente du journal ; le client est le 8e champ de la ligne signée, la carte remplacée le 19e. */
const sale = (saleNumber: number, type: string, cardUid: string, { lost = '', kept = false } = {}): CounterJournalEntry => ({
  saleNumber, type, cardUid, status: 'Confirmed', upload: kept ? 'NotSent' : 'Accepted', uploadResult: kept ? null : 'RECORDED', amountMillimes: 0,
  canonical: ['JANUS-SALE/1', 'C', saleNumber, 0, 0, type, cardUid, '', ...Array(10).fill(''), lost, 0].join('|'),
  lineHash: `${type}-${saleNumber}`, signature: 's', abandonReason: null
});
const journal = (entries: CounterJournalEntry[] = [], change: object = {}) =>
  ({ counterCode: 'C', startedAt: 'T1', journalPublicKey: 'k', online: true, stopped: false, unsent: 0, cards: 1, entries, ...change });
const plan = (change: object = {}) => ({
  cardUid: LOST, reason: 'LOST', profile: { profileCode: 'CIVIL', holderId: null, proofId: null },
  contracts: [{ productCode: 'R30', firstServiceDay: '2026-12-15', lastServiceDay: '2027-01-10' }],
  newCardFeeMillimes: 5000, newCardFeeCharged: false, replacementCardUid: null, unreceivedContracts: 0, ...change
});
const good = (type: string) => ({ succeeded: true, refusal: null, equipmentFault: false, sale: sale(9, type, NEW), duplicate: false });
const bad = (refusal: string | null) => ({ succeeded: false, refusal, equipmentFault: false, sale: null, duplicate: false });
const proof = (id: number, lastValidDay: string, status = 'VALID') =>
  ({ id, profileCode: 'ECOLE', documentReference: `DOC-${id}`, issuer: null, lastValidDay, status });
const person = { id: 7, lastName: 'Trabelsi', firstName: 'Amel', birthDate: '2010-05-04' };
const school = { profile: { profileCode: 'ECOLE', holderId: 7, proofId: null } };

describe('CounterComponent, carte perdue ou volée', () => {
  let h: ReferentialHarness<CounterComponent>;

  const list = (items: object[] = [], nextAfter: number | null = null, after?: number) =>
    h.reply('GET', after === undefined ? LIST : `${LIST}?after=${after}`, { items, nextAfter });
  const readJournal = (entries: CounterJournalEntry[] = [], change: object = {}) => h.reply('GET', `${SIM}/journal`, journal(entries, change));
  const readPlan = (change: object = {}) => h.reply('GET', `/api/cards/${LOST}/replacement-plan`, plan(change));
  const readHolder = (...proofs: object[]) => h.reply('GET', `${BASE}/holders/7`, { ...person, erased: false, retentionEndsOn: null, proofs });
  const open = async (entries: CounterJournalEntry[] = [], change: object = {}) => {
    TestBed.inject(SessionService).setAdminToken('jeton-admin');
    h.refresh();
    readJournal(entries, change);
    h.reply('GET', `${BASE}/lines`, { serviceDay: DAY, lines: [] });
    h.reply('GET', `${BASE}/profiles?day=${DAY}`, {
      profiles: [['CIVIL', 'CIVIL', 'Civil'], ['ECOLE', 'SCHOOL', 'Scolaire']].map(([profileCode, nature, name]) => ({ profileCode, nature, name, status: 'ACTIVE' }))
    });
    h.reply('GET', `${BASE}/products`, [{ code: 'R30', name: 'Réseau 30', wholeNetwork: true, lines: [], variant: 'ALL_DAYS' }]);
    h.reply('GET', `${BASE}/price-grids?day=${DAY}`, { prices: [] });
    await h.settle();
  };
  const choose = (label: string) => {
    const button = h.all<HTMLButtonElement>('app-choice button').find(b => b.querySelector('strong')!.textContent!.includes(label));
    if (!button) throw new Error(`Choix absent : ${label}`);
    expect(button.disabled).withContext(label).toBeFalse();
    button.click();
    h.refresh();
  };
  const primary = () => h.one<HTMLButtonElement>('#primary');
  const next = async (label: string) => {
    expect(primary().textContent!.trim()).toBe(label);
    expect(primary().disabled).withContext(label).toBeFalse();
    primary().click();
    h.refresh();
    await h.settle();
  };
  const title = () => h.one('h1').textContent!.replace(/\s+/g, ' ').trim();
  /** Le vrai geste de l'agent : le numéro noté par le client, avec des espaces et en minuscules. */
  const findByNumber = async (status = 'Active', holderId?: number) => {
    h.click('#lostCard');
    choose('Avec le numéro de la carte');
    h.type('#lostNumber', '04aa bbcc ddee ff');
    await next('Chercher la carte');
    h.reply('GET', `/api/cards/${LOST}`, { status });
    if (status !== 'Active') return;
    if (holderId) h.reply('GET', `/api/cards/${LOST}/holder`, { holderId });
    else h.fail('GET', `/api/cards/${LOST}/holder`, 404, { error: 'card_holder_not_found' });
  };
  const atDeclaration = async (entries: CounterJournalEntry[] = [], change: object = {}) => {
    await open(entries, change);
    list();
    await findByNumber();
    choose('Carte n° 04AA BBCC DDEE FF');
    await next('Continuer');
  };
  const confirmLoss = async (reason: 'Perdue' | 'Volée' = 'Perdue') => {
    choose(reason);
    h.click('#confirmLoss');
    await next(`Déclarer la carte ${reason.toLowerCase()}`);
    return h.expect('POST', `/api/cards/${LOST}/loss-declarations`);
  };
  /** Remplacement ouvert depuis l'accueil, plan lu. */
  const resuming = async (change: object = {}, entries: CounterJournalEntry[] = []) => {
    await open(entries);
    list([{ lostCardUid: LOST, replacementCardUid: NEW, state: 'READY' }]);
    h.click('#incomplete button');
    readPlan({ replacementCardUid: NEW, ...change });
  };
  /** Client d'accord, frais encaissés, demande partie. */
  const pay = async () => {
    h.click('#agreed');
    await h.settle();
    await next('J\'ai encaissé 5,000 TND');
    return h.expect('POST', `${SIM}/replacements`);
  };
  const answer = (request: { flush: (body: object) => void }, outcomes: object[], change: object = {}) => {
    request.flush({ newCardUid: NEW, resumed: false, unreceivedContracts: 0, outcomes, ...change });
    h.refresh();
  };
  const lose = (request: { flush: (body: object, options: object) => void }) => {
    request.flush({}, { status: 504, statusText: 'Error' });
    h.refresh();
  };

  beforeEach(() => {
    ReferentialHarness.configure();
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    h = ReferentialHarness.create(CounterComponent);
  });

  afterEach(() => h.http.verify());

  describe('accueil', () => {
    it('devrait suivre la liste jusqu\'à la dernière page, même après une page vide', async () => {
      await open();
      list([], 200);
      list([{ lostCardUid: LOST, replacementCardUid: NEW, state: 'READY' }, { lostCardUid: '04FF', replacementCardUid: '04FE', state: 'WAITING' }], 400, 200);
      expect(h.all('#incomplete').length).withContext('liste pas encore complète').toBe(0);
      list([], null, 400);
      expect(h.all('#incomplete li').length).toBe(1);
      expect(h.one('#incomplete').textContent).toContain('0411 2233 4455 66');
      expect(h.one('#waitingReplacements').textContent).toContain(': 1.');
    });

    it('devrait relire une page refusée pour trop de requêtes, et proposer de réessayer après un échec', fakeAsync(() => {
      void open();
      tick();
      h.refresh();
      h.fail('GET', LIST, 429, {});
      tick(PAGE_RETRY_MS);
      h.fail('GET', LIST, 500, {});
      expect(h.one('#incompleteError').textContent).toContain('n\'a pas pu être lue');
      h.click('#retryIncomplete');
      list();
      expect(h.all('#incompleteError').length).toBe(0);
    }));

    it('devrait compléter la liste avec le journal : émission sans frais à terminer, frais enregistrés terminés', async () => {
      await open([sale(1, 'CARD_ISSUE', NEW, { lost: LOST }), sale(2, 'CARD_ISSUE', '0401', { lost: '0402' }), sale(3, 'NEW_CARD_FEE', '0401', { lost: '0402', kept: true }), sale(4, 'CARD_ISSUE', '0403')], { stopped: true });
      expect(h.all('#incomplete li').length).withContext('journal seul').toBe(1);
      list([{ lostCardUid: LOST, replacementCardUid: NEW, state: 'READY' }, { lostCardUid: '0402', replacementCardUid: '0401', state: 'READY' }]);
      expect(h.all('#incomplete li').length).withContext('sans doublon, ni ce qui est fini ici').toBe(1);
      expect(h.one('#incomplete li').textContent).toContain('0411 2233 4455 66');
    });

    it('devrait garder à terminer un remplacement dont une vente en retard arrive après les frais reçus', async () => {
      await open([sale(1, 'CARD_ISSUE', NEW, { lost: LOST }), sale(2, 'NEW_CARD_FEE', NEW, { lost: LOST })]);
      expect(h.all('#incomplete').length).toBe(0);
      list([{ lostCardUid: LOST, replacementCardUid: NEW, state: 'READY' }]);
      expect(h.all('#incomplete li').length).toBe(1);
    });

    it('ne devrait pas proposer la déclaration sans son droit', async () => {
      const can = PermissionService.prototype.can;
      spyOn(TestBed.inject(PermissionService), 'can').and.callFake(function (this: PermissionService, p) { return p !== 'counter.declareLoss' && can.call(TestBed.inject(PermissionService), p); });
      await open();
      list();
      expect(h.all('#newCard').length).toBe(1);
      expect(h.all('#lostCard').length).toBe(0);
    });

    it('devrait avertir quand le guichet a redémarré avec des ventes non envoyées', async () => {
      await open([sale(1, 'CARD_ISSUE', NEW, { kept: true }), sale(2, 'SUBSCRIPTION', NEW, { kept: true })]);
      h.http.match(LIST);
      h.reply('POST', `${SIM}/sync`, { status: 'Completed', accepted: 0, unsent: 0 });
      readJournal([], { startedAt: 'T2' });
      expect(h.one('#restarted').textContent!.replace(/\s+/g, ' ')).toContain('a redémarré : 2 ventes non envoyées et les cartes virtuelles sont perdues. Ce qui a été encaissé pour elles n\'est pas enregistré : prévenez le responsable.');
      list();
      h.click('#restartRead');
      expect(h.all('#restarted').length).toBe(0);
    });

    it('ne devrait pas avertir d\'un redémarrage sans vente en attente, ni d\'un envoi normal', async () => {
      await open([sale(1, 'CARD_ISSUE', NEW, { kept: true })]);
      h.http.match(LIST);
      h.reply('POST', `${SIM}/sync`, { status: 'Completed', accepted: 1, unsent: 0 });
      readJournal([sale(1, 'CARD_ISSUE', NEW)]);
      expect(h.all('#restarted').length).toBe(0);
      list();
      h.click('#networkToggle');
      h.reply('PUT', `${SIM}/network`, { online: false });
      readJournal([], { startedAt: 'T2' });
      expect(h.all('#restarted').length).toBe(0);
    });
  });

  describe('retrouver la carte', () => {
    it('devrait montrer les cartes du client avec leur état et ce qui est possible', async () => {
      await open();
      list([{ lostCardUid: '0403', replacementCardUid: '0404', state: 'READY' }]);
      h.click('#lostCard');
      expect(primary().disabled).toBeTrue();
      choose('Avec le nom du client');
      h.type('#lostName', 'T');
      await next('Chercher le client');
      expect(h.one('#stepError').textContent).toContain('au moins 2 lettres');
      h.type('#lostName', 'Trabelsi');
      await next('Chercher le client');
      const search = h.reply('POST', `${BASE}/holders/search`, { items: [person], totalCount: 1 });
      expect(search.request.body).toEqual({ lastName: 'Trabelsi', birthDate: null });
      expect(primary().disabled).toBeTrue();
      choose('Amel Trabelsi');
      const card = (cardUid: string, state: string, replacementCardUid: string | null = null) => ({ cardUid, state, replacementCardUid });
      h.reply('GET', `${BASE}/holders/7/cards`, [card(LOST, 'USABLE'), card('0401', 'LOST'), card('0402', 'STOLEN', NEW), card('0403', 'LOST', '0404'), card('0405', 'BLOCKED')]);
      choose('04AA BBCC');
      expect(primary().disabled).withContext('le nom du client doit être lu avant de déclarer').toBeTrue();
      readHolder();
      expect(h.one('#lostCards h2').textContent).toBe('Cartes au nom de Amel Trabelsi');
      const rows = h.all<HTMLButtonElement>('#lostCards button').map(b => [b.querySelector('.detail')!.textContent, b.disabled]);
      expect(rows).toEqual([
        ['En service', false], ['Carte bloquée, à remplacer', false], ['Remplacée par la carte n° 0411 2233 4455 66', true],
        ['Remplacement à terminer', false], ['Bloquée par le responsable. Adressez le client au responsable. Si la carte est perdue ou volée, il la déclare d\'abord ; vous pourrez ensuite la remplacer ici.', true]
      ]);
      expect(primary().textContent).toContain('Continuer');
      choose('Carte n° 0403');
      expect(primary().textContent).toContain('Reprendre le remplacement');
      choose('Carte n° 0401');
      await next('Remplacer cette carte');
      h.expect('GET', '/api/cards/0401/replacement-plan');
      expect(h.all('#planReading').length).toBe(1);
    });

    it('devrait retrouver une carte sans nom par son numéro et montrer son état', async () => {
      await open();
      list();
      h.click('#lostCard');
      choose('Avec le numéro de la carte');
      expect(h.one('#noNumber').textContent).toContain('Sans nom ni numéro');
      h.type('#lostNumber', '04AA B');
      await next('Chercher la carte');
      expect(h.one('#stepError').textContent).toContain('de 8 à 20 caractères');
      h.type('#lostNumber', '04aa-bbcc ddee ff');
      await next('Chercher la carte');
      h.reply('GET', `/api/cards/${LOST}`, { status: 'Active' });
      h.fail('GET', `/api/cards/${LOST}/holder`, 404, {});
      expect(h.one('#lostCards').textContent).toContain('En service');
      expect(primary().disabled).withContext('la carte doit être choisie').toBeTrue();
      h.type('#lostNumber', '04AABBCCDDEE00');
      expect(h.all('#lostCards').length).toBe(0);
    });

    for (const [reason, status, detail] of [['LOST', 200, 'Carte bloquée, à remplacer'], [null, 409, 'Bloquée par le responsable']] as const) {
      it(`devrait distinguer une carte bloquée ${reason ? 'perdue' : 'par le responsable'}`, async () => {
        await open();
        list();
        await findByNumber('Revoked');
        if (status === 200) readPlan();
        else h.fail('GET', `/api/cards/${LOST}/replacement-plan`, status, { error: 'card_not_declared' });
        h.fail('GET', `/api/cards/${LOST}/holder`, 404, {});
        expect(h.one('#lostCards').textContent).toContain(detail);
        expect(h.one<HTMLButtonElement>('#lostCards button').disabled).toBe(!reason);
      });
    }

    it('devrait expliquer un numéro inconnu, et une carte créée ici mais pas encore envoyée', async () => {
      await open([sale(1, 'CARD_ISSUE', LOST, { kept: true })], { stopped: true });
      list();
      h.click('#lostCard');
      choose('Avec le numéro de la carte');
      for (const [uid, message] of [[NEW, 'Aucune carte ne porte ce numéro'], [LOST, 'n\'est pas encore envoyée']]) {
        h.type('#lostNumber', uid);
        await next('Chercher la carte');
        h.fail('GET', `/api/cards/${uid}`, 404, { error: 'card_not_found' });
        expect(h.one('#stepError').textContent).toContain(message);
      }
    });
  });

  describe('déclaration', () => {
    it('devrait demander une confirmation claire, puis envoyer le motif et montrer le plan', async () => {
      await atDeclaration();
      expect(h.one('#declaredCard').textContent).toContain('04AA BBCC DDEE FF');
      expect(h.one('#declaredCard').textContent).toContain('Carte sans nom');
      expect(primary().disabled).toBeTrue();
      choose('Perdue');
      expect(h.one('#definitive').textContent).toContain('Cette déclaration est définitive : la carte ne fonctionnera plus jamais, même retrouvée.');
      expect(primary().disabled).withContext('sans la case').toBeTrue();
      h.click('#confirmLoss');
      choose('Volée');
      expect(primary().disabled).withContext('un autre motif demande une nouvelle confirmation').toBeTrue();
      h.click('#confirmLoss');
      await next('Déclarer la carte volée');
      const request = h.expect('POST', `/api/cards/${LOST}/loss-declarations`);
      expect(request.request.body).toEqual({ reason: 'STOLEN', requestId: jasmine.stringMatching(/^[0-9a-f-]{36}$/) });
      request.flush({ plan: plan() });
      h.refresh();
      expect(title()).toBe('Remplacez la carte');
      expect(h.one('#plan').textContent).toContain('Réseau 30');
      expect(h.one('#back').textContent).toContain('Remplacer plus tard');
      expect(h.all('#abandon').length).toBe(0);
      h.click('#back');
      expect(title()).toBe('Que veut le client ?');
      list();
    });

    it('ne devrait rien envoyer sans confirmation ni accord, même si le bouton est contourné', async () => {
      const loss = h.fixture.debugElement.injector.get(LossFlow);
      await atDeclaration();
      choose('Perdue');
      loss.declare();
      h.http.expectNone(r => r.method === 'POST' && r.url.endsWith('/loss-declarations'));
      h.click('#confirmLoss');
      await next('Déclarer la carte perdue');
      h.reply('POST', `/api/cards/${LOST}/loss-declarations`, { plan: plan() });
      loss.replace();
      h.http.expectNone(`${SIM}/replacements`);
    });

    it('devrait revenir en arrière sans rien déclarer', async () => {
      await atDeclaration();
      h.click('#back');
      expect(title()).toBe('Quelle carte est perdue ou volée ?');
      h.click('#back');
      expect(title()).toBe('Que veut le client ?');
      list();
    });

    it('devrait garder la même demande quand la réponse se perd', async () => {
      await atDeclaration();
      const first = await confirmLoss();
      lose(first);
      expect(h.one('#stepError').textContent).toContain('elle ne sera pas déclarée deux fois');
      await next('Déclarer la carte perdue');
      const second = h.expect('POST', `/api/cards/${LOST}/loss-declarations`);
      expect(second.request.body).toEqual(first.request.body);
      second.flush({ plan: plan() });
      h.refresh();
      expect(title()).toBe('Remplacez la carte');
    });

    it('devrait lire le plan d\'une carte déjà déclarée par quelqu\'un d\'autre, et dire les autres refus', async () => {
      await atDeclaration();
      (await confirmLoss()).flush({ error: 'database_busy' }, { status: 409, statusText: 'Error' });
      h.refresh();
      expect(h.one('#stepError').textContent).toContain('momentanément verrouillé');
      await next('Déclarer la carte perdue');
      h.fail('POST', `/api/cards/${LOST}/loss-declarations`, 409, { error: 'card_already_declared' });
      h.fail('GET', `/api/cards/${LOST}/replacement-plan`, 500, {});
      expect(h.all('#planError').length).toBe(1);
      h.click('#retryPlan');
      readPlan();
      expect(h.all('#plan').length).toBe(1);
    });

    it('devrait envoyer d\'abord les ventes en attente', async () => {
      const kept = [sale(1, 'CARD_ISSUE', LOST, { kept: true })];
      await open(kept);
      h.http.match(LIST);
      const sync = h.expect('POST', `${SIM}/sync`);
      await findByNumber();
      choose('Carte n°');
      await next('Continuer');
      choose('Perdue');
      h.click('#confirmLoss');
      expect(h.one('#pendingSales').textContent).toContain('Envoi des ventes en attente');
      expect(primary().disabled).withContext('pendant l\'envoi').toBeTrue();
      sync.flush({ status: 'Completed', accepted: 1, unsent: 0 });
      readJournal([sale(1, 'CARD_ISSUE', LOST)]);
      expect(h.all('#pendingSales').length).toBe(0);
      expect(primary().disabled).toBeFalse();
    });

    it('devrait déclarer hors réseau, puis relire le plan et remplacer au retour du réseau', async () => {
      const kept = [sale(1, 'CARD_ISSUE', LOST, { kept: true })];
      await open(kept, { online: false });
      h.http.match(LIST);
      h.reply('POST', `${SIM}/sync`, { status: 'Offline', accepted: 0, unsent: 1 });
      readJournal(kept, { online: false });
      await findByNumber();
      h.reply('POST', `${SIM}/sync`, { status: 'Offline', accepted: 0, unsent: 1 });
      readJournal(kept, { online: false });
      choose('Carte n°');
      await next('Continuer');
      expect(h.one('#pendingSales').textContent).toContain('Des ventes ne sont pas encore envoyées. La carte peut être déclarée maintenant ; le remplacement se fera au retour du réseau.');
      (await confirmLoss()).flush({ plan: plan({ contracts: [] }) });
      h.refresh();
      expect(h.one('#waitsForSales').textContent).toContain('il se fera au retour du réseau');
      expect(h.all('#agreed').length).toBe(0);
      expect(primary().disabled).toBeTrue();
      expect(primary().textContent).withContext('rien à encaisser hors réseau').not.toContain('encaissé');
      h.click('#networkToggle');
      h.reply('PUT', `${SIM}/network`, { online: true });
      readJournal(kept);
      h.reply('POST', `${SIM}/sync`, { status: 'Completed', accepted: 1, unsent: 0 });
      readJournal([sale(1, 'CARD_ISSUE', LOST)]);
      readPlan();
      expect(h.one('#plan').textContent).withContext('le plan relu contient l\'abonnement envoyé').toContain('Réseau 30');
      expect(h.all('#agreed').length).toBe(1);
    });

    it('devrait bloquer le remplacement si l\'envoi est arrêté', async () => {
      await atDeclaration([sale(1, 'CARD_ISSUE', NEW, { kept: true })], { stopped: true });
      expect(h.one('#pendingSales').textContent).toContain('prévenez votre responsable');
      (await confirmLoss()).flush({ plan: plan() });
      h.refresh();
      expect(h.one('#waitsForSales').textContent).toContain('ne peut pas être remplacée ici');
      expect(primary().disabled).toBeTrue();
    });
  });

  describe('remplacement', () => {
    /** Carte sans nom, déclarée, plan affiché. */
    const declared = async (change: object = {}) => {
      await atDeclaration();
      (await confirmLoss()).flush({ plan: plan(change) });
      h.refresh();
    };

    it('devrait demander l\'accord du client, rendre la monnaie et donner le nouveau numéro', async () => {
      await declared();
      expect(primary().disabled).withContext('sans accord').toBeTrue();
      h.click('#agreed');
      await h.settle();
      h.type('#given', '4');
      expect(primary().disabled).withContext('somme trop petite').toBeTrue();
      h.type('#given', '20');
      expect(h.one('#change').textContent).toContain('15,000 TND');
      await next('J\'ai encaissé 5,000 TND');
      const request = h.expect('POST', `${SIM}/replacements`);
      expect(request.request.body).toEqual({
        lostCardUid: LOST, newCardUid: jasmine.stringMatching(/^04[0-9A-F]{12}$/), holderId: null, proofId: null, proofLastValidDay: null
      });
      answer(request, [good('CARD_ISSUE'), good('RECONSTITUTION'), good('NEW_CARD_FEE')]);
      readJournal();
      expect(title()).toBe('Carte remplacée');
      expect(h.one('#replacedFacts').textContent).toContain('5,000 TND encaissés');
      expect(h.one('#replacedFacts').textContent).toContain('Abonnements remis sur la carte : 1');
      expect(h.one('#cardNumber').textContent).toContain('le client doit noter son nouveau numéro : 0411 2233 4455 66');
      expect(h.all('#resume, #stillDue, #stopped').length).toBe(0);
      h.click('#nextClient');
      expect(title()).toBe('Que veut le client ?');
      list();
    });

    it('ne devrait jamais faire deux remplacements quand la réponse se perd', async () => {
      await declared();
      const first = await pay();
      lose(first);
      const second = h.expect('POST', `${SIM}/replacements`);
      expect(second.request.body).toEqual(first.request.body);
      lose(second);
      expect(title()).toBe('N\'encaissez pas une deuxième fois');
      expect(h.one('#verifyError').textContent).toContain('n\'a pas abouti');
      for (const status of [429, 503]) {
        h.click('#verify');
        h.fail('POST', `${SIM}/replacements`, status, { error: 'platform_unreachable' });
        expect(h.all('#unverified').length).withContext(`doute gardé après ${status}`).toBe(1);
      }
      h.click('#verify');
      const third = h.expect('POST', `${SIM}/replacements`);
      expect(third.request.body).toEqual(first.request.body);
      answer(third, [], { resumed: true });
      readJournal();
      expect(title()).toBe('Carte remplacée');
      expect(h.one('#replacedFacts').textContent).toContain('5,000 TND encaissés');
    });

    it('devrait dire que rien n\'est fait quand le refus est certain, et relire le plan', async () => {
      await declared();
      (await pay()).flush({ error: 'platform_unreachable' }, { status: 503, statusText: 'Error' });
      h.refresh();
      expect(h.all('#unverified').length).toBe(0);
      expect(h.one('#stepError').textContent).toContain('Le réseau manque');
      readPlan({ newCardFeeMillimes: 6000 });
      readJournal();
      expect(h.one<HTMLInputElement>('#agreed').checked).withContext('un autre prix demande un nouvel accord').toBeFalse();
      expect(primary().textContent).toContain('6,000 TND');
      h.click('#agreed');
      await h.settle();
      await next('J\'ai encaissé 6,000 TND');
      answer(h.expect('POST', `${SIM}/replacements`), [bad('PROFILE_NOT_SOLD')], { newCardUid: null });
      readPlan({ newCardFeeMillimes: 6000 });
      readJournal();
      expect(title()).toBe('Remplacez la carte');
      expect(h.one('#stepError').textContent).toContain('Ce tarif n\'est pas proposé');
      expect(h.one<HTMLInputElement>('#agreed').checked).toBeFalse();
    });

    it('devrait reprendre avec la même nouvelle carte, sans redemander les frais payés', async () => {
      await resuming({ newCardFeeCharged: true });
      expect(title()).toBe('Terminez le remplacement');
      expect(h.text).toContain('la nouvelle carte n° 0411 2233 4455 66');
      h.click('#agreed');
      await h.settle();
      expect(h.all('#cash').length).toBe(0);
      await next('Terminer le remplacement');
      const request = h.expect('POST', `${SIM}/replacements`);
      expect(request.request.body.newCardUid).toBe(NEW);
      answer(request, [good('RECONSTITUTION')], { resumed: true, unreceivedContracts: 2 });
      readJournal();
      expect(h.one('#replacedFacts').textContent).toContain('Rien à payer');
      expect(h.one('#stillDue').textContent).toContain(': 2.');
    });

    it('devrait reprendre une carte connue du seul journal du guichet', async () => {
      await open([sale(1, 'CARD_ISSUE', NEW, { lost: LOST })]);
      list();
      h.click('#incomplete button');
      readPlan();
      expect(title()).toBe('Terminez le remplacement');
      expect((await pay()).request.body.newCardUid).toBe(NEW);
    });

    it('devrait expliquer qu\'une carte virtuelle disparue ne peut pas être terminée ici', async () => {
      await resuming();
      (await pay()).flush({ error: 'card_not_in_simulator' }, { status: 404, statusText: 'Error' });
      h.refresh();
      readPlan({ replacementCardUid: NEW });
      readJournal();
      expect(h.one('#stepError').textContent).toContain('La nouvelle carte n\'existe plus dans la démonstration (API redémarrée). Ce remplacement ne peut pas être terminé ici.');
    });

    it('devrait garder l\'abonnement dû quand la nouvelle carte est pleine', async () => {
      await resuming();
      answer(await pay(), [bad('CARD_FULL')], { resumed: true });
      readJournal();
      expect(title()).toBe('Remplacement à terminer');
      expect(h.one('#stopped').textContent).toContain('L\'abonnement déjà payé reste dû : demandez au client de revenir');
      expect(h.one('#feeNotCharged').textContent).toContain('5,000 TND ne sont pas enregistrés : rendez-les au client');
      expect(h.all('#resume').length).toBe(0);
    });

    it('devrait proposer de reprendre après un autre arrêt', async () => {
      await resuming({ newCardFeeCharged: true });
      h.click('#agreed');
      await next('Terminer le remplacement');
      answer(h.expect('POST', `${SIM}/replacements`), [good('RECONSTITUTION'), bad('CARD_WRITE_INTERRUPTED')], { resumed: true });
      readJournal();
      expect(h.one('#stopped').textContent).toContain('retirée trop tôt');
      expect(h.all('#feeNotCharged').length).toBe(0);
      h.click('#resume');
      readPlan({ replacementCardUid: NEW });
      expect(title()).toBe('Terminez le remplacement');
      expect(h.one<HTMLInputElement>('#agreed').checked).toBeFalse();
    });

    for (const [what, change, message] of [
      ['déjà terminé', { contracts: [], newCardFeeCharged: true, replacementCardUid: NEW }, 'Ce remplacement est terminé'],
      ['sans vente d\'origine reçue', { profile: null }, 'La vente de l\'ancienne carte n\'est pas encore reçue'],
      ['sans prix en vigueur', { newCardFeeMillimes: null }, 'Aucun prix n\'est en vigueur']
    ] as const) {
      it(`ne devrait rien permettre pour un remplacement ${what}`, async () => {
        await declared(change);
        expect(h.one('.question').textContent).toContain(message);
        if (h.all('#agreed').length) h.click('#agreed');
        expect(primary().disabled).toBeTrue();
      });
    }

    it('devrait annoncer les abonnements pas encore reçus d\'un autre guichet', async () => {
      await declared({ unreceivedContracts: 1 });
      expect(h.one('#unreceived').textContent).toContain('Ils seront remis plus tard, sans nouveaux frais');
    });
  });

  describe('document du client', () => {
    const atDocument = async (...proofs: object[]) => {
      await open();
      list([{ lostCardUid: LOST, replacementCardUid: NEW, state: 'READY' }]);
      h.click('#incomplete button');
      readPlan(school);
      expect(h.all('#holderReading').length).toBe(1);
      expect(h.all('#identity').length).withContext('le client de la carte est imposé').toBe(0);
      expect(primary().disabled).toBeTrue();
      readHolder(...proofs);
      await h.settle();
    };

    it('devrait demander un document valable avant de créer la carte, et l\'envoyer', async () => {
      await atDocument(proof(1, '2026-12-01', 'EXPIRED'));
      expect(title()).toBe('Il faut un document valable');
      expect(h.text).toContain('l\'ancienne carte reste bloquée, ses abonnements restent dus');
      expect(h.all('#changeClient').length).toBe(0);
      expect(h.one('#back').textContent).toContain('Remplacer plus tard');
      h.type('#reference', 'NOUVEAU-1');
      await next('Enregistrer le document');
      expect(h.expect('POST', `${BASE}/holders/7/proofs`).request.body.profileCode).toBe('ECOLE');
    });

    it('devrait remplacer avec le nouveau document, et en redemander un s\'il prend fin entre-temps', async () => {
      await atDocument(proof(2, '2027-06-30'));
      await next('Continuer');
      expect(title()).toBe('Remplacez la carte');
      const request = await pay();
      expect(request.request.body).toEqual(jasmine.objectContaining({ holderId: 7, proofId: 2, proofLastValidDay: '2027-06-30' }));
      answer(request, [bad('PROOF_REQUIRED')], { newCardUid: null });
      readPlan(school);
      expect(title()).withContext('avant même la relecture du dossier').toBe('Il faut un document valable');
      readHolder();
      readJournal();
      expect(title()).toBe('Il faut un document valable');
      expect(h.one('#stepError').textContent).toContain('demande un document');
    });

    it('devrait reprendre le document de l\'ancienne carte s\'il est encore valable', async () => {
      await open();
      list([{ lostCardUid: LOST, replacementCardUid: NEW, state: 'READY' }]);
      h.click('#incomplete button');
      readPlan({ profile: { ...school.profile, proofId: 1 } });
      readHolder(proof(1, '2027-06-30'), proof(2, '2027-09-30'));
      expect(title()).toBe('Remplacez la carte');
      expect(h.one('#recap').textContent).toContain('Amel Trabelsi');
      const request = await pay();
      expect(request.request.body.proofId).withContext('le guichet lit celui du plan').toBeNull();
      answer(request, [good('CARD_ISSUE')]);
      readJournal();
      expect(h.one('#cardNumber').textContent).toContain('Numéro de la nouvelle carte');
      expect(h.one('app-card-visual').textContent).toContain('Amel Trabelsi');
    });

    it('ne devrait pas redemander de document pour une carte déjà émise', async () => {
      await resuming(school);
      readHolder();
      expect(title()).toBe('Terminez le remplacement');
    });
  });

  describe('carte sur le lecteur', () => {
    const present = async (check: object) => {
      await open([sale(1, 'CARD_ISSUE', NEW)]);
      list();
      h.click('#subscription');
      h.type('#cardSelect', h.all<HTMLOptionElement>('#cardSelect option')[1].value);
      h.reply('GET', `/api/simulator/cards/${NEW}/image`, {
        cardUid: NEW, transactionCounter: 1, cardLastServiceDay: '2031-12-15', profile: { profileCode: 'CIVIL', lastServiceDay: null }, recentPassages: 0, contracts: []
      });
      h.reply('POST', `${SIM}/card-checks`, { cardUid: NEW, state: 'USABLE', checked: true, replacementOf: null, replacementIncomplete: false, ...check });
      h.fail('GET', `/api/cards/${NEW}/holder`, 404, {});
    };

    it('devrait terminer le remplacement avant un abonnement, mais laisser renouveler le tarif', async () => {
      await present({ replacementOf: LOST, replacementIncomplete: true });
      expect(h.one('#replacementIncomplete').textContent).toContain('Remplacement à terminer');
      expect(h.one<HTMLButtonElement>('#sell').disabled).toBeTrue();
      expect(h.one<HTMLButtonElement>('#renew').disabled).toBeFalse();
      h.click('#finishReplacement');
      readPlan({ replacementCardUid: NEW });
      expect(title()).toBe('Terminez le remplacement');
    });

    it('ne devrait rien bloquer pour un remplacement terminé ou en attente d\'un autre guichet', async () => {
      await present({ replacementOf: LOST });
      expect(h.all('#replacementIncomplete').length).toBe(0);
      expect(h.one<HTMLButtonElement>('#sell').disabled).toBeFalse();
    });

    it('devrait proposer de remplacer une carte perdue, jamais une carte bloquée par le responsable', async () => {
      await present({ state: 'BLOCKED' });
      expect(h.all('#cardBlocked').length).toBe(1);
      expect(h.all('#replaceCard').length).toBe(0);
      h.click('#cardHome');
      list();
      h.click('#subscription');
      h.type('#cardSelect', h.all<HTMLOptionElement>('#cardSelect option')[1].value);
      h.reply('GET', `/api/simulator/cards/${NEW}/image`, {
        cardUid: NEW, transactionCounter: 1, cardLastServiceDay: '2031-12-15', profile: { profileCode: 'CIVIL', lastServiceDay: null }, recentPassages: 0, contracts: []
      });
      h.reply('POST', `${SIM}/card-checks`, { cardUid: NEW, state: 'STOLEN', checked: true, replacementOf: null, replacementIncomplete: false });
      h.fail('GET', `/api/cards/${NEW}/holder`, 404, {});
      h.click('#replaceCard');
      h.expect('GET', `/api/cards/${NEW}/replacement-plan`);
    });
  });
});
