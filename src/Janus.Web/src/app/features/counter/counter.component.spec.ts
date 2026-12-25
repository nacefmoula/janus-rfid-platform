import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { routes } from '../../app.routes';
import { CounterJournalEntry } from '../../core/models/counter.model';
import { signInAs } from '../../../testing/session';
import { BASE, ReferentialHarness } from '../../../testing/referential-harness';
import { CounterComponent } from './counter.component';
import { forgetTill } from '../../../testing/till-requests';
import { RETRY_MS } from './shared/counter-store';

const SIM = '/api/simulator/counter';
const CARD = '04AABBCCDDEEFF';
const OTHER = '04112233445566';
const DAY = '2026-12-15';
const UUID = /^[0-9a-f-]{36}$/;

/** Vente du journal ; `holderId` est le 8e champ de la ligne signée. */
const sale = (saleNumber: number, type: string, cardUid = CARD, change: Partial<CounterJournalEntry> = {}, holderId: number | '' = ''): CounterJournalEntry => ({
  saleNumber, type, cardUid, status: 'Confirmed', upload: 'Accepted', uploadResult: 'RECORDED', amountMillimes: 0,
  canonical: `JANUS-SALE/1|COUNTER-DEMO-01|${saleNumber}|0|0|${type}|${cardUid}|${holderId}|9`,
  lineHash: `${type}-${saleNumber}`, signature: `sig-${saleNumber}`, abandonReason: null, ...change
});
const kept = (saleNumber: number, type: string, cardUid = CARD) => sale(saleNumber, type, cardUid, { upload: 'NotSent', uploadResult: null });
const journal = (entries: CounterJournalEntry[] = [], change: object = {}) =>
  ({ counterCode: 'COUNTER-DEMO-01', startedAt: 'T1', journalPublicKey: 'k', online: true, stopped: false, unsent: 0, cards: 1, entries, ...change });
const ok = (entry: CounterJournalEntry) => ({ succeeded: true, refusal: null, equipmentFault: false, sale: entry, duplicate: false });
const refused = (refusal: string) => ({ succeeded: false, refusal, equipmentFault: false, sale: null, duplicate: false });
const profile = (profileCode: string, nature: string, name: string) => ({ profileCode, nature, status: 'ACTIVE', name });
const proof = (id: number, profileCode: string, lastValidDay: string, status = 'VALID') =>
  ({ id, profileCode, documentReference: `DOC-${id}`, issuer: null, lastValidDay, status });
const person = { id: 7, lastName: 'Trabelsi', firstName: 'Amel', birthDate: '2010-05-04' };
const holder = (...proofs: object[]) => ({ ...person, erased: false, retentionEndsOn: null, proofs });
const contract = (index: number, productCode: string, firstServiceDay: string, lastServiceDay: string) =>
  ({ index, productCode, firstServiceDay, lastServiceDay, saleCounterCode: 'COUNTER-DEMO-01', saleNumber: 2 });

