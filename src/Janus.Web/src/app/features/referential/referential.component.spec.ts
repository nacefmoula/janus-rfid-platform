import { TestBed } from '@angular/core/testing';
import { signInAs } from '../../../testing/session';
import { NotificationService } from '../../core/services/notification.service';
import { ReferentialComponent } from './referential.component';
import { BASE, ReferentialHarness } from '../../../testing/referential-harness';

describe('ReferentialComponent', () => {
  let h: ReferentialHarness<ReferentialComponent>;
  const today = () => h.reply('GET', `${BASE}/lines`, { serviceDay: '2026-12-15', lines: [] });
  const grid = (day: string) => [`price-grids?day=${day}`, 'products', `profiles?day=${day}`].map(url => h.expect('GET', `${BASE}/${url}`));

  beforeEach(() => {
    ReferentialHarness.configure();
    signInAs('MANAGER');
    h = ReferentialHarness.create(ReferentialComponent);
  });

  afterEach(() => h.http.verify());

  it('devrait ouvrir la grille de prix à la journée de service donnée par le serveur', () => {
    today();
    grid('2026-12-15');
    expect(h.component.day()).toBe('2026-12-15');
    expect(h.one('[data-tab=prices]').getAttribute('aria-pressed')).toBe('true');
  });

  it('devrait consulter demain, une autre journée, puis revenir à aujourd\'hui', () => {
    today();
    grid('2026-12-15');
    h.click('#dayTomorrow');
    grid('2026-12-16');
    h.component.selectDay('');
    h.refresh();
    h.type('#consultedDay', '2027-02-01');
    grid('2027-02-01');
    h.click('#dayToday');
    grid('2026-12-15');
    expect(h.component.day()).toBe('2026-12-15');
  });

  it('devrait charger chaque onglet seulement à son ouverture', () => {
    today();
    grid('2026-12-15');
    const open = (tab: string, ...urls: string[]) => {
      h.click(`[data-tab=${tab}]`);
      for (const url of urls) h.expect('GET', `${BASE}/${url}`);
      h.http.verify();
      expect(h.one(`[data-tab=${tab}]`).getAttribute('aria-pressed')).toBe('true');
    };
    open('holidays', 'holidays?from=2026-01-01&to=2027-12-31', 'holidays/events');
    expect(h.all('#consultedDay').length).toBe(0);
    open('profiles', 'profiles?day=2026-12-15');
    open('products', 'products', 'lines?day=2026-12-15');
    open('arabic', 'arabic-names');
    expect(h.all('#consultedDay').length).toBe(0);
  });

  it('devrait afficher une erreur dans l\'écran, sans notification, et permettre de réessayer', () => {
    const notify = spyOn(TestBed.inject(NotificationService), 'error');
    h.fail('GET', `${BASE}/lines`, 503, { error: 'service_busy' });
    expect(h.one('[role=alert]').textContent).toContain('occupé');
    h.click('#retryReferential');
    today();
    grid('2026-12-15');
    expect(notify).not.toHaveBeenCalled();
  });
});
