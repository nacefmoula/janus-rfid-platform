import { PricesTabComponent } from './prices-tab.component';
import { BASE, INPUTS, ReferentialHarness, TRACE } from '../../../../testing/referential-harness';

const profile = (profileCode: string, nature: string, status = 'ACTIVE') => ({ ...TRACE, profileCode, nature, status, name: profileCode, version: 1, effectiveFrom: '2026-12-01' });
const PROFILES = [profile('CIVIL', 'CIVIL'), profile('ELEVE', 'SCHOOL'), profile('LIBRE', 'FREE'), profile('VIEUX', 'CIVIL', 'INACTIVE')];
const PRODUCTS = [{ ...TRACE, code: 'P7', name: 'Semaine' }, { ...TRACE, code: 'P30', name: 'Mois' }];
const GRID = {
  ...TRACE, organizationCode: 'DEMO-TRANSIT', version: 3, effectiveFrom: '2026-12-01', newCardFeeMillimes: 5000,
  prices: [
    { productCode: 'P7', profileCode: 'CIVIL', priceMillimes: 1005 },
    { productCode: 'P7', profileCode: 'LIBRE', priceMillimes: 0 },
    { productCode: 'P30', profileCode: 'VIEUX', priceMillimes: 9000 }
  ]
};
const GRIDS = `${BASE}/price-grids`;

