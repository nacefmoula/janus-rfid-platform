import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, effect, inject, input, signal } from '@angular/core';
import type { CardFace, ReaderScene } from './engine/objects.js';
import { ObjectsService } from './objects.service';

/** Le lecteur du guichet en trois dimensions : la carte du client se pose dessus, son anneau dit si elle est acceptée. */
@Component({
  selector: 'app-reader-stage',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: ``,
  styles: `
    :host { display: block; position: relative; border-radius: var(--radius-panel); overflow: hidden; background: linear-gradient(#f4f6f9, #cfd6e0); }
    :host ::ng-deep canvas { position: absolute; inset: 0; width: 100% !important; height: 100% !important; touch-action: pan-y; }
  `,
  host: { role: 'img', '[attr.aria-label]': "card() ? 'Carte posée sur le lecteur' : 'Lecteur de cartes, sans carte'", '[hidden]': 'objects.still()' }
})
export class ReaderStageComponent {
  readonly card = input<CardFace | null>(null);
  readonly refused = input(false);
  readonly objects = inject(ObjectsService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly scene = signal<ReaderScene | null>(null);

  constructor() {
    let alive = true;
    afterNextRender(async () => {
      const objects = await this.objects.open();
      if (alive && objects) this.scene.set(objects.mount(this.host, 'reader'));
    });
    effect(() => this.scene()?.showCard(this.card(), this.refused()));
    inject(DestroyRef).onDestroy(async () => {
      alive = false;
      if (this.scene()) (await this.objects.open())?.release(this.host);
    });
  }
}
