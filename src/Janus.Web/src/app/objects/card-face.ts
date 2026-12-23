import { ProfileNature } from '../core/models/referential.model';
import { shortCardNumber } from '../core/utils/card-number';
import type { CardFace, CardKind } from './engine/objects.js';

const KINDS: Readonly<Record<ProfileNature, CardKind>> = { CIVIL: 'civil', UNIVERSITY: 'uni', SCHOOL: 'sco', FREE: 'grat' };

/** Dessin d'une carte. Seule la fin de son numéro est écrite. */
export function cardFace(uid: string, nature: ProfileNature | undefined, title: string): CardFace {
  return { uid, kind: KINDS[nature ?? 'CIVIL'], title, detail: `Carte ${shortCardNumber(uid)}` };
}
