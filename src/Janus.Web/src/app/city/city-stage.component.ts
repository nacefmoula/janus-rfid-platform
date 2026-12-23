import {
  ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, booleanAttribute, computed, effect, inject, input, output, signal, viewChild
} from '@angular/core';
import { LineBadgeComponent } from '../shared/components/line-badge/line-badge.component';
import { IconComponent } from '../shared/components/icon/icon.component';
import { CityService } from './city.service';
import { CameraView, City, CityState, FleetVehicle, FrameOptions } from './engine/city.js';
import { Box, CityLabel, LabelState, placeLabels } from './labels';
import { DESTINATIONS } from './places';

/** Véhicule arrêté : la ville ne sait que l'arrêt de son dernier passage. */
export interface ParkedVehicle {
  readonly id: string;
  readonly line: string;
  /** Rang de l'arrêt dans la ligne, à partir de 0. */
  readonly stop: number;
}

/** Ce qu'un écran demande à la ville. */
export interface CityScene {
  /** La caméra ne repart que si cette clé change : le geste de la personne n'est jamais annulé par une donnée reçue. */
  readonly key: string;
  readonly state: CityState;
  readonly camera: (city: City) => CameraView;
  readonly labels?: (city: City) => readonly CityLabel[];
  readonly fleet?: readonly ParkedVehicle[];
}

const DEFAULT_STATE: CityState = { mode: '', focus: null, curtain: false, flow: null, follow: null, network: true, vehicles: true, hidden: null, grey: 0 };

/** Longueur laissée entre deux véhicules au même arrêt, en mètres. */
const BERTH = 55;

/** Pose chaque véhicule à son arrêt ; plusieurs au même endroit se rangent l'un derrière l'autre. */
export function park(city: Pick<City, 'lines'>, vehicles: readonly ParkedVehicle[]): FleetVehicle[] {
  const taken = new Map<string, number>();
  const parked: FleetVehicle[] = [];
  for (const { id, line, stop } of vehicles) {
    const path = city.lines[line];
    if (!path || stop < 0 || stop >= path.s.length) continue;
    const key = `${line}/${stop}`;
    const rank = taken.get(key) ?? 0;
    taken.set(key, rank + 1);
    const side = stop === path.s.length - 1 ? -1 : 1;
    parked.push({ id, line, at: Math.min(path.len, Math.max(0, path.s[stop] + side * rank * BERTH)) });
  }
  return parked;
}

/**
 * Fenêtre sur la ville. La scène 3D vit derrière la page ; ce cadre transparent dit où la montrer. Les noms sont des
 * étiquettes sur fond plein, placées ici sans jamais se couvrir. Sans 3D, une image fixe prend la place.
 */
