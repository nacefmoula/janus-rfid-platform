import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { ProfileNature } from '../../../core/models/referential.model';
import { shortCardNumber } from '../../../core/utils/card-number';
import { cardFace } from '../../../objects/card-face';

/** La carte telle qu'elle est imprimée : un dessin par famille de tarif, et la fin de son numéro. */
@Component({
  selector: 'app-card-picture',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<img [src]="'/objects/card-' + face().kind + '.webp'" alt="" width="1200" height="757" /><b>{{ title() }}</b><small>Carte {{ end() }}</small>`,
  host: { '[class]': 'face().kind', '[class.off]': 'off()' },
  styles: `
    :host {
      display: block;
      position: relative;
      container-type: inline-size;
      aspect-ratio: 1200 / 757;
      overflow: hidden;
      border-radius: 4.6% / 7.3%;
      background: #15171c;
      box-shadow: 0 18px 34px -20px rgba(9, 18, 42, 0.65);
      color: #15171c;
      text-align: left;
    }
    :host(.civil) { color: #fff; }
    :host(.off) img { filter: grayscale(1) brightness(0.8); }
    img { display: block; width: 100%; height: 100%; object-fit: cover; }
    b, small { position: absolute; left: 5.4%; right: 5.4%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    b { bottom: 11.4%; font-size: max(9px, 4.6cqw); font-weight: 650; line-height: 1.15; }
    small { bottom: 5.2%; font-size: max(8px, 3.2cqw); line-height: 1.2; }
  `
})
export class CardPictureComponent {
  readonly uid = input.required<string>();
  readonly nature = input<ProfileNature>();
  readonly title = input('');
  /** Une carte qui ne fonctionne plus perd ses couleurs. */
  readonly off = input(false);
  readonly face = computed(() => cardFace(this.uid(), this.nature(), this.title()));
  readonly end = computed(() => shortCardNumber(this.uid()));
}
