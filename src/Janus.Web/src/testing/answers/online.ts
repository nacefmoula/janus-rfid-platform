import { ApplicationReview, OnlineShop, SubscriptionApplication, TravellerPass, Vehicle } from '../../app/core/models/online.model';
import { TODAY } from './network';

export const SHOP: OnlineShop = {
  organizationName: 'Réseau de démonstration',
  simulatedPayment: true,
  catalog: {
    serviceDay: TODAY,
    profiles: [{ code: 'CIVIL', name: 'Civil', nature: 'CIVIL', documentTypes: [] }, { code: 'ETUDIANT', name: 'Étudiant', nature: 'UNIVERSITY', documentTypes: ['UNIVERSITY_CERTIFICATE', 'STUDENT_CARD'] }],
    products: [
      { code: 'RESEAU-30', name: 'Réseau 30 jours', durationDays: 30, variant: 'ALL_DAYS', wholeNetwork: true, lines: [], prices: [{ profileCode: 'CIVIL', priceMillimes: 45_000 }, { profileCode: 'ETUDIANT', priceMillimes: 12_000 }] },
      { code: 'L4-30', name: 'Ligne 4, 30 jours', durationDays: 30, variant: 'ALL_DAYS', wholeNetwork: false, lines: ['4'], prices: [{ profileCode: 'CIVIL', priceMillimes: 25_000 }] }
    ]
  }
};

export const DRAFT: SubscriptionApplication = {
  id: 7, status: 'DRAFT', productCode: 'RESEAU-30', productName: 'Réseau 30 jours', profileCode: 'ETUDIANT', profileName: 'Étudiant', profileNature: 'UNIVERSITY', requestedFirstDay: TODAY, firstServiceDay: TODAY,
  lastServiceDay: '2027-01-21', shortenedByProfile: false, priceMillimes: 12_000, minor: false, guardianName: null, documentTypes: ['UNIVERSITY_CERTIFICATE', 'STUDENT_CARD'], photo: null, proofs: [], missing: 'photo_required',
  decisionReason: null, photosLeft: 10, paymentStatus: null, expiresAt: '2027-01-21T00:00:00Z', passId: null
};
export const PROOF = { id: 12, documentType: 'STUDENT_CARD', createdAt: `${TODAY}T08:00:00Z`, erased: false };
export const READY: SubscriptionApplication = { ...DRAFT, photo: { id: 11, verdict: 'ACCEPTED', issues: [] }, proofs: [PROOF], missing: null };

export const PASS: TravellerPass = {
  id: 3, productName: 'Réseau 30 jours', profileName: 'Étudiant', profileNature: 'UNIVERSITY', wholeNetwork: true, lines: [], firstServiceDay: TODAY, lastServiceDay: '2027-01-21', blocked: false, phoneSince: null
};

export const REVIEW: ApplicationReview = {
  application: { ...READY, status: 'SUBMITTED' }, holderId: 5, lastName: 'Trabelsi', firstName: 'Sana', birthDate: '2004-05-06', sameIdentity: 0, needsValidUntil: false, payments: [],
  events: [{ type: 'SUBMITTED', detail: null, actor: 'v-sana', at: `${TODAY}T08:05:00Z` }, { type: 'FILE_VIEWED', detail: 'STUDENT_CARD', actor: 'nour.ayari', at: `${TODAY}T08:10:00Z` }]
};

export const BUSES: readonly Vehicle[] = [
  { code: 'DEMO-101', lineCode: '4', sticker: 'JV1|DEMO-TRANSIT|DEMO-101', boardingsToday: 12, lastBoardingAt: `${TODAY}T08:00:00Z` }, { code: 'DEMO-102', lineCode: null, sticker: 'JV1|DEMO-TRANSIT|DEMO-102', boardingsToday: 0, lastBoardingAt: null }
];

/** Petite image réelle, comme celle d'un téléphone. */
export async function smallPicture(): Promise<Blob> {
  const canvas = document.createElement('canvas');
  canvas.width = canvas.height = 8;
  canvas.getContext('2d')!.fillRect(0, 0, 8, 8);
  return new Promise(resolve => canvas.toBlob(blob => resolve(blob!), 'image/png'));
}
