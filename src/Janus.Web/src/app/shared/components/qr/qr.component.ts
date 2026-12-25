import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import qrcode from 'qrcode-generator';

// Sans ce réglage, la bibliothèque coupe chaque lettre arabe ou accentuée à un octet : le code se lirait, mais avec un autre texte.
qrcode.stringToBytes = text => [...new TextEncoder().encode(text)];

/** Dessin du code QR, calculé dans la page : le texte, souvent secret, ne part vers aucun service. */
export function qrPath(text: string): { path: string; size: number } {
  const code = qrcode(0, 'M');
  code.addData(text);
  code.make();
  const count = code.getModuleCount();
  let path = '';
  for (let row = 0; row < count; row++) for (let column = 0; column < count; column++) if (code.isDark(row, column)) path += `M${column} ${row}h1v1h-1z`;
  return { path, size: count };
}

/** Un code QR à montrer à un téléphone. Toujours sombre sur clair : beaucoup d'appareils ne lisent pas l'inverse. */
@Component({
  selector: 'app-qr',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <svg [attr.viewBox]="frame()" role="img" [attr.aria-label]="label()" shape-rendering="crispEdges">
      <path [attr.d]="code().path" />
    </svg>
  `,
  styles: `
    svg {
      display: block;
      width: min(240px, 100%);
      border-radius: 12px;
      background: #fff;
      fill: #14171c;
    }
  `
})
export class QrComponent {
  readonly text = input.required<string>();
  readonly label = input.required<string>();
  protected readonly code = computed(() => qrPath(this.text()));
  /** La marge claire de quatre modules fait partie de la norme : sans elle, la lecture échoue souvent. */
  protected readonly frame = computed(() => `-4 -4 ${this.code().size + 8} ${this.code().size + 8}`);
}