@Component({
  selector: 'app-city-stage',
  imports: [IconComponent, LineBadgeComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './city-stage.component.html',
  styleUrl: './city-stage.component.css',
  host: { '[class.still]': "city.availability() === 'still'" }
})
export class CityStageComponent {
  readonly city = inject(CityService);
  readonly scene = input.required<CityScene>();
  /** Ce que montre la vue, pour qui ne la voit pas. */
  readonly description = input.required<string>();
  /** Autorise les gestes (déplacer, tourner, approcher) et montre leurs boutons. */
  readonly free = input(false, { transform: booleanAttribute });
  readonly frame = input<FrameOptions>({});
  readonly stillImage = input('/img/city-day.jpg');
  /** Étiquette choisie. */
  readonly pick = output<CityLabel>();
  /** Véhicule choisi. */
  readonly vehicle = output<string>();

  readonly destinations = DESTINATIONS;
  readonly placesOpen = signal(false);
  readonly creditsOpen = signal(false);
  readonly percent = computed(() => Math.round(this.city.progress() * 100));
  readonly labels = signal<readonly CityLabel[]>([]);

  private readonly host = viewChild.required<ElementRef<HTMLElement>>('stage');
  private readonly layer = viewChild.required<ElementRef<HTMLElement>>('layer');
  private readonly engine = signal<City | null>(null);
  private states: LabelState[] = [];
  private elements = new Map<string, HTMLElement>();
  private islands: Box[] = [];
  private measuredAt = 0;
  private key = '';

  constructor() {
    const destroyRef = inject(DestroyRef);
    let alive = true;
    afterNextRender(async () => {
      const city = await this.city.open();
      if (alive && city) this.attach(city);
    });
    effect(() => {
      const city = this.engine();
      if (city) this.show(city, this.scene());
    });
    destroyRef.onDestroy(() => {
      alive = false;
      const city = this.engine();
      if (!city) return;
      city.onFrame = city.onClick = city.onHover = city.onMove = undefined;
      city.mount(null);
    });
  }

  zoom(factor: number): void {
    this.engine()?.zoom(factor);
  }

  rotate(angle: number): void {
    this.engine()?.rotate(angle);
  }

  reframe(): void {
    const city = this.engine();
    if (city) city.fly(this.scene().camera(city), { force: true });
  }

  goTo(place: (typeof DESTINATIONS)[number]): void {
    const [x, y] = this.city.toMeters(place.lon, place.lat);
    this.engine()?.fly({ x, y, d: place.d, az: place.az, el: place.el }, { force: true });
    this.placesOpen.set(false);
  }

  private attach(city: City): void {
    const host = this.host().nativeElement;
    city.onFrame = () => this.arrange(city);
    city.onClick = (x, y) => {
      const id = city.hit(x, y);
      if (id) this.vehicle.emit(id);
    };
    city.onHover = () => {
      const [x, y] = city.pointer ?? [-1, -1];
      host.style.cursor = this.free() ? (city.pointer && city.hit(x, y) ? 'pointer' : 'grab') : '';
    };
    this.measureIslands();
    city.mount(host, this.options());
    this.engine.set(city);
  }

  private show(city: City, scene: CityScene): void {
    city.update({ ...DEFAULT_STATE, ...scene.state });
    city.setFleet(park(city, scene.fleet ?? []));
    if (scene.key !== this.key) {
      this.measureIslands();
      city.mount(this.host().nativeElement, this.options());
      city.fly(scene.camera(city), { force: true, instant: this.key === '' });
      this.key = scene.key;
    }
    this.labels.set(scene.labels?.(city) ?? []);
  }

  /** Les panneaux posés sur la ville réduisent le cadre utile : la vue se centre dans ce qui reste visible. */
  private options(): FrameOptions {
    const stage = this.host().nativeElement.getBoundingClientRect();
    const pad = { l: 0, t: 0, r: 0, b: 0 };
    document.querySelectorAll<HTMLElement>('[data-edge]').forEach(panel => {
      const box = panel.getBoundingClientRect();
      const outside = box.right <= stage.left || box.left >= stage.right || box.bottom <= stage.top || box.top >= stage.bottom;
      if (!box.width || outside) return;
      if (panel.dataset['edge'] === 'left') pad.l = Math.max(pad.l, box.right - stage.left);
      if (panel.dataset['edge'] === 'right') pad.r = Math.max(pad.r, stage.right - box.left);
      if (panel.dataset['edge'] === 'top') pad.t = Math.max(pad.t, box.bottom - stage.top);
      if (panel.dataset['edge'] === 'bottom') pad.b = Math.max(pad.b, stage.bottom - box.top);
    });
    return { pad, ...this.frame() };
  }

  private measureIslands(): void {
    const stage = this.host().nativeElement.getBoundingClientRect();
    this.islands = [...document.querySelectorAll('[data-island]')]
      .map(island => island.getBoundingClientRect())
      .filter(box => box.width > 0)
      .map(box => ({
        left: box.left - stage.left - 4,
        top: box.top - stage.top - 4,
        right: box.right - stage.left + 4,
        bottom: box.bottom - stage.top + 4
      }));
    this.measuredAt = performance.now();
  }

  private arrange(city: City): void {
    const view = city.frame();
    if (!view) return;
    if (performance.now() - this.measuredAt > 400) this.measureIslands();
    this.syncStates();
    placeLabels(
      this.states,
      { width: view.w, height: view.h, scale: city.metersPerPixel, project: (point, height) => city.project(point[0], point[1], height) },
      this.islands
    );
    for (const state of this.states) {
      const element = this.elements.get(state.label.key)!;
      element.style.visibility = state.shown ? 'visible' : 'hidden';
      if (state.shown) element.style.transform = `translate(${state.x.toFixed(1)}px, ${state.y.toFixed(1)}px)`;
    }
  }

  /** Relie chaque étiquette demandée à son élément, mesuré une fois. */
  private syncStates(): void {
    const labels = this.labels();
    if (this.states.length === labels.length && this.states.every((state, index) => state.label === labels[index])) return;
    this.elements = new Map([...this.layer().nativeElement.querySelectorAll<HTMLElement>('[data-key]')].map(e => [e.dataset['key']!, e]));
    const known = new Map(this.states.map(state => [state.label.key, state]));
    this.states = labels
      .filter(label => this.elements.has(label.key))
      .map(label => {
        const element = this.elements.get(label.key)!;
        const old = known.get(label.key);
        return { shown: false, anchor: 0, x: 0, y: 0, ...old, label, width: element.offsetWidth, height: element.offsetHeight };
      });
  }
}
