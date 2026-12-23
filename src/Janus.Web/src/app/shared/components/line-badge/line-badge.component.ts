import { ChangeDetectionStrategy, Component, booleanAttribute, computed, input } from '@angular/core';

/** Texte le plus lisible sur la couleur d'une ligne : blanc ou encre, selon le meilleur contraste. */
export function inkOn(color: string): string {
  const channel = (start: number): number => {
    const value = Number.parseInt(color.slice(start, start + 2), 16) / 255;
    return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
  };
  const luminance = 0.2126 * channel(1) + 0.7152 * channel(3) + 0.0722 * channel(5);
  const inkLuminance = 0.0103;
  return 1.05 / (luminance + 0.05) >= (luminance + 0.05) / (inkLuminance + 0.05) ? '#fff' : '#0e1a33';
}

/** Pastille d'une ligne : sa couleur est celle de la carte, son numéro est toujours écrit. */
@Component({
  selector: 'app-line-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: '{{ code() }}',
  host: { '[style.background]': 'color()', '[style.color]': 'ink()', '[class.small]': 'small()', '[class.long]': 'code().length > 2' },
  styles: `
    :host {
      display: inline-grid;
      place-items: center;
      min-width: 28px;
      height: 28px;
      padding: 0 7px;
      flex: none;
      border-radius: 8px;
      font-size: 15px;
      font-weight: 700;
      line-height: 1;
      letter-spacing: -0.01em;
      white-space: nowrap;
    }
    :host(.long) {
      border-radius: 14px;
      font-size: 13.5px;
    }
    :host(.small) {
      min-width: 22px;
      height: 22px;
      padding: 0 6px;
      border-radius: 7px;
      font-size: 12.5px;
    }
  `
})
export class LineBadgeComponent {
  readonly code = input.required<string>();
  readonly color = input.required<string>();
  readonly small = input(false, { transform: booleanAttribute });
  readonly ink = computed(() => inkOn(this.color()));
}
