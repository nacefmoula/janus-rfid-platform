import { ChangeDetectionStrategy, Component, booleanAttribute, input, model } from '@angular/core';
import { COINS, NOTES } from '../../../core/models/till.model';
import { formatMoney } from '../../../core/utils/format';
import { IconComponent } from '../icon/icon.component';

/** Nombre de billets ou de pièces pour chaque valeur, en millimes. */
export type Pieces = Readonly<Record<number, number>>;

/** Un tiroir ne contient jamais autant de billets ou de pièces d'une même valeur. */
const MAX_PIECES = 9999;

/** Teintes des billets et des pièces, pour les reconnaître d'un coup d'œil. La valeur est toujours écrite. */
const TINTS: Readonly<Record<number, string>> = { 50_000: '#50719c', 20_000: '#a34b45', 10_000: '#44699a', 5_000: '#457d58', 2_000: '#c9a24a', 1_000: '#aeb4be', 500: '#aeb4be' };
const COPPER = '#c98f5a';

export const totalOf = (pieces: Pieces): number => Object.entries(pieces).reduce((sum, [value, count]) => sum + Number(value) * count, 0);

/** Lit `50000x9,20000x1`. */
export function readPieces(text: string): Pieces {
  return Object.fromEntries(
    text.split(',').map(part => part.split('x').map(Number) as [number, number]).filter(([value, count]) => value > 0 && count > 0)
  );
}

/** Billets et pièces d'une caisse, comptés un par un. */
@Component({
  selector: 'app-cash-pieces',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @for (group of groups; track group.name) {
      <section [attr.aria-label]="group.name">
        <h2>{{ group.name }}</h2>
        <ul>
          @for (value of group.values; track value) {
            <li [class.filled]="pieces()[value]">
              <i [class]="group.kind" [style.--c]="tint(value)" aria-hidden="true">{{ short(value) }}</i>
              <b>{{ money(value) }}</b>
              @if (locked()) {
                <strong>{{ pieces()[value] || 0 }}</strong>
              } @else {
                <span class="stepper">
                  <button type="button" [attr.aria-label]="'Un de moins, ' + money(value)" [disabled]="!pieces()[value]" (click)="add(value, -1)"><app-icon name="minus" [size]="18" /></button>
                  <input inputmode="numeric" [attr.id]="'piece-' + value" [attr.aria-label]="'Nombre, ' + money(value)" [value]="pieces()[value] || ''" placeholder="0" (change)="count(value, $any($event.target).value)" />
                  <button type="button" [attr.aria-label]="'Un de plus, ' + money(value)" (click)="add(value, 1)"><app-icon name="plus" [size]="18" /></button>
                </span>
              }
            </li>
          }
        </ul>
      </section>
    }
  `,
  styleUrl: './cash-pieces.component.css'
})
export class CashPiecesComponent {
  readonly pieces = model<Pieces>({});
  readonly locked = input(false, { transform: booleanAttribute });

  readonly groups = [
    { name: 'Billets', kind: 'note', values: NOTES },
    { name: 'Pièces', kind: 'coin', values: COINS }
  ] as const;
  readonly money = formatMoney;

  tint(value: number): string {
    return TINTS[value] ?? COPPER;
  }

  /** Ce qui est écrit sur le dessin : des dinars, ou des millimes pour les petites pièces. */
  short(value: number): string {
    return String(value >= 1000 ? value / 1000 : value);
  }

  count(value: number, text: string): void {
    const count = Math.min(MAX_PIECES, Math.max(0, Math.trunc(Number(text)) || 0));
    this.pieces.update(pieces => ({ ...pieces, [value]: count }));
  }

  add(value: number, change: 1 | -1): void {
    this.count(value, String((this.pieces()[value] ?? 0) + change));
  }
}
