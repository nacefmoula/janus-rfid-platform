import { TestBed } from '@angular/core/testing';
import { FakeCity } from '../../testing/fake-city';
import { ObjectsService } from '../objects/objects.service';
import { CityService } from './city.service';

type Engine = Awaited<ReturnType<CityService['importEngine']>>;

class TestCityService extends CityService {
  engineReading: () => Promise<Partial<Engine>> = () => Promise.reject(new Error('sans réseau'));
  protected override importEngine(): Promise<Engine> {
    return this.engineReading() as Promise<Engine>;
  }
}

describe('Ouverture de la 3D', () => {
  let service: TestCityService;
  let city: FakeCity;

  beforeEach(() => {
    service = TestBed.configureTestingModule({ providers: [TestCityService] }).inject(TestCityService);
    city = new FakeCity();
    service.engineReading = () => Promise.resolve({ createCity: () => city, toMeters: (x, y) => [x * 2, y * 2] });
  });
  afterEach(() => city.canvas.remove());

  it("devrait n'ouvrir qu'une ville, derrière la page, pour tous les écrans", async () => {
    expect(service.availability()).toBe('idle');
    const [first, second] = await Promise.all([service.open(), service.open()]);
    expect(first).toBe(city);
    expect(second).toBe(city);
    expect(service.availability()).toBe('ready');
    expect(document.body.firstChild).toBe(city.canvas);
    expect(city.canvas.style.zIndex).toBe('0');
    expect(service.toMeters(1, 2)).toEqual([2, 4]);
  });

  it('devrait passer aux images fixes sans 3D, sans réseau ou si la ville ne se charge pas', async () => {
    Object.assign(city, { supported: false });
    expect(await service.open()).toBeNull();
    expect(service.availability()).toBe('still');

    const offline = TestBed.runInInjectionContext(() => new TestCityService());
    expect(await offline.open()).toBeNull();
    expect(offline.availability()).toBe('still');

    const broken = TestBed.runInInjectionContext(() => new TestCityService());
    const unread = new FakeCity();
    unread.load = () => Promise.resolve(false);
    broken.engineReading = () => Promise.resolve({ createCity: () => unread });
    expect(await broken.open()).toBeNull();
    expect(unread.canvas.isConnected).toBeFalse();
  });

  it('devrait suivre le chargement, et le dire quand un appareil lent abandonne plus tard', async () => {
    await service.open();
    const { onProgress, onFailure } = city as unknown as { onProgress(value: number): void; onFailure(slow: boolean): void };
    onProgress(0.4);
    expect(service.progress()).toBe(0.4);
    onFailure(true);
    expect(service.tooSlow()).toBeTrue();
    expect(service.availability()).toBe('still');
    expect(city.canvas.isConnected).toBeFalse();
  });

  it("devrait garder les textes quand les objets n'ont pas de 3D", async () => {
    class Flat extends ObjectsService {
      protected override importEngine() {
        return Promise.resolve({ createObjects: () => ({ supported: false as const }) });
      }
    }
    class Unread extends ObjectsService {
      protected override importEngine() {
        return Promise.reject(new Error('sans réseau'));
      }
    }
    for (const objects of TestBed.runInInjectionContext(() => [new Flat(), new Unread()])) {
      expect(objects.still()).toBeFalse();
      expect(await objects.open()).toBeNull();
      expect(objects.still()).toBeTrue();
    }
  });
});
