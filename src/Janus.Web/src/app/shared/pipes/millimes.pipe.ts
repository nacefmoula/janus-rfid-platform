import { Pipe, PipeTransform } from '@angular/core';
import { formatMoney } from '../../core/utils/format';

/** Montant en dinars, dans toute l'application : 1500 donne « 1,500 DT », 30000 donne « 30 DT ». */
@Pipe({ name: 'millimes' })
export class MillimesPipe implements PipeTransform {
  transform(value: number | null | undefined): string {
    return formatMoney(value || 0);
  }
}
