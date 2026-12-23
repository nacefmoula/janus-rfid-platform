import { DISTRICTS, MONUMENTS, WATERS } from './places';
import { CityLine, Point } from './engine/city.js';

/** Étiquette posée sur la ville : toujours sur fond plein, jamais sur une autre. */
export interface CityLabel {
  readonly key: string;
  readonly text: string;
  readonly kind: 'line' | 'district' | 'water' | 'monument' | 'stop' | 'device';
  /** Emplacements possibles, par ordre de préférence, en mètres. */
  readonly anchors: readonly Point[];
  readonly height?: number;
  /** Les plus importantes sont placées les premières. */
  readonly priority: number;
  /** Échelles, en mètres par pixel, entre lesquelles l'étiquette a un sens. */
  readonly from?: number;
  readonly until?: number;
  /** Ligne ou arrêt : couleur et pastille. */
  readonly line?: string;
  readonly color?: string;
  readonly tone?: 'ok' | 'bad' | 'warn';
  /** Une étiquette qu'on peut choisir est un bouton. */
  readonly action?: boolean;
}

export interface Box {
  readonly left: number;
  readonly top: number;
  readonly right: number;
  readonly bottom: number;
}

export interface LabelState {
  readonly label: CityLabel;
  readonly width: number;
  readonly height: number;
  shown: boolean;
  anchor: number;
  x: number;
  y: number;
}

export interface Projection {
  readonly width: number;
  readonly height: number;
  readonly scale: number;
  project(point: Point, height: number): readonly [number, number, boolean];
}

const EDGE = 4;
const GAP = 3;
/** Avance donnée à une étiquette déjà visible : elle ne clignote pas quand deux noms se disputent une place. */
const STAY = 6;

const overlaps = (a: Box, b: Box): boolean => a.left < b.right && a.right > b.left && a.top < b.bottom && a.bottom > b.top;

/**
 * Place les étiquettes sans qu'aucune n'en couvre une autre, ni un panneau. Une étiquette qui ne trouve pas de place est
 * cachée ; elle garde son emplacement tant qu'il reste libre.
 */
export function placeLabels(states: readonly LabelState[], view: Projection, islands: readonly Box[]): void {
  const taken = [...islands];
  const rank = (state: LabelState): number => state.label.priority + (state.shown ? STAY : 0);
  for (const state of [...states].sort((a, b) => rank(b) - rank(a))) {
    const { label } = state;
    const visible = view.scale > (label.from ?? 0) && view.scale < (label.until ?? Infinity);
    const box = visible ? findPlace(state, view, taken) : null;
    state.shown = box !== null;
    if (!box) continue;
    state.x = box.left;
    state.y = box.top;
    taken.push({ left: box.left - GAP, top: box.top - GAP, right: box.right + GAP, bottom: box.bottom + GAP });
  }
}

function findPlace(state: LabelState, view: Projection, taken: readonly Box[]): Box | null {
  const { label, width, height } = state;
  const first = state.shown ? state.anchor : 0;
  // Le nom d'un quartier est centré sur lui ; les autres étiquettes laissent voir ce qu'elles nomment.
  const lift = label.kind === 'district' || label.kind === 'water' ? height / 2 : height + 9;
  for (let step = 0; step < label.anchors.length; step++) {
    const anchor = (first + step) % label.anchors.length;
    const [x, y, inFront] = view.project(label.anchors[anchor], (label.height ?? 0) + 4);
    const box = { left: x - width / 2, top: y - lift, right: x + width / 2, bottom: y - lift + height };
    const inside = box.left >= EDGE && box.top >= EDGE && box.right <= view.width - EDGE && box.bottom <= view.height - EDGE;
    if (inFront && inside && !taken.some(other => overlaps(box, other))) {
      state.anchor = anchor;
      return box;
    }
  }
  return null;
}

type ToMeters = (longitude: number, latitude: number) => Point;

/** Noms des quartiers, des eaux et des monuments. */
export function placeLabelsOf(toMeters: ToMeters): CityLabel[] {
  const districtScale = { 1: 15, 2: 24, 3: 60 } as const;
  return [
    ...DISTRICTS.map<CityLabel>(p => ({
      key: `d-${p.name}`,
      text: p.name,
      kind: 'district',
      anchors: [toMeters(p.lon, p.lat)],
      priority: 10 + p.rank * 8,
      from: 3.2,
      until: districtScale[p.rank]
    })),
    ...WATERS.map<CityLabel>(p => ({
      key: `w-${p.name}`,
      text: p.name,
      kind: p.land ? 'district' : 'water',
      anchors: [toMeters(p.lon, p.lat)],
      priority: 28,
      from: 5,
      until: p.until
    })),
    ...MONUMENTS.map<CityLabel>(p => ({
      key: `m-${p.name}`,
      text: p.name,
      kind: 'monument',
      anchors: [toMeters(p.lon, p.lat)],
      height: p.height,
      priority: 30,
      until: 6.5
    }))
  ];
}

export interface LineCaption {
  readonly code: string;
  readonly name: string;
  readonly color: string;
  readonly mode: string;
  readonly stops: readonly string[];
}

const stopPoint = (line: CityLine, index: number): Point => {
  const at = line.at(line.s[index]);
  return [at.x, at.y];
};

/** Une étiquette par ligne, au terminus si la place est libre, sinon plus loin sur le tracé. */
export function lineLabelsOf(lines: Readonly<Record<string, CityLine>>, captions: readonly LineCaption[], focus: string | null): CityLabel[] {
  return captions
    .filter(caption => lines[caption.code])
    .map(caption => {
      const line = lines[caption.code];
      const last = line.s.length - 1;
      return {
        key: `l-${caption.code}`,
        text: caption.name,
        kind: 'line',
        line: caption.code,
        color: caption.color,
        anchors: [last, Math.round(last * 0.72), Math.round(last * 0.5)].map(index => stopPoint(line, index)),
        priority: focus === caption.code ? 100 : caption.mode === 'BUS' ? 62 : 74,
        until: 170,
        action: true
      };
    });
}

/** Noms des arrêts ; un arrêt partagé par deux lignes n'est nommé qu'une fois. */
export function stopLabelsOf(
  lines: Readonly<Record<string, CityLine>>,
  captions: readonly LineCaption[],
  { priority = 26, until = 5.5 } = {}
): CityLabel[] {
  const labels = new Map<string, CityLabel>();
  for (const caption of captions) {
    const line = lines[caption.code];
    if (!line) continue;
    caption.stops.slice(0, line.s.length).forEach((name, index) => {
      const key = `s-${name}`;
      if (labels.has(key)) return;
      const terminus = index === 0 || index === caption.stops.length - 1;
      labels.set(key, {
        key,
        text: name,
        kind: 'stop',
        color: caption.color,
        anchors: [stopPoint(line, index)],
        priority: priority + (terminus ? 20 : 0),
        until
      });
    });
  }
  return [...labels.values()];
}
