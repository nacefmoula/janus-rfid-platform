import { Injectable, signal } from '@angular/core';
import type { Objects } from './engine/objects.js';

/** Moteur des objets en 3D, demandé au premier écran qui en montre un. Sans 3D, l'écran garde ses textes et ses boutons. */
@Injectable({ providedIn: 'root' })
export class ObjectsService {
  readonly still = signal(false);
  private opening?: Promise<Objects | null>;

  open(): Promise<Objects | null> {
    return (this.opening ??= this.start());
  }

  protected importEngine(): Promise<typeof import('./engine/objects.js')> {
    return import('./engine/objects.js');
  }

  private async start(): Promise<Objects | null> {
    const objects = await this.importEngine().then(engine => engine.createObjects()).catch(() => null);
    if (objects?.supported) return objects;
    this.still.set(true);
    return null;
  }
}
