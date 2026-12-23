import { CELLS } from '../../../testing/answers/ridership';
import { CrowdLayout, byAnswer, byHour, byLine, byProduct } from './crowd-layout';
import { WHOLE, matches, toPoints, total, totalsBy, unitFor } from './ridership.model';

const HOURS = [5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 0, 1];

describe('la foule', () => {
  const points = toPoints(CELLS, 1);
  const inside = (layout: CrowdLayout, width: number, height: number) =>
    [...layout.places.values()].every(({ x, y }) => x >= 0 && x <= width && y >= 0 && y <= height);

  for (const [width, height] of [[1200, 500], [340, 420]]) {
    it(`devrait poser chaque point une seule fois dans le cadre (${width} × ${height})`, () => {
      const frame = { width, height };
      const accepted = points.filter(point => !point.cell.refusal).length;
      for (const [layout, expected] of [
        [byHour(points, HOURS, new Map([[7, 40]]), frame), points.length], [byLine(points, frame), points.length], [byProduct(points, frame), accepted], [byAnswer(points, frame), points.length]
      ] as const) {
        expect(layout.places.size).toBe(expected);
        expect(layout.zones.reduce((sum, zone) => sum + zone.points, 0)).toBe(expected);
        expect(inside(layout, width, height)).toBeTrue();
      }
    });
  }

  it('devrait écrire une heure sur deux quand les colonnes sont étroites', () => {
    expect(byHour(points, HOURS, new Map(), { width: 340, height: 420 }).captions.length).toBe(11);
    expect(byHour(points, HOURS, new Map(), { width: 1200, height: 420 }).captions.length).toBe(HOURS.length);
  });

  it('devrait ranger la plus grande ligne en haut et les acceptés d\'abord', () => {
    expect(byLine(points, { width: 1200, height: 500 }).zones.map(zone => zone.key)).toEqual(['4', 'TGM', '20B']);
    expect(byAnswer(points, { width: 1200, height: 500 }).zones.map(zone => zone.key)).toEqual(['ACCEPTED', 'SUBSCRIPTION_NOT_IN_PERIOD', 'ALREADY_VALIDATED']);
  });

  it('devrait garder un dessin vide sans aucun passage', () => {
    for (const layout of [byHour([], [], new Map(), { width: 300, height: 200 }), byLine([], { width: 300, height: 200 }), byProduct([], { width: 300, height: 200 })]) {
      expect(layout.places.size).toBe(0);
    }
  });
});

describe('les passages en points', () => {
  it('devrait garder le total à un point près, sans gonfler les petites cellules', () => {
    for (const unit of [1, 5, 10, 50]) expect(toPoints(CELLS, unit).length).toBe(Math.round(total(CELLS) / unit));
    expect(toPoints(CELLS, 50).some(point => point.cell.count === 4)).toBeFalse();
  });

  it('devrait choisir une valeur de point lisible à toute échelle', () => {
    expect([200, 1601, 270_000, 1e9].map(count => unitFor(count))).toEqual([1, 2, 200, 10_000]);
  });

  it('devrait combiner les filtres et laisser libre l\'axe affiché', () => {
    const modeOf = (line: string) => (line === 'TGM' ? 'TRAIN' as const : 'BUS' as const);
    const keep = (selection: object, except?: 'hours' | 'line' | 'product') => total(CELLS.filter(cell => matches(cell, { ...WHOLE, ...selection }, modeOf, except)));
    expect(keep({ hours: [7, 7] })).toBe(95);
    expect(keep({ hours: [7, 7] }, 'hours')).toBe(200);
    expect(keep({ mode: 'TRAIN', product: 'RESEAU-30' })).toBe(60);
    expect(keep({ line: '4', hours: [17, 23] })).toBe(18);
    expect(totalsBy(CELLS, cell => cell.refusal)).toEqual([['SUBSCRIPTION_NOT_IN_PERIOD', 6], ['ALREADY_VALIDATED', 4]]);
  });
});
