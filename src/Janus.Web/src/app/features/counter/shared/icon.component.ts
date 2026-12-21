import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

const PATHS = {
  card: 'M4.500 5h15a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2h-15a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2zM2.500 10h19M6 15h4',
  calendar: 'M5 5h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2zM3 10h18M8 3v4M16 3v4M8 15l2.500 2.500L16 13',
  document: 'M6 3h8l5 5v13H6zM14 3v5h5M9 13h6M9 17h4',
  check: 'M4 12.500l5 5L20 6.500',
  back: 'M19 12H5M11 6l-6 6 6 6',
  warning: 'M12 3.500L22 20.500H2zM12 10v5M12 18v.2',
  offline: 'M3 3l18 18M5 12.500a10 10 0 0 1 4-2.400M15 10a10 10 0 0 1 4 2.500M8.500 16a5 5 0 0 1 7 0M12 20v.1',
  send: 'M12 19V5M6 11l6-6 6 6',
  tap: 'M7 15a4 4 0 0 1 0-6M4.500 17.500a8 8 0 0 1 0-11M13 5h6a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2h-6a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2z'
} as const;

export type IconName = keyof typeof PATHS;

/** Dessin d'accompagnement : le texte voisin porte toujours le sens. */
@Component({
  selector: 'app-icon',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<svg aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" [attr.width]="size()" [attr.height]="size()"
    [attr.stroke-width]="weight()" stroke-linecap="round" stroke-linejoin="round"><path [attr.d]="path()" /></svg>`,
  styles: ':host { display: inline-flex; flex: none; }'
})
export class IconComponent {
  readonly name = input.required<IconName>();
  readonly size = input(24);
  readonly weight = input(2);
  readonly path = computed(() => PATHS[this.name()]);
}
