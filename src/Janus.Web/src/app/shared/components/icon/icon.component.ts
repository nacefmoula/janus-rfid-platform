import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** Tracés des icônes, sur une grille de 24. */
const PATHS = {
  alert: 'M12 3 2 20h20zM12 10v4M12 17v.1',
  arrow: 'M19 12H5M11 6l-6 6 6 6',
  bank: 'M3 21h18M4 10h16M12 3l8 5H4zM6 10v8M10 10v8M14 10v8M18 10v8',
  bell: 'M6 16V10a6 6 0 0 1 12 0v6l2 2H4zM10 21h4',
  bus: 'M4 5h16v12H4zM4 11h16M7 20v-3M17 20v-3',
  calendar: 'M5 5h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2zM3 10h18M8 3v4M16 3v4M8 15l2.5 2.5L16 13',
  card: 'M4.5 5h15a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2h-15a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2zM2.5 10h19M6 15h4',
  cards: 'M3 6h18v12H3zM3 10h18',
  chain: 'M10 14a4 4 0 0 0 6 .4l3-3a4 4 0 0 0-5.7-5.7L12 7M14 10a4 4 0 0 0-6-.4l-3 3a4 4 0 0 0 5.7 5.7L12 17',
  check: 'M4 12.5 10 18.5 20 6.5',
  clients: 'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 21c0-4 3.6-6 8-6s8 2 8 6',
  close: 'M5 5l14 14M19 5 5 19',
  contactless: 'M8.5 8.5a5 5 0 0 0 0 7M5.5 5.5a9.2 9.2 0 0 0 0 13M15.5 8.5a5 5 0 0 1 0 7M18.5 5.5a9.2 9.2 0 0 1 0 13M12 12v.1',
  copy: 'M8 8h12v12H8zM16 8V4H4v12h4',
  cube: 'M12 3l8 4.5v9L12 21l-8-4.5v-9zM4 7.5l8 4.5 8-4.5M12 12v9',
  day: 'M4 6h16v15H4zM4 10h16M8 3v4M16 3v4',
  document: 'M6 3h8l5 5v13H6zM14 3v5h5M9 13h6M9 17h4',
  entries: 'M5 3h14v18H5zM12 7v10M8 8h1M8 12h1M15 10h1M15 14h1',
  exit: 'M10 4H5v16h5M14 8l4 4-4 4M18 12H9',
  eye: 'M2.5 12C5 7.5 8.3 5.5 12 5.5S19 7.5 21.5 12c-2.5 4.5-5.8 6.5-9.5 6.5S5 16.5 2.5 12zM12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z',
  flow: 'M3 7c5 0 5 5 9 5s4-5 9-5M3 17c5 0 5-5 9-5s4 5 9 5',
  forward: 'M9 5l7 7-7 7',
  frame: 'M4 9V5h4M20 9V5h-4M4 15v4h4M20 15v4h-4M9 12h6',
  journal: 'M5 4h14v16H5zM9 9h6M9 13h6',
  live: 'M4 13h6V4H4zM14 20h6V4h-6zM4 20h6v-4H4z',
  lock: 'M6 11h12v9H6zM8.5 11V8a3.5 3.5 0 0 1 7 0v3',
  matching: 'M4 6h5M4 12h5M4 18h5M15 6h5M15 12h5M15 18h5M9 6h6M9 12h6M9 18l2-2M13 16l2 2',
  minus: 'M5 12h14',
  network: 'M6 7a2 2 0 1 0 0-4 2 2 0 0 0 0 4zM18 21a2 2 0 1 0 0-4 2 2 0 0 0 0 4zM6 7v5a4 4 0 0 0 4 4h4a4 4 0 0 1 4 4',
  offline: 'M3 3l18 18M4 9a12 12 0 0 1 4-2.5M12 6a12 12 0 0 1 8 3M12 17.5v.1',
  online: 'M4 9a12 12 0 0 1 16 0M7.5 13a7 7 0 0 1 9 0M12 17.5v.1',
  page: 'M6 3h9l4 4v14H6zM9 12h7M9 16h7',
  pause: 'M8 5v14M16 5v14',
  person: 'M12 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM5 21c0-4 3-6.5 7-6.5s7 2.5 7 6.5',
  phone: 'M8 2.5h8a2 2 0 0 1 2 2v15a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2v-15a2 2 0 0 1 2-2zM11 18.5h2',
  place: 'M12 21c4.5-5 7-8.5 7-11.5a7 7 0 0 0-14 0C5 12.5 7.5 16 12 21zM12 12a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5z',
  play: 'M7 4.5v15l12-7.5z',
  plus: 'M12 5v14M5 12h14',
  previous: 'M15 5l-7 7 7 7',
  reader: 'M6 3h12v18H6zM9 6h6v5H9zM12 17a1.6 1.6 0 1 0 0-3.2 1.6 1.6 0 0 0 0 3.2z',
  receipt: 'M5 3h14v18l-3-2-2 2-2-2-2 2-2-2-3 2zM9 8h6M9 12h6',
  rotate: 'M20 12a8 8 0 1 1-2.5-5.8M20 3v4.5h-4.5',
  search: 'M11 18a7 7 0 1 0 0-14 7 7 0 0 0 0 14zM16 16l5 5',
  send: 'M12 19V5M6 11l6-6 6 6',
  server: 'M4 4h16v7H4zM4 13h16v7H4zM8 7.5v.1M8 16.5v.1',
  share: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM12 12V3M12 12l7.5 5M12 12l-7.5 5',
  shield: 'M12 3l8 3v6c0 4.5-3.2 7.8-8 9-4.8-1.2-8-4.5-8-9V6z',
  spread: 'M4 6h16M4 11h11M4 16h7M4 21h4',
  stats: 'M5 19v.1M5 14v.1M5 9v.1M12 19v.1M12 14v.1M12 9v.1M12 4v.1M19 19v.1M19 14v.1',
  table: 'M4 5h16v14H4zM4 10h16M4 14.5h16M10 5v14',
  tag: 'M3 12V4h8l10 10-8 8zM7.5 8v.1',
  tap: 'M7 15a4 4 0 0 1 0-6M4.5 17.5a8 8 0 0 1 0-11M13 5h6a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2h-6a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2z',
  team: 'M9 11a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7zM2.5 20c0-3.5 3-5.5 6.5-5.5s6.5 2 6.5 5.5M16 4.5a3.5 3.5 0 0 1 0 6.5M18.5 15c2 .8 3 2.5 3 5',
  till: 'M3 10h18v10H3zM7 10V4h10v6M7 15h6',
  tills: 'M3 10h18v10H3zM7 10V4h10v6M7 15h6',
  tram: 'M7 3h10a2 2 0 0 1 2 2v10a3 3 0 0 1-3 3H8a3 3 0 0 1-3-3V5a2 2 0 0 1 2-2zM5 11h14M8.5 14.5v.1M15.5 14.5v.1M8 18l-2 3M16 18l2 3',
  wall: 'M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5',
  warning: 'M12 3.5L22 20.5H2zM12 10v5M12 18v.2'
} as const;

export type IconName = keyof typeof PATHS;

/** Dessin d'accompagnement : le texte voisin porte toujours le sens. */
@Component({
  selector: 'app-icon',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<svg
    aria-hidden="true"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    [attr.width]="size()"
    [attr.height]="size()"
    [attr.stroke-width]="weight()"
    stroke-linecap="round"
    stroke-linejoin="round"
  >
    <path [attr.d]="path()" />
  </svg>`,
  styles: ':host { display: inline-flex; flex: none; }'
})
export class IconComponent {
  readonly name = input.required<IconName>();
  readonly size = input(22);
  readonly weight = input(1.75);
  readonly path = computed(() => PATHS[this.name()]);
}
