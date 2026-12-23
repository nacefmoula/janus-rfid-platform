/** Contrat du moteur de la ville (three.js), chargé à la demande : voir CityService. Mètres depuis 10,20° E 36,80° N, y au nord. */
export type Point = readonly [number, number];

/** Point visé, distance, orientation et hauteur de la caméra (radians). */
export interface CameraView {
  x?: number;
  y?: number;
  d?: number;
  az?: number;
  el?: number;
}

export interface Padding {
  l?: number;
  t?: number;
  r?: number;
  b?: number;
}

export interface FrameOptions {
  /** Partie du cadre cachée par des panneaux : la vue se centre dans le reste. */
  pad?: Padding;
  /** Lente rotation, en radians par seconde. */
  drift?: number;
  fps?: number;
  sticky?: boolean;
  haze?: number;
}

export interface FleetVehicle {
  readonly id: string;
  readonly line: string;
  /** Distance depuis le départ de la ligne, en mètres. */
  readonly at: number;
  /** Vrai s'il roule vers le départ. */
  readonly back?: boolean;
}

export interface CityState {
  /** Heure du jour, 0 à 24 : elle règle la lumière. */
  hour?: number;
  mode?: string;
  focus?: string | null;
  curtain?: boolean;
  /** Hauteur, en mètres, du relief d'affluence à un arrêt. */
  flow?: ((line: string, stop: number, hour: number) => number) | null;
  follow?: string | null;
  network?: boolean;
  vehicles?: boolean;
  hidden?: readonly string[] | null;
  grey?: number;
  colors?: Readonly<Record<string, string>>;
}

export interface CityLine {
  readonly id: string;
  readonly mode: string;
  readonly len: number;
  /** Tracé, puis distance de chaque arrêt. */
  readonly P: readonly (readonly [number, number, number])[];
  readonly s: readonly number[];
  at(distance: number, into?: object): { x: number; y: number };
}

export interface City {
  readonly supported: boolean;
  readonly ready: boolean;
  readonly progress: number;
  paused: boolean;
  readonly canvas: HTMLCanvasElement;
  readonly metersPerPixel: number;
  readonly lines: Readonly<Record<string, CityLine>>;
  onProgress?: (progress: number) => void;
  onFailure?: (slow?: boolean) => void;
  onFrame?: () => void;
  onClick?: (x: number, y: number) => void;
  onHover?: () => void;
  /** Position du pointeur dans le cadre, puis dans la page ; absente hors du cadre. */
  readonly pointer?: readonly [number, number, number, number] | null;
  onMove?: () => void;
  load(): Promise<boolean>;
  mount(host: HTMLElement | null, options?: FrameOptions): void;
  fly(view: CameraView, options?: { instant?: boolean; force?: boolean; duration?: number; hop?: number }): void;
  fit(points: readonly (readonly number[])[], options?: { az?: number; el?: number; maxTilt?: number; margin?: number; extra?: number; min?: number }): CameraView;
  update(state: CityState): void;
  setFleet(fleet: readonly FleetVehicle[]): void;
  zoom(factor: number): void;
  rotate(azimuth: number, elevation?: number): void;
  isFree(): boolean;
  hit(x: number, y: number): string | null;
  locate(id: string): { x: number; y: number; az: number } | null;
  /** Position à l'écran dans le cadre ; le troisième terme est faux derrière la caméra. */
  project(x: number, y: number, height?: number): readonly [number, number, boolean];
  frame(): { w: number; h: number } | null;
  settle(): void;
  step(seconds: number, frames?: number): void;
  giveUp(): void;
}

export function createCity(): City;
export function toMeters(longitude: number, latitude: number): [number, number];
