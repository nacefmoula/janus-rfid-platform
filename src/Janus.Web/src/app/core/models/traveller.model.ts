import { CardState } from './counter.model';
import { ProfileNature, TransportMode } from './referential.model';

export interface TravellerContract {
  readonly slot: number;
  readonly productCode: string;
  readonly productName: string;
  readonly wholeNetwork: boolean;
  readonly lines: readonly string[];
  readonly firstServiceDay: string;
  readonly lastServiceDay: string;
}

export interface TravellerCard {
  readonly cardUid: string;
  readonly state: CardState;
  readonly declaredAt: string | null;
  readonly replacedBy: string | null;
  readonly profileCode: string | null;
  readonly profileName: string | null;
  readonly profileNature: ProfileNature | null;
  readonly profileLastServiceDay: string | null;
  readonly cardLastServiceDay: string | null;
  readonly contracts: readonly TravellerContract[];
}

export interface TravellerCards {
  readonly serviceDay: string;
  readonly firstName: string | null;
  readonly cards: readonly TravellerCard[];
}

export interface TravellerTrip {
  readonly at: string;
  readonly serviceDay: string;
  readonly lineCode: string;
  readonly sectionCode: string;
  readonly cardEnd: string;
}

export interface TravellerTrips {
  readonly asOf: string;
  /** Début de ce qui est montré, après une remise d'accès au guichet. */
  readonly since: string | null;
  readonly trips: readonly TravellerTrip[];
}

export interface TravellerLine {
  readonly code: string;
  readonly name: string;
  readonly mode: TransportMode;
  readonly color: string;
  readonly stops: readonly { readonly code: string; readonly name: string }[];
}

export interface TravellerNetwork {
  readonly serviceDay: string;
  readonly lines: readonly TravellerLine[];
  readonly nextHoliday: { readonly day: string; readonly name: string } | null;
}