describe('PricesTabComponent', () => {
  let h: ReferentialHarness<PricesTabComponent>;
  const rest = () => {
    h.http.expectOne(`${BASE}/products`).flush(PRODUCTS);
    h.reply('GET', `${BASE}/profiles?day=2026-12-15`, { profiles: PROFILES });
  };
  const load = (grid: object = GRID) => {
    h.http.expectOne(`${GRIDS}?day=2026-12-15`).flush(grid);
    rest();
  };
  const loadEmpty = () => {
    h.fail('GET', `${GRIDS}?day=2026-12-15`, 404, { error: 'price_grid_not_found' });
    rest();
  };
  const open = async (day = '2026-12-16') => {
    h.click('#newGrid');
    h.reply('GET', `${BASE}/profiles?day=${day}`, { profiles: PROFILES });
    await h.settle();
    h.type('#changeReason', 'Hausse');
  };
  const cell = (key: string) => `[data-cell="${key}"]`;
  const error = () => h.one('.form-error').textContent ?? '';

  beforeEach(() => {
    ReferentialHarness.configure();
    h = ReferentialHarness.create(PricesTabComponent, INPUTS);
  });

  afterEach(() => h.http.verify());

  it('devrait distinguer un prix nul d\'un couple non vendu', () => {
    load();
    const rows = h.all('#gridTable tbody tr').map(row => Array.from(row.querySelectorAll('td')).map(td => td.textContent?.trim()));
    expect(rows[0].slice(1)).toEqual(['1,005\u00a0DT', 'non vendu', 'Gratuit', 'non vendu']);
    expect(h.text).toContain('nouvelle carte : 5 DT');
  });

  it('devrait publier la grille complète en millimes entiers, sans les cases vides', async () => {
    load();
    await open();
    expect(h.one<HTMLInputElement>(cell('P7|CIVIL')).value).toBe('1,005');
    expect(h.all(cell('P30|VIEUX')).length).toBe(0);
    expect(h.one('#inactiveProfiles').textContent).toContain('VIEUX');
    h.type(cell('P30|ELEVE'), '4.35');
    h.click(cell('P30|LIBRE'));
    h.click('#changeSubmit');
    const request = h.expect('POST', GRIDS);
    expect(request.request.body).toEqual({
      baseVersion: 3, effectiveFrom: '2026-12-16', newCardFeeMillimes: 5000, reason: 'Hausse',
      prices: [
        { productCode: 'P7', profileCode: 'CIVIL', priceMillimes: 1005 },
        { productCode: 'P7', profileCode: 'LIBRE', priceMillimes: 0 },
        { productCode: 'P30', profileCode: 'ELEVE', priceMillimes: 4350 },
        { productCode: 'P30', profileCode: 'LIBRE', priceMillimes: 0 }
      ]
    });
    request.flush({ ...GRID, version: 4 });
    h.refresh();
    load();
  });

  it('devrait retirer de la vente un couple vidé ou décoché, jamais le vendre à 0', async () => {
    load();
    await open();
    h.type(cell('P7|CIVIL'), '  ');
    h.type(cell('P30|CIVIL'), '2');
    h.click(cell('P7|LIBRE'));
    h.click('#changeSubmit');
    expect(h.expect('POST', GRIDS).request.body.prices).toEqual([{ productCode: 'P30', profileCode: 'CIVIL', priceMillimes: 2000 }]);
  });

  it('devrait toujours envoyer 0 pour un profil à gratuité', async () => {
    load({ ...GRID, prices: [{ productCode: 'P7', profileCode: 'LIBRE', priceMillimes: 700 }] });
    await open();
    h.click('#changeSubmit');
    expect(h.expect('POST', GRIDS).request.body.prices).toEqual([{ productCode: 'P7', profileCode: 'LIBRE', priceMillimes: 0 }]);
  });

  it('devrait publier la première grille avec baseVersion 0', async () => {
    loadEmpty();
    expect(h.text).toContain('Aucune grille n\'est en vigueur');
    await open();
    h.click('#changeSubmit');
    expect(error()).toContain('Frais de nouvelle carte');
    h.type('#gridFee', '0');
    h.click('#changeSubmit');
    expect(error()).toContain('au moins un prix');
    h.type(cell('P7|CIVIL'), '3,500');
    h.click('#changeSubmit');
    const body = h.expect('POST', GRIDS).request.body;
    expect(body.baseVersion).toBe(0);
    expect(body.newCardFeeMillimes).toBe(0);
  });

  it('devrait refuser un montant invalide et le signaler', async () => {
    load();
    await open();
    for (const text of ['1,2345', '1000,001', 'abc']) {
      h.type(cell('P7|CIVIL'), text);
      expect(h.one(cell('P7|CIVIL')).classList).toContain('invalid');
      h.click('#changeSubmit');
      expect(error()).withContext(text).toContain('prix est invalide');
    }
    h.type(cell('P7|CIVIL'), '1');
    h.type('#changeReason', '');
    h.click('#changeSubmit');
    expect(error()).toContain('motif');
  });

  it('devrait relire les profils actifs à la journée d\'effet choisie', async () => {
    load();
    await open();
    h.type('#changeDay', '2026-12-15');
    h.click('#changeSubmit');
    expect(error()).toContain('au plus tôt le lendemain');
    h.type('#changeDay', '2027-01-01');
    h.click('#changeSubmit');
    expect(error()).toContain('pas encore chargés');
    h.reply('GET', `${BASE}/profiles?day=2027-01-01`, { profiles: [PROFILES[1]] });
    expect(h.all('#gridInputs thead th').length).toBe(2);
    expect(h.one('#inactiveProfiles').textContent).toContain('CIVIL, LIBRE, VIEUX');
  });

  it('409 stale_version : devrait lire la grille courante, garder la saisie et attendre l\'administrateur', async () => {
    load();
    await open();
    h.type(cell('P7|CIVIL'), '2');
    h.click('#changeSubmit');
    h.fail('POST', GRIDS, 409, { error: 'stale_version', currentVersion: 5 });
    h.reply('GET', `${GRIDS}/5`, { ...GRID, version: 5, newCardFeeMillimes: 7000, prices: [{ productCode: 'P7', profileCode: 'CIVIL', priceMillimes: 8000 }] });
    expect(h.one('.form-notice[role=status]').textContent).toContain('version 5');
    expect(h.one<HTMLInputElement>(cell('P7|CIVIL')).value).toBe('2');
    h.http.verify();

    h.click('#useNewerGrid');
    await h.settle();
    expect(h.one<HTMLInputElement>(cell('P7|CIVIL')).value).toBe('8,000');
    h.click('#changeSubmit');
    const body = h.expect('POST', GRIDS).request.body;
    expect(body.baseVersion).toBe(5);
    expect(body.newCardFeeMillimes).toBe(7000);
  });

  it('409 sans version courante : devrait seulement demander de recharger', async () => {
    load();
    await open();
    h.click('#changeSubmit');
    h.fail('POST', GRIDS, 409, { error: 'stale_version', currentVersion: null });
    expect(error()).toContain('Relisez');
  });

  it('devrait afficher une autre erreur 404 au lieu de la prendre pour une absence de grille', () => {
    h.http.expectOne(`${BASE}/products`);
    h.http.expectOne(`${BASE}/profiles?day=2026-12-15`);
    h.fail('GET', `${GRIDS}?day=2026-12-15`, 404, { error: 'organization_not_found' });
    expect(error()).toContain('Cette société n\'existe pas');
    expect(h.one<HTMLButtonElement>('#newGrid').disabled).toBeTrue();
  });
});
