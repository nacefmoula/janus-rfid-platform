import { TestBed } from '@angular/core/testing';
import { NotificationService } from '../../../core/services/notification.service';
import { SessionService } from '../../../core/services/session.service';
import { BASE, ReferentialHarness } from '../../referential/shared/referential-harness.spec';
import { CardEdit, CardFileComponent } from './card-file.component';

const UID = '04AABBCCDDEEFF';
const OTHER = '04112233445566';
const card = (change: object = {}) => ({
  uid: UID, organizationCode: 'DEMO-TRANSIT', status: 'Active', label: 'Carte test', balanceMillimes: 0, transactionsCount: 0,
  limit: 50, offset: 0, transactions: [], ...change
});
const plan = (change: object = {}) => ({
  cardUid: UID, reason: 'LOST', declaredAt: '2026-12-22T12:00:00Z', profile: null, contracts: [], newCardFeeMillimes: 5000,
  newCardFeeCharged: false, replacementCardUid: null, unreceivedContracts: 0, ...change
});
const sale = (id: number, change: object = {}) => ({
  id, counterCode: 'GUICHET-1', saleNumber: id, type: 'SUBSCRIPTION', serviceDay: '2026-12-02', cardUid: UID, productCode: 'R30',
  firstServiceDay: '2026-12-02', lastServiceDay: '2026-12-31', replacedCardUid: null, amountMillimes: 30000, result: 'RECORDED', ...change
});
const ledger = (change: object = {}) => ({
  cardUid: UID, balanceMillimes: 0, ledgerSumMillimes: 0, isBalanced: true, items: [], page: 1, pageSize: 25, totalCount: 0, totalPages: 0, ...change
});

