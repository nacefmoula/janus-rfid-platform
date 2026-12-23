import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, effect, inject, input, signal } from '@angular/core';
import type { CardFace, TerminalScene } from './engine/objects.js';
import { ObjectsService } from './objects.service';

export interface TerminalLine {
  readonly code: string;
  readonly color: string;
}

/** Une borne en trois dimensions, avec la ligne qu'elle dessert et la carte qu'on lui présente. */
@Component({
  selector: 'app-terminal-stage',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<ng-content />`,
  styles: `
    :host { display: block; position: relative; min-height: 0; border-radius: var(--radius-panel); overflow: hidden; background: linear-gradient(#f4f6f9, #cfd6e0); }
    :host ::ng-deep canvas { position: absolute; inset: 0; width: 100% !important; height: 100% !important; touch-action: pan-y; }
  `,
  host: { role: 'img', 'aria-label': 'Borne de validation' }
})
export class TerminalStageComponent {
  readonly line = input<TerminalLine>();
  readonly card = input<CardFace>();
  private readonly objects = inject(ObjectsService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly scene = signal<TerminalScene | null>(null);

  constructor() {
    let alive = true;
    afterNextRender(async () => {
      const objects = await this.objects.open();
      if (alive && objects) this.scene.set(objects.mount(this.host, 'terminal'));
    });
    effect(() => {
      const line = this.line();
      if (line) this.scene()?.setLine(line);
    });
    effect(() => {
      const card = this.card();
      if (card) this.scene()?.showCard(card);
    });
    inject(DestroyRef).onDestroy(async () => {
      alive = false;
      if (this.scene()) (await this.objects.open())?.release(this.host);
    });
  }

  /** Joue le geste, puis rend la main quand la borne affiche sa réponse. */
  async present(card: CardFace, answer: { accepted: boolean; text: string }): Promise<void> {
    await this.scene()?.present(card, answer);
  }
}
