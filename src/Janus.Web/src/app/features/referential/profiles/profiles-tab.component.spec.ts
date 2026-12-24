import { ProfilesTabComponent } from './profiles-tab.component';
import { BASE, INPUTS, ReferentialHarness, TRACE } from '../../../../testing/referential-harness';

const SCHOOL = {
  ...TRACE, profileCode: 'ELEVE', organizationCode: 'DEMO-TRANSIT', nature: 'SCHOOL', version: 1, effectiveFrom: '2026-12-01', status: 'ACTIVE',
  name: 'Élève', endOfYear: '06-30'
};
const CIVIL = { ...SCHOOL, profileCode: 'CIVIL', nature: 'CIVIL', name: 'Civil', endOfYear: null, status: 'INACTIVE' };
const VERSIONS = `${BASE}/profiles/ELEVE/versions`;

describe('ProfilesTabComponent', () => {
  let h: ReferentialHarness<ProfilesTabComponent>;
  const list = (...profiles: object[]) => h.reply('GET', `${BASE}/profiles?day=2026-12-15`, { profiles });

  beforeEach(() => {
    ReferentialHarness.configure();
    h = ReferentialHarness.create(ProfilesTabComponent, INPUTS);
  });

  afterEach(() => h.http.verify());

  const create = async (nature: string) => {
    list();
    h.click('#newProfile');
    await h.settle();
    h.type('#profileCode', 'new');
    h.type('#profileName', 'Nouveau');
    h.type('#profileNature', nature);
    await h.settle();
    h.type('#changeReason', 'Ouverture');
  };

  it('devrait lister les profils en vigueur, inactifs compris', () => {
    list(CIVIL, SCHOOL);
    const rows = h.all('#profilesTable tbody tr').map(row => row.textContent ?? '');
    expect(rows[0]).toContain('Arrêté');
    expect(rows[0]).toContain('Aucune');
    expect(rows[1]).toContain('Scolaire');
    expect(rows[1]).toContain('06-30');
  });

  it('ne devrait jamais envoyer de fin d\'année pour un profil civil, même saisie avant de changer de nature', async () => {
    await create('SCHOOL');
    h.type('#profileEndOfYear', '06-30');
    h.type('#profileNature', 'CIVIL');
    expect(h.all('#profileEndOfYear').length).toBe(0);
    h.click('#changeSubmit');
    expect(h.expect('POST', `${BASE}/profiles`).request.body).toEqual({
      code: 'NEW', nature: 'CIVIL', name: 'Nouveau', endOfYear: null, effectiveFrom: '2026-12-16', reason: 'Ouverture'
    });
  });

  for (const nature of ['SCHOOL', 'UNIVERSITY']) {
    it(`devrait exiger une fin d'année qui existe chaque année pour ${nature}`, async () => {
      await create(nature);
      for (const text of ['', '02-29', '30-06']) {
        h.type('#profileEndOfYear', text);
        h.click('#changeSubmit');
        expect(h.one('.form-error').textContent).withContext(text).toContain('fin d\'année');
      }
      h.type('#profileEndOfYear', '08-31');
      h.click('#changeSubmit');
      const request = h.reply('POST', `${BASE}/profiles`, SCHOOL);
      expect(request.request.body.endOfYear).toBe('08-31');
      list(SCHOOL);
    });
  }

  it('devrait publier une version, puis reprendre après un 409 stale_version', async () => {
    list(SCHOOL);
    h.click('.profile-version');
    h.reply('GET', VERSIONS, [SCHOOL]);
    await h.settle();
    h.type('#profileStatus', 'INACTIVE');
    h.type('#changeReason', 'Fin');
    h.click('#changeSubmit');
    const first = h.fail('POST', VERSIONS, 409, { error: 'stale_version', currentVersion: 4 });
    expect(first.request.body).toEqual({
      baseVersion: 1, status: 'INACTIVE', name: 'Élève', endOfYear: '06-30', effectiveFrom: '2026-12-16', reason: 'Fin'
    });
    h.reply('GET', VERSIONS, [SCHOOL, { ...SCHOOL, version: 4 }]);
    h.http.verify();
    h.click('#changeSubmit');
    const second = h.expect('POST', VERSIONS).request.body;
    expect(second.baseVersion).toBe(4);
    expect(second.status).toBe('INACTIVE');
  });

  it('devrait afficher l\'historique et signaler une version illisible', () => {
    list(SCHOOL);
    h.click('.profile-history');
    h.reply('GET', VERSIONS, [SCHOOL]);
    expect(h.all('.history-table tbody tr').length).toBe(1);
    h.click('.profile-version');
    h.fail('GET', VERSIONS, 404, { error: 'profile_not_found' });
    expect(h.one('.form-error').textContent).toContain('n\'existe pas');
  });
});
