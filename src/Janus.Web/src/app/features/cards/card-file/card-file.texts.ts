import { CardState, ReplacementPlan } from '../../../core/models/counter.model';
import { Sale } from '../../../core/models/sale.model';
import { formatDay } from '../../../core/utils/service-day';
import { cardNumber } from '../../counter/shared/counter-messages';
import { lossWord } from '../../counter/shared/loss-texts';
import { replacementStep } from './card-file.rules';

const STATE_LABELS: Readonly<Record<CardState, string>> = {
  USABLE: 'En service', BLOCKED: 'Bloquée', LOST: 'Perdue', STOLEN: 'Volée'
};

const SALE_LABELS: Readonly<Record<string, string>> = {
  CARD_ISSUE: 'Nouvelle carte',
  SUBSCRIPTION: 'Abonnement',
  PROFILE_RENEWAL: 'Renouvellement de tarif',
  RECONSTITUTION: 'Abonnement remis après perte',
  NEW_CARD_FEE: 'Frais de nouvelle carte'
};

export const ALREADY_DECLARED = 'Cette carte était déjà déclarée. Voici son état.';

export function stateLabel(state: CardState): string {
  return STATE_LABELS[state];
}

/** Ce que l'état veut dire pour le responsable. */
export function stateText(state: CardState, declaration: ReplacementPlan | null): string {
  if (declaration) {
    const day = new Date(declaration.declaredAt).toLocaleDateString('fr-FR');
    return `Déclarée ${lossWord(declaration.reason)} le ${day}. Elle ne fonctionnera plus jamais.`;
  }
  return state === 'USABLE'
    ? 'La carte fonctionne.'
    : 'Bloquée par le responsable : rien ne peut être vendu dessus au guichet. Vous pouvez la remettre en service.';
}

/** Ce qu'il reste à faire pour remplacer la carte. */
export function replacementText(plan: ReplacementPlan): string {
  const step = replacementStep(plan);
  if (step === 'TO_DO') return 'Le client peut demander sa nouvelle carte au guichet.';
  const replaced = `Remplacée par la carte n° ${cardNumber(plan.replacementCardUid!)}.`;
  if (step === 'TO_FINISH') return `${replaced} Le remplacement est à terminer au guichet.`;
  if (step === 'WAITING') return `${replaced} La vente d'un abonnement n'est pas encore reçue : il pourra être remis ensuite.`;
  return replaced;
}

export function saleText(sale: Sale): string {
  const label = Object.hasOwn(SALE_LABELS, sale.type) ? SALE_LABELS[sale.type] : sale.type;
  return sale.firstServiceDay && sale.lastServiceDay
    ? `${label}, du ${formatDay(sale.firstServiceDay)} au ${formatDay(sale.lastServiceDay)}` : label;
}
