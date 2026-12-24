import { ProductsTabComponent } from './products-tab.component';
import { BASE, INPUTS, ReferentialHarness, TRACE } from '../../../../testing/referential-harness';

const line = (lineCode: string, status = 'ACTIVE') => ({
  ...TRACE, lineCode, version: 1, effectiveFrom: '2026-12-01', status, name: `Ligne ${lineCode}`, defaultSectionCode: 'S1',
  sections: [{ position: 1, code: 'S1', name: 'Gare' }, { position: 2, code: 'S2', name: 'AFH' }]
});
const PRODUCT = {
  ...TRACE, code: 'RESEAU-30', organizationCode: 'DEMO-TRANSIT', name: 'Réseau', durationDays: 30, variant: 'ALL_DAYS', wholeNetwork: true, lines: []
};

describe('ProductsTabComponent', () => {
  let h: ReferentialHarness<ProductsTabComponent>;
  const load = (...products: object[]) => {
    h.http.expectOne(`${BASE}/products`).flush(products);
    h.reply('GET', `${BASE}/lines?day=2026-12-15`, { lines: [line('3'), line('9'), line('X', 'INACTIVE')] });
  };
  const create = async () => {
    load();
    h.click('#newProduct');
    await h.settle();
    h.type('#productCode', 'p1');
    h.type('#productName', 'Produit');
    h.type('#changeReason', 'Ouverture');
  };

  beforeEach(() => {
    ReferentialHarness.configure();
    h = ReferentialHarness.create(ProductsTabComponent, INPUTS);
  });

  afterEach(() => h.http.verify());

  it('devrait lister les produits et leur périmètre, sans action de modification', () => {
    load(PRODUCT, { ...PRODUCT, code: 'L3', variant: 'SUNDAYS_AND_HOLIDAYS', wholeNetwork: false, lines: [{ lineCode: '3', sectionCodes: ['S1', 'S2'] }] });
    const rows = h.all('#productsTable tbody tr').map(row => row.textContent ?? '');
    expect(rows[0]).toContain('Tout le réseau');
    expect(rows[1]).toContain('3 (S1, S2)');
    expect(rows[1]).toContain('Dimanches et jours fériés');
    expect(h.all('#productsTable button').length).toBe(0);
  });

  it('devrait créer un produit sur des sections choisies, citées une à une', async () => {
    await create();
    h.click('#productWholeNetwork');
    h.click('#changeSubmit');
    expect(h.one('.form-error').textContent).toContain('au moins une section');
    expect(h.all('.perimeter-all').length).toBe(2);
    h.click('.perimeter-all', 0);
    h.click('.perimeter-section', 3);
    h.component.draft()!.durationDays = 365;
    h.type('#productVariant', 'SUNDAYS_AND_HOLIDAYS');
    h.click('#changeSubmit');
    expect(h.expect('POST', `${BASE}/products`).request.body).toEqual({
      code: 'P1', name: 'Produit', durationDays: 365, variant: 'SUNDAYS_AND_HOLIDAYS', wholeNetwork: false, reason: 'Ouverture',
      lines: [{ lineCode: '3', sectionCodes: ['S1', 'S2'] }, { lineCode: '9', sectionCodes: ['S2'] }]
    });
  });

  it('devrait retirer une ligne entièrement décochée du périmètre', async () => {
    await create();
    h.click('#productWholeNetwork');
    h.click('.perimeter-all', 0);
    h.click('.perimeter-all', 0);
    h.click('.perimeter-section', 2);
    h.click('.perimeter-section', 2);
    h.click('#changeSubmit');
    expect(h.one('.form-error').textContent).toContain('au moins une section');
  });

  it('ne devrait envoyer aucune ligne pour tout le réseau, même après un choix de sections', async () => {
    await create();
    h.click('#productWholeNetwork');
    h.click('.perimeter-all', 0);
    h.click('#productWholeNetwork');
    h.click('#changeSubmit');
    const request = h.reply('POST', `${BASE}/products`, PRODUCT);
    expect(request.request.body.wholeNetwork).toBeTrue();
    expect(request.request.body.lines).toEqual([]);
    expect(typeof request.request.body.durationDays).toBe('number');
    load(PRODUCT);
  });
});
