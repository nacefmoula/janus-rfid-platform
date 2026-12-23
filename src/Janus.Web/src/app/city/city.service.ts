import { Injectable, signal } from '@angular/core';
import type { City } from './engine/city.js';

type Engine = typeof import('./engine/city.js');

/** `still` : pas de 3D sur cet appareil, les écrans montrent une image fixe et gardent toutes leurs fonctions. */
export type CityAvailability = 'idle' | 'loading' | 'ready' | 'still';

/**
 * La ville : une seule scène 3D pour toute l'application, derrière les pages. Le moteur et les données (9 Mo) ne sont
 * demandés qu'au premier écran qui montre la ville, jamais à la connexion.
 */
@Injectable({ providedIn: 'root' })
export class CityService {
  readonly availability = signal<CityAvailability>('idle');
  readonly progress = signal(0);
  /** L'appareil était trop lent : la 3D s'est arrêtée d'elle-même. */
  readonly tooSlow = signal(false);

  private engine?: Engine;
  private city?: City;
  private opening?: Promise<City | null>;

  open(): Promise<City | null> {
    return (this.opening ??= this.start());
  }

  toMeters(longitude: number, latitude: number): [number, number] {
    return this.engine!.toMeters(longitude, latitude);
  }

  protected importEngine(): Promise<Engine> {
    return import('./engine/city.js');
  }

  private async start(): Promise<City | null> {
    this.availability.set('loading');
    try {
      this.engine = await this.importEngine();
      const city = this.engine.createCity();
      if (!city.supported) return this.fallBack();
      city.onProgress = progress => this.progress.set(progress);
      city.onFailure = slow => {
        this.tooSlow.set(!!slow);
        this.fallBack();
      };
      Object.assign(city.canvas.style, { position: 'fixed', left: '0', top: '0', zIndex: '0', visibility: 'hidden' });
      document.body.prepend(city.canvas);
      this.city = city;
      if (!(await city.load())) return this.fallBack();
      this.availability.set('ready');
      return city;
    } catch {
      return this.fallBack();
    }
  }

  private fallBack(): null {
    this.city?.canvas.remove();
    this.availability.set('still');
    return null;
  }
}
