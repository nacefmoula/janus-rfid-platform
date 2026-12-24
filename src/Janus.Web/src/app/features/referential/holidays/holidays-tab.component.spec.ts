import { HolidaysTabComponent } from './holidays-tab.component';
import { BASE, INPUTS, ReferentialHarness, TRACE } from '../../../../testing/referential-harness';

const event = (id: number, day: string, action = 'ADDED', movedFrom: string | null = null) => ({ ...TRACE, id, day, action, name: 'Aïd', movedFrom });

describe('HolidaysTabComponent', () => {
  let h: ReferentialHarness<HolidaysTabComponent>;
  const load = () => {
    h.reply('GET', `${BASE}/holidays?from=2026-01-01&to=2027-12-31`, {
      holidays: [{ day: '2026-12-14', name: 'Passé' }, { day: '2026-12-15', name: 'Jour même' }, { day: '2026-12-16', name: 'Aïd' }]
    });
    h.reply('GET', `${BASE}/holidays/events`, [event(1, '2026-12-16'), event(2, '2026-12-20', 'REMOVED'), event(3, '2026-12-21', 'ADDED', '2026-12-20')]);
  };
  const error = () => h.one('.form-error').textContent ?? '';

  beforeEach(() => {
    ReferentialHarness.configure();
    h = ReferentialHarness.create(HolidaysTabComponent, INPUTS);
    load();
  });

  afterEach(() => h.http.verify());

  it('devrait proposer un changement jusqu\'à la veille seulement', () => {
    const rows = h.all('#holidaysTable tbody tr');
    expect(rows.map(row => row.querySelectorAll('button').length)).toEqual([0, 0, 2]);
  });

  it('devrait afficher le journal, le plus récent en premier', () => {
    const rows = h.all('#holidayEvents tbody tr').map(row => row.textContent ?? '');
    expect(rows[0]).toContain('Ajout (déplacé du 20/12/2026)');
    expect(rows[1]).toContain('Retrait');
    expect(rows[2]).toContain('16/12/2026');
  });

  it('devrait ajouter un jour férié', async () => {
    h.click('#newHoliday');
    await h.settle();
    h.type('#changeReason', 'Décret');
    h.click('#changeSubmit');
    expect(error()).toContain('Nom du jour férié');
    h.type('#holidayName', ' Fête ');
    h.type('#changeDay', '2026-12-15');
    h.click('#changeSubmit');
    expect(error()).toContain('au plus tôt le lendemain');
    h.type('#changeDay', '2027-03-20');
    h.click('#changeSubmit');
    const request = h.reply('POST', `${BASE}/holidays`, event(4, '2027-03-20'));
    expect(request.request.body).toEqual({ day: '2027-03-20', name: 'Fête', reason: 'Décret' });
    load();
    expect(h.all('#holidayForm').length).toBe(0);
  });

  it('devrait déplacer un jour férié vers une autre journée', async () => {
    h.click('.holiday-move');
    await h.settle();
    h.type('#changeReason', 'Lune');
    h.click('#changeSubmit');
    expect(error()).toContain('autre journée');
    h.type('#changeDay', '2026-12-17');
    h.click('#changeSubmit');
    const request = h.fail('POST', `${BASE}/holidays/2026-12-16/move`, 409, { error: 'holiday_exists' });
    expect(request.request.body).toEqual({ to: '2026-12-17', reason: 'Lune' });
    expect(error()).toContain('déjà fériée');
  });

  it('devrait retirer un jour férié avec un motif, sans demander de journée', async () => {
    h.click('.holiday-remove');
    await h.settle();
    expect(h.all('#changeDay').length).toBe(0);
    h.click('#changeSubmit');
    expect(error()).toContain('motif');
    h.type('#changeReason', 'Erreur');
    h.click('#changeSubmit');
    const request = h.reply('POST', `${BASE}/holidays/2026-12-16/removal`, event(5, '2026-12-16', 'REMOVED'));
    expect(request.request.body).toEqual({ reason: 'Erreur' });
    load();
  });
});