describe('CardFileComponent', () => {
  let h: ReferentialHarness<CardFileComponent>;
  const heard: { closed: number; changed: number; opened: string[]; edited: CardEdit[] } = { closed: 0, changed: 0, opened: [], edited: [] };

  const cardUrl = (uid = UID) => `/api/cards/${uid}?limit=50&offset=0`;
  const salesUrl = (options = '', uid = UID, base = BASE) => `${base}/sales?cardUid=${uid}${options}`;
  const noHolder = (uid = UID) => h.fail('GET', `/api/cards/${uid}/holder`, 404, { error: 'card_holder_not_found' });
  const readSales = (items: object[] = [], nextAfterId: number | null = null, issue: object[] = [], uid = UID) => {
    h.reply('GET', salesUrl('', uid), { items, nextAfterId });
    h.reply('GET', salesUrl('&type=CARD_ISSUE', uid), { items: issue, nextAfterId: null });
  };
  const start = (uid = UID) => {
    h = ReferentialHarness.create(CardFileComponent, { uid });
    Object.assign(heard, { closed: 0, changed: 0, opened: [], edited: [] });
    h.component.closed.subscribe(() => heard.closed++);
    h.component.changed.subscribe(() => heard.changed++);
    h.component.opened.subscribe(other => heard.opened.push(other));
    h.component.edited.subscribe(edit => heard.edited.push(edit));
  };
  /** Fiche d'une carte sans nom ni vente. */
  const open = (change: object = {}, declaration?: object) => {
    start();
    h.reply('GET', cardUrl(), card(change));
    if (declaration) h.reply('GET', `/api/cards/${UID}/replacement-plan`, declaration);
    else if ('status' in change) h.fail('GET', `/api/cards/${UID}/replacement-plan`, 409, { error: 'card_not_declared' });
    noHolder();
    readSales();
  };
  const has = (selector: string) => h.all(selector).length > 0;
  const text = (selector: string) => h.one(selector).textContent!.replace(/\s+/g, ' ').trim();
  const declareUrl = `/api/cards/${UID}/loss-declarations`;
  const fillDeclaration = (index = 0) => {
    h.all<HTMLInputElement>('input[name=lossReason]')[index].click();
    h.refresh();
    h.click('#confirmLoss');
  };
  const send = (index = 0) => {
    h.click('#askLoss');
    fillDeclaration(index);
    h.click('#declare');
    return h.expect('POST', declareUrl);
  };

  beforeEach(() => {
    ReferentialHarness.configure();
    TestBed.inject(SessionService).setAdminToken('jeton-admin');
  });

  afterEach(() => h.http.verify());

  describe('état réel', () => {
    it('devrait dire qu\'une carte est en service sans demander de déclaration', () => {
      open();
      expect(text('#cardState')).toContain('En service');
      expect(text('#cardState')).toContain('La carte fonctionne.');
      expect(has('#askLoss')).toBeTrue();
      expect(has('#replacement')).toBeFalse();
    });

    it('devrait dire qu\'une carte seulement bloquée peut être remise en service ou déclarée', () => {
      open({ status: 'Revoked' });
      expect(text('#cardState')).toContain('Bloquée');
      expect(text('#cardState')).toContain('Vous pouvez la remettre en service');
      expect(has('#askLoss')).toBeTrue();
      h.click('#editCard');
      expect(heard.edited).toEqual([{ card: jasmine.objectContaining({ uid: UID, status: 'Revoked', label: 'Carte test' }) as never, declared: false }]);
    });

    for (const [reason, label, word] of [['LOST', 'Perdue', 'perdue'], ['STOLEN', 'Volée', 'volée']]) {
      it(`devrait distinguer une carte ${word} : ni déclaration, ni remise en service`, () => {
        open({ status: 'Revoked' }, plan({ reason }));
        expect(text('#cardState')).toContain(label);
        expect(text('#cardState')).toContain(`Déclarée ${word} le 22/12/2026`);
        expect(text('#cardState')).not.toContain('remettre en service');
        expect(text('#replacement')).toContain('au guichet');
        expect(has('#loss')).toBeFalse();
        h.click('#editCard');
        expect(heard.edited[0].declared).toBeTrue();
      });
    }

    it('devrait ouvrir la nouvelle carte, et l\'ancienne depuis la nouvelle', () => {
      open({ status: 'Revoked' }, plan({ replacementCardUid: OTHER, newCardFeeCharged: true }));
      expect(text('#replacement')).toBe('Remplacée par la carte n° 0411 2233 4455 66.');
      h.click('#openNew');
      expect(heard.opened).toEqual([OTHER]);

      h.fixture.componentRef.setInput('uid', OTHER);
      h.refresh();
      h.reply('GET', cardUrl(OTHER), card({ uid: OTHER }));
      noHolder(OTHER);
      readSales([], null, [sale(8, { type: 'CARD_ISSUE' }), sale(7, { type: 'CARD_ISSUE', replacedCardUid: UID })], OTHER);
      expect(text('#replaces')).toContain('04AA BBCC DDEE FF');
      h.click('#openOld');
      expect(heard.opened).toEqual([OTHER, UID]);
    });

    it('ne devrait jamais présenter une erreur de lecture comme un état, puis relire', () => {
      start();
      h.fail('GET', cardUrl(), 500, {});
      expect(has('#cardState')).toBeFalse();
      expect(has('#editCard')).toBeFalse();
      expect(has('#fileError')).toBeTrue();
      h.click('#fileError button');
      expect(has('#fileError')).toBeFalse();
      h.reply('GET', cardUrl(), card({ status: 'Revoked' }));
      // Bloquée, ou perdue ? Sans la réponse, la fiche ne tranche pas.
      h.fail('GET', `/api/cards/${UID}/replacement-plan`, 503, {});
      expect(has('#cardState')).toBeFalse();
      expect(has('#askLoss')).toBeFalse();
      expect(has('#fileError')).toBeTrue();
      expect(TestBed.inject(NotificationService).toasts()).toEqual([]);
    });

    it('devrait ignorer la réponse d\'une carte quittée', () => {
      start();
      const late = h.expect('GET', cardUrl());
      h.fixture.componentRef.setInput('uid', OTHER);
      h.refresh();
      expect(late.cancelled).toBeTrue();
      h.reply('GET', cardUrl(OTHER), card({ uid: OTHER, label: 'Autre carte' }));
      noHolder(OTHER);
      readSales([], null, [], OTHER);
      expect(text('#cardHolder')).toContain('Autre carte');
    });
  });

  describe('client et ventes', () => {
    it('devrait lire le client et les ventes dans la société de la carte', () => {
      const base = '/api/organizations/AUTRE';
      start();
      h.reply('GET', cardUrl(), card({ organizationCode: 'AUTRE' }));
      h.reply('GET', `/api/cards/${UID}/holder`, { holderId: 7 });
      h.reply('GET', `${base}/holders/7`, { id: 7, firstName: 'Amel', lastName: 'Trabelsi', birthDate: '2001-03-14', erased: false, retentionEndsOn: null, proofs: [] });
      h.reply('GET', salesUrl('', UID, base), { items: [], nextAfterId: null });
      h.reply('GET', salesUrl('&type=CARD_ISSUE', UID, base), { items: [], nextAfterId: null });
      expect(text('#cardHolder')).toContain('Amel Trabelsi');
      expect(text('#cardHolder')).toContain('14/03/2001');
      expect(text('#cardSales')).toContain('Aucune vente reçue');
    });

    it('devrait distinguer une carte sans nom, un client effacé et un client illisible', () => {
      open();
      expect(text('#cardHolder')).toContain('Carte sans nom');

      h.fixture.componentRef.setInput('uid', OTHER);
      h.refresh();
      h.reply('GET', cardUrl(OTHER), card({ uid: OTHER }));
      h.fail('GET', `/api/cards/${OTHER}/holder`, 500, {});
      readSales([], null, [], OTHER);
      expect(text('#cardHolder')).not.toContain('Carte sans nom');
      h.click('#cardHolder button');
      h.reply('GET', `/api/cards/${OTHER}/holder`, { holderId: 7 });
      h.reply('GET', `${BASE}/holders/7`, { id: 7, firstName: null, lastName: null, birthDate: null, erased: true, retentionEndsOn: null, proofs: [] });
      expect(text('#cardHolder')).toContain('Client effacé');
      expect(text('#cardHolder')).not.toContain('naissance');
    });

    it('devrait montrer chaque vente, signaler les anomalies et ajouter la page suivante', () => {
      start();
      h.reply('GET', cardUrl(), card());
      noHolder();
      readSales([sale(9, { result: 'ANOMALY' }), sale(8, { type: 'CARD_ISSUE', firstServiceDay: null, lastServiceDay: null, amountMillimes: 0 })], 8);
      const rows = () => h.all('#cardSales tbody tr').map(r => r.textContent!.replace(/\s+/g, ' ').trim());
      expect(rows()[0]).toContain('Abonnement, du 02/12/2026 au 31/12/2026');
      expect(rows()[0]).toContain('GUICHET-1');
      expect(rows()[0]).toContain('30,000 TND');
      expect(rows()[0]).toContain('Avec anomalie');
      expect(rows()[1]).toContain('Nouvelle carte');
      expect(rows()[1]).not.toContain('Avec anomalie');

      h.click('#moreSales');
      expect(h.one<HTMLButtonElement>('#moreSales').disabled).toBeTrue();
      h.fail('GET', salesUrl('&afterId=8'), 503, {});
      expect(rows().length).toBe(2); // ce qui est lu reste affiché
      expect(has('#cardSales [role=alert]')).toBeTrue();
      h.click('#moreSales');
      h.reply('GET', salesUrl('&afterId=8'), { items: [sale(3)], nextAfterId: null });
      expect(rows().length).toBe(3);
      expect(has('#moreSales')).toBeFalse();
      expect(has('#cardSales [role=alert]')).toBeFalse();
    });

    it('devrait dire que les ventes sont illisibles, pas qu\'il n\'y en a pas', () => {
      start();
      h.reply('GET', cardUrl(), card());
      noHolder();
      const issue = h.expect('GET', salesUrl('&type=CARD_ISSUE'));
      h.fail('GET', salesUrl(), 500, {});
      expect(issue.cancelled).toBeTrue();
      expect(text('#cardSales')).not.toContain('Aucune vente');
      h.click('#cardSales button');
      readSales([sale(1)]);
      expect(h.all('#cardSales tbody tr').length).toBe(1);
    });
  });

  describe('ancien porte-monnaie', () => {
    const unfold = async () => {
      h.one<HTMLDetailsElement>('#wallet').open = true;
      h.one('#wallet').dispatchEvent(new Event('toggle'));
      h.refresh();
    };

    it('devrait rester fermé et n\'être lu qu\'à l\'ouverture', async () => {
      start();
      h.reply('GET', cardUrl(), card({
        balanceMillimes: 8500, transactionsCount: 1,
        transactions: [{ id: 1, terminalId: 'BORNE-HIST', eventId: 'uuid-1', amountMillimes: 1500, balanceAfterMillimes: 8500, createdAt: '2026-12-01T08:00:01Z' }]
      }));
      noHolder();
      readSales();
      expect(h.one<HTMLDetailsElement>('#wallet').open).toBeFalse();
      h.http.expectNone(r => r.url.includes('/ledger'));

      await unfold();
      h.reply('GET', `/api/cards/${UID}/ledger?page=1&pageSize=25`, ledger({
        balanceMillimes: 8500, ledgerSumMillimes: 8500, totalCount: 1,
        items: [{ id: 1, entryType: 'OPENING_BALANCE', amountMillimes: 8500, balanceAfterMillimes: 8500, actor: 'ADMIN', reason: null, createdAt: '2026-12-01T07:00:00Z' }]
      }));
      expect(text('#frozenBalance')).toBe('8,500 TND');
      expect(text('#ledgerCheck')).toContain('équilibré, 1 écriture');
      expect(h.all('#debits tbody tr').length).toBe(1);
      expect(h.all('#ledger tbody tr').length).toBe(1);
    });

    it('devrait le dire quand la carte n\'en a jamais eu, et relire un journal illisible', async () => {
      open();
      await unfold();
      h.fail('GET', `/api/cards/${UID}/ledger?page=1&pageSize=25`, 500, {});
      expect(has('#noWallet')).toBeFalse();
      h.click('#wallet button');
      h.reply('GET', `/api/cards/${UID}/ledger?page=1&pageSize=25`, ledger());
      expect(has('#noWallet')).toBeTrue();
      expect(has('#frozenBalance')).toBeFalse();
    });

    it('devrait signaler un journal qui ne tombe pas juste', async () => {
      open();
      await unfold();
      h.reply('GET', `/api/cards/${UID}/ledger?page=1&pageSize=25`, ledger({ isBalanced: false, totalCount: 1 }));
      expect(text('#ledgerCheck')).toContain('écart détecté');
    });
  });

  describe('déclarer perdue ou volée', () => {
    it('devrait demander le motif, avertir que c\'est définitif et exiger la case, comme au guichet', () => {
      open();
      h.click('#askLoss');
      const ready = () => !h.one<HTMLButtonElement>('#declare').disabled;
      expect(ready()).toBeFalse();
      expect(has('#definitive')).toBeFalse();
      h.all<HTMLInputElement>('input[name=lossReason]')[0].click();
      h.refresh();
      expect(text('#definitive')).toContain('définitive : la carte ne fonctionnera plus jamais, même retrouvée');
      expect(text('app-loss-declaration')).toContain('Le client confirme : la carte 04AA BBCC DDEE FF est perdue');
      expect(ready()).toBeFalse();
      h.click('#confirmLoss');
      expect(ready()).toBeTrue();
      expect(text('#declare')).toBe('Déclarer la carte perdue');
      // Un autre motif demande une nouvelle confirmation.
      h.all<HTMLInputElement>('input[name=lossReason]')[1].click();
      h.refresh();
      expect(ready()).toBeFalse();
      expect(text('#declare')).toBe('Déclarer la carte volée');
      h.click('#cancelDeclare');
      expect(has('app-loss-declaration')).toBeFalse();
      expect(has('#askLoss')).toBeTrue();
    });

    for (const status of ['Active', 'Revoked']) {
      it(`devrait déclarer une carte ${status === 'Active' ? 'en service' : 'bloquée'}, puis relire la fiche et la liste`, () => {
        open(status === 'Active' ? {} : { status });
        const request = send(1);
        expect(request.request.body).toEqual({ reason: 'STOLEN', requestId: jasmine.stringMatching(/^[0-9a-f-]{36}$/) });
        h.click('#closeFile');
        h.component.close();
        expect(heard.closed).toBe(0); // le responsable voit d'abord l'issue
        expect(h.one<HTMLButtonElement>('#editCard').disabled).toBeTrue();
        expect(h.one<HTMLButtonElement>('#declare').matches(':disabled')).toBeTrue();
        request.flush({ plan: plan({ reason: 'STOLEN' }) });
        h.refresh();
        expect(heard.changed).toBe(1);
        h.reply('GET', cardUrl(), card({ status: 'Revoked' }));
        h.reply('GET', `/api/cards/${UID}/replacement-plan`, plan({ reason: 'STOLEN' }));
        noHolder();
        readSales();
        expect(text('#cardState')).toContain('Déclarée volée le 22/12/2026');
        expect(has('#notice')).toBeFalse();
        expect(has('#loss')).toBeFalse();
        h.click('#closeFile');
        expect(heard.closed).toBe(1);
      });
    }

    it('devrait montrer l\'état réel, sans erreur, d\'une carte déjà déclarée ailleurs', () => {
      open();
      send(0).flush({ error: 'card_already_declared' }, { status: 409, statusText: 'Conflict' });
      h.refresh();
      h.reply('GET', cardUrl(), card({ status: 'Revoked' }));
      h.reply('GET', `/api/cards/${UID}/replacement-plan`, plan({ reason: 'STOLEN', replacementCardUid: OTHER }));
      noHolder();
      readSales();
      expect(text('#notice')).toContain('déjà déclarée');
      expect(text('#cardState')).toContain('Déclarée volée');
      expect(text('#replacement')).toContain('0411 2233 4455 66');
      expect(has('[role=alert]')).toBeFalse();
      expect(heard.changed).toBe(1);
      expect(TestBed.inject(NotificationService).toasts()).toEqual([]);
    });

    it('devrait renvoyer la même demande quand la réponse se perd, et une autre pour un autre motif', () => {
      open();
      const first = send(0);
      first.flush({}, { status: 504, statusText: 'Error' });
      h.refresh();
      expect(text('#declareError')).toContain('ne sera pas déclarée deux fois');
      expect(heard.changed).toBe(0);
      h.click('#declare');
      const again = h.expect('POST', declareUrl);
      expect(again.request.body).toEqual(first.request.body);
      expect(has('#declareError')).toBeFalse();
      again.flush({}, { status: 0, statusText: 'Error' });
      h.refresh();
      fillDeclaration(1);
      h.click('#declare');
      const other = h.expect('POST', declareUrl);
      expect(other.request.body.reason).toBe('STOLEN');
      expect(other.request.body.requestId).not.toBe(first.request.body.requestId);
      other.flush({ error: 'database_busy' }, { status: 503, statusText: 'Error' });
      h.refresh();
      expect(has('#declareError')).toBeTrue();
    });

    it('devrait dire un refus, et ne pas garder la demande ouverte pour une autre carte', () => {
      open();
      send(0).flush({ error: 'invalid' }, { status: 403, statusText: 'Error' });
      h.refresh();
      expect(text('#declareError')).toContain('session administrateur');
      h.fixture.componentRef.setInput('uid', OTHER);
      h.refresh();
      h.reply('GET', cardUrl(OTHER), card({ uid: OTHER }));
      noHolder(OTHER);
      readSales([], null, [], OTHER);
      expect(has('app-loss-declaration')).toBeFalse();
      h.click('#askLoss');
      expect(has('#declareError')).toBeFalse();
    });
  });

  it('devrait cacher les actions sans le droit, même sur une carte lue', () => {
    open();
    TestBed.inject(SessionService).setActiveRole('ANONYMOUS');
    h.refresh();
    expect(has('#askLoss')).toBeFalse();
    expect(has('#editCard')).toBeFalse();
  });

  it('devrait se fermer avec Échap', () => {
    open();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(heard.closed).toBe(1);
  });
});
