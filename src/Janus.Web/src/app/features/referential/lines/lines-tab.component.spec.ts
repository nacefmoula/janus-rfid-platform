import { LinesTabComponent } from './lines-tab.component';
import { BASE, INPUTS, ReferentialHarness, TRACE } from '../shared/referential-harness.spec';

const V1 = {
  ...TRACE, lineCode: 'L3', organizationCode: 'DEMO-TRANSIT', version: 1, effectiveFrom: '2026-12-01', status: 'ACTIVE', name: 'Bab Jdid',
  defaultSectionCode: 'S1', sections: [{ position: 1, code: 'S1', name: 'Gare' }, { position: 2, code: 'S2', name: 'AFH' }]
};
const V2 = { ...V1, version: 2, effectiveFrom: '2027-01-10', name: 'Bab Jdid bis', reason: 'Travaux' };
const LIST = `${BASE}/lines?day=2026-12-15`;
const VERSIONS = `${BASE}/lines/L3/versions`;

describe('LinesTabComponent', () => {
  let h: ReferentialHarness<LinesTabComponent>;
  const list = (...lines: object[]) => h.reply('GET', LIST, { organizationCode: 'DEMO-TRANSIT', serviceDay: '2026-12-15', lines });
  const error = () => h.one('.form-error').textContent ?? '';

  beforeEach(() => {
    ReferentialHarness.configure();
    h = ReferentialHarness.create(LinesTabComponent, INPUTS);
  });

  afterEach(() => h.http.verify());

  const create = async () => {
    list();
    h.click('#newLine');
    await h.settle();
    h.type('#lineCode', ' l9 ');
    h.type('#lineName', ' Ligne 9 ');
    h.type('.section-code', 'a');
    h.type('.section-name', 'Alpha');
    h.type('#changeReason', ' Extension ');
  };

  it('devrait lister les lignes en vigueur la journée consultée', () => {
    expect(h.text).toContain('Chargement…');
    list(V1, { ...V1, lineCode: 'X', status: 'INACTIVE', sections: [], defaultSectionCode: null });
    const rows = h.all('#linesTable tbody tr').map(row => row.textContent ?? '');
    expect(rows[0]).toContain('L3');
    expect(rows[0]).toContain('S1');
    expect(rows[0]).toContain('01/12/2026');
    expect(rows[1]).toContain('Inactif');
    expect(rows[1]).toContain('—');
  });

  it('devrait relire la liste au changement de journée et ignorer la réponse dépassée', () => {
    const old = h.expect('GET', LIST);
    h.fixture.componentRef.setInput('day', '2026-12-16');
    h.refresh();
    expect(old.cancelled).toBeTrue();
    h.reply('GET', `${BASE}/lines?day=2026-12-16`, { lines: [] });
    expect(h.text).toContain('Aucune ligne n\'est en vigueur');
  });

  it('devrait afficher une erreur de lecture et permettre de réessayer', () => {
    h.fail('GET', LIST, 500, { message: 'Panne' });
    expect(error()).toContain('Panne');
    h.click('app-tab-state button');
    list(V1);
    expect(h.all('.form-error').length).toBe(0);
  });

  it('devrait créer une ligne avec ses sections dans l\'ordre affiché', async () => {
    await create();
    h.click('#addSection');
    h.click('#addSection');
    h.type('.section-code', 'B', 1);
    h.type('.section-name', 'Beta', 1);
    h.type('.section-code', 'C', 2);
    h.type('.section-name', 'Gamma', 2);
    h.click('.section-up', 2);
    h.click('.section-down', 0);
    h.click('#changeSubmit');

    const request = h.expect('POST', `${BASE}/lines`);
    expect(request.request.body).toEqual({
      code: 'L9', name: 'Ligne 9', effectiveFrom: '2026-12-16', reason: 'Extension',
      sections: [{ code: 'C', name: 'Gamma' }, { code: 'A', name: 'Alpha' }, { code: 'B', name: 'Beta' }]
    });
    expect(h.one<HTMLButtonElement>('#changeSubmit').disabled).toBeTrue();
    expect(h.one<HTMLButtonElement>('#changeCancel').disabled).toBeTrue();
    h.component.save();
    h.http.expectNone('second envoi');
    request.flush({ ...V1, lineCode: 'L9' });
    h.refresh();
    expect(h.all('#lineForm').length).toBe(0);
    list(V1);
  });

  it('devrait refuser une saisie invalide sans appeler l\'API', async () => {
    await create();
    const attempt = (selector: string, bad: string, good: string, message: string) => {
      h.type(selector, bad);
      h.click('#changeSubmit');
      expect(error()).withContext(selector).toContain(message);
      h.type(selector, good);
    };
    attempt('#lineCode', 'é', 'L9', 'Code de la ligne');
    attempt('#lineCode', '-A', 'L9', 'Code de la ligne');
    attempt('#lineName', '  ', 'Ligne', 'Nom de la ligne');
    attempt('.section-code', '', 'A', 'Code de la section 1');
    attempt('.section-name', '', 'Alpha', 'Nom de la section 1');
    attempt('#changeDay', '2026-12-15', '2026-12-16', 'au plus tôt le lendemain');
    attempt('#changeDay', '', '2026-12-16', 'absente ou invalide');
    attempt('#changeReason', '   ', 'Motif', 'motif est obligatoire');
    h.click('#addSection');
    h.type('.section-code', 'a', 1);
    h.click('#changeSubmit');
    expect(error()).toContain('deux fois');
    h.click('.section-remove', 1);
    h.click('.section-remove', 0);
    h.click('#changeSubmit');
    expect(error()).toContain('au moins une section');
  });

  it('devrait limiter une ligne à 64 sections', async () => {
    await create();
    const draft = h.component.draft()!;
    for (let i = 0; i < 70; i++) h.component.addSection(draft);
    expect(draft.sections.length).toBe(64);
    h.component.moveSection(draft, 0, -1);
    h.component.moveSection(draft, 63, 1);
    expect(draft.sections[0].code).toBe('a');
  });

  it('devrait partir de la dernière version publiée, même pas encore en vigueur', async () => {
    list(V1);
    h.click('.line-version');
    h.reply('GET', VERSIONS, [V2, V1]);
    await h.settle();
    expect(h.one('.form-notice').textContent).toContain('version 2, prévue le 10/01/2027');
    expect(h.one<HTMLInputElement>('#changeDay').value).toBe('2027-01-10');
    h.type('#changeReason', 'Correction');
    h.click('#changeSubmit');
    const request = h.reply('POST', VERSIONS, { ...V2, version: 3 });
    expect(request.request.body).toEqual({
      baseVersion: 2, name: 'Bab Jdid bis', status: 'ACTIVE', effectiveFrom: '2027-01-10', reason: 'Correction',
      sections: [{ code: 'S1', name: 'Gare' }, { code: 'S2', name: 'AFH' }]
    });
    list(V1);
  });

  it('devrait publier une ligne inactive sans section', async () => {
    list(V1);
    h.click('.line-version');
    h.reply('GET', VERSIONS, [V1]);
    await h.settle();
    expect(h.all('.form-notice').length).toBe(0);
    expect(h.one<HTMLInputElement>('#changeDay').value).toBe('2026-12-16');
    h.type('#lineStatus', 'INACTIVE');
    h.type('#changeReason', 'Fermeture');
    h.click('#changeSubmit');
    const body = h.expect('POST', VERSIONS).request.body;
    expect(body.status).toBe('INACTIVE');
    expect(body.sections).toEqual([]);
  });

  it('409 stale_version : devrait relire la dernière version, garder la saisie et ne rien renvoyer seul', async () => {
    list(V1);
    h.click('.line-version');
    h.reply('GET', VERSIONS, [V1]);
    await h.settle();
    h.type('#lineName', 'Ma saisie');
    h.type('#changeReason', 'Nom');
    h.click('#changeSubmit');
    h.fail('POST', VERSIONS, 409, { error: 'stale_version', currentVersion: 2 });
    h.reply('GET', VERSIONS, [V1, V2]);
    expect(h.one('.form-notice').textContent).toContain('version 2');
    expect(h.all('.form-error').length).toBe(0);
    expect(h.one<HTMLInputElement>('#lineName').value).toBe('Ma saisie');
    h.http.verify();

    h.click('#changeSubmit');
    const body = h.expect('POST', VERSIONS).request.body;
    expect(body.baseVersion).toBe(2);
    expect(body.name).toBe('Ma saisie');
  });

  it('devrait garder le formulaire ouvert après un refus de l\'API', async () => {
    await create();
    h.click('#changeSubmit');
    h.fail('POST', `${BASE}/lines`, 409, { error: 'line_code_taken' });
    expect(error()).toContain('déjà utilisé');
    expect(h.one<HTMLButtonElement>('#changeSubmit').disabled).toBeFalse();
    h.click('#changeCancel');
    expect(h.all('#lineForm').length).toBe(0);
  });

  it('devrait ouvrir l\'historique sans fermer le formulaire, puis le refermer', async () => {
    list(V1);
    h.click('#newLine');
    await h.settle();
    h.click('.line-history');
    expect(h.text).toContain('Chargement de l\'historique');
    h.reply('GET', VERSIONS, [V1, V2]);
    expect(h.all('.history-table tbody tr').length).toBe(2);
    expect(h.text).toContain('Travaux');
    expect(h.all('#lineForm').length).toBe(1);
    h.click('.line-history');
    expect(h.all('.history-table').length).toBe(0);
  });

  it('devrait signaler une lecture d\'historique ou de version refusée', () => {
    list(V1);
    h.click('.line-history');
    h.fail('GET', VERSIONS, 404, { error: 'line_not_found' });
    expect(error()).toContain('n\'existe pas');
    h.click('.line-version');
    h.fail('GET', VERSIONS, 503, { error: 'database_busy' });
    expect(error()).toContain('verrouillé');
  });
});
