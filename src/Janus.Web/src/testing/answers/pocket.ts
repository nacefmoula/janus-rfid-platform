import { InspectionCheck, InspectionDay } from '../../app/core/models/field.model';
import { TravellerCard, TravellerCards, TravellerNetwork, TravellerTrips } from '../../app/core/models/traveller.model';
import { Answers } from '../server';
import { CARD, LOST_CARD } from './back-office';
import { LINES, NETWORK, TODAY } from './network';

export const CHECK: InspectionCheck = {
  id: 31, checkedAt: `${TODAY}T09:12:00Z`, cardUid: CARD, lineCode: '4', sectionCode: 'S02', accepted: true, reason: 'SUBSCRIPTION_VALID', productName: 'Réseau 30 jours', lastServiceDay: '2027-01-20',
  profileName: 'Civil', lastPassage: { at: `${TODAY}T08:50:00Z`, lineCode: '4', sectionCode: 'S01' }
};
export const REFUSED: InspectionCheck = { ...CHECK, id: 32, accepted: false, reason: 'OUTSIDE_PERIMETER', lastPassage: null };

const checked = (id: number, accepted: boolean, reported: boolean): InspectionDay['items'][number] => ({
  id, checkedAt: `${TODAY}T09:12:00Z`, cardEnd: 'EE FF', passId: null, lineCode: '4', sectionCode: 'S02', accepted, reason: accepted ? 'SUBSCRIPTION_VALID' : 'NO_SUBSCRIPTION', reported
});
export const FIELD: Answers = {
  ...NETWORK,
  'GET /api/simulator/inspection/cards': [{ cardUid: CARD, situation: 'RUNNING', productName: 'Réseau 30 jours' }, { cardUid: LOST_CARD, situation: 'BLOCKED', productName: null }],
  'POST /api/inspection/checks': CHECK,
  'GET /api/inspection/checks': { serviceDay: TODAY, checked: 12, accepted: 10, reports: 1, items: [checked(2, false, true), checked(1, true, false)] },
  'GET /api/inspection/messages': [{ id: 1, text: 'Contrôle renforcé au Bardo', createdBy: 'nour.ayari', createdAt: `${TODAY}T07:00:00Z` }],
  'POST /api/inspection/reports': null
};

export const MY_CARD: TravellerCard = {
  cardUid: CARD, state: 'USABLE', declaredAt: null, replacedBy: null, profileCode: 'SCOLAIRE', profileName: 'Scolaire', profileNature: 'SCHOOL', profileLastServiceDay: '2027-06-30', cardLastServiceDay: '2030-12-31',
  contracts: [
    { slot: 0, productCode: 'RESEAU-30', productName: 'Réseau 30 jours', wholeNetwork: true, lines: [], firstServiceDay: '2026-12-10', lastServiceDay: '2027-01-08' },
    { slot: 1, productCode: 'L4-30', productName: 'Ligne 4, 30 jours', wholeNetwork: false, lines: ['4'], firstServiceDay: '2026-11-01', lastServiceDay: '2026-11-30' }
  ]
};
export const LOST: TravellerCard = { ...MY_CARD, cardUid: LOST_CARD, state: 'LOST', declaredAt: '2026-12-09T10:00:00Z', replacedBy: CARD, contracts: [] };
export const MY_CARDS: TravellerCards = { serviceDay: TODAY, firstName: 'Sana', cards: [LOST, MY_CARD] };
const TRIPS: TravellerTrips = {
  asOf: `${TODAY}T09:00:00Z`, since: null,
  trips: [
    { at: `${TODAY}T07:10:00Z`, serviceDay: TODAY, lineCode: '4', sectionCode: 'S02', cardEnd: 'EE FF' }, { at: '2026-12-21T16:10:00Z', serviceDay: '2026-12-21', lineCode: 'TGM', sectionCode: 'S03', cardEnd: 'EE FF' },
    { at: '2026-12-21T07:05:00Z', serviceDay: '2026-12-21', lineCode: '4', sectionCode: 'S01', cardEnd: 'EE FF' }
  ]
};
export const MY_NETWORK: TravellerNetwork = {
  serviceDay: TODAY, nextHoliday: { day: '2027-01-01', name: 'Jour de l\'An' },
  lines: LINES.map(line => ({ code: line.lineCode, name: line.name, mode: line.mode, color: line.color, stops: line.sections.map(({ code, name }) => ({ code, name })) }))
};
export const TRAVELLER: Answers = { 'GET /api/traveller/cards': MY_CARDS, 'GET /api/traveller/trips': TRIPS, 'GET /api/traveller/network': MY_NETWORK };
