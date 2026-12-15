import { TestBed } from '@angular/core/testing';
import { NotificationService } from '../../core/services/notification.service';
import { SessionService } from '../../core/services/session.service';
import { routes } from '../../app.routes';
import { ReferentialComponent } from './referential.component';
import { ReferentialHarness } from './shared/referential-harness.spec';

const org = (code: string, status = 'Active') => ({ code, name: `Société ${code}`, status, createdAt: '2026-12-01T08:00:00Z' });

describe('ReferentialComponent', () => {
  let h: ReferentialHarness<ReferentialComponent>;
  let session: SessionService;
  const signIn = () => {
    session.setAdminToken('jeton-admin');
    h.refresh();
  };
  const ready = (code = 'DEMO-TRANSIT', ...organizations: object[]) => {
    h.reply('GET', '/api/organizations', organizations.length ? organizations : [org('AUTRE'), org('DEMO-TRANSIT'), org('A B', 'Suspended')]);
    today(code);
  };
  const today = (code: string) => h.reply('GET', `/api/organizations/${code}/lines`, { serviceDay: '2026-12-15', lines: [] });
  const lines = (code: string, day: string) => h.reply('GET', `/api/organizations/${code}/lines?day=${day}`, { serviceDay: day, lines: [] });

  beforeEach(() => {
    ReferentialHarness.configure();
    session = TestBed.inject(SessionService);
    h = ReferentialHarness.create(ReferentialComponent);
  });

  afterEach(() => h.http.verify());

  it('devrait être servi par la route /referential', async () => {
    const route = routes.find(r => r.path === 'referential');
    expect(await route!.loadComponent!()).toBe(ReferentialComponent);
  });

  it('ne devrait appeler aucune route sans session administrateur', () => {
    expect(h.all('#adminRequired').length).toBe(1);
    session.setTerminalToken('jeton-borne');
    h.refresh();
    expect(h.all('#adminRequired').length).toBe(1);
    expect(h.all('.tab-button').length).toBe(0);
  });

  it('devrait choisir DEMO-TRANSIT et la journée de service donnée par l\'API', () => {
    signIn();
    ready();
    lines('DEMO-TRANSIT', '2026-12-15');
    expect(h.component.organization()).toBe('DEMO-TRANSIT');
    expect(h.text).toContain('Journée de service en cours : 15/12/2026');
    expect(h.text).toContain('au plus tôt le 16/12/2026');
    expect(h.text).toContain('suspendue');
  });

  it('devrait choisir la première organisation sans DEMO-TRANSIT', () => {
    signIn();
    ready('AUTRE', org('AUTRE'), org('ZZ'));
    lines('AUTRE', '2026-12-15');
    expect(h.component.organization()).toBe('AUTRE');
  });

  it('devrait consulter demain, une autre journée, puis revenir à aujourd\'hui', () => {
    signIn();
    ready();
    lines('DEMO-TRANSIT', '2026-12-15');
    h.click('#dayTomorrow');
    lines('DEMO-TRANSIT', '2026-12-16');
    h.component.selectDay('');
    h.refresh();
    h.type('#consultedDay', '2027-02-01');
    lines('DEMO-TRANSIT', '2027-02-01');
    h.click('#dayToday');
    lines('DEMO-TRANSIT', '2026-12-15');
    expect(h.component.day()).toBe('2026-12-15');
  });

  it('devrait changer d\'organisation sans garder ni requête ni saisie de la précédente', async () => {
    signIn();
    ready();
    const old = h.expect('GET', '/api/organizations/DEMO-TRANSIT/lines?day=2026-12-15');
    h.click('#newLine');
    expect(h.all('#lineForm').length).toBe(1);
    await h.settle();
    h.type('#organizationSelect', 'A B');
    expect(old.cancelled).toBeTrue();
    today('A%20B');
    lines('A%20B', '2026-12-15');
    expect(h.all('#lineForm').length).toBe(0);
  });

  it('devrait charger chaque onglet seulement à son ouverture', () => {
    signIn();
    ready();
    lines('DEMO-TRANSIT', '2026-12-15');
    const base = '/api/organizations/DEMO-TRANSIT';
    const open = (tab: string, ...urls: string[]) => {
      h.click(`[data-tab=${tab}]`);
      for (const url of urls) h.expect('GET', `${base}/${url}`);
      h.http.verify();
      expect(h.one(`[data-tab=${tab}]`).getAttribute('aria-current')).toBe('page');
    };
    open('holidays', 'holidays?from=2026-01-01&to=2027-12-31', 'holidays/events');
    expect(h.all('#consultedDay').length).toBe(0);
    open('profiles', 'profiles?day=2026-12-15');
    open('products', 'products', 'lines?day=2026-12-15');
    open('prices', 'price-grids?day=2026-12-15', 'products', 'profiles?day=2026-12-15');
  });

  it('devrait vider l\'écran à la fin de la session administrateur', () => {
    signIn();
    ready();
    lines('DEMO-TRANSIT', '2026-12-15');
    session.clearTokens();
    h.refresh();
    expect(h.all('#adminRequired').length).toBe(1);
    expect(h.component.organizations()).toEqual([]);
    expect(h.component.serviceDay()).toBeNull();
  });

  it('devrait afficher une erreur dans l\'écran, sans notification globale, et permettre de réessayer', () => {
    const notify = spyOn(TestBed.inject(NotificationService), 'error');
    signIn();
    h.fail('GET', '/api/organizations', 403, {});
    expect(h.one('.form-error').textContent).toContain('session administrateur');
    h.click('#retryReferential');
    h.reply('GET', '/api/organizations', [org('DEMO-TRANSIT')]);
    h.fail('GET', '/api/organizations/DEMO-TRANSIT/lines', 500, { message: 'Panne' });
    expect(h.one('.form-error').textContent).toContain('Panne');
    expect(notify).not.toHaveBeenCalled();
  });
});
