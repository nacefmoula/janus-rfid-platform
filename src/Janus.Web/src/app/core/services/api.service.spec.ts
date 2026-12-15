import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { JanusApiService } from './api.service';
import { SKIP_ERROR_TOAST_CONTEXT, SKIP_GLOBAL_ERROR_TOAST_HEADER } from '../interceptors/error.interceptor';

describe('JanusApiService', () => {
  let service: JanusApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        JanusApiService,
        provideHttpClient(withXhr()),
        provideHttpClientTesting()
      ]
    });
    service = TestBed.inject(JanusApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('devrait appeler GET /health pour vérifier la disponibilité de l\'API', () => {
    service.getHealth().subscribe(res => {
      expect(res.status).toBe('healthy');
      expect(res.service).toBe('janus-api');
    });

    const req = httpMock.expectOne('/health');
    expect(req.request.method).toBe('GET');
    req.flush({ status: 'healthy', service: 'janus-api' });
  });

  it('LOT-7.3b (F02) : n\'expose plus aucune méthode de validation en ligne ni de recharge', () => {
    const api = service as unknown as Record<string, unknown>;
    expect(api['validate']).toBeUndefined();
    expect(api['creditCard']).toBeUndefined();
    expect(api['upsertCard']).toBeUndefined();
  });

  it('devrait appeler GET /api/simulator/cards pour alimenter le simulateur sans privilèges admin ni exposition du solde', () => {
    service.getSimulatorCards().subscribe(cards => {
      expect(cards.length).toBe(2);
      expect(cards[0].uid).toBe('04A1B2C3D4E5F6');
      expect('balanceMillimes' in cards[0]).toBeFalse();
    });

    const req = httpMock.expectOne('/api/simulator/cards');
    expect(req.request.method).toBe('GET');
    req.flush([
      { uid: '04A1B2C3D4E5F6', status: 'Active', label: 'Carte démo active' },
      { uid: '04DEAD00000001', status: 'Revoked', label: 'Carte démo révoquée' }
    ]);
  });

  it('devrait récupérer la synthèse métier via GET /api/dashboard/summary sans appeler /metrics', () => {
    const mockSummary = {
      totalValidations: 15,
      acceptedValidations: 12,
      rejectedValidations: 3,
      activeCardsCount: 2,
      revokedCardsCount: 1,
      totalCardsCount: 3,
      scrapedAt: '2026-10-16T10:00:00Z'
    };

    service.getMetricsSummary().subscribe(summary => {
      expect(summary.totalValidations).toBe(15);
      expect(summary.acceptedValidations).toBe(12);
      expect(summary.rejectedValidations).toBe(3);
      expect(summary.activeCardsCount).toBe(2);
      expect(summary.scrapedAt instanceof Date).toBeTrue();
    });

    const req = httpMock.expectOne('/api/dashboard/summary');
    expect(req.request.method).toBe('GET');
    req.flush(mockSummary);
  });

  it('devrait appeler GET /api/cards avec pagination et filtres serveur pour l\'administration', () => {
    service.getCards(2, 10, '04A1', 'Active').subscribe(res => {
      expect(res.page).toBe(2);
      expect(res.pageSize).toBe(10);
      expect(res.totalCount).toBe(15);
      expect(res.totalPages).toBe(2);
      expect(res.items.length).toBe(1);
      expect('balanceMillimes' in res.items[0]).toBeFalse();
    });

    const req = httpMock.expectOne('/api/cards?page=2&pageSize=10&q=04A1&status=Active');
    expect(req.request.method).toBe('GET');
    req.flush({
      items: [
        { uid: '04A1B2C3D4E5F6', status: 'Active', label: 'Carte 1' }
      ],
      page: 2,
      pageSize: 10,
      totalCount: 15,
      totalPages: 2
    });
  });

  it('devrait appeler GET /api/cards avec paramètres par défaut sans q ni status superflu', () => {
    service.getCards().subscribe(res => {
      expect(res.page).toBe(1);
      expect(res.pageSize).toBe(25);
      expect(res.items.length).toBe(0);
    });

    const req = httpMock.expectOne('/api/cards?page=1&pageSize=25');
    expect(req.request.method).toBe('GET');
    req.flush({
      items: [],
      page: 1,
      pageSize: 25,
      totalCount: 0,
      totalPages: 1
    });
  });

  it('ne devrait pas ajouter de paramètre q vide ni de filtre status ALL à GET /api/cards', () => {
    service.getCards(1, 25, '   ', 'ALL').subscribe(res => {
      expect(res.page).toBe(1);
    });

    const req = httpMock.expectOne('/api/cards?page=1&pageSize=25');
    expect(req.request.method).toBe('GET');
    req.flush({
      items: [],
      page: 1,
      pageSize: 25,
      totalCount: 0,
      totalPages: 1
    });
  });

  it('devrait appeler GET /api/cards/{uid}/audit avec pagination serveur pour l\'administration', () => {
    service.getCardAudit('04A1B2C3D4E5F6', 1, 25).subscribe(res => {
      expect(res.cardUid).toBe('04A1B2C3D4E5F6');
      expect(res.totalCount).toBe(1);
      expect(res.items.length).toBe(0);
    });

    const req = httpMock.expectOne('/api/cards/04A1B2C3D4E5F6/audit?page=1&pageSize=25');
    expect(req.request.method).toBe('GET');
    req.flush({
      cardUid: '04A1B2C3D4E5F6',
      totalCount: 1,
      items: [],
      page: 1,
      pageSize: 25,
      totalPages: 1
    });
  });

  it('LOT-7.3b : met à jour statut et libellé via PUT /api/cards/{uid}, sans jamais envoyer de solde', () => {
    service.updateCard(' 04A1B2C3D4E5F6 ', { status: 'Revoked', label: 'Bloquée', reason: 'Fraude' }).subscribe(res => {
      expect(res).toEqual({ uid: '04A1B2C3D4E5F6', status: 'Revoked', label: 'Bloquée' });
    });

    const req = httpMock.expectOne('/api/cards/04A1B2C3D4E5F6');
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ status: 'Revoked', label: 'Bloquée', reason: 'Fraude' });
    expect(Object.keys(req.request.body)).not.toContain('balanceMillimes');
    expect(Object.keys(req.request.body)).not.toContain('expectedBalanceMillimes');
    req.flush({ uid: '04A1B2C3D4E5F6', status: 'Revoked', label: 'Bloquée' });
  });

  it('LOT-7.3b : lit le journal comptable historique via GET /api/cards/{uid}/ledger, paginé', () => {
    service.getCardLedger(' 04A1B2C3D4E5F6 ', 2, 10).subscribe(res => {
      expect(res.isBalanced).toBeTrue();
      expect(res.items[0].entryType).toBe('FARE_DEBIT');
    });

    const req = httpMock.expectOne('/api/cards/04A1B2C3D4E5F6/ledger?page=2&pageSize=10');
    expect(req.request.method).toBe('GET');
    req.flush({
      cardUid: '04A1B2C3D4E5F6', balanceMillimes: 8500, ledgerSumMillimes: 8500, isBalanced: true,
      items: [{ id: 2, entryType: 'FARE_DEBIT', amountMillimes: -1500, balanceAfterMillimes: 8500, actor: 'BORNE', reason: null, createdAt: '2026-12-01T08:00:01Z' }],
      page: 2, pageSize: 10, totalCount: 11, totalPages: 2
    });
  });

  it('LOT-7.3b : lit le journal avec la pagination par défaut', () => {
    service.getCardLedger('04A1B2C3D4E5F6').subscribe();
    const req = httpMock.expectOne('/api/cards/04A1B2C3D4E5F6/ledger?page=1&pageSize=25');
    req.flush({ cardUid: '04A1B2C3D4E5F6', balanceMillimes: 0, ledgerSumMillimes: 0, isBalanced: true, items: [], page: 1, pageSize: 25, totalCount: 0, totalPages: 0 });
  });

  it('devrait appeler GET /api/simulator/cards/{uid}/presence pour vérifier le statut sans solde', () => {
    service.getCardPresence('04A1B2C3D4E5F6').subscribe(res => {
      expect(res.uid).toBe('04A1B2C3D4E5F6');
      expect(res.status).toBe('Active');
    });

    const req = httpMock.expectOne('/api/simulator/cards/04A1B2C3D4E5F6/presence');
    expect(req.request.method).toBe('GET');
    req.flush({
      uid: '04A1B2C3D4E5F6',
      status: 'Active'
    });
  });
  it('LOT-7.3a : présente une carte à la borne de démonstration via POST /api/simulator/terminal/passages, UID dans le corps, sans toast global', () => {
    const request = { cardUid: '04A1B2C3D4E5F6', lineId: '3', sectionId: 'S01', sectionSource: 'GPS' as const };
    service.simulatePassage(request).subscribe(res => expect(res.decision).toBe('ACCEPTED'));

    const req = httpMock.expectOne('/api/simulator/terminal/passages');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(request);
    expect(req.request.url).not.toContain('04A1B2C3D4E5F6');
    expect(req.request.context.get(SKIP_ERROR_TOAST_CONTEXT)).toBeTrue();
    expect(req.request.headers.get(SKIP_GLOBAL_ERROR_TOAST_HEADER)).toBe('true');
    req.flush({ decision: 'ACCEPTED' });
  });

  it('LOT-7.3a : pilote le guichet de démonstration (journal, émission, devis, vente, envoi), UID toujours dans le corps', () => {
    const UUID = /^[0-9a-f-]{36}$/;
    service.getDemoCounterJournal().subscribe(res => expect(res.counterCode).toBe('COUNTER-DEMO-01'));
    const journal = httpMock.expectOne('/api/simulator/counter/journal');
    expect(journal.request.method).toBe('GET');
    journal.flush({ counterCode: 'COUNTER-DEMO-01', entries: [] });

    service.issueDemoCard('CIVIL').subscribe(res => expect(res.cardUid).toBe('04A1B2C3D4E5F6'));
    const issue = httpMock.expectOne('/api/simulator/counter/cards');
    expect(issue.request.method).toBe('POST');
    expect(issue.request.body).toEqual({ requestId: jasmine.stringMatching(UUID), profileCode: 'CIVIL' });
    issue.flush({ cardUid: '04A1B2C3D4E5F6' });

    service.quoteDemoSubscription('04A1B2C3D4E5F6', 'RESEAU-30').subscribe(res => expect(res.amountMillimes).toBe(60000));
    const quote = httpMock.expectOne('/api/simulator/counter/quotes');
    expect(quote.request.method).toBe('POST');
    expect(quote.request.body).toEqual({ cardUid: '04A1B2C3D4E5F6', productCode: 'RESEAU-30' });
    quote.flush({ amountMillimes: 60000 });

    service.sellDemoSubscription('04A1B2C3D4E5F6', 'RESEAU-30', 60000, '2027-01-10').subscribe(res => expect(res.succeeded).toBeTrue());
    const sale = httpMock.expectOne('/api/simulator/counter/sales');
    expect(sale.request.method).toBe('POST');
    expect(sale.request.body.requestId).not.toBe(issue.request.body.requestId);
    expect(sale.request.body).toEqual({ requestId: jasmine.stringMatching(UUID), cardUid: '04A1B2C3D4E5F6', productCode: 'RESEAU-30', expectedAmountMillimes: 60000, expectedLastServiceDay: '2027-01-10' });
    sale.flush({ succeeded: true });

    service.syncDemoCounter().subscribe(res => expect(res.status).toBe('UpToDate'));
    const sync = httpMock.expectOne('/api/simulator/counter/sync');
    expect(sync.request.method).toBe('POST');
    expect(sync.request.body).toEqual({});
    sync.flush({ status: 'UpToDate' });

    for (const r of [journal, issue, quote, sale, sync]) {
      expect(r.request.url).not.toContain('04A1B2C3D4E5F6');
    }
  });
});
