import { Injectable, signal } from '@angular/core';
import { CityScene } from '../city/city-stage.component';

/** Ce qu'un écran de téléphone montre de la ville. Sur un grand écran elle est à côté ; sur un téléphone, seulement si l'écran le demande. */
@Injectable({ providedIn: 'root' })
export class PocketStage {
  readonly scene = signal<CityScene | null>(null);
  readonly onPhone = signal(false);

  show(scene: CityScene | null, onPhone = false): void {
    this.scene.set(scene);
    this.onPhone.set(onPhone);
  }
}
