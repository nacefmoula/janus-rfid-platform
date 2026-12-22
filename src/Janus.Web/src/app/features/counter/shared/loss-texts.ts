import { LossReason } from '../../../core/models/counter.model';
import { cardNumber } from './counter-messages';

/** Mots de la déclaration définitive, les mêmes au guichet et dans la fiche du responsable. */
export const LOSS_REASONS: readonly { value: LossReason; label: string; detail: string }[] = [
  { value: 'LOST', label: 'Perdue', detail: 'Le client ne la retrouve plus' },
  { value: 'STOLEN', label: 'Volée', detail: 'Quelqu\'un l\'a prise' }
];

export const LOSS_DEFINITIVE = 'Cette déclaration est définitive : la carte ne fonctionnera plus jamais, même retrouvée.';

export const LOSS_UNANSWERED =
  'Le serveur n\'a pas répondu : on ne sait pas si la carte est déclarée. Appuyez de nouveau : elle ne sera pas déclarée deux fois.';

export function lossWord(reason: LossReason): string {
  return reason === 'STOLEN' ? 'volée' : 'perdue';
}

export function lossAction(reason: LossReason | null): string {
  return reason ? `Déclarer la carte ${lossWord(reason)}` : 'Déclarer la carte';
}

export function lossConfirmation(cardUid: string, reason: LossReason): string {
  return `Le client confirme : la carte ${cardNumber(cardUid)} est ${lossWord(reason)}`;
}
