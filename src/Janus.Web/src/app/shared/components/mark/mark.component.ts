import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** Marque Janus : un disque ouvert en son milieu, comme deux vantaux. */
@Component({
  selector: 'app-mark',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<svg [attr.width]="size()" [attr.height]="size()" viewBox="0 0 40 40" fill="currentColor" aria-hidden="true">
    <path d="M17.5 4A16 16 0 0 0 17.5 36Z" />
    <path d="M22.5 4A16 16 0 0 1 22.5 36Z" />
  </svg>`,
  styles: ':host { display: inline-flex; flex: none; }'
})
export class MarkComponent {
  readonly size = input(28);
}
