import { City, createCity, toMeters } from './city.js';

const LOAD_LIMIT = 60_000;

/** Le vrai moteur, avec la vraie ville, dessiné par le processeur : une seule image par vérification. */
describe('Moteur de la ville', () => {
  let city: City;
  let host: HTMLElement;
  const progress: number[] = [];

  const colors = (): number => {
    const { width, height } = city.canvas;
    const copy = document.createElement('canvas');
    copy.width = 64;
    copy.height = 48;
    const pen = copy.getContext('2d')!;
    city.step(0.05);
    pen.drawImage(city.canvas, 0, 0, width, height, 0, 0, 64, 48);
    const pixels = new Uint32Array(pen.getImageData(0, 0, 64, 48).data.buffer);
    return new Set(pixels).size;
  };

  beforeAll(async () => {
    host = document.createElement('div');
    host.dataset['free'] = '';
    host.style.cssText = 'position:fixed;left:0;top:0;width:480px;height:320px';
    document.body.append(host);
    city = createCity();
    Object.assign(city.canvas.style, { position: 'fixed', left: '0', top: '0', pointerEvents: 'none' });
    document.body.prepend(city.canvas);
    city.onProgress = value => progress.push(value);
    city.paused = true;
    await city.load();
  }, LOAD_LIMIT);

  beforeEach(() => {
    city.mount(host, { pad: { l: 80 } });
    city.fly({ x: 0, y: 0, d: 3000, az: 0.3, el: 0.8 }, { instant: true, force: true });
    city.settle();
    city.step(0.05);
  });

  afterAll(() => {
    city.canvas.remove();
    host.remove();
  });

  it('devrait charger la ville une seule fois, en disant où elle en est', async () => {
    expect(city.supported).toBeTrue();
    expect(city.ready).toBeTrue();
    expect(progress.at(-1)).toBe(1);
    expect(progress).toEqual([...progress].sort((a, b) => a - b));
    expect(await city.load()).toBeTrue();
  });

  it("devrait placer l'origine au centre de Tunis et le nord vers le haut", () => {
    expect(toMeters(10.2, 36.8).map(Math.round)).toEqual([0, 0]);
    const [east, north] = toMeters(10.21, 36.81);
    expect(east).toBeGreaterThan(800);
    expect(north).toBeGreaterThan(1000);
  });

  it('devrait connaître chaque ligne du Grand Tunis et la position de ses arrêts', () => {
    expect(Object.keys(city.lines)).toContain('TGM');
    for (const line of Object.values(city.lines)) {
      expect(line.s.length).withContext(line.id).toBeGreaterThan(1);
      expect(line.s[0]).withContext(line.id).toBeGreaterThanOrEqual(0);
      expect(line.s.at(-1)!)
        .withContext(line.id)
        .toBeLessThanOrEqual(line.len + 1);
      expect([...line.s].sort((a, b) => a - b))
        .withContext(line.id)
        .toEqual([...line.s]);
    }
  });

  it('devrait dessiner la ville de jour et de nuit', () => {
    city.update({ hour: 11 });
    const day = colors();
    expect(day).toBeGreaterThan(40);
    city.update({ hour: 22 });
    expect(colors()).toBeGreaterThan(40);
  });

  it('devrait cadrer une ligne entière dans la partie libre du cadre', () => {
    const tgm = city.lines['TGM'];
    const points = tgm.s.map(at => tgm.at(at)).map(({ x, y }) => [x, y]);
    city.fly(city.fit(points, { el: 0.9 }), { instant: true, force: true });
    city.settle();
    city.step(0.05);
    const { w, h } = city.frame()!;
    for (const [x, y] of points) {
      const [left, top, inFront] = city.project(x, y);
      expect(inFront).toBeTrue();
      expect(left).toBeGreaterThan(0);
      expect(left).toBeLessThan(w);
      expect(top).toBeGreaterThan(0);
      expect(top).toBeLessThan(h);
    }
  });

  it('devrait poser les véhicules sur leur ligne, les retrouver, et cacher une ligne', () => {
    const tgm = city.lines['TGM'];
    city.setFleet([
      { id: 'TGM-01', line: 'TGM', at: tgm.s[2] },
      { id: 'BUS-01', line: '20B', at: 0, back: true },
      { id: 'M4-01', line: '4', at: 900 },
    ]);
    city.update({ hour: 10, focus: null, network: true, vehicles: true, hidden: null });
    city.step(0.05, 2);
    const seen = city.locate('TGM-01')!;
    const stop = tgm.at(tgm.s[2]);
    expect(Math.hypot(seen.x - stop.x, seen.y - stop.y)).toBeLessThan(400);
    expect(city.locate('INCONNU')).toBeNull();
    expect(city.hit(-500, -500)).toBeNull();

    city.update({ hidden: ['TGM'], focus: '4', curtain: true, flow: (_, stop) => 200 + stop * 10, grey: 1, colors: { '4': '#0f7b3c' } });
    expect(() => city.step(0.05, 2)).not.toThrow();
    city.update({ hidden: null, focus: null, curtain: false, flow: null, grey: 0, follow: 'M4-01' });
    expect(() => city.step(0.05, 2)).not.toThrow();
    city.update({ follow: null, mode: 'bus' });
    expect(() => city.step(0.05)).not.toThrow();
    city.update({ mode: '' });
  });

  it('devrait suivre les gestes de la personne et dire où elle a cliqué', () => {
    const clicks: number[][] = [];
    let moves = 0;
    city.onClick = (x, y) => clicks.push([x, y]);
    city.onMove = () => moves++;
    host.setPointerCapture = () => undefined;
    const point = (type: string, clientX: number, clientY: number, more: PointerEventInit = {}) =>
      host.dispatchEvent(new PointerEvent(type, { clientX, clientY, pointerId: 1, bubbles: true, ...more }));

    point('pointerdown', 100, 100);
    point('pointerup', 101, 100);
    expect(clicks).toEqual([[101, 100]]);

    point('pointermove', 90, 90);
    expect(city.pointer?.slice(0, 2)).toEqual([90, 90]);
    point('pointerdown', 100, 100);
    point('pointermove', 160, 140);
    point('pointerup', 160, 140);
    point('pointerdown', 100, 100, { shiftKey: true });
    point('pointermove', 160, 140);
    point('pointercancel', 160, 140);
    const wheel = new WheelEvent('wheel', { deltaY: 120, bubbles: true, cancelable: true });
    host.dispatchEvent(wheel);
    expect(wheel.defaultPrevented).toBeTrue();
    point('pointerleave', 0, 0);
    expect(city.pointer).toBeNull();
    expect(moves).toBe(3);
    expect(clicks.length).toBe(1);
    expect(city.isFree()).toBeTrue();

    const before = city.metersPerPixel;
    city.zoom(0.5);
    city.rotate(0.4);
    city.settle();
    city.step(0.05);
    expect(city.metersPerPixel).toBeLessThan(before);
  });

  it("devrait s'effacer quand aucun écran ne la montre", () => {
    city.mount(null);
    expect(city.canvas.style.visibility).toBe('hidden');
    expect(city.frame()).toBeNull();
    expect(() => city.step(0.05)).not.toThrow();
  });

  it("devrait abandonner la 3D une seule fois si l'appareil ne suit pas", () => {
    const slowCity = createCity();
    document.body.append(slowCity.canvas);
    const failures: (boolean | undefined)[] = [];
    slowCity.onFailure = slow => failures.push(slow);
    slowCity.giveUp();
    slowCity.giveUp();
    expect(failures).toEqual([true]);
    expect(slowCity.supported).toBeFalse();
    expect(slowCity.canvas.isConnected).toBeFalse();
  });

  it('devrait dire quand la ville ne se charge pas', async () => {
    const lost = createCity();
    spyOn(window, 'fetch').and.resolveTo(new Response('', { status: 404 }));
    spyOn(console, 'warn');
    const failure = jasmine.createSpy();
    lost.onFailure = failure;
    expect(await lost.load()).toBeFalse();
    expect(failure).toHaveBeenCalledOnceWith();
    expect(lost.supported).toBeFalse();
  });
});
