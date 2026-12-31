import { Holder } from '../../app/core/models/counter.model';
import { DeskState, PassSale } from '../../app/core/models/desk.model';
import { SubscriptionApplication } from '../../app/core/models/online.model';
import { Answers } from '../server';
import { TILL, OPEN_TILL } from './counter';
import { TODAY } from './network';
import { DRAFT, REVIEW, SHOP, smallPicture } from './online';

export const PERSON: Holder = { id: 5, revision: 1, erased: false, lastName: 'Trabelsi', firstName: 'Sana', birthDate: '2004-05-06', retentionEndsOn: null, proofs: [] };
export const EMPTY_DESK: DeskState = { application: null, passes: [], previousPhoto: false, minor: false, catalog: SHOP.catalog };
export const DESK_DRAFT: SubscriptionApplication = { ...DRAFT, profileCode: 'CIVIL', profileName: 'Civil', profileNature: 'CIVIL', documentTypes: [], priceMillimes: 45_000 };
export const DESK_READY: SubscriptionApplication = { ...DESK_DRAFT, photo: { id: 11, verdict: 'ACCEPTED', issues: [] }, missing: null };
export const SALE: PassSale = { passId: 3, applicationId: 7, amountMillimes: 45_000, method: 'CASH', firstServiceDay: TODAY, lastServiceDay: '2027-01-21' };

/** Guichet ouvert, avec une personne connue et rien de commencé. */
export async function deskAnswers(state: Partial<DeskState> = {}): Promise<Answers> {
  return {
    [`GET ${TILL}`]: OPEN_TILL,
    'POST holders/search': { items: [{ id: 5, lastName: 'Trabelsi', firstName: 'Sana', birthDate: '2004-05-06' }], totalCount: 1 },
    'GET holders/5': PERSON,
    'GET holders/5/application': { ...EMPTY_DESK, ...state },
    'PUT holders/5/application': DESK_DRAFT,
    'PUT holders/5/application/photo': { verdict: 'ACCEPTED', issues: [], application: DESK_READY },
    'GET applications/7/files/11': await smallPicture(),
    [`POST ${TILL}/passes`]: SALE,
    'GET applications/7': { ...REVIEW, application: { ...DESK_READY, status: 'ISSUED', passId: 3 } },
    'POST passes/3/paper': { ticket: 'JP1|DEMO', expiresAt: '2027-01-22T02:00:00Z' }
  };
}
