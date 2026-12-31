import { catchDownloads } from '../../../testing/downloads';
import { COMPENSATION, FINANCE, SPREAD } from '../../../testing/answers/finance';
import { Screen } from '../../../testing/screen';
import { csvOf } from '../../core/utils/save-file';
import { drawSpread } from './spread-chart';

const open = (screen: string, role: 'ACCOUNTANT' | 'MANAGER' = 'ACCOUNTANT') => Screen.open(role, `/finance/${screen}`, FINANCE);
/** Le mois de novembre refuse sa lecture. */
const failing = async (screen: string, route: string) => {
  const s = await open(screen);
  s.server.refuse(`GET accounting/months/2026-11/${route}`, 503, 'service_busy');
  await s.press('app-month-picker button');
  return s;
};

describe('Compensation', () => {
  it('devrait donner le montant à demander et ce qui en est retiré', async () => {
    const s = await open('compensation');
    expect(s.one('.huge').textContent).toBe('1\u202f640\u00a0DT');
    expect(s.texts('.bars h2')).toEqual(['Gratuité handicap', 'Scolaire']);
    expect(s.one('.paper').textContent).toContain('Décembre 2026, provisoire');
    expect(s.texts('.proofs .warn')).toEqual([jasmine.stringContaining('1 titres sans document'), jasmine.stringContaining('2 titres n\'ont pas de prix plein')]);
  });

  it('devrait enregistrer le dossier en tableau et l\'imprimer', async () => {
    const saved = catchDownloads();
    const print = spyOn(window, 'print');
    const s = await open('compensation');
    await s.press('#saveCompensation');
    await s.pressText('Imprimer le dossier');
    const [file] = await saved();
    expect(file.name).toBe('compensation-2026-12-provisoire.csv');
    expect(file.text).toContain('"Gratuité handicap";26;0;2;"1560,000";"0,000";"1560,000"');
    expect(print).toHaveBeenCalled();
  });

  it('devrait dire un mois sans tarif réduit, ou une lecture ratée', async () => {
    const s = await failing('compensation', 'compensation');
    expect(s.one('.page > .notice').textContent).toContain('Réessayer');
    s.server.use({ 'GET accounting/months/2026-11/compensation': { ...COMPENSATION, closed: true, lines: [], totalDueMillimes: 0 } });
    await s.pressText('Réessayer');
    expect(s.text).toContain('Aucun titre à tarif réduit vendu ce mois.');
    expect(s.one<HTMLButtonElement>('#saveCompensation').disabled).toBeTrue();
  });

  it('devrait écrire un tableau qu\'aucun tableur ne lit comme une formule', async () => {
    expect(await csvOf([['=1+1', '@x', 'dit "oui"', -3]]).text()).toContain('"\'=1+1";"\'@x";"dit ""oui""";-3');
  });
});

describe('Étalement', () => {
  it('devrait partager l\'argent à la date de clôture choisie', async () => {
    const s = await open('etalement');
    expect([s.one('#earned').textContent, s.one('#due').textContent]).toEqual(['155\u00a0DT', '155\u00a0DT']);
    await s.write('#closingDate', '59');
    expect([s.one('#earned').textContent, s.one('#due').textContent]).toEqual(['300\u00a0DT', '10\u00a0DT']);
    expect(s.texts('.name')).toEqual(['Réseau 30 jours270 DT', 'Ligne 4, 30 jours40 DT']);
    s.one('.area g rect').dispatchEvent(new PointerEvent('pointerenter'));
    await s.settle();
    expect(s.one('.hint').textContent).toContain('vendus la semaine du 30/11/2026 : 180\u00a0DT');
    await s.pressText('Un an');
    expect(s.server.asked('GET accounting/months/2026-12/spread')).toEqual(['GET accounting/months/2026-12/spread?months=3', 'GET accounting/months/2026-12/spread?months=13']);
  });

  it('devrait dire un mois sans abonnement, ou une lecture ratée', async () => {
    const s = await failing('etalement', 'spread');
    s.server.use({ 'GET accounting/months/2026-11/spread': { ...SPREAD, weeks: [] } });
    await s.pressText('Réessayer');
    expect(s.text).toContain('Aucun abonnement vendu ce mois.');
  });

  it('devrait garder chaque barre dans le dessin, de son premier à son dernier jour', () => {
    for (const [width, height] of [[1100, 420], [340, 380]]) {
      const chart = drawSpread(SPREAD, width, height, name => name);
      expect(chart.months.map(month => month.month)).toEqual(['2026-12', '2027-01', '2027-02']);
      for (const { bars } of chart.rows) for (const bar of bars) expect(bar.x >= chart.left && bar.x + bar.width <= width && bar.y + bar.height <= height).toBeTrue();
      expect(chart.rows[0].bars[0].width).toBeCloseTo(chart.at(35) - chart.at(0), 6);
    }
  });
});

