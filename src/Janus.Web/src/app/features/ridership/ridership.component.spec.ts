import { NETWORK, TODAY } from '../../../testing/answers/network';
import { RIDERSHIP } from '../../../testing/answers/ridership';
import { Screen } from '../../../testing/screen';

const PATH = '/exploitation/frequentation';

describe('Fréquentation', () => {
  const open = (path = PATH) => Screen.open('MANAGER', path, { ...NETWORK, ...RIDERSHIP });
  const total = (s: Screen) => s.one('.phrase h1 b').textContent;
  const choose = (s: Screen, label: string, value: string) => s.write(`select[aria-label="${label}"]`, value);
  const table = async (s: Screen, view: string) => {
    await s.pressText(view);
    return s.texts('.data-table tbody tr');
  };

  it('devrait compter la journée et dire ce qu\'il faut en retenir', async () => {
    const s = await open();
    expect(total(s)).toBe('200');
    const facts = s.texts('.reading section:first-child button');
    expect(facts[0]).toContain('La pointe est à 7 h95 passages, 47,5 % du total.');
    expect(facts[1]).toContain('La ligne 4 est en têteKheireddine fait 56,0 %');
    expect(facts[2]).toContain('5,0 % de refus');
    expect(facts[3]).toContain('Réseau 30 jours');
    await s.press('.reading section:first-child button', 2);
    expect(s.one('.bar [aria-pressed=true]').textContent).toContain('Réponses');
  });

  it('devrait comparer la journée en cours à la même heure, et une journée finie à une journée entière', async () => {
    const s = await open();
    const asked = () => s.server.asked('GET passages/statistics');
    expect(asked()).toContain('GET passages/statistics?from=2026-12-15&to=2026-12-15&untilNow=true');
    expect(asked()).toContain('GET passages/statistics?from=2026-12-16&to=2026-12-22');
    await choose(s, 'Période', 'yesterday');
    expect(asked().at(-1)).toBe('GET passages/statistics?from=2026-12-14&to=2026-12-14');
  });

  it('devrait donner les mêmes chiffres en tableau pour chaque façon de ranger', async () => {
    const s = await open();
    await s.pressText('Tableau');
    expect(await table(s, 'Par heure')).toEqual(['7 h 9547,5 %', '8 h 4623,0 %', '17 h 5929,5 %']);
    expect((await table(s, 'Par ligne'))[0]).toBe('4 Kheireddine 11256,0 %');
    expect(await table(s, 'Par titre')).toEqual(['Réseau 30 jours 15280,0 %', 'Ligne 4, 30 jours 3820,0 %']);
    expect((await table(s, 'Réponses'))[0]).toContain('Acceptés 19095,0 %');
    expect(await table(s, "L'année")).toEqual(['22/12/2026 200100,0 %']);
  });

  it('devrait combiner les filtres de la phrase, puis tout réafficher', async () => {
    const s = await open();
    await choose(s, 'Lignes', '4');
    expect(total(s)).toBe('112');
    await choose(s, 'Titres', 'L4-30');
    expect(total(s)).toBe('38');
    await choose(s, 'Lignes', 'mode:TRAIN');
    expect(total(s)).toBe('0');
    expect(s.text).toContain('Rien à lire sur ce choix.');
    await s.pressText('Tout afficher');
    expect(total(s)).toBe('200');
    await s.press('.legend button', 1);
    expect(total(s)).toBe('66');
    await s.press('.legend button', 1);
    expect(total(s)).toBe('200');
  });

  it('devrait choisir des heures en glissant sur la foule, puis retirer ce filtre', async () => {
    const s = await open();
    const canvas = s.one<HTMLCanvasElement>('app-crowd canvas');
    const zone = canvas.clientWidth / 19;
    const at = (name: string, hour: number) => canvas.dispatchEvent(new PointerEvent(name, { clientX: canvas.getBoundingClientRect().left + (hour - 5 + 0.5) * zone, clientY: canvas.getBoundingClientRect().top + 20 }));
    at('pointermove', 7);
    await s.settle();
    expect(s.one('app-crowd .tip').textContent).toContain('95');
    at('pointerdown', 7);
    at('pointerup', 8);
    await s.settle();
    expect(total(s)).toBe('141');
    expect(s.one('.chip').textContent).toContain('de 7 h à 9 h');
    await s.press('.chip');
    expect(total(s)).toBe('200');
    at('pointerleave', 7);
    await s.settle();
    expect(s.has('app-crowd .tip')).toBeFalse();
  });

  it('devrait choisir une ligne ou un titre dans la foule', async () => {
    const s = await open();
    for (const view of ['Par ligne', 'Réponses', 'Par titre']) {
      await s.pressText(view);
      const canvas = s.one<HTMLCanvasElement>('app-crowd canvas');
      expect(s.all('app-crowd .caption').length).withContext(view).toBeGreaterThan(1);
      const at = { clientX: canvas.getBoundingClientRect().left + canvas.clientWidth * 0.3, clientY: canvas.getBoundingClientRect().top + 10 };
      canvas.dispatchEvent(new PointerEvent('pointerdown', at));
      canvas.dispatchEvent(new PointerEvent('pointerup', at));
      await s.settle();
    }
    expect(s.one<HTMLSelectElement>('select[aria-label="Lignes"]').value).toBe('4');
  });

  it('devrait montrer les passages de chaque arrêt dans la ville', async () => {
    const s = await open(`${PATH}?ligne=TGM`);
    expect(total(s)).toBe('66');
    await s.pressText('Dans la ville');
    expect([s.city.state.focus, s.city.state.curtain, s.city.state.vehicles]).toEqual(['TGM', true, false]);
    expect(s.city.state.flow!('4', 0, 10)).toBe(4200);
    expect(s.city.state.flow!('4', 3, 10)).toBe(0);
    expect(s.city.flights.length).toBeGreaterThan(0);
  });

  it('devrait lire une journée du calendrier et la comparer', async () => {
    const s = await open();
    await choose(s, 'Comparer à', 'year');
    expect(s.server.asked('GET passages/statistics').at(-1)).toContain('2025');
    await s.pressText("L'année");
    const day = s.all('app-year-calendar button, app-year-calendar rect, app-year-calendar [data-day]');
    expect(day.length).toBeGreaterThan(300);
    await s.press('.reading .week button', 0);
    expect(s.one<HTMLSelectElement>('select[aria-label="Période"]').value).toBe('day');
    expect(s.server.asked('GET passages/statistics')).toContain('GET passages/statistics?from=2026-12-16&to=2026-12-16');
    await s.write('input[aria-label="Jour"]', '2026-12-01');
    expect(s.server.asked('GET passages/statistics')).toContain('GET passages/statistics?from=2026-12-01&to=2026-12-01');
    for (const period of ['week', 'month', 'year', 'today']) await choose(s, 'Période', period);
    expect(s.server.asked('GET passages/statistics').some(key => key.endsWith(`from=${TODAY}&to=${TODAY}`))).toBeTrue();
  });

  it('devrait dire que la lecture a échoué, sans effacer les chiffres déjà lus', async () => {
    const s = await open();
    s.server.refuse('GET passages/statistics', 503, 'service_busy');
    await choose(s, 'Période', 'month');
    expect(s.one('.canvas .notice').textContent).toContain('n\'ont pas pu être lus');
    expect(total(s)).toBe('200');
  });
});
