import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { DEMO_PRODUCT_CODE, PASSAGE_REASON_LABELS, SimulatorComponent } from './simulator.component';
import { JanusApiService } from '../../core/services/api.service';
import { SessionService } from '../../core/services/session.service';
import { ValidationSessionService } from '../../core/services/validation-session.service';
import { NotificationService } from '../../core/services/notification.service';
import { DemoCounterJournal, SimulatorPassageResult } from '../../core/models/terminal-simulator.model';

function journal(...cardUids: string[]): DemoCounterJournal {
  return {
    counterCode: 'COUNTER-DEMO-01',
    online: true,
    unsent: 0,
    cards: cardUids.length,
    entries: cardUids.flatMap((uid, i) => [
      { saleNumber: 2 * i + 1, type: 'CARD_ISSUE', status: 'Confirmed', upload: 'Accepted', uploadResult: 'RECORDED', cardUid: uid },
      { saleNumber: 2 * i + 2, type: 'SUBSCRIPTION', status: 'Confirmed', upload: 'Accepted', uploadResult: 'RECORDED', cardUid: uid }
    ])
  };
}

function passage(overrides: Partial<SimulatorPassageResult> = {}): SimulatorPassageResult {
  return {
    terminalCode: 'TERMINAL-DEMO-01',
    cardUid: '04AAAAAAAAAAAA',
    decision: 'ACCEPTED',
    reason: 'SUBSCRIPTION_VALID',
    signal: { accepted: true, reason: 'SUBSCRIPTION_VALID' },
    serviceDay: '2026-12-12',
    contractIndex: 0,
    contractSale: { counterCode: 'COUNTER-DEMO-01', saleNumber: 2 },
    markers: [],
    sequence: 7,
    cardTransactionCounter: 1,
    equipmentFault: false,
    upload: { result: 'RECORDED', anomalies: [], reason: null },
    unsent: 0,
    ...overrides
  };
}

