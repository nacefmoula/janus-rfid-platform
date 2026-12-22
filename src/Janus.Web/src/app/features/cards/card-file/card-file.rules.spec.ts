import { CardDetail, CardLedgerResponse } from '../../../core/models/card.model';
import { ReplacementPlan } from '../../../core/models/counter.model';
import { Sale } from '../../../core/models/sale.model';
import { canDeclare, cardState, hasWalletHistory, replacementStep } from './card-file.rules';
import { replacementText, saleText } from './card-file.texts';

const plan = (change: Partial<ReplacementPlan> = {}): ReplacementPlan => ({
  cardUid: '04AABBCCDDEEFF', reason: 'LOST', declaredAt: '2026-12-22T12:00:00Z', profile: null, contracts: [], newCardFeeMillimes: 5000,
  newCardFeeCharged: true, replacementCardUid: '04112233445566', unreceivedContracts: 0, ...change
});
const contract = { productCode: 'R30', firstServiceDay: '2026-12-02', lastServiceDay: '2026-12-31' };

describe('Règles de la fiche carte', () => {
  it('devrait lire l\'état réel dans le statut et la déclaration', () => {
    expect(cardState('Active', null)).toBe('USABLE');
    expect(cardState('Revoked', null)).toBe('BLOCKED');
    expect(cardState('Revoked', plan())).toBe('LOST');
    expect(cardState('Revoked', plan({ reason: 'STOLEN' }))).toBe('STOLEN');
  });

  it('ne devrait laisser déclarer qu\'une carte dont l\'état est lu et pas encore déclaré', () => {
    expect([canDeclare('USABLE'), canDeclare('BLOCKED'), canDeclare('LOST'), canDeclare('STOLEN'), canDeclare(null)]).toEqual([true, true, false, false, false]);
  });

  it('devrait suivre le remplacement jusqu\'à sa fin, avec une phrase pour chaque étape', () => {
    const steps: [Partial<ReplacementPlan>, string, string][] = [
      [{ replacementCardUid: null, newCardFeeCharged: false }, 'TO_DO', 'peut demander sa nouvelle carte'],
      [{ contracts: [contract] }, 'TO_FINISH', 'à terminer au guichet'],
      [{ newCardFeeCharged: false }, 'TO_FINISH', 'à terminer au guichet'],
      [{ unreceivedContracts: 1, contracts: [contract] }, 'TO_FINISH', 'à terminer au guichet'],
      [{ unreceivedContracts: 1 }, 'WAITING', 'n\'est pas encore reçue'],
      [{}, 'DONE', 'Remplacée par la carte n° 0411 2233 4455 66.']
    ];
    for (const [change, step, words] of steps) {
      expect(replacementStep(plan(change))).withContext(step).toBe(step as never);
      expect(replacementText(plan(change))).withContext(step).toContain(words);
    }
  });

  it('devrait voir l\'ancien porte-monnaie dans le solde, les débits ou les écritures', () => {
    const card = (change: Partial<CardDetail>) => ({ balanceMillimes: 0, transactionsCount: 0, ...change }) as CardDetail;
    expect(hasWalletHistory(card({}), null)).toBeFalse();
    expect(hasWalletHistory(card({}), { totalCount: 0 } as CardLedgerResponse)).toBeFalse();
    expect(hasWalletHistory(card({ balanceMillimes: -1 }), null)).toBeTrue();
    expect(hasWalletHistory(card({ transactionsCount: 1 }), null)).toBeTrue();
    expect(hasWalletHistory(card({}), { totalCount: 1 } as CardLedgerResponse)).toBeTrue();
  });

  it('devrait nommer chaque type de vente avec les mots du responsable', () => {
    const text = (type: string, days: Partial<Sale> = {}) => saleText({ type, firstServiceDay: null, lastServiceDay: null, ...days } as Sale);
    expect(['CARD_ISSUE', 'SUBSCRIPTION', 'PROFILE_RENEWAL', 'RECONSTITUTION', 'NEW_CARD_FEE', 'NOUVEAU'].map(t => text(t))).toEqual([
      'Nouvelle carte', 'Abonnement', 'Renouvellement de tarif', 'Abonnement remis après perte', 'Frais de nouvelle carte', 'NOUVEAU'
    ]);
    expect(text('RECONSTITUTION', { firstServiceDay: '2026-12-02', lastServiceDay: '2026-12-31' })).toBe('Abonnement remis après perte, du 02/12/2026 au 31/12/2026');
  });
});
