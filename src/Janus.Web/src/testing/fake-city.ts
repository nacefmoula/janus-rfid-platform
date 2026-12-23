import { CameraView, City, CityLine, CityState, FleetVehicle } from '../app/city/engine/city.js';
import { LINES } from './answers/network';

const STEP = 700;

/** Une ville de papier : chaque ligne est une droite, un arrêt tous les 700 m. Elle retient ce que l'écran lui demande. */
export class FakeCity implements City {
  readonly supported = true;
  readonly ready = true;
  readonly progress = 1;
  readonly canvas = document.createElement('canvas');
  readonly metersPerPixel = 4;
  paused = false;
  pointer: City['pointer'] = null;
  onFrame?: () => void;
  onClick?: (x: number, y: number) => void;
  onHover?: () => void;
  onMove?: () => void;

  readonly lines: Record<string, CityLine> = Object.fromEntries(
    LINES.map((line, row) => {
      const s = line.sections.map((_, index) => index * STEP);
      const len = s[s.length - 1];
      return [line.lineCode, { id: line.lineCode, mode: line.mode.toLowerCase(), len, s, P: s.map(x => [x, row * 900, x] as const), at: (distance: number) => ({ x: distance, y: row * 900 }) }];
    })
  );
  readonly states: CityState[] = [];
  readonly flights: CameraView[] = [];
  readonly gestures: string[] = [];
  fleet: readonly FleetVehicle[] = [];
  host: HTMLElement | null = null;

  /** Dernier état demandé. */
  get state(): CityState {
    return this.states[this.states.length - 1];
  }

  load = () => Promise.resolve(true);
  mount = (host: HTMLElement | null) => void (this.host = host);
  fly = (view: CameraView) => void this.flights.push(view);
  fit = (points: readonly (readonly number[])[]): CameraView => ({ x: points[0]?.[0] ?? 0, y: points[0]?.[1] ?? 0, d: 500 + points.length });
  update = (state: CityState) => void this.states.push(state);
  setFleet = (fleet: readonly FleetVehicle[]) => void (this.fleet = fleet);
  zoom = (factor: number) => void this.gestures.push(`zoom ${factor}`);
  rotate = (angle: number) => void this.gestures.push(`rotate ${angle}`);
  isFree = () => false;
  /** Le premier véhicule est sous le pointeur dès que x est positif. */
  hit = (x: number) => (x > 0 ? (this.fleet[0]?.id ?? null) : null);
  locate = (id: string) => (this.fleet.some(vehicle => vehicle.id === id) ? { x: 10, y: 20, az: 0 } : null);
  project = (x: number, y: number) => [200 + x / 4, 200 + y / 4, true] as const;
  frame = () => ({ w: 1600, h: 1000 });
  settle = () => undefined;
  step = () => undefined;
  giveUp = () => undefined;
}