describe('SimulatorComponent', () => {
  let component: SimulatorComponent;
  let fixture: ComponentFixture<SimulatorComponent>;
  let apiSpy: jasmine.SpyObj<JanusApiService>;
  let notificationSpy: jasmine.SpyObj<NotificationService>;
  let sessionService: SessionService;
  let validationSession: ValidationSessionService;

  beforeEach(async () => {
    apiSpy = jasmine.createSpyObj('JanusApiService', [
      'getDemoCounterJournal', 'issueDemoCard', 'quoteDemoSubscription', 'sellDemoSubscription', 'syncDemoCounter',
      'simulatePassage', 'validate', 'getSimulatorCards'
    ]);
    notificationSpy = jasmine.createSpyObj('NotificationService', ['success', 'warning', 'error', 'info']);
    apiSpy.getDemoCounterJournal.and.returnValue(of(journal('04AAAAAAAAAAAA', '04BBBBBBBBBBBB')));

    await TestBed.configureTestingModule({
      imports: [SimulatorComponent],
      providers: [
        { provide: JanusApiService, useValue: apiSpy },
        { provide: NotificationService, useValue: notificationSpy },
        SessionService,
        ValidationSessionService,
        provideHttpClient(withXhr()),
        provideHttpClientTesting()
      ]
    }).compileComponents();

    sessionService = TestBed.inject(SessionService);
    validationSession = TestBed.inject(ValidationSessionService);
    sessionService.configureSession({ terminalToken: null, adminToken: 'admin-token', role: 'ADMIN' });
    fixture = TestBed.createComponent(SimulatorComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('charge les cartes émises par le guichet de démonstration, la plus récente d\'abord, sans jamais appeler l\'ancienne route de débit', () => {
    expect(apiSpy.getDemoCounterJournal).toHaveBeenCalled();
    expect(component.demoCards()).toEqual(['04BBBBBBBBBBBB', '04AAAAAAAAAAAA']);
    expect(component.selectedUid).toBe('04BBBBBBBBBBBB');
    expect(apiSpy.validate).not.toHaveBeenCalled();
    expect(apiSpy.getSimulatorCards).not.toHaveBeenCalled();
  });

  it('présente la carte à la borne avec la ligne et la section, affiche le passage accepté et l\'inscrit au journal de session', () => {
    apiSpy.simulatePassage.and.returnValue(of(passage({ cardUid: '04BBBBBBBBBBBB' })));
    component.lineId = ' 264 ';
    component.sectionId = 's02';
    component.sectionSource = 'DRIVER';

    component.presentCard();

    expect(apiSpy.simulatePassage).toHaveBeenCalledWith({ cardUid: '04BBBBBBBBBBBB', lineId: '264', sectionId: 'S02', sectionSource: 'DRIVER' });
    expect(component.currentResult()?.decision).toBe('ACCEPTED');
    expect(validationSession.count()).toBe(1);
    fixture.detectChanges();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.screen-primary')?.textContent).toContain('PASSAGE ACCEPTÉ');
    expect(compiled.textContent).not.toContain('TND');
  });

  it('affiche le motif d\'un refus en clair (anti-retour)', () => {
    apiSpy.simulatePassage.and.returnValue(of(passage({
      decision: 'REJECTED', reason: 'ALREADY_VALIDATED', signal: { accepted: false, reason: 'ALREADY_VALIDATED' },
      contractIndex: null, contractSale: null, cardTransactionCounter: null
    })));

    component.presentCard();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.screen-reason')?.textContent).toContain(PASSAGE_REASON_LABELS['ALREADY_VALIDATED']);
  });

  it('signale un passage qui attend le réseau', () => {
    apiSpy.simulatePassage.and.returnValue(of(passage({ upload: null, unsent: 2 })));

    component.presentCard();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('En attente du réseau (2 passage(s))');
  });

  it('affiche l\'erreur renvoyée par l\'API (carte inconnue du simulateur)', () => {
    apiSpy.simulatePassage.and.returnValue(throwError(() => ({
      status: 404, error: { error: 'card_not_in_simulator', message: 'This card was not issued by the demo counter since the API started.' }
    })));

    component.presentCard();

    expect(component.currentError()?.status).toBe(404);
    expect(component.currentError()?.error).toBe('card_not_in_simulator');
    expect(validationSession.entries()[0].error?.status).toBe(404);
  });

  it('émet une carte avec abonnement : émission, devis, vente aux valeurs du devis, envoi, puis sélection de la carte', () => {
    apiSpy.issueDemoCard.and.returnValue(of({ cardUid: '04CCCCCCCCCCCC', outcome: { succeeded: true, refusal: null, equipmentFault: false } }));
    apiSpy.quoteDemoSubscription.and.returnValue(of({ isAllowed: true, refusal: null, amountMillimes: 30000, firstServiceDay: '2026-12-12', lastServiceDay: '2027-01-10' }));
    apiSpy.sellDemoSubscription.and.returnValue(of({ succeeded: true, refusal: null, equipmentFault: false }));
    apiSpy.syncDemoCounter.and.returnValue(of({ status: 'UpToDate', accepted: 2, unsent: 0 }));
    apiSpy.getDemoCounterJournal.and.returnValue(of(journal('04AAAAAAAAAAAA', '04BBBBBBBBBBBB', '04CCCCCCCCCCCC')));

    component.issueDemoCard(true);

    expect(apiSpy.issueDemoCard).toHaveBeenCalledWith('CIVIL');
    expect(apiSpy.sellDemoSubscription).toHaveBeenCalledWith('04CCCCCCCCCCCC', DEMO_PRODUCT_CODE, 30000, '2027-01-10');
    expect(apiSpy.syncDemoCounter).toHaveBeenCalled();
    expect(component.selectedUid).toBe('04CCCCCCCCCCCC');
    expect(notificationSpy.success).toHaveBeenCalled();
  });

  it('émet une carte sans abonnement sans demander de devis', () => {
    apiSpy.issueDemoCard.and.returnValue(of({ cardUid: '04DDDDDDDDDDDD', outcome: { succeeded: true, refusal: null, equipmentFault: false } }));
    apiSpy.syncDemoCounter.and.returnValue(of({ status: 'UpToDate', accepted: 1, unsent: 0 }));

    component.issueDemoCard(false);

    expect(apiSpy.quoteDemoSubscription).not.toHaveBeenCalled();
    expect(apiSpy.syncDemoCounter).toHaveBeenCalled();
  });

  it('prévient si le guichet refuse la vente', () => {
    apiSpy.issueDemoCard.and.returnValue(of({ cardUid: '04CCCCCCCCCCCC', outcome: { succeeded: true, refusal: null, equipmentFault: false } }));
    apiSpy.quoteDemoSubscription.and.returnValue(of({ isAllowed: false, refusal: 'card_full', amountMillimes: null, firstServiceDay: null, lastServiceDay: null }));

    component.issueDemoCard(true);

    expect(apiSpy.sellDemoSubscription).not.toHaveBeenCalled();
    expect(notificationSpy.warning).toHaveBeenCalledWith('Guichet de démonstration', 'Vente refusée : card_full');
  });

  it('explique que le simulateur n\'existe qu\'en Development (404)', () => {
    apiSpy.getDemoCounterJournal.and.returnValue(throwError(() => ({ status: 404 })));
    component.loadDemoCards();
    expect(component.demoCards()).toEqual([]);
    expect(component.simulatorUnavailable()).toContain('Development');
  });

  it('demande une session administrateur et ne charge rien sans elle', () => {
    apiSpy.getDemoCounterJournal.calls.reset();
    sessionService.configureSession({ terminalToken: 'borne', adminToken: null, role: 'TERMINAL' });
    fixture.detectChanges();
    expect(component.isAdmin()).toBeFalse();
    expect(apiSpy.getDemoCounterJournal).not.toHaveBeenCalled();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('session administrateur');
  });

  it('clearTokens() purge l\'état du simulateur et ignore toute réponse tardive d\'une ancienne session', () => {
    const delayed$ = new Subject<DemoCounterJournal>();
    apiSpy.getDemoCounterJournal.and.returnValue(delayed$.asObservable());

    component.loadDemoCards();
    expect(component.loadingCards()).toBeTrue();

    sessionService.clearTokens();
    expect(component.demoCards()).toEqual([]);
    expect(component.loadingCards()).toBeFalse();

    delayed$.next(journal('04EEEEEEEEEEEE'));
    expect(component.demoCards()).toEqual([]);
  });
  it('prévient si le guichet refuse l\'émission, sans devis ni envoi', () => {
    apiSpy.issueDemoCard.and.returnValue(of({ cardUid: '04CCCCCCCCCCCC', outcome: { succeeded: false, refusal: 'card_present', equipmentFault: false } }));

    component.issueDemoCard(true);

    expect(apiSpy.quoteDemoSubscription).not.toHaveBeenCalled();
    expect(apiSpy.syncDemoCounter).not.toHaveBeenCalled();
    expect(notificationSpy.warning).toHaveBeenCalledWith('Guichet de démonstration', 'Émission refusée : card_present');
    expect(component.isIssuing()).toBeFalse();
  });

  it('prévient si la vente échoue après le devis, sans envoi', () => {
    apiSpy.issueDemoCard.and.returnValue(of({ cardUid: '04CCCCCCCCCCCC', outcome: { succeeded: true, refusal: null, equipmentFault: false } }));
    apiSpy.quoteDemoSubscription.and.returnValue(of({ isAllowed: true, refusal: null, amountMillimes: 60000, firstServiceDay: '2026-12-12', lastServiceDay: '2027-01-10' }));
    apiSpy.sellDemoSubscription.and.returnValue(of({ succeeded: false, refusal: null, equipmentFault: true }));

    component.issueDemoCard(true);

    expect(apiSpy.syncDemoCounter).not.toHaveBeenCalled();
    expect(notificationSpy.warning).toHaveBeenCalledWith('Guichet de démonstration', 'Vente refusée : motif inconnu');
  });

  it('demande une carte avant de présenter quoi que ce soit à la borne', () => {
    component.selectedUid = '';

    component.presentCard();

    expect(apiSpy.simulatePassage).not.toHaveBeenCalled();
    expect(notificationSpy.warning).toHaveBeenCalledWith('Carte requise', jasmine.stringContaining('carte de démonstration'));
  });

  it('recharge les cartes du guichet quand une session administrateur revient', () => {
    sessionService.configureSession({ terminalToken: 'borne', adminToken: null, role: 'TERMINAL' });
    fixture.detectChanges();
    expect(component.demoCards()).toEqual([]);
    apiSpy.getDemoCounterJournal.calls.reset();
    apiSpy.getDemoCounterJournal.and.returnValue(of(journal('04FFFFFFFFFFFF')));

    sessionService.configureSession({ terminalToken: null, adminToken: 'admin-token', role: 'ADMIN' });
    fixture.detectChanges();

    expect(apiSpy.getDemoCounterJournal).toHaveBeenCalled();
    expect(component.demoCards()).toEqual(['04FFFFFFFFFFFF']);
  });
});