describe('CounterComponent', () => {
  let h: ReferentialHarness<CounterComponent>;

  const readJournal = (entries: CounterJournalEntry[] = [], change: object = {}) => h.reply('GET', `${SIM}/journal`, journal(entries, change));
  const loseJournal = () => h.fail('GET', `${SIM}/journal`, 0, {});
  const readCard = (uid = CARD, change: object = {}) => h.reply('GET', `/api/simulator/cards/${uid}/image`, {
    cardUid: uid, transactionCounter: 1, cardLastServiceDay: '2031-12-15', profile: { profileCode: 'CIVIL', lastServiceDay: null }, recentPassages: 0, contracts: [], ...change
  });
  /** État de la carte lu par le guichet (guichet guidé 1b-1) ; hors réseau, `checked` est faux. */
  const checkCard = (state: string | null = 'USABLE', checked = true, uid = CARD) =>
    h.reply('POST', `${SIM}/card-checks`, { cardUid: uid, state, checked });
  const readHolder = (...proofs: object[]) => h.reply('GET', `${BASE}/holders/7`, holder(...proofs));
  const catalog = (change: object = {}) => {
    h.reply('GET', `${BASE}/lines`, { serviceDay: DAY, lines: [{ lineCode: '3', name: 'Bab Jdid', sections: [{ code: 'S1' }] }] });
    h.reply('GET', `${BASE}/profiles?day=${DAY}`, {
      profiles: [profile('CIVIL', 'CIVIL', 'Civil'), profile('ECOLE', 'SCHOOL', 'Scolaire'), profile('GRATUIT', 'FREE', 'Gratuité'),
        { ...profile('ANCIEN', 'CIVIL', 'Ancien'), status: 'INACTIVE' }]
    });
    h.reply('GET', `${BASE}/products`, [
      { code: 'R30', name: 'Réseau 30', wholeNetwork: true, lines: [], variant: 'ALL_DAYS' },
      { code: 'L3', name: 'Ligne 3', wholeNetwork: false, lines: [{ lineCode: '3', sectionCodes: ['S1'] }], variant: 'ALL_DAYS' },
      { code: 'X', name: 'Jamais vendu', wholeNetwork: true, lines: [], variant: 'ALL_DAYS' }
    ]);
    h.reply('GET', `${BASE}/price-grids?day=${DAY}`, {
      prices: [['R30', 'CIVIL', 35500], ['L3', 'CIVIL', 12000], ['R30', 'ECOLE', 20000], ['R30', 'GRATUIT', 0]]
        .map(([productCode, profileCode, priceMillimes]) => ({ productCode, profileCode, priceMillimes })), ...change
    });
  };
  const ready = async (entries: CounterJournalEntry[] = [], change: object = {}) => {
    readJournal(entries, change);
    catalog();
    await h.settle();
  };
  const choose = (label: string) => {
    const button = h.all('app-choice button').find(b => b.querySelector('strong')!.textContent === label);
    if (!button) throw new Error(`Choix absent : ${label}`);
    button.click();
    h.refresh();
  };
  const next = async (label?: string) => {
    const button = h.one<HTMLButtonElement>('#primary');
    if (label) expect(button.textContent.trim()).toBe(label);
    expect(button.disabled).withContext(`bouton « ${button.textContent.trim()} »`).toBeFalse();
    button.click();
    h.refresh();
    await h.settle();
  };
  const blocked = () => h.one<HTMLButtonElement>('#primary').disabled;
  const title = () => h.one('h1').textContent.replace(/\s+/g, ' ').trim();
  const errors = () => h.all('[role=alert]').map(e => e.textContent).join('|');
  const quoted = (change: object = {}) => h.reply('POST', `${SIM}/quotes`, {
    isAllowed: true, refusal: null, amountMillimes: 35500, firstServiceDay: '2026-12-16', lastServiceDay: '2027-01-14', truncatedByProfile: false, ...change
  });

  /** Nouvelle carte civile sans nom, jusqu'à l'accord du client. */
  const anonymousCard = async (wish = 'Réseau 30') => {
    h.click('#newCard');
    choose('Civil');
    await next('Continuer');
    choose('Carte sans nom');
    await next('Continuer');
    choose(wish);
    h.click('#agreed');
  };
  /** Demande de création envoyée ; `known` : ventes déjà au journal. */
  const createCard = async (known: CounterJournalEntry[] = []) => {
    await next('Créer la carte');
    readJournal(known);
    return h.expect('POST', `${SIM}/cards`);
  };
  /** Carte posée sur le lecteur, avec ou sans client. */
  const presentCard = async (change: object = {}, holderId?: number, entries = [sale(1, 'CARD_ISSUE')]) => {
    await ready(entries);
    h.click('#subscription');
    h.type('#cardSelect', h.all<HTMLOptionElement>('#cardSelect option')[1].value);
    readCard(CARD, change);
    checkCard();
    if (holderId) h.reply('GET', `/api/cards/${CARD}/holder`, { holderId });
    else h.fail('GET', `/api/cards/${CARD}/holder`, 404, { error: 'card_holder_not_found' });
  };
  /** Vente en cours, à l'étape du paiement. */
  const atPayment = async (change: object = {}) => {
    await presentCard();
    h.click('#sell');
    choose('Réseau 30');
    quoted(change);
    await next('Continuer');
  };
  const issued = [sale(1, 'CARD_ISSUE')];
  const pay = async () => {
    await next('J\'ai encaissé 35,500\u00a0DT');
    readJournal(issued);
    return h.expect('POST', `${SIM}/sales`);
  };

  beforeEach(() => {
    ReferentialHarness.configure();
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    signInAs('COUNTER_CLERK');
    h = ReferentialHarness.create(CounterComponent);
  });

  afterEach(() => {
    // La liste de l'accueil est vérifiée dans counter-loss.spec.ts, la caisse dans counter-till.spec.ts.
    forgetTill(h);
    h.http.match(r => r.url === `${BASE}/replacements/incomplete`);
    h.http.verify();
  });

  describe('ouverture', () => {
    it('devrait être servi par /guichet/cartes et demander avant de quitter', async () => {
      const route = routes.find(r => r.path === 'guichet/cartes')!;
      expect(await route.loadComponent!()).toBe(CounterComponent);
      const guard = route.canDeactivate![0] as (c: CounterComponent) => unknown;
      spyOn(h.component, 'canLeave').and.returnValue(true);
      expect(guard(h.component)).toBeTrue();
      h.http.match(`${SIM}/journal`);
    });

    it('devrait poser une seule question et ne montrer aucun mot technique', async () => {
      await ready();
      expect(title()).toBe('Que veut le client ?');
      expect(h.text).toContain('mardi 15 décembre 2026');
      h.one('app-demo-tools').remove();
      expect(h.text).not.toMatch(/COUNTER|DEMO|API|JSON|profil|porteur|journal/i);
    });

    it('devrait expliquer l\'absence du guichet hors démonstration, sans lire le référentiel', () => {
      h.fail('GET', `${SIM}/journal`, 404, {});
      expect(h.all('#counterMissing').length).toBe(1);
      expect(errors()).toBe('');
    });

    it('devrait afficher une erreur de chargement et permettre de réessayer', async () => {
      h.fail('GET', `${SIM}/journal`, 503, { error: 'counter_simulator_unavailable' });
      expect(errors()).toContain('ne peut pas démarrer');
      h.click('#counterRetry');
      readJournal();
      h.fail('GET', `${BASE}/lines`, 500, { message: 'Panne' });
      expect(errors()).toContain('a rencontré un problème');
      h.click('#counterRetry');
      readJournal();
      catalog();
      expect(errors()).toBe('');
      h.component.store.refreshJournal();
      h.fail('GET', `${SIM}/journal`, 429, {});
      expect(errors()).toContain('Trop de demandes');
      h.click('#counterRetry');
      readJournal();
      expect(errors()).toBe('');
    });

    it('devrait émettre la carte sous le numéro d\'une vraie carte lue, et refuser un numéro impossible', async () => {
      await ready(issued);
      const use = async (number: string) => { h.type('#realCardUid', number); await h.settle(); h.click('#useRealCard'); await h.settle(); };
      for (const wrong of ['04A1B2', '04A1B2C3D', 'bonjour!', '04'.repeat(11), CARD]) {
        await use(wrong);
        expect(h.one('#realCardError').textContent).withContext(wrong).toContain('ne convient pas');
        expect(h.component.flow.chosenUid()).toBeNull();
      }
      await use('04 a1:b2-c3 d4 e5 f6');
      expect(h.all('#realCardError').length).toBe(0);
      expect(h.one('#chosenCard').textContent).toContain('04A1B2C3D4E5F6');
      await anonymousCard();
      expect((await createCard(issued)).request.body.cardUid).toBe('04A1B2C3D4E5F6');
    });

    it('devrait oublier le client et le parcours en quittant la page', async () => {
      await presentCard({}, 7);
      readHolder();
      expect(h.text).toContain('Trabelsi');
      h.click('#sell');
      forgetTill(h);
      h.fixture.destroy();
      h = ReferentialHarness.create(CounterComponent);
      await ready();
      expect(title()).toBe('Que veut le client ?');
      expect(h.component.store.holder()).toBeNull();
      expect(h.text).not.toContain('Trabelsi');
    });

    it('devrait abandonner les lectures en quittant la page', async () => {
      await ready(issued);
      h.component.flow.presentCard(CARD);
      const reading = [h.expect('GET', `/api/simulator/cards/${CARD}/image`), h.expect('POST', `${SIM}/card-checks`), h.expect('GET', `/api/cards/${CARD}/holder`)];
      h.fixture.destroy();
      expect(reading.every(r => r.cancelled)).toBeTrue();
    });
  });

  describe('envoi des ventes', () => {
    const synced = (status = 'UpToDate') => h.reply('POST', `${SIM}/sync`, { status, accepted: 0, unsent: 0 });
    const state = () => h.one('#sendState').textContent.trim();

    it('devrait reprendre l\'envoi à l\'ouverture et dire combien de ventes attendent', async () => {
      h.refresh();
      readJournal([sale(1, 'CARD_ISSUE'), kept(2, 'SUBSCRIPTION'), kept(3, 'SUBSCRIPTION'), sale(4, 'SUBSCRIPTION', CARD, { status: 'Abandoned', upload: 'NotSent' })]);
      expect(state()).toBe('Ventes en attente d\'envoi : 2');
      synced();
      readJournal([sale(1, 'CARD_ISSUE'), sale(2, 'SUBSCRIPTION'), sale(3, 'SUBSCRIPTION')]);
      expect(state()).toBe('Tout est envoyé');
      catalog();
    });

    it('ne devrait rien envoyer quand rien n\'attend', async () => {
      await ready(issued);
      expect(h.one<HTMLButtonElement>('#sendNow').disabled).toBeTrue();
      h.component.store.send();
      expect(state()).toBe('Tout est envoyé');
    });

    it('devrait réessayer toutes les 30 secondes sans réseau, puis s\'arrêter quand tout est reçu', async () => {
      const timers: (() => void)[] = [];
      const real = window.setTimeout.bind(window);
      spyOn(window, 'setTimeout').and.callFake(((run: () => void, delay?: number) => delay === RETRY_MS ? timers.push(run) : real(run, delay)) as typeof setTimeout);
      await ready([kept(1, 'CARD_ISSUE')]);
      synced('Offline');
      readJournal([kept(1, 'CARD_ISSUE')]);
      expect(state()).toBe('Hors réseau, ventes en attente : 1');
      expect(h.one('#offlineNote').textContent).toContain('partiront seules');
      expect(timers.length).toBe(1);
      timers[0]();
      h.fail('POST', `${SIM}/sync`, 502, { error: 'platform_refused' });
      expect(timers.length).toBe(2);
      timers[1]();
      synced();
      readJournal(issued);
      expect(state()).toBe('Tout est envoyé');
      expect(timers.length).toBe(2);
    });

    it('ne devrait plus réessayer après avoir quitté l\'écran', async () => {
      await ready([kept(1, 'CARD_ISSUE')]);
      synced('Offline');
      const clear = spyOn(window, 'clearTimeout').and.callThrough();
      const real = window.setTimeout.bind(window);
      spyOn(window, 'setTimeout').and.callFake(((run: () => void, delay?: number) => delay === RETRY_MS ? 4242 : real(run, delay)) as typeof setTimeout);
      readJournal([kept(1, 'CARD_ISSUE')]);
      h.fixture.destroy();
      expect(clear).toHaveBeenCalledWith(4242);
    });

    it('devrait envoyer aussitôt une vente faite pendant un envoi, sans tenir compte d\'un journal plus ancien', async () => {
      await ready([kept(1, 'CARD_ISSUE')]);
      h.expect('POST', `${SIM}/sync`).flush({ status: 'UpToDate', accepted: 1, unsent: 0 });
      const older = h.expect('GET', `${SIM}/journal`);
      h.component.store.refreshJournal();
      const newer = h.http.match(r => r.url === `${SIM}/journal`)[0];
      newer.flush(journal([sale(1, 'CARD_ISSUE'), kept(2, 'SUBSCRIPTION')]));
      older.flush(journal(issued));
      h.refresh();
      expect(h.component.store.waiting()).toBe(1);
      synced();
      readJournal([sale(1, 'CARD_ISSUE'), sale(2, 'SUBSCRIPTION')]);
      expect(state()).toBe('Tout est envoyé');
    });

    it('devrait attendre avant de renvoyer quand le serveur répond sans rien accepter', async () => {
      const timers: (() => void)[] = [];
      const real = window.setTimeout.bind(window);
      spyOn(window, 'setTimeout').and.callFake(((run: () => void, delay?: number) => delay === RETRY_MS ? timers.push(run) : real(run, delay)) as typeof setTimeout);
      await ready([kept(1, 'CARD_ISSUE')]);
      synced();
      readJournal([kept(1, 'CARD_ISSUE')]);
      h.http.expectNone(`${SIM}/sync`);
      expect(timers.length).toBe(1);
      timers[0]();
      synced();
      readJournal(issued);
      expect(state()).toBe('Tout est envoyé');
    });

    it('devrait s\'arrêter après un refus de la plateforme et le dire, vente refusée comprise', async () => {
      await ready([sale(1, 'CARD_ISSUE', CARD, { upload: 'Stopped' }), kept(2, 'SUBSCRIPTION')], { stopped: true });
      expect(state()).toContain('Envoi bloqué, 2 en attente');
      expect(h.one<HTMLButtonElement>('#sendNow').disabled).toBeTrue();
    });

    it('devrait couper le réseau, puis envoyer dès son retour', async () => {
      await ready();
      h.click('#networkToggle');
      expect(h.reply('PUT', `${SIM}/network`, { online: false }).request.body).toEqual({ online: false });
      readJournal([], { online: false });
      expect(state()).toBe('Hors réseau');
      h.click('#networkToggle');
      expect(h.reply('PUT', `${SIM}/network`, { online: true }).request.body).toEqual({ online: true });
      readJournal([kept(1, 'CARD_ISSUE')]);
      synced();
      readJournal(issued);
      h.click('#networkToggle');
      h.fail('PUT', `${SIM}/network`, 429, {});
      expect(h.one('#toolsError').textContent).toContain('Trop de demandes');
    });
  });

  describe('quitter le guichet', () => {
    const dialog = () => h.one<HTMLDialogElement>('#leaveDialog');
    const unload = () => {
      // Karma prendrait cet événement pour un vrai rechargement de la page.
      const karma = window.onbeforeunload;
      window.onbeforeunload = null;
      const event = new Event('beforeunload', { cancelable: true });
      window.dispatchEvent(event);
      window.onbeforeunload = karma;
      return event.defaultPrevented;
    };

    it('devrait partir sans question quand tout est envoyé', async () => {
      await ready(issued);
      expect(h.component.canLeave()).toBeTrue();
      expect(unload()).toBeFalse();
      expect(dialog().open).toBeFalse();
    });

    it('devrait avertir s\'il reste des ventes, tenter un envoi et suivre la réponse de l\'agent', async () => {
      await ready([kept(1, 'CARD_ISSUE')]);
      h.reply('POST', `${SIM}/sync`, { status: 'Offline', accepted: 0, unsent: 1 });
      readJournal([kept(1, 'CARD_ISSUE')]);
      expect(unload()).toBeTrue();

      const first = h.component.canLeave();
      h.refresh();
      expect(dialog().open).toBeTrue();
      expect(h.one('#leaveWaiting').textContent).toContain('en attente d\'envoi : 1');
      h.click('#stay');
      expect(await first).toBeFalse();
      expect(dialog().open).toBeFalse();
      h.reply('POST', `${SIM}/sync`, { status: 'UpToDate', accepted: 1, unsent: 0 });
      readJournal([kept(1, 'CARD_ISSUE'), kept(2, 'SUBSCRIPTION')]);
      h.reply('POST', `${SIM}/sync`, { status: 'Offline', accepted: 0, unsent: 1 });
      readJournal([kept(1, 'CARD_ISSUE')]);

      const escaped = h.component.canLeave();
      dialog().dispatchEvent(new Event('cancel', { cancelable: true }));
      expect(await escaped).toBeFalse();
      const second = h.component.canLeave();
      const third = h.component.canLeave();
      expect(await second).toBeFalse();
      h.click('#confirmLeave');
      expect(await third).toBeTrue();
      h.expect('POST', `${SIM}/sync`);
    });

    it('devrait avertir pendant une opération, même si tout est envoyé', async () => {
      await atPayment();
      const request = await pay();
      expect(unload()).toBeTrue();
      void h.component.canLeave();
      h.refresh();
      expect(dialog().textContent).toContain('n\'est pas terminée');
      h.click('#stay');
      request.flush(refused('CARD_EXPIRED'));
      quoted();
    });
  });

  describe('nouvelle carte', () => {
    it('devrait montrer les prix du tarif et demander l\'accord avant de créer la carte', async () => {
      await ready();
      h.click('#newCard');
      expect(blocked()).toBeTrue();
      expect(h.all('#tariffs app-choice').length).toBe(3);
      choose('Civil');
      await next('Continuer');
      expect(blocked()).toBeTrue();
      choose('Carte sans nom');
      await next('Continuer');
      expect(h.all('#offers .price').map(p => p.textContent)).toEqual(['35,500\u00a0DT', '12\u00a0DT']);
      expect(h.one('#offers').textContent).toContain('Bab Jdid');
      expect(blocked()).toBeTrue();
      expect(h.all('#agreed').length).toBe(0);
      choose('Réseau 30');
      expect(h.one('.check').textContent).toContain('35,500\u00a0DT');
      expect(blocked()).toBeTrue();
      h.component.flow.issue();
      h.click('#agreed');
      expect(blocked()).toBeFalse();
      choose('Ligne 3');
      expect(blocked()).withContext('un autre prix demande un autre accord').toBeTrue();
      h.click('#agreed');
      h.click('#back');
      await next('Continuer');
      expect(blocked()).withContext('accord repris après un retour').toBeTrue();
    });

    it('devrait créer la carte, reprendre l\'abonnement choisi, encaisser le prix du devis et annoncer la fin', async () => {
      await ready();
      await anonymousCard();
      const request = await createCard();
      const uid: string = request.request.body.cardUid;
      expect(request.request.body).toEqual({
        requestId: jasmine.stringMatching(UUID), cardUid: jasmine.stringMatching(/^04[0-9A-F]{12}$/), profileCode: 'CIVIL', holderId: null, proofId: null, proofLastValidDay: null
      });
      expect(h.one('#primary').textContent).toContain('Enregistrement');
      expect(h.one<HTMLButtonElement>('#back').disabled).toBeTrue();
      request.flush({ cardUid: uid, outcome: ok(sale(1, 'CARD_ISSUE', uid)) });
      h.refresh();
      expect(quoted().request.body).toEqual({ cardUid: uid, productCode: 'R30', firstServiceDay: null });
      readCard(uid);
      readJournal([sale(1, 'CARD_ISSUE', uid)]);
      expect(title()).toBe('Quel abonnement ?');
      expect(h.all('#abandon').length).toBe(0);
      expect(h.one('#recap').textContent).toContain('14/01/2027 inclus');
      await next('Continuer');
      expect(h.all('#abandon').length).withContext('le numéro de la carte doit encore être donné').toBe(0);
      await next('J\'ai encaissé 35,500\u00a0DT');
      readJournal([sale(1, 'CARD_ISSUE', uid)]);
      const sold = h.reply('POST', `${SIM}/sales`, ok(kept(2, 'SUBSCRIPTION', uid)));
      expect(sold.request.body).toEqual({
        requestId: jasmine.stringMatching(UUID), cardUid: uid, productCode: 'R30', firstServiceDay: null, expectedAmountMillimes: 35500, expectedLastServiceDay: '2027-01-14'
      });
      readCard(uid);
      readJournal([sale(1, 'CARD_ISSUE', uid), kept(2, 'SUBSCRIPTION', uid)]);
      expect(title()).toBe('C\'est fait');
      expect(h.one('#doneFacts').textContent).toContain('35,500\u00a0DT encaissés, vente n°\u00a02');
      expect(h.one('#doneWaiting').textContent).toContain('tout seul');
      expect(h.one('#cardNumber').textContent).toContain(`${uid.slice(0, 4)} ${uid.slice(4, 8)}`);
      expect(h.one('#cardNumber').textContent).toContain('doit noter son numéro');
      h.reply('POST', `${SIM}/sync`, { status: 'UpToDate', accepted: 1, unsent: 0 });
      readJournal([sale(1, 'CARD_ISSUE', uid), sale(2, 'SUBSCRIPTION', uid)]);
      expect(h.all('#doneSent').length).toBe(1);

      h.click('#nextClient');
      expect(h.component.store.cardUid()).toBeNull();
      await anonymousCard();
      const other = await createCard([sale(1, 'CARD_ISSUE', uid)]);
      expect(other.request.body.cardUid).not.toBe(uid);
    });

    it('devrait s\'arrêter à la carte seule, puis permettre de vendre', async () => {
      await ready();
      await anonymousCard('Seulement la carte');
      const request = await createCard();
      const uid = request.request.body.cardUid;
      request.flush({ cardUid: uid, outcome: ok(sale(1, 'CARD_ISSUE', uid)) });
      h.refresh();
      expect(h.one<HTMLButtonElement>('#sellNow').disabled).toBeTrue();
      readCard(uid);
      readJournal([sale(1, 'CARD_ISSUE', uid)]);
      expect(h.one('#doneLead').textContent).toContain('ne permet pas de voyager');
      expect(h.all('#doneSent').length).toBe(1);
      h.click('#sellNow');
      expect(h.all('#offers app-choice').length).toBe(2);
      h.click('#back');
      expect(h.one('#cardName').textContent).toBe('Carte sans nom');
    });

    it('devrait donner le numéro de la carte si le client renonce à l\'abonnement', async () => {
      await ready();
      await anonymousCard();
      const request = await createCard();
      const uid = request.request.body.cardUid;
      request.flush({ cardUid: uid, outcome: ok(sale(1, 'CARD_ISSUE', uid)) });
      h.refresh();
      const quote = h.expect('POST', `${SIM}/quotes`);
      readCard(uid);
      readJournal([sale(1, 'CARD_ISSUE', uid)]);
      expect(h.one('#back').textContent).toContain('Terminer sans abonnement');
      h.click('#back');
      expect(quote.cancelled).toBeTrue();
      expect(h.all('#cardNumber').length).toBe(1);
      expect(h.all('#doneSent').length).toBe(1);
    });

    it('devrait montrer un prix qui a changé depuis l\'accord, et une fin raccourcie', async () => {
      await presentCard();
      h.click('#sell');
      choose('Réseau 30');
      quoted();
      expect(h.all('#priceChanged, #truncated').length).toBe(0);
      choose('Réseau 30');
      quoted({ amountMillimes: 40000, truncatedByProfile: true });
      expect(h.one('#priceChanged').textContent).toContain('40\u00a0DT');
      expect(h.one('#truncated').textContent).toContain('14/01/2027');
      await next();
      expect(h.all('#priceChanged').length).toBe(1);
      expect(h.one('#primary').textContent).toContain('40\u00a0DT');
    });

    it('devrait garder l\'UID et le requestId quand la réponse se perd et que rien n\'est enregistré', async () => {
      await ready();
      await anonymousCard();
      const first = await createCard();
      first.flush({}, { status: 504, statusText: 'Timeout' });
      readJournal();
      expect(errors()).toContain('rien n\'a été enregistré');
      const second = await createCard();
      expect(second.request.body).toEqual(first.request.body);
      second.flush({ cardUid: CARD, outcome: refused('PROFILE_NOT_SOLD') });
      h.refresh();
      expect(errors()).toContain('pas proposé');
      expect(title()).toBe('Montrez les prix au client');
    });

    it('devrait retrouver sa carte quand une première demande est arrivée en retard', async () => {
      await ready();
      await anonymousCard('Seulement la carte');
      const request = await createCard();
      const uid = request.request.body.cardUid;
      request.flush({ cardUid: uid, outcome: refused('CARD_NOT_BLANK') });
      readJournal([sale(4, 'CARD_ISSUE', uid)]);
      readCard(uid);
      readJournal([sale(4, 'CARD_ISSUE', uid)]);
      expect(title()).toBe('C\'est fait');
      h.click('#nextClient');
      await anonymousCard();
      (await createCard()).flush({ cardUid: CARD, outcome: refused('CARD_NOT_BLANK') });
      readJournal();
      expect(errors()).toContain('déjà servi');
    });
  });

  describe('client et document', () => {
    const atClient = async (tariff = 'Scolaire') => {
      await ready();
      h.click('#newCard');
      choose(tariff);
      await next('Continuer');
    };
    const identity = async () => {
      h.type('#lastName', ' Trabelsi ');
      h.type('#firstName', 'Amel');
      h.type('#birthDate', '2010-05-04');
      await next('Chercher le client');
    };
    const found = (items: object[] = [person], totalCount = items.length) => h.reply('POST', `${BASE}/holders/search`, { items, totalCount });

    it('devrait chercher avec le nom dans le corps, choisir la personne et la rattacher à la carte', async () => {
      await atClient();
      h.type('#lastName', ' T ');
      await next('Chercher le client');
      expect(errors()).toContain('au moins 2 lettres');
      await identity();
      const request = found([person], 30);
      expect(request.request.body).toEqual({ lastName: 'Trabelsi', birthDate: '2010-05-04' });
      expect(h.one('#matches').textContent).toContain('1 personnes affichées sur 30');
      expect(blocked()).toBeTrue();
      choose('Amel Trabelsi');
      readHolder(proof(4, 'ECOLE', '2027-01-31'), proof(5, 'ECOLE', '2027-08-31'), proof(6, 'ECOLE', '2028-08-31', 'WITHDRAWN'), proof(3, 'GRATUIT', '2029-08-31'));
      expect(h.all('#documents strong').map(e => e.textContent)).toEqual(['DOC-5', 'DOC-4']);
      expect(h.one('#recap').textContent).toContain('31/08/2027');
      choose('DOC-4');
      await next('Continuer');
      choose('Réseau 30');
      h.click('#agreed');
      expect((await createCard()).request.body).toEqual(jasmine.objectContaining({ profileCode: 'ECOLE', holderId: 7, proofId: 4, proofLastValidDay: '2027-01-31' }));
    });

    it('devrait créer un dossier inconnu, avec le même requestId au nouvel essai et un autre si la saisie change', async () => {
      await atClient();
      h.type('#lastName', 'Trabelsi');
      await next();
      expect(found([]).request.body.birthDate).toBeNull();
      expect(h.one('#unknown').textContent).toContain('Personne à ce nom');
      await next('Créer son dossier');
      expect(errors()).toContain('il faut le nom, le prénom et la date');
      await identity();
      found([]);
      await next('Créer son dossier');
      const first = h.fail('POST', `${BASE}/holders`, 0, {});
      expect(errors()).toContain('Serveur injoignable');
      await next('Créer son dossier');
      const second = h.fail('POST', `${BASE}/holders`, 0, {});
      expect(second.request.body).toEqual({ requestId: first.request.body.requestId, lastName: 'Trabelsi', firstName: 'Amel', birthDate: '2010-05-04' });
      h.type('#firstName', 'Amal');
      expect(h.all('#unknown').length).withContext('chercher de nouveau').toBe(0);
      await next('Chercher le client');
      found();
      h.click('#createAnyway');
      const third = h.reply('POST', `${BASE}/holders`, holder());
      expect(third.request.body.requestId).not.toBe(first.request.body.requestId);
      readHolder();
      expect(h.one('#client').textContent).toContain('Amel Trabelsi');
      h.click('#changeClient');
      expect(h.all('#identity').length).toBe(1);
    });

    it('devrait exiger un document valable et l\'enregistrer, sans date de fin pour un scolaire', async () => {
      await atClient();
      await identity();
      found();
      choose('Amel Trabelsi');
      readHolder(proof(1, 'ECOLE', '2026-12-01', 'EXPIRED'));
      expect(h.all('#validUntil').length).toBe(0);
      await next('Enregistrer le document');
      expect(errors()).toContain('Il faut le numéro du document.');
      h.type('#reference', ' ETU-1 ');
      h.type('#issuer', ' Lycée ');
      await next('Enregistrer le document');
      const first = h.fail('POST', `${BASE}/holders/7/proofs`, 0, {});
      await next('Enregistrer le document');
      const request = h.reply('POST', `${BASE}/holders/7/proofs`, proof(9, 'ECOLE', '2027-08-31'));
      expect(request.request.body).toEqual({
        requestId: first.request.body.requestId, profileCode: 'ECOLE', documentReference: 'ETU-1', issuer: 'Lycée', validUntil: null
      });
      expect(h.text).withContext('le client reste à l\'écran').toContain('Amel Trabelsi');
      readHolder(proof(8, 'ECOLE', '2028-08-31'), proof(9, 'ECOLE', '2027-08-31'));
      expect(h.component.flow.proof()?.id).withContext('le document présenté est retenu').toBe(9);
      h.click('#newDocument');
      expect(h.one<HTMLInputElement>('#reference').value).toBe('');
      h.click('#keepDocument');
      await next('Continuer');
      expect(title()).toBe('Montrez les prix au client');
    });

    it('devrait demander la date de fin d\'une gratuité, vendue 0 sans rendu de monnaie', async () => {
      await atClient('Gratuité');
      await identity();
      found();
      choose('Amel Trabelsi');
      readHolder();
      h.type('#reference', 'AB-1');
      await next('Enregistrer le document');
      expect(errors()).toContain('sa date de fin');
      h.type('#validUntil', '2027-03-01');
      await next('Enregistrer le document');
      expect(h.fail('POST', `${BASE}/holders/7/proofs`, 400, { error: 'proof_expired' }).request.body.validUntil).toBe('2027-03-01');
      expect(errors()).toContain('n\'est plus valable');
    });

    it('ne devrait rattacher une carte civile au client que si elle est à son nom', async () => {
      await atClient('Civil');
      expect(h.all('#identity').length).toBe(0);
      choose('Carte à son nom');
      await identity();
      found();
      choose('Amel Trabelsi');
      readHolder();
      expect(h.all('#document').length).toBe(0);
      await next('Continuer');
      choose('Réseau 30');
      h.click('#agreed');
      const request = await createCard();
      expect(request.request.body).toEqual(jasmine.objectContaining({ holderId: 7, proofId: null }));
      request.flush({ cardUid: CARD, outcome: refused('PROFILE_NOT_SOLD') });
      h.refresh();
      h.click('#back');
      choose('Carte sans nom');
      expect(h.text).not.toContain('Trabelsi');
      await next('Continuer');
      h.click('#agreed');
      expect((await createCard()).request.body.holderId).toBeNull();
    });

    it('devrait effacer le client quand l\'agent abandonne', async () => {
      await atClient();
      await identity();
      found();
      choose('Amel Trabelsi');
      readHolder(proof(4, 'ECOLE', '2027-01-31'));
      h.click('#abandon');
      expect(title()).toBe('Que veut le client ?');
      expect(h.component.store.holder()).toBeNull();
      expect(h.component.flow.profileCode()).toBeNull();
    });

    it('devrait dire si le dossier du client est illisible', async () => {
      await atClient();
      await identity();
      found();
      choose('Amel Trabelsi');
      h.fail('GET', `${BASE}/holders/7`, 404, { error: 'holder_not_found' });
      expect(errors()).toContain('n\'existe pas');
    });
  });

  describe('carte bloquée', () => {
    const presentChecked = async (state: string | null, checked = true) => {
      await ready(issued);
      h.click('#subscription');
      h.type('#cardSelect', h.all<HTMLOptionElement>('#cardSelect option')[1].value);
      readCard();
      checkCard(state, checked);
      h.fail('GET', `/api/cards/${CARD}/holder`, 404, { error: 'card_holder_not_found' });
    };
    const closed = () => h.one<HTMLButtonElement>('#sell').disabled && h.one<HTMLButtonElement>('#renew').disabled;

    it('devrait refuser toute vente sur une carte perdue, volée ou bloquée, et dire quoi faire', async () => {
      await presentChecked('LOST');
      expect(h.one('#cardBlocked').textContent).toContain('déclarée perdue');
      expect(h.one('#cardBlocked').textContent).toContain('carte de remplacement');
      expect(h.one('#cardBlocked').getAttribute('role')).toBe('alert');
      expect(closed()).toBeTrue();
      expect(h.all('#cardUnchecked').length).toBe(0);

      h.component.store.selectCard(CARD);
      readCard();
      expect(h.all('#cardBlocked').length).withContext('l\'ancien état ne reste pas affiché').toBe(0);
      expect(closed()).toBeTrue();
      checkCard('STOLEN');
      h.fail('GET', `/api/cards/${CARD}/holder`, 404, {});
      expect(h.one('#cardBlocked').textContent).toContain('déclarée volée');
      expect(closed()).toBeTrue();

      h.component.store.selectCard(CARD);
      readCard();
      checkCard('BLOCKED');
      h.fail('GET', `/api/cards/${CARD}/holder`, 404, {});
      expect(h.one('#cardBlocked').textContent).toContain('bloquée par le responsable');
      expect(h.one('#cardBlocked').textContent).toContain('il la déclare d\'abord ; vous pourrez ensuite la remplacer ici');
      expect(closed()).toBeTrue();
    });

    it('devrait ouvrir la vente sur une carte utilisable ou encore inconnue de la plateforme', async () => {
      await presentChecked('USABLE');
      expect(h.all('#cardBlocked, #cardUnchecked, #cardChecking').length).toBe(0);
      expect(h.one<HTMLButtonElement>('#sell').disabled).toBeFalse();
      h.component.store.selectCard(CARD);
      readCard();
      checkCard(null);
      h.fail('GET', `/api/cards/${CARD}/holder`, 404, {});
      expect(h.all('#cardBlocked, #cardUnchecked').length).toBe(0);
      expect(h.one<HTMLButtonElement>('#sell').disabled).toBeFalse();
    });

    it('devrait dire hors réseau que la carte n\'est pas vérifiée, et laisser vendre', async () => {
      await presentChecked(null, false);
      expect(h.one('#cardUnchecked').textContent).toContain('ne peut pas vérifier si cette carte est bloquée');
      expect(h.one('#cardUnchecked').textContent).toContain('contrôlée à l\'envoi');
      expect(h.one<HTMLButtonElement>('#sell').disabled).toBeFalse();
      expect(h.one<HTMLButtonElement>('#renew').disabled).toBeFalse();
    });

    it('devrait attendre la vérification avant d\'ouvrir la vente, et laisser vendre si elle échoue', async () => {
      await ready(issued);
      h.click('#subscription');
      h.type('#cardSelect', h.all<HTMLOptionElement>('#cardSelect option')[1].value);
      readCard();
      h.fail('GET', `/api/cards/${CARD}/holder`, 404, {});
      expect(h.one('#cardChecking').textContent).toContain('Vérification');
      expect(h.one<HTMLButtonElement>('#sell').disabled).toBeTrue();
      const check = h.expect('POST', `${SIM}/card-checks`);
      expect(check.request.body).toEqual({ cardUid: CARD });
      check.flush({}, { status: 500, statusText: 'Erreur' });
      h.refresh();
      expect(h.one('#cardUnchecked')).toBeTruthy();
      expect(h.one<HTMLButtonElement>('#sell').disabled).toBeFalse();
    });

    it('devrait abandonner la vérification d\'une carte retirée', async () => {
      await ready(issued);
      h.component.store.selectCard(CARD);
      const first = h.expect('POST', `${SIM}/card-checks`);
      h.component.store.selectCard(null);
      expect(first.cancelled).toBeTrue();
      expect(h.component.store.cardCheck()).toBeNull();
      h.expect('GET', `/api/simulator/cards/${CARD}/image`);
      h.expect('GET', `/api/cards/${CARD}/holder`);
    });

    it('devrait vérifier de nouveau la carte posée quand le réseau change', async () => {
      await presentChecked('USABLE');
      h.click('#networkToggle');
      h.reply('PUT', `${SIM}/network`, { online: false });
      readJournal(issued, { online: false });
      checkCard(null, false);
      expect(h.one('#cardUnchecked')).toBeTruthy();
      h.click('#networkToggle');
      h.reply('PUT', `${SIM}/network`, { online: true });
      readJournal(issued);
      checkCard('LOST');
      expect(h.one('#cardBlocked')).toBeTruthy();
      expect(closed()).toBeTrue();
    });

    it('devrait relire la carte quand le guichet refuse une vente parce qu\'elle est bloquée', async () => {
      await atPayment();
      (await pay()).flush(refused('CARD_DECLARED_LOST'));
      h.refresh();
      checkCard('LOST');
      quoted({ isAllowed: false, refusal: 'CARD_DECLARED_LOST', amountMillimes: null, lastServiceDay: null, firstServiceDay: null });
      expect(errors()).toContain('déclarée perdue ou volée');
      expect(h.component.store.cardBlocked()).toBeTrue();
    });

    it('devrait dire qu\'une vente envoyée a été enregistrée avec une anomalie', async () => {
      await ready([sale(1, 'CARD_ISSUE'), sale(2, 'SUBSCRIPTION', CARD, { uploadResult: 'ANOMALY' }), sale(3, 'PROFILE_RENEWAL', CARD, { status: 'Abandoned', uploadResult: 'ANOMALY' })]);
      expect(h.one('#flaggedState').textContent.replace(/\s+/g, ' ').trim()).toBe('Une vente enregistrée avec une anomalie : le responsable la verra');
      h.component.store.journal.set(journal([sale(1, 'CARD_ISSUE', CARD, { uploadResult: 'ANOMALY' }), sale(2, 'SUBSCRIPTION', CARD, { uploadResult: 'ANOMALY' })]));
      h.refresh();
      expect(h.one('#flaggedState').textContent.replace(/\s+/g, ' ').trim()).toBe('2 ventes enregistrées avec une anomalie : le responsable les verra');
      h.component.store.journal.set(journal(issued));
      h.refresh();
      expect(h.all('#flaggedState').length).toBe(0);
    });
  });

  describe('carte sur le lecteur', () => {
    it('devrait montrer le client et l\'état de chaque abonnement', async () => {
      await presentCard({
        contracts: [contract(0, 'R30', '2026-12-01', '2026-12-30'), contract(1, 'L3', '2026-11-01', '2026-12-14'), contract(2, 'R30', '2026-12-16', '2027-01-14')]
      }, 7);
      readHolder();
      expect(h.one('#cardName').textContent).toBe('Amel Trabelsi');
      const lines = h.all('#contracts li').map(e => e.textContent);
      expect(lines[0]).toContain('Réseau 30. En cours, jusqu\'au 30/12/2026');
      expect(lines[1]).toContain('Ligne 3. Terminé le 14/12/2026');
      expect(lines[2]).toContain('Du 16/12/2026 au 14/01/2027');
    });

    it('devrait lire le client d\'une vente pas encore envoyée dans le journal du guichet', async () => {
      await ready([sale(1, 'CARD_ISSUE', OTHER, {}, 8), sale(2, 'CARD_ISSUE', CARD, { status: 'Abandoned' }, 9), sale(3, 'CARD_ISSUE', CARD, {}, 7), sale(4, 'SUBSCRIPTION')]);
      h.component.flow.presentCard(CARD);
      readCard();
      checkCard();
      readHolder();
      expect(h.one('#cardName').textContent).toBe('Amel Trabelsi');
    });

    it('devrait exiger le renouvellement d\'un tarif terminé, et refuser une carte terminée', async () => {
      await presentCard({ profile: { profileCode: 'ECOLE', lastServiceDay: '2026-12-14' } });
      expect(h.one('#tariffEnded').textContent).toContain('14/12/2026');
      expect(h.one<HTMLButtonElement>('#sell').disabled).toBeTrue();
      expect(h.one<HTMLButtonElement>('#renew').disabled).toBeFalse();
      h.component.store.selectCard(CARD);
      readCard(CARD, { cardLastServiceDay: '2026-12-14', profile: { profileCode: 'ECOLE', lastServiceDay: DAY } });
      checkCard();
      h.fail('GET', `/api/cards/${CARD}/holder`, 404, {});
      expect(h.all('#cardEnded').length).toBe(1);
      expect(h.one<HTMLButtonElement>('#sell').disabled).toBeTrue();
      expect(h.one<HTMLButtonElement>('#renew').disabled).toBeTrue();
      h.component.store.selectCard(CARD);
      readCard(CARD, { cardLastServiceDay: DAY, profile: { profileCode: 'ECOLE', lastServiceDay: DAY } });
      checkCard();
      h.fail('GET', `/api/cards/${CARD}/holder`, 404, {});
      expect(h.one<HTMLButtonElement>('#sell').disabled).withContext('le dernier jour compte').toBeFalse();
    });

    it('ne devrait pas renouveler tant que le client de la carte est inconnu, et permettre de relire', async () => {
      await ready(issued);
      h.component.flow.presentCard(CARD);
      readCard();
      checkCard();
      expect(h.one<HTMLButtonElement>('#renew').disabled).toBeTrue();
      h.fail('GET', `/api/cards/${CARD}/holder`, 500, {});
      expect(errors()).toContain('n\'a pas pu être lu');
      expect(h.one<HTMLButtonElement>('#renew').disabled).toBeTrue();
      h.click('#retryHolder');
      readCard();
      checkCard();
      h.reply('GET', `/api/cards/${CARD}/holder`, { holderId: 7 });
      readHolder();
      expect(h.one<HTMLButtonElement>('#renew').disabled).toBeFalse();
    });

    it('devrait dire si la carte n\'existe plus et permettre de relire', async () => {
      await ready(issued);
      h.click('#renewTariff');
      expect(title()).toBe('Posez la carte du client sur le lecteur');
      h.component.flow.presentCard(CARD);
      h.fail('GET', `/api/simulator/cards/${CARD}/image`, 404, { error: 'card_not_in_simulator' });
      checkCard(null);
      h.fail('GET', `/api/cards/${CARD}/holder`, 404, {});
      expect(h.one('#cardError').textContent).toContain('n\'existe plus');
      h.click('#retryCard');
      readCard();
      checkCard();
      h.fail('GET', `/api/cards/${CARD}/holder`, 404, {});
      h.click('#cardHome');
      expect(h.component.store.cardUid()).toBeNull();
    });

    it('ne devrait pas changer de carte au milieu d\'une vente', async () => {
      await atPayment();
      expect(h.one<HTMLSelectElement>('#cardSelect').disabled).toBeTrue();
      h.component.flow.presentCard(OTHER);
      expect(h.component.store.cardUid()).toBe(CARD);
    });
  });

  describe('vente', () => {
    it('devrait demander un devis à chaque choix, et ne jamais continuer sans lui', async () => {
      await presentCard();
      h.click('#sell');
      expect(blocked()).toBeTrue();
      choose('Réseau 30');
      const dropped = h.expect('POST', `${SIM}/quotes`);
      expect(blocked()).toBeTrue();
      choose('Ligne 3');
      expect(dropped.cancelled).toBeTrue();
      expect(quoted({ amountMillimes: 12000 }).request.body).toEqual({ cardUid: CARD, productCode: 'L3', firstServiceDay: null });
      expect(blocked()).toBeFalse();
      expect(h.one('#firstDay').getAttribute('min')).toBe(DAY);
      expect(h.one('#firstDay').getAttribute('max')).toBe('2027-01-14');
      h.type('#firstDay', '2026-12-20');
      expect(blocked()).withContext('le devis d\'avant ne vaut plus').toBeTrue();
      expect(quoted({ isAllowed: false, refusal: 'CARD_FULL' }).request.body.firstServiceDay).toBe('2026-12-20');
      expect(errors()).toContain('elle est pleine');
      expect(blocked()).toBeTrue();
      h.type('#firstDay', '');
      h.fail('POST', `${SIM}/quotes`, 404, { error: 'card_not_in_simulator' });
      expect(errors()).toContain('n\'existe plus');
      expect(blocked()).toBeTrue();
    });

    it('devrait calculer le rendu et refuser une somme insuffisante', async () => {
      await atPayment();
      expect(h.all('.given button').map(b => b.textContent.trim())).toEqual(['35,500\u00a0DT', '40\u00a0DT', '50\u00a0DT']);
      expect(blocked()).withContext('le rendu est facultatif').toBeFalse();
      h.click('.given button', 2);
      expect(h.one('#change strong').textContent.trim()).toBe('14,500\u00a0DT');
      h.type('#given', '35,499');
      expect(h.one('#change').textContent).toContain('Il manque 0,001\u00a0DT');
      expect(blocked()).toBeTrue();
      h.type('#given', '35,5');
      expect(h.one('#change strong').textContent.trim()).toBe('0\u00a0DT');
      expect(blocked()).toBeFalse();
      h.type('#given', 'abc');
      expect(h.one('#change').textContent).toContain('Écrivez une somme');
      expect(blocked()).toBeTrue();
      const enter = new KeyboardEvent('keydown', { key: 'Enter', cancelable: true });
      h.one('#given').dispatchEvent(enter);
      expect(enter.defaultPrevented).withContext('Entrée ne valide pas la vente').toBeTrue();
    });

    it('ne devrait rien demander à payer pour un abonnement gratuit', async () => {
      await atPayment({ amountMillimes: 0 });
      expect(title()).toBe('Rien à payer, validez');
      expect(h.all('#cash').length).toBe(0);
      await next('Valider');
      readJournal(issued);
      h.reply('POST', `${SIM}/sales`, ok(sale(2, 'SUBSCRIPTION')));
      readCard();
      readJournal([...issued, sale(2, 'SUBSCRIPTION')]);
      expect(h.one('#doneFacts').textContent).toContain('Gratuit, vente n°\u00a02');
      expect(h.all('#cardNumber').length).toBe(0);
    });

    it('ne devrait vendre qu\'une fois pour un double clic', async () => {
      await atPayment();
      h.one('#primary').click();
      h.one('#primary').click();
      h.component.flow.sell();
      h.refresh();
      readJournal(issued);
      h.expect('POST', `${SIM}/sales`);
      h.component.flow.home();
      expect(h.component.flow.screen()).withContext('pas d\'abandon pendant l\'envoi').toBe('journey');
    });

    it('devrait revenir au choix avec un nouveau devis après un refus, sans revendre seul', async () => {
      await atPayment();
      (await pay()).flush(refused('QUOTE_CHANGED'));
      h.refresh();
      expect(title()).toBe('Quel abonnement ?');
      expect(blocked()).toBeTrue();
      quoted({ amountMillimes: 40000 });
      expect(errors()).toContain('rien n\'a été vendu');
      expect(errors()).toContain('n\'est plus celui montré');
    });

    it('devrait dire que rien n\'est fait si le journal est illisible avant l\'envoi ou si le guichet n\'a pas les prix', async () => {
      await atPayment();
      await next();
      loseJournal();
      expect(errors()).toContain('Serveur injoignable');
      (await pay()).flush({ error: 'platform_unreachable' }, { status: 503, statusText: 'Indisponible' });
      h.refresh();
      expect(errors()).toContain('Rien n\'a été enregistré');
      expect(title()).toBe('Encaissez, puis validez');
      expect(h.component.store.unverified()).toBeNull();
    });

    it('devrait interdire tout autre geste tant que l\'issue est inconnue, puis retrouver la vente', async () => {
      await atPayment();
      (await pay()).flush({}, { status: 0, statusText: 'Réseau' });
      loseJournal();
      expect(title()).toBe('N\'encaissez pas une deuxième fois');
      expect(h.all('#primary').length).toBe(0);
      expect(h.one<HTMLSelectElement>('#cardSelect').disabled).toBeTrue();
      h.component.store.write('SUBSCRIPTION', { cardUid: CARD }, () => fail('aucun envoi attendu')!).subscribe(() => fail('aucune écriture attendue'));
      h.click('#verify');
      loseJournal();
      expect(h.one('#verifyError').textContent).toContain('Réessayez');
      expect(h.one<HTMLButtonElement>('#verify').disabled).toBeFalse();
      h.click('#verify');
      const after = [...issued, sale(3, 'SUBSCRIPTION')];
      readJournal(after);
      readCard();
      readJournal(after);
      expect(title()).toBe('C\'est fait');
      expect(h.one('#doneFacts').textContent).toContain('vente n°\u00a03');
    });

    it('ne devrait pas prendre une vente ancienne, d\'une autre carte, d\'un autre type ou abandonnée pour la vente perdue', async () => {
      await atPayment();
      await next();
      const before = [...issued, sale(2, 'SUBSCRIPTION')];
      readJournal(before);
      h.fail('POST', `${SIM}/sales`, 502, {});
      readJournal([...before, sale(3, 'SUBSCRIPTION', OTHER), sale(4, 'PROFILE_RENEWAL'), sale(5, 'SUBSCRIPTION', CARD, { status: 'Abandoned' })]);
      expect(errors()).toContain('rien n\'a été enregistré');
      expect(title()).toBe('Encaissez, puis validez');
    });

    it('devrait garder le requestId d\'une vente sans réponse, et en changer pour une autre vente', async () => {
      await atPayment();
      const first = await pay();
      const id = first.request.body.requestId;
      first.flush({}, { status: 504, statusText: 'Timeout' });
      readJournal(issued);
      const second = await pay();
      expect(second.request.body.requestId).toBe(id);
      second.flush(refused('CARD_FULL'));
      h.refresh();
      quoted();
      await next();
      const third = await pay();
      expect(third.request.body.requestId).not.toBe(id);
    });

    it('devrait dire qu\'aucun abonnement n\'est vendu à ce tarif', async () => {
      await presentCard({ profile: { profileCode: 'ANCIEN', lastServiceDay: null } });
      h.click('#sell');
      expect(h.all('#noOffer').length).toBe(1);
      expect(blocked()).toBeTrue();
    });
  });

  describe('renouvellement', () => {
    const school = { profile: { profileCode: 'ECOLE', lastServiceDay: '2026-12-10' } };

    it('devrait proposer le tarif et le client de la carte, puis renouveler et permettre de vendre', async () => {
      await presentCard(school, 7);
      readHolder(proof(5, 'ECOLE', '2027-08-31'));
      h.click('#renew');
      expect(h.one('app-choice button[aria-pressed=true] strong').textContent).toBe('Scolaire');
      await next('Continuer');
      expect(h.all('#changeClient, #identity, #naming').length).withContext('une carte garde son client').toBe(0);
      await next('Continuer');
      expect(h.one('#renewal').textContent).toContain('Scolaire, jusqu\'au 10/12/2026');
      expect(h.one('#renewal').textContent).toContain('Scolaire, jusqu\'au 31/08/2027');
      await next('Renouveler le tarif');
      readJournal(issued);
      const request = h.reply('POST', `${SIM}/profile-renewals`, ok(sale(2, 'PROFILE_RENEWAL')));
      expect(request.request.body).toEqual({ requestId: jasmine.stringMatching(UUID), cardUid: CARD, profileCode: 'ECOLE', holderId: 7, proofId: 5, proofLastValidDay: '2027-08-31' });
      readCard(CARD, { profile: { profileCode: 'ECOLE', lastServiceDay: '2027-08-31' } });
      readJournal([...issued, sale(2, 'PROFILE_RENEWAL')]);
      expect(title()).toBe('Tarif renouvelé');
      h.click('#sellNow');
      expect(h.one('#recap').textContent).toContain('31/08/2027');
      expect(h.all('#offers app-choice').length).toBe(1);
    });

    it('ne devrait pas renouveler pour la même date de fin', async () => {
      await presentCard({ profile: { profileCode: 'ECOLE', lastServiceDay: '2027-08-31' } }, 7);
      readHolder(proof(5, 'ECOLE', '2027-08-31'));
      h.click('#renew');
      await next();
      await next();
      expect(h.all('#unchanged').length).toBe(1);
      expect(blocked()).toBeTrue();
    });

    it('devrait refuser de renouveler un tarif civil déjà au nom du client, mais permettre un autre tarif', async () => {
      await presentCard({}, 7);
      readHolder(proof(3, 'GRATUIT', '2027-03-01'));
      h.click('#renew');
      expect(h.all('#nothingToRenew').length).toBe(1);
      expect(blocked()).toBeTrue();
      h.component.flow.renew();
      choose('Gratuité');
      expect(h.all('#nothingToRenew').length).toBe(0);
      await next();
      await next();
      await next();
      readJournal(issued);
      h.reply('POST', `${SIM}/profile-renewals`, refused('PROOF_REQUIRED'));
      expect(errors()).toContain('en cours de validité');
    });

    it('devrait mettre à son nom une carte sans nom', async () => {
      await presentCard();
      h.click('#renew');
      await next();
      choose('Carte à son nom');
      h.component.flow.chooseHolder(7);
      readHolder();
      await next('Continuer');
      await next('Renouveler le tarif');
      readJournal(issued);
      expect(h.reply('POST', `${SIM}/profile-renewals`, ok(sale(2, 'PROFILE_RENEWAL'))).request.body.holderId).toBe(7);
      readCard();
      readJournal([...issued, sale(2, 'PROFILE_RENEWAL')]);
      expect(h.component.face()!.title).toBe('Amel Trabelsi');
      h.click('#sellNow');
      h.click('#back');
      expect(h.one<HTMLButtonElement>('#renew').disabled).toBeFalse();
      expect(h.one('#cardName').textContent).toBe('Amel Trabelsi');
    });
  });

  it('devrait garder le journal signé dans les outils de démonstration : 50 dernières lignes, la plus récente en premier', async () => {
    await ready([...Array.from({ length: 51 }, (_, i) => sale(i + 1, 'SUBSCRIPTION')), sale(52, 'AUTRE', CARD, { status: 'Abandoned', upload: 'NotSent', uploadResult: null })]);
    expect(h.one<HTMLDetailsElement>('#demoTools').open).toBeFalse();
    const rows = h.all('#journalTable tbody tr');
    expect(rows.length).toBe(50);
    expect(rows[0].textContent).toContain('Abandonnée');
    expect(rows[0].textContent).not.toContain('À envoyer');
    expect(rows[1].textContent).not.toContain('RECORDED');
    expect(rows[1].textContent).toContain('sig-51');
    expect(h.one('#journalTable caption').textContent).toContain('les 50 lignes les plus récentes sur 52');
  });
});
