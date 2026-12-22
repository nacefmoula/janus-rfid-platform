import { CardDetail, CardLedgerResponse } from '../../../core/models/card.model';
import { CardState, ReplacementPlan } from '../../../core/models/counter.model';

/** Où en est le remplacement d'une carte perdue ou volée. */
export type ReplacementStep = 'TO_DO' | 'TO_FINISH' | 'WAITING' | 'DONE';

/** État réel : le statut du serveur est le même pour une carte bloquée et pour une carte perdue, seule la déclaration les distingue. */
export function cardState(status: string, declaration: ReplacementPlan | null): CardState {
  if (declaration) return declaration.reason;
  return status === 'Active' ? 'USABLE' : 'BLOCKED';
}

/** Une déclaration est définitive : elle ne se fait qu'une fois. */
export function canDeclare(state: CardState | null): boolean {
  return state === 'USABLE' || state === 'BLOCKED';
}

/** Même règle que la liste des remplacements à terminer (`ReplacementProgress`, côté serveur). */
export function replacementStep(plan: ReplacementPlan): ReplacementStep {
  if (!plan.replacementCardUid) return 'TO_DO';
  if (plan.contracts.length > 0 || !plan.newCardFeeCharged) return 'TO_FINISH';
  return plan.unreceivedContracts > 0 ? 'WAITING' : 'DONE';
}

/** La carte a servi du temps du porte-monnaie : solde figé, débits ou écritures. */
export function hasWalletHistory(card: CardDetail, ledger: CardLedgerResponse | null): boolean {
  return card.balanceMillimes !== 0 || card.transactionsCount > 0 || (ledger?.totalCount ?? 0) > 0;
}
