import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, computed, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { CrowdLayout, CrowdView, Zone, byAnswer, byHour, byLine, byProduct } from './crowd-layout';
import { CrowdPoint } from './ridership.model';

interface Dot {
  x: number;
  y: number;
  alpha: number;
  fromX: number;
  fromY: number;
  fromAlpha: number;
  toX: number;
  toY: number;
  toAlpha: number;
}

export interface CrowdCaption {
  readonly title: string;
  readonly count: string;
}

const MOVE_MS = 900;
const FADED = 0.16;
const REFUSED = '#d92b2b';
const PLAIN = '#b9c1cc';

const ease = (t: number): number => (t < 0.5 ? 4 * t * t * t : 1 - (-2 * t + 2) ** 3 / 2);

/** La foule : un point vaut toujours le même nombre de passages, et les mêmes points se rangent autrement selon la question. */
@Component({
  selector: 'app-crowd',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <canvas
      #canvas
      role="img"
      [attr.aria-label]="description()"
      (pointermove)="move($event)"
      (pointerdown)="press($event)"
      (pointerup)="release($event)"
      (pointerleave)="hovered.set(null)"
    ></canvas>
    @for (caption of captions(); track caption.key) {
      <span class="caption" [class.left]="caption.align === 'left'" [class.row]="view() === 'lines'" [style.left.px]="caption.x" [style.top.px]="caption.y">
        <b>{{ caption.title }}</b>
        @if (caption.count) {
          <small>{{ caption.count }}</small>
        }
      </span>
    }
    @if (hovered(); as zone) {
      <span class="tip" [style.left.px]="pointer().x" [style.top.px]="pointer().y">{{ describe()(zone.key).title }}, {{ describe()(zone.key).count }}</span>
    }
  `,
  styleUrl: './crowd.component.css'
})
export class CrowdComponent {
  readonly points = input.required<readonly CrowdPoint[]>();
  readonly view = input.required<CrowdView>();
  /** Vrai pour un point qui répond à tous les filtres ; les autres restent en retrait. */
  readonly lit = input.required<(point: CrowdPoint) => boolean>();
  readonly colorOf = input.required<(line: string) => string>();
  readonly hours = input.required<readonly number[]>();
  /** Points de la période comparée, par heure. */
  readonly reference = input<ReadonlyMap<number, number>>(new Map());
  readonly describe = input.required<(key: string) => CrowdCaption>();
  readonly description = input.required<string>();
  /** Groupe choisi ; pour les heures, un glissement choisit de la première à la dernière. */
  readonly choose = output<readonly [string, string]>();

  readonly hovered = signal<Zone | null>(null);
  readonly pointer = signal({ x: 0, y: 0 });
  private readonly size = signal({ width: 0, height: 0 });
  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');
  private readonly calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
  private dots = new Map<CrowdPoint, Dot>();
  private frame = 0;
  private startedAt = 0;
  private pressed: string | null = null;

  readonly layout = computed<CrowdLayout | null>(() => {
    const size = this.size();
    const points = this.points();
    if (!size.width || !size.height) return null;
    switch (this.view()) {
      case 'hours':
        return byHour(points, this.hours(), this.reference(), size);
      case 'lines':
        return byLine(points, size);
      case 'products':
        return byProduct(points, size);
      case 'answers':
        return byAnswer(points, size);
    }
  });
  readonly captions = computed(() => (this.layout()?.captions ?? []).map(caption => ({ ...caption, ...this.describe()(caption.key), ...(this.view() === 'hours' ? { count: '' } : {}) })));

  constructor() {
    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const observer = new ResizeObserver(() => this.size.set({ width: host.clientWidth, height: host.clientHeight }));
    afterNextRender(() => observer.observe(host));
    inject(DestroyRef).onDestroy(() => {
      observer.disconnect();
      cancelAnimationFrame(this.frame);
    });
    effect(() => {
      const layout = this.layout();
      if (layout) this.start(layout, this.lit());
    });
  }

  move(event: PointerEvent): void {
    const zone = this.zoneAt(event);
    this.pointer.set({ x: event.offsetX, y: event.offsetY });
    this.hovered.set(zone);
    this.canvas().nativeElement.style.cursor = zone ? 'pointer' : '';
  }

  press(event: PointerEvent): void {
    this.pressed = this.zoneAt(event)?.key ?? null;
  }

  release(event: PointerEvent): void {
    const zone = this.zoneAt(event);
    if (zone && this.pressed) this.choose.emit(this.view() === 'hours' ? [this.pressed, zone.key] : [zone.key, zone.key]);
    this.pressed = null;
  }

  private zoneAt(event: PointerEvent): Zone | null {
    const { offsetX: x, offsetY: y } = event;
    return this.layout()?.zones.find(zone => x >= zone.left && x < zone.left + zone.width && y >= zone.top && y < zone.top + zone.height) ?? null;
  }

  private start(layout: CrowdLayout, lit: (point: CrowdPoint) => boolean): void {
    const known = this.dots;
    const spare = [...known.keys()].filter(point => !layout.places.has(point));
    const next = new Map<CrowdPoint, Dot>();
    for (const [point, place] of layout.places) {
      const old = known.get(point) ?? known.get(spare.pop()!);
      const from = old ?? { x: place.x, y: place.y - 34, alpha: 0 };
      const toAlpha = lit(point) ? 1 : FADED;
      next.set(point, { x: from.x, y: from.y, alpha: from.alpha, fromX: from.x, fromY: from.y, fromAlpha: from.alpha, toX: place.x, toY: place.y, toAlpha });
    }
    this.dots = next;
    this.startedAt = performance.now();
    cancelAnimationFrame(this.frame);
    this.draw(this.calm ? Infinity : this.startedAt);
  }

  private readonly draw = (now: number): void => {
    const layout = this.layout();
    const canvas = this.canvas().nativeElement;
    const context = canvas.getContext('2d');
    if (!layout || !context) return;
    const { width, height } = this.size();
    const ratio = Math.min(2, devicePixelRatio || 1);
    if (canvas.width !== Math.round(width * ratio) || canvas.height !== Math.round(height * ratio)) {
      canvas.width = Math.round(width * ratio);
      canvas.height = Math.round(height * ratio);
    }
    context.setTransform(ratio, 0, 0, ratio, 0, 0);
    context.clearRect(0, 0, width, height);
    context.fillStyle = '#ebeef3';
    for (const ghost of layout.ghosts) {
      context.beginPath();
      context.roundRect(ghost.left, ghost.top, ghost.width, ghost.height, [5, 5, 0, 0]);
      context.fill();
    }
    let moving = false;
    const radius = Math.max(0.8, layout.step * 0.41);
    const answers = this.view() === 'answers';
    const color = this.colorOf();
    for (const [point, dot] of this.dots) {
      const elapsed = (now - this.startedAt) / MOVE_MS - point.delay * 0.35;
      const t = Math.min(1, Math.max(0, elapsed));
      if (t < 1) moving = true;
      const k = ease(t);
      dot.x = dot.fromX + (dot.toX - dot.fromX) * k;
      dot.y = dot.fromY + (dot.toY - dot.fromY) * k;
      dot.alpha = dot.fromAlpha + (dot.toAlpha - dot.fromAlpha) * k;
      context.globalAlpha = dot.alpha;
      context.fillStyle = answers ? (point.cell.refusal ? REFUSED : PLAIN) : color(point.cell.lineCode);
      context.beginPath();
      context.arc(dot.x, dot.y, radius, 0, 6.2832);
      context.fill();
    }
    context.globalAlpha = 1;
    if (moving) this.frame = requestAnimationFrame(this.draw);
  };
}
