import { LINES, NETWORK, TODAY } from '../../../testing/answers/network';
import { RIDERSHIP, statisticsOf, statisticsWithScans } from '../../../testing/answers/ridership';
import { Screen } from '../../../testing/screen';

const PATH = '/exploitation/lignes';

describe('Lignes', () => {
  const next = { ...LINES[0], version: 2, effectiveFrom: '2027-02-01', reason: 'Travaux au Bardo' };
  const open = (path = PATH, versions: object = [LINES[0]]) =>
    Screen.open('MANAGER', path, { ...NETWORK, ...RIDERSHIP, 'GET lines/4/versions': versions, 'GET lines/TGM/versions': [LINES[1]] });
  const error = (s: Screen) => s.one('app-line-editor [role=alert]').textContent;

  it('devrait montrer une ligne, son tracé et l\'endroit où l\'on monte', async () => {
    const s = await open();
    expect(s.one('.card').textContent).toContain('2,1 km');
    expect(s.texts('.route em')).toEqual(['85', '27', '0', '0']);
    expect(s.city.state.focus).toBe('4');
    await s.press('.tabs button', 1);
    expect(s.url).toBe(`${PATH}?ligne=TGM`);
    await s.pressText('30 jours');
    expect(s.server.asked('GET passages/statistics').at(-1)).toBe(`GET passages/statistics?from=2026-11-23&to=${TODAY}&line=TGM`);
  });

  it('devrait dire les autocollants scannés, qui n\'ont pas d\'arrêt', async () => {
    const s = await Screen.open('MANAGER', PATH, { ...NETWORK, ...RIDERSHIP, 'GET lines/4/versions': [LINES[0]], 'GET passages/statistics': statisticsWithScans(TODAY, TODAY) });
    expect(s.one('.sum').textContent).toContain('250');
    expect(s.one('.panel .notice').textContent).toContain('Dont 50\u00a0autocollants scannés');
  });

  it('devrait écrire chaque nombre de passages sur une seule ligne, même au dernier arrêt', async () => {
    const counts = [1250, 60, 90, 1790];
    const s = await Screen.open('MANAGER', PATH, {
      ...NETWORK, ...RIDERSHIP, 'GET lines/4/versions': [LINES[0]],
      'GET passages/statistics': { ...statisticsOf(TODAY, TODAY), sections: counts.map((accepted, index) => ({ lineCode: '4', sectionCode: `S0${index + 1}`, accepted, refused: 0 })) }
    });
    const heights = s.all('.route em').map(number => number.offsetHeight);
    expect(heights.length).toBe(counts.length);
    expect(new Set(heights).size).withContext(`Hauteurs : ${heights.join(', ')}`).toBe(1);
  });

  it('devrait publier une nouvelle version, au plus tôt demain, et garder les arrêts dans l\'ordre choisi', async () => {
    const s = await open();
    await s.press('#editLine');
    await s.press('app-line-editor ol .tool', 1);
    await s.press('#addStop');
    await s.press('app-line-editor button[type=submit]');
    expect(error(s)).toContain('Code de l\'arrêt 5');
    await s.write('[name=stopCode]', ' s05 ', 4);
    await s.write('[name=stopName]', 'Hôpital militaire', 4);
    await s.write('[name=day]', TODAY);
    await s.press('app-line-editor button[type=submit]');
    expect(s.server.bodies('POST lines/4/versions')).toEqual([]);
    await s.write('[name=day]', '2027-01-10');
    await s.write('[name=reason]', 'Nouvel arrêt');
    s.server.use({ 'POST lines/4/versions': { ...next, effectiveFrom: '2027-01-10' }, 'GET lines/4/versions': [LINES[0], next] });
    await s.press('app-line-editor button[type=submit]');
    const [sent] = s.server.bodies('POST lines/4/versions');
    expect(sent['baseVersion']).toBe(1);
    expect((sent['sections'] as { code: string }[]).map(stop => stop.code)).toEqual(['S02', 'S01', 'S03', 'S04', 'S05']);
    expect(s.toasts[0]).toContain('10/01/2027');
    expect(s.texts('.data-table tbody tr')[0]).toContain('À venir');
  });

  it('devrait prévenir que la publication remplace une version à venir, et relire une version dépassée sans perdre la saisie', async () => {
    const s = await open(PATH, [next, LINES[0]]);
    await s.press('#editLine');
    expect(s.one('app-line-editor .notice').textContent).toContain('prévue le 01/02/2027');
    await s.write('[name=name]', 'Barcelone, Kheireddine par le Bardo');
    await s.write('[name=reason]', 'Nom complet');
    s.server.refuse('POST lines/4/versions', 409, 'stale_version');
    const read = s.server.asked('GET lines/4/versions').length;
    await s.press('app-line-editor button[type=submit]');
    expect(error(s)).toContain('Une autre version a été publiée');
    expect(s.server.asked('GET lines/4/versions').length).toBe(read + 1);
    expect(s.one<HTMLInputElement>('[name=name]').value).toBe('Barcelone, Kheireddine par le Bardo');
    await s.pressText('Annuler');
    expect(s.has('app-line-editor')).toBeFalse();
  });

  it('devrait arrêter une ligne sans arrêt', async () => {
    const s = await open();
    await s.press('#editLine');
    await s.write('[name=status]', 'INACTIVE');
    expect(s.has('app-line-editor ol')).toBeFalse();
    await s.write('[name=reason]', 'Fin du service');
    s.server.use({ 'POST lines/4/versions': { ...next, status: 'INACTIVE', sections: [] } });
    await s.press('app-line-editor button[type=submit]');
    expect(s.server.bodies('POST lines/4/versions')[0]).toEqual(jasmine.objectContaining({ status: 'INACTIVE', sections: [] }));
  });

  it('devrait créer une ligne et refuser deux arrêts de même code', async () => {
    const s = await open();
    await s.press('#newLine');
    await s.pressText('Métro');
    expect(s.one<HTMLInputElement>('[name=color]').value).toBe('#0a74c4');
    await s.write('[name=code]', '7');
    await s.write('[name=name]', 'Ligne 7');
    for (const index of [0, 1]) {
      await s.write('[name=stopCode]', 'A', index);
      await s.write('[name=stopName]', `Arrêt ${index}`, index);
    }
    await s.write('[name=reason]', 'Ouverture');
    await s.press('app-line-editor button[type=submit]');
    expect(error(s)).toContain('même code');
    await s.press('app-line-editor ol .tool', -1);
    s.server.use({ 'POST lines': { ...LINES[0], lineCode: '7', effectiveFrom: '2026-12-23' }, 'GET lines': { serviceDay: TODAY, lines: [...LINES, { ...LINES[0], lineCode: '7' }] }, 'GET lines/7/versions': [] });
    await s.press('app-line-editor button[type=submit]');
    expect(s.server.bodies('POST lines')[0]).toEqual(jasmine.objectContaining({ code: '7', mode: 'METRO', effectiveFrom: '2026-12-23', sections: [{ code: 'A', name: 'Arrêt 0' }] }));
    expect(s.url).toBe(`${PATH}?ligne=7`);
  });

  it('devrait dire ce qui n\'a pas pu être lu', async () => {
    const s = await Screen.open('MANAGER', '/compte', {});
    s.server.refuse('GET lines', 500, 'internal_error');
    await s.go(PATH);
    expect(s.one('[role=alert]').textContent).toContain('n\'ont pas pu être lues');
    s.server.use({ ...NETWORK }).refuse('GET passages/statistics', 503, 'service_busy').refuse('GET lines/4/versions', 503, 'service_busy');
    await s.pressText('Réessayer');
    expect(s.texts('[role=alert]')).toEqual(['Les passages n\'ont pas pu être lus.', 'Les versions n\'ont pas pu être lues.']);
  });
});
