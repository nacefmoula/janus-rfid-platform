import { TestBed } from '@angular/core/testing';
import { NotificationService } from '../../../core/services/notification.service';
import { ArabicNamesTabComponent } from './arabic-names-tab.component';
import { BASE, INPUTS, ReferentialHarness } from '../../../../testing/referential-harness';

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
    expect(rows()[1]).toContain('À traduire');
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
    expect(h.one('#arabicInput').getAttribute('aria-invalid')).toBe('true');
    h.type('#arabicInput', ' باب سعدون ');
    h.click('#saveArabic');
    const request = h.reply('PUT', url, { kind: 'STOP', name: 'Bab Saadoun', arabicName: 'باب سعدون' });
    expect(request.request.body).toEqual({ name: 'Bab Saadoun', arabicName: 'باب سعدون' });
    expect(rows()[1]).toContain('باب سعدون');
    expect(h.all('#arabicInput').length).toBe(0);
  });

  it('devrait suivre le clavier, et ne jamais perdre une saisie en silence', async () => {
    const edit = (row: number) => h.click(`#arabicNames tbody tr:nth-child(${row}) .edit-arabic`);
    edit(2);
    await h.settle();
    expect(document.activeElement).toBe(h.one('#arabicInput'));
    h.type('#arabicInput', 'باب سعدون');
    edit(3);
    await h.settle();
    expect(h.one('#arabicError').textContent).toContain('d\'abord « Bab Saadoun »');
    expect(h.one('#arabicInput').getAttribute('aria-describedby')).toBe('arabicError');
    expect(h.one('#arabicInput').hasAttribute('aria-invalid')).toBe(false);
    expect(h.one<HTMLInputElement>('#arabicInput').value).toBe('باب سعدون');
    h.click('#arabicNames tbody tr:nth-child(2) .btn');
    await h.settle();
    expect(document.activeElement?.getAttribute('data-name')).toBe('Bab Saadoun');
    edit(3);
    await h.settle();
    h.type('#arabicInput', 'رأس السنة');
    h.click('#saveArabic');
    h.reply('PUT', url, { kind: 'HOLIDAY', name: 'Jour de l’An', arabicName: 'رأس السنة' });
    await h.settle();
    expect(document.activeElement?.getAttribute('data-name')).toBe('Jour de l’An');
    expect(TestBed.inject(NotificationService).toasts().at(-1)?.title).toBe('Nom arabe enregistré');
  });

  it('devrait passer au nom suivant quand le filtre retire la ligne enregistrée', async () => {
    h.click('#missingOnly');
    for (const [name, arabicName, next] of [['Bab Saadoun', 'باب سعدون', 'Jour de l’An'], ['Jour de l’An', 'رأس السنة', undefined]] as const) {
      h.click('#arabicNames tbody tr:nth-child(1) .edit-arabic');
      await h.settle();
      h.type('#arabicInput', arabicName);
      h.click('#saveArabic');
      h.reply('PUT', url, { kind: 'STOP', name, arabicName });
      await h.settle();
      if (next) expect(document.activeElement?.getAttribute('data-name')).toBe(next);
      else expect(document.activeElement?.id).toBe('missingOnly');
    }
  });

  it('devrait garder à l\'écran le nom en cours, quoi que dise la recherche', async () => {
    h.click('#arabicNames tbody tr:nth-child(2) .edit-arabic');
    await h.settle();
    h.type('#arabicInput', 'باب');
    h.type('#searchNames', 'bardo');
    expect(rows().length).toBe(2);
    h.click('#arabicNames tbody tr:nth-child(1) .edit-arabic');
    await h.settle();
    expect(h.one('#arabicError').textContent).toContain('Bab Saadoun');
    expect(document.activeElement).toBe(h.one('#arabicInput'));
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
