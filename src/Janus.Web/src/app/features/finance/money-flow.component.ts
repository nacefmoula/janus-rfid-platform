import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, computed, inject, input, signal, viewChild } from '@angular/core';
import { formatDinars } from '../../core/utils/format';
import { DinarStory, readableLinks } from './month-flow';
import { FlowPlan, Ribbon, alongRibbon, drawFlow } from './money-flow';

const ease = (t: number): number => (t < 0.5 ? 2 * t * t : 1 - (-2 * t + 2) ** 2 / 2);
const between = (time: number, from: number, length: number): number => ease(Math.min(1, Math.max(0, (time - from) / length)));

/** Durées, en secondes, du voyage d'un dinar. */
const LEAVES = 0.5;
const LEAVES_AGAIN = 3;
const TRAVEL = 1.6;
const ENDS = 9;

/** L'argent du mois, dessiné à l'échelle. Une pièce peut suivre son chemin, phrase après phrase. */
@Component({
  selector: 'app-money-flow',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './money-flow.component.html',
  styleUrl: './money-flow.component.css'
})
export class MoneyFlowComponent {
  readonly plan = input.required<FlowPlan>();
  /** Phrase montrée quand rien n'est choisi. */
  readonly caption = input.required<string>();

  readonly dinars = formatDinars;
  readonly size = signal({ width: 0, height: 0 });
  readonly drawing = computed(() => drawFlow(this.plan(), this.size().width, this.size().height, formatDinars));
  readonly lines = computed(() => readableLinks(this.plan()));
  readonly pointed = signal<Ribbon | null>(null);
  readonly coin = signal<readonly [number, number] | null>(null);
  readonly spoken = signal('');
  readonly text = computed(() => this.spoken() || this.pointed()?.caption || this.caption());

  private readonly area = viewChild.required<ElementRef<HTMLElement>>('area');
  private frame = 0;

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const element = this.area().nativeElement;
      const observer = new ResizeObserver(() => this.size.set({ width: element.clientWidth, height: element.clientHeight }));
      observer.observe(element);
      destroyRef.onDestroy(() => observer.disconnect());
    });
    destroyRef.onDestroy(() => cancelAnimationFrame(this.frame));
  }

  /** Fait voyager une pièce le long de deux rubans. Sans animation, les trois phrases se lisent d'un coup. */
  follow(story: DinarStory): void {
    cancelAnimationFrame(this.frame);
    this.coin.set(null);
    const [first, second] = this.drawing().ribbons;
    const out = first?.find(ribbon => ribbon.from === story.from && ribbon.to === story.through);
    const back = second?.find(ribbon => ribbon.from === story.through && ribbon.to === story.to);
    if (!out || !back || matchMedia('(prefers-reduced-motion: reduce)').matches) {
      this.spoken.set(story.sentences.join(' '));
      return;
    }
    const start = performance.now();
    const step = (now: number): void => {
      const time = (now - start) / 1000;
      this.spoken.set(story.sentences[time < LEAVES + TRAVEL * 0.7 ? 0 : time < LEAVES_AGAIN + 0.4 ? 1 : 2]);
      this.coin.set(time < LEAVES + TRAVEL ? alongRibbon(out, between(time, LEAVES, TRAVEL)) : alongRibbon(back, between(time, LEAVES_AGAIN, TRAVEL)));
      if (time < ENDS) this.frame = requestAnimationFrame(step);
      else this.coin.set(null);
    };
    this.frame = requestAnimationFrame(step);
  }

  /** Arrête la pièce : le dessin a changé. */
  rest(): void {
    cancelAnimationFrame(this.frame);
    this.coin.set(null);
    this.spoken.set('');
  }

  point(ribbon: Ribbon | null): void {
    this.pointed.set(ribbon);
    if (!this.coin()) this.spoken.set('');
  }
}
