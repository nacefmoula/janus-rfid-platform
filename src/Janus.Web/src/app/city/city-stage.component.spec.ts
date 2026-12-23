import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FakeCity } from '../../testing/fake-city';
import { CityScene, CityStageComponent, park } from './city-stage.component';
import { CityAvailability, CityService } from './city.service';
import { CityLabel } from './labels';

const label = (key: string, x: number, more: Partial<CityLabel> = {}): CityLabel => ({
  key,
  text: key,
  kind: 'stop',
  anchors: [[x, 0]],
  priority: 1,
  ...more,
});

describe('Fenêtre sur la ville', () => {
  let city: FakeCity;
  let fixture: ComponentFixture<CityStageComponent>;
  const availability = signal<CityAvailability>('ready');
  const root = () => fixture.nativeElement as HTMLElement;
  const button = (name: string) => root().querySelector<HTMLButtonElement>(`[aria-label="${name}"]`)!;
  const settle = async () => {
    for (let tick = 0; tick < 3; tick++) {
      fixture.detectChanges();
      await new Promise(resolve => setTimeout(resolve));
    }
    fixture.detectChanges();
  };
  const scene = (change: Partial<CityScene> = {}): CityScene => ({
    key: 'réseau',
    state: { hour: 9 },
    camera: () => ({ x: 1, y: 2, d: 3000 }),
    ...change,
  });
  const open = async (inputs: Record<string, unknown> = {}) => {
    fixture = TestBed.createComponent(CityStageComponent);
    Object.assign(root().style, { position: 'fixed', left: '0', top: '0', width: '800px', height: '600px', display: 'block' });
    fixture.componentRef.setInput('scene', scene());
    fixture.componentRef.setInput('description', 'Le réseau');
    for (const [name, value] of Object.entries(inputs)) fixture.componentRef.setInput(name, value);
    await settle();
  };

  beforeEach(() => {
    city = new FakeCity();
    availability.set('ready');
    TestBed.configureTestingModule({
      providers: [
        {
          provide: CityService,
          useValue: {
            availability,
            progress: signal(0.42),
            tooSlow: signal(false),
            open: () => Promise.resolve(availability() === 'ready' ? city : null),
            toMeters: () => [70, 80],
          },
        },
      ],
    });
  });

  it("devrait ranger les véhicules d'un même arrêt l'un derrière l'autre, et oublier une place inconnue", () => {
    const at = (line: string, stop: number, id: string) => ({ id, line, stop });
    const [first, second, last, lastBehind, ...others] = park(city, [
      at('4', 1, 'a'),
      at('4', 1, 'b'),
      at('4', 3, 'c'),
      at('4', 3, 'd'),
      at('4', 9, 'e'),
      at('99', 0, 'f'),
      at('4', -1, 'g'),
    ]);
    expect([first.at, second.at]).toEqual([700, 755]);
    expect([last.at, lastBehind.at]).toEqual([2100, 2045]);
    expect(others).toEqual([]);
  });

  it('devrait montrer la scène demandée et ne bouger la caméra que si la scène change', async () => {
    await open();
    expect(city.host).toBe(root().querySelector('.stage'));
    expect(root().querySelector('.stage')!.getAttribute('aria-label')).toBe('Le réseau');
    expect(city.flights.length).toBe(1);
    fixture.componentRef.setInput('scene', scene({ state: { hour: 10 }, fleet: [{ id: 'M4-01', line: '4', stop: 1 }] }));
    await settle();
    expect(city.state.hour).toBe(10);
    expect(city.fleet.map(vehicle => vehicle.id)).toEqual(['M4-01']);
    expect(city.flights.length).toBe(1);
    fixture.componentRef.setInput('scene', scene({ key: 'ligne 4' }));
    await settle();
    expect(city.flights.length).toBe(2);
    fixture.destroy();
    expect(city.host).toBeNull();
    expect(city.onFrame).toBeUndefined();
  });

  it("devrait poser les étiquettes sans qu'elles se couvrent, et annoncer celle qu'on choisit", async () => {
    const picked: string[] = [];
    await open({
      scene: scene({
        labels: () => [
          label('Barcelone', 0, { priority: 5 }),
          label('Bardo', 20),
          label('Ligne 4', 1200, { kind: 'line', line: '4', color: '#0f7b3c', action: true }),
        ],
      }),
    });
    fixture.componentInstance.pick.subscribe(item => picked.push(item.key));
    city.onFrame!();
    const visible = Array.from(root().querySelectorAll<HTMLElement>('[data-key]')).filter(element => element.style.visibility === 'visible');
    expect(visible.map(element => element.dataset['key'])).toEqual(['Barcelone', 'Ligne 4']);
    expect(visible[0].style.transform).toContain('translate(');
    root().querySelector<HTMLButtonElement>('button.label')!.click();
    expect(picked).toEqual(['Ligne 4']);
    city.frame = () => null as never;
    expect(() => city.onFrame!()).not.toThrow();
  });

  it("devrait dire quel véhicule est choisi et montrer qu'il se choisit", async () => {
    const vehicles: string[] = [];
    await open({ free: true, scene: scene({ fleet: [{ id: 'M4-01', line: '4', stop: 1 }] }) });
    fixture.componentInstance.vehicle.subscribe(id => vehicles.push(id));
    city.onClick!(-1, 0);
    city.onClick!(10, 10);
    expect(vehicles).toEqual(['M4-01']);
    const stage = root().querySelector<HTMLElement>('.stage')!;
    city.pointer = [10, 10, 10, 10];
    city.onHover!();
    expect(stage.style.cursor).toBe('pointer');
    city.pointer = null;
    city.onHover!();
    expect(stage.style.cursor).toBe('grab');
  });

  it("devrait approcher, tourner, revenir à l'ensemble et aller à un lieu avec des boutons", async () => {
    await open({ free: true });
    for (const name of ['Approcher', 'Éloigner', 'Tourner la vue', "Revoir l'ensemble", 'Aller à un lieu']) button(name).click();
    fixture.detectChanges();
    expect(city.gestures).toEqual(['zoom 0.62', 'zoom 1.6', 'rotate 0.6']);
    expect(city.flights.length).toBe(2);
    root().querySelector<HTMLButtonElement>('.places button')!.click();
    fixture.detectChanges();
    expect(city.flights.at(-1)).toEqual(jasmine.objectContaining({ x: 70, y: 80 }));
    expect(root().querySelector('.places')).toBeNull();
  });

  it('devrait garder libre la place des panneaux posés dessus', async () => {
    const mounts: unknown[] = [];
    const mount = city.mount;
    city.mount = ((host: HTMLElement | null, options: unknown) => (mounts.push(options), mount(host))) as typeof city.mount;
    const panels = (['left', 'right', 'top', 'bottom', 'left'] as const).map((edge, index) => {
      const panel = document.createElement('div');
      panel.dataset['edge'] = edge;
      const place = {
        left: 'left:0;top:0;width:200px;height:600px',
        right: 'left:700px;top:0;width:100px;height:600px',
        top: 'left:0;top:0;width:800px;height:50px',
        bottom: 'left:0;top:560px;width:800px;height:40px',
      }[edge];
      panel.style.cssText = `position:fixed;${index === 4 ? 'left:2000px;top:0;width:900px;height:9px' : place}`;
      document.body.append(panel);
      return panel;
    });
    await open();
    panels.forEach(panel => panel.remove());
    expect(mounts.at(-1)).toEqual({ pad: { l: 200, r: 100, t: 50, b: 40 } });
  });

  it("devrait montrer une image quand l'appareil n'a pas de 3D, et l'attente pendant le chargement", async () => {
    availability.set('still');
    await open({ free: true });
    expect(root().querySelector('img')!.getAttribute('src')).toBe('/img/city-day.jpg');
    expect(root().querySelector('.tools')).toBeNull();
    availability.set('loading');
    fixture.detectChanges();
    expect(root().querySelector('.arriving')!.textContent).toContain('La ville arrive');
    expect(root().querySelector<HTMLElement>('.arriving u')!.style.width).toBe('42%');
  });

  it('devrait toujours citer les sources des données', async () => {
    await open();
    const credit = root().querySelector<HTMLButtonElement>('.credit button')!;
    expect(credit.textContent).toContain('OpenStreetMap');
    credit.click();
    fixture.detectChanges();
    expect(root().querySelector('.credit p')!.textContent).toContain('Copernicus');
  });
});