describe('Part des lignes', () => {
  it('devrait partager la recette entre les lignes et isoler celle qu\'on choisit', async () => {
    const s = await open('repartition');
    expect(s.texts('.panel li span small')).toEqual(['75,0 % : 600 passages, 0 titre QR', '25,0 % : 200 passages, 12 titres QR']);
    expect(s.texts('.panel dl div')).toEqual(['Métro480 DT', 'Train160 DT']);
    expect(s.one('.notice.warn').textContent).toContain('3\u00a0trajets sans ligne connue');
    expect(s.one('.panel > p').textContent).toContain('40\u00a0DT, suit les titres QR lus aux bornes et les autocollants scannés');
    expect(s.city.state.flow!('4', 0, 0)).toBe(3300);
    await s.press('.panel li button', 1);
    expect(s.city.state.focus).toBe('TGM');
    await s.press('.panel li button', 1);
    expect(s.city.state.focus).toBeNull();
  });

  it('devrait dire une lecture ratée', async () => {
    const s = await failing('repartition', 'line-shares');
    expect(s.one('.page > .notice').textContent).toContain('Réessayer');
  });
});

describe('Écritures', () => {
  it('devrait montrer des totaux équilibrés, par compte puis par jour', async () => {
    const s = await open('ecritures');
    expect(s.one('h1').textContent).toBe('Écritures de décembre');
    expect(s.one('.page-head .status').textContent).toBe('Équilibré');
    expect(s.texts('.stackable .panel:first-child tbody tr')[0]).toBe('4367TVA collectée70 DT');
    await s.pressText('4367');
    expect(s.one('.toolbar h2').textContent).toBe('Compte 4367, TVA collectée');
    expect(s.all('.tall tbody tr').length).toBe(1);
    await s.pressText('Voir tous les comptes');
    expect(s.all('.tall tbody tr').length).toBe(4);
  });

  it('devrait enregistrer le fichier du serveur', async () => {
    const saved = catchDownloads();
    const s = await open('ecritures');
    s.server.use({ 'GET accounting/months/2026-12/entries.csv': new Blob(['JournalCode']) });
    await s.press('#saveEntries');
    expect(await saved()).toEqual([{ name: 'ecritures-2026-12-provisoires.csv', text: 'JournalCode' }]);
    s.server.refuse('GET accounting/months/2026-12/entries.csv', 503, 'service_busy');
    await s.press('#saveEntries');
    expect(s.has('.page > .notice')).toBeTrue();
  });

  it('devrait changer les comptes et la TVA avec un motif', async () => {
    const s = await open('ecritures');
    s.server.use({ 'POST accounting/settings': null });
    await s.press('#changeSettings');
    await s.answer({ bankAccount: '5321', vat: '7,5', reason: 'Avis de l\'expert' });
    expect(s.server.bodies('POST accounting/settings')).toEqual([{
      cashAccount: '541', cardAccount: '531', bankAccount: '5321', salesAccount: '706', deferredAccount: '472', vatAccount: '4367', differenceAccount: '636', vatPermille: 75, reason: 'Avis de l\'expert'
    }]);
  });

  it('devrait laisser le responsable lire seulement, et dire une lecture ratée', async () => {
    const s = await open('ecritures', 'MANAGER');
    expect(s.has('#changeSettings')).toBeFalse();
    s.server.refuse('GET accounting/months/2026-11/entries', 503, 'service_busy');
    await s.press('app-month-picker button');
    expect(s.has('.page > .notice')).toBeTrue();
  });
});
