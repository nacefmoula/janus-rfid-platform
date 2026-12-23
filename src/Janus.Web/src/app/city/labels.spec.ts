import { LINES } from '../../testing/answers/network';
import { FakeCity } from '../../testing/fake-city';
import { Box, CityLabel, LabelState, LineCaption, Projection, lineLabelsOf, placeLabels, placeLabelsOf, stopLabelsOf } from './labels';

const view: Projection = { width: 400, height: 300, scale: 4, project: ([x, y]) => [x, y, x >= 0] };
const state = (key: string, x: number, y: number, more: Partial<CityLabel> = {}): LabelState => ({
  label: { key, text: key, kind: 'stop', anchors: [[x, y]], priority: 10, ...more },
  width: 80,
  height: 20,
  shown: false,
  anchor: 0,
  x: 0,
  y: 0,
});
const shown = (states: readonly LabelState[]) => states.filter(item => item.shown).map(item => item.label.key);
const boxes = (states: readonly LabelState[]): Box[] =>
  states.filter(item => item.shown).map(item => ({ left: item.x, top: item.y, right: item.x + item.width, bottom: item.y + item.height }));

describe('Étiquettes de la ville', () => {
  const place = (states: LabelState[], islands: Box[] = [], change: Partial<Projection> = {}) => {
    placeLabels(states, { ...view, ...change }, islands);
    return shown(states);
  };

  it('ne devrait jamais en poser une sur une autre, et garder la plus importante', () => {
    const states = [state('Bardo', 200, 150), state('Barcelone', 220, 155, { priority: 30 }), state('Ariana', 60, 60)];
    expect(place(states)).toEqual(['Barcelone', 'Ariana']);

    const crowd = Array.from({ length: 60 }, (_, index) => state(`arrêt ${index}`, (index * 67) % 400, (index * 41) % 300));
    place(crowd);
    const placed = boxes(crowd);
    expect(placed.length).toBeGreaterThan(3);
    for (const [index, a] of placed.entries()) {
      for (const b of placed.slice(index + 1)) expect(a.left < b.right && a.right > b.left && a.top < b.bottom && a.bottom > b.top).toBeFalse();
    }
  });

  it('ne devrait pas passer sous un panneau, sortir du cadre ou nommer ce qui est derrière la caméra', () => {
    const panel = { left: 150, top: 100, right: 250, bottom: 200 };
    expect(
      place([state('sous le panneau', 200, 150), state('au bord', 10, 150), state('derrière', -50, 150), state('libre', 60, 250)], [panel]),
    ).toEqual(['libre']);
  });

  it('devrait essayer un autre emplacement avant de se cacher', () => {
    const line = state('Ligne 4', 200, 150, {
      anchors: [
        [200, 150],
        [60, 250],
      ],
    });
    expect(place([line], [{ left: 150, top: 100, right: 250, bottom: 200 }])).toEqual(['Ligne 4']);
    expect(line.anchor).toBe(1);
  });

  it("ne devrait montrer un nom qu'aux échelles où il a un sens", () => {
    const district = state('Médina', 200, 150, { from: 3, until: 15 });
    expect(place([district], [], { scale: 20 })).toEqual([]);
    expect(place([district], [], { scale: 2 })).toEqual([]);
    expect(place([district], [], { scale: 8 })).toEqual(['Médina']);
  });

  it('devrait laisser en place une étiquette déjà visible face à une autre à peine plus importante', () => {
    const states = [state('visible', 200, 150), state('nouvelle', 205, 150, { priority: 12 })];
    states[0].shown = true;
    expect(place(states)).toEqual(['visible']);
  });

  describe('noms', () => {
    const { lines } = new FakeCity();
    const captions: LineCaption[] = LINES.map(line => ({
      code: line.lineCode,
      name: line.name,
      color: line.color,
      mode: line.mode,
      stops: line.sections.map(stop => stop.name),
    }));

    it('devrait nommer les quartiers, les eaux et les monuments à leur place', () => {
      const labels = placeLabelsOf((longitude, latitude) => [longitude, latitude]);
      expect(new Set(labels.map(label => label.key)).size).toBe(labels.length);
      expect(labels.find(label => label.text === 'Médina')).toEqual(jasmine.objectContaining({ kind: 'district', anchors: [[10.1703, 36.799]] }));
      expect(labels.some(label => label.kind === 'water')).toBeTrue();
      expect(labels.find(label => label.text === 'Mosquée Zitouna')?.height).toBe(60);
    });

    it("devrait nommer chaque ligne tracée, celle qu'on regarde d'abord", () => {
      const labels = lineLabelsOf(lines, [...captions, { ...captions[0], code: 'ABSENTE' }], 'TGM');
      expect(labels.map(label => label.line)).toEqual(['4', 'TGM', '20B']);
      expect([...labels].sort((a, b) => b.priority - a.priority).map(label => label.line)).toEqual(['TGM', '4', '20B']);
      expect(labels[0].anchors[0]).toEqual([2100, 0]);
    });

    it("ne devrait nommer qu'une fois un arrêt partagé, les terminus d'abord", () => {
      const shared = captions.map(caption => ({ ...caption, stops: ['Centre', ...caption.stops.slice(1)] }));
      const labels = stopLabelsOf(lines, [...shared, { ...shared[0], code: 'ABSENTE' }]);
      expect(labels.filter(label => label.text === 'Centre').length).toBe(1);
      expect(labels.find(label => label.text === 'Kheireddine')!.priority).toBeGreaterThan(labels.find(label => label.text === 'Bardo')!.priority);
    });
  });
});
