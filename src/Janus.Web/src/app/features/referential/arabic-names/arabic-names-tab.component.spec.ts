import { ArabicNamesTabComponent } from './arabic-names-tab.component';
import { BASE, INPUTS, ReferentialHarness } from '../shared/referential-harness.spec';

describe('ArabicNamesTabComponent', () => {
  let h: ReferentialHarness<ArabicNamesTabComponent>;
  const url = `${BASE}/arabic-names`;
  const rows = () => h.all('#arabicNames tbody tr').map(row => row.textContent?.replace(/\s+/g, ' ').trim() ?? '');

  beforeEach(() => {
    ReferentialHarness.configure();
    h = ReferentialHarness.create(ArabicNamesTabComponent, INPUTS);
    h.reply('GET', url, [
      { kind: 'STOP', name: 'Bardo', arabicName: 'باردو' },
      { kind: 'STOP', name: 'Bab Saadoun', arabicName: null },
      { kind: 'HOLIDAY', name: 'Jour de l’An', arabicName: null }
    ]);
  });

  afterEach(() => h.http.verify());

  it('devrait montrer les noms, et ceux qui manquent', () => {
    expect(rows().length).toBe(3);
    expect(rows()[0]).toContain('باردو');
    expect(rows()[1]).toContain('Manque');
    expect(rows()[2]).toContain('Jour férié');
    h.click('#missingOnly');
    expect(rows().length).toBe(2);
    h.type('#searchNames', 'saadoun');
    expect(rows().length).toBe(1);
  });

  it('devrait enregistrer un nom arabe sans relire la liste', async () => {
    h.click('#arabicNames tbody tr:nth-child(2) .edit-arabic');
    await h.settle();
    h.type('#arabicInput', 'Bab Saadoun');
    h.click('#saveArabic');
    expect(h.one('[role=alert]').textContent).toContain('en arabe');
    h.type('#arabicInput', ' باب سعدون ');
    h.click('#saveArabic');
    const request = h.reply('PUT', url, { kind: 'STOP', name: 'Bab Saadoun', arabicName: 'باب سعدون' });
    expect(request.request.body).toEqual({ name: 'Bab Saadoun', arabicName: 'باب سعدون' });
    expect(rows()[1]).toContain('باب سعدون');
    expect(h.all('#arabicInput').length).toBe(0);
  });

  it('devrait garder la saisie quand le serveur refuse', async () => {
    h.click('#arabicNames tbody tr:nth-child(1) .edit-arabic');
    await h.settle();
    h.type('#arabicInput', '');
    h.click('#saveArabic');
    h.fail('PUT', url, 404, { error: 'name_not_found' });
    expect(h.one('[role=alert]').textContent).toContain('n\'est plus utilisé');
    expect(h.all('#arabicInput').length).toBe(1);
  });
});
