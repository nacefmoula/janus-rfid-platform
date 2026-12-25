import { OnlineShop, SubscriptionApplication } from './online.model';
import { PaymentMethod } from './till.model';

/** Titre en cours ou à venir d'un client. */
export interface DeskPass {
  readonly id: number;
  readonly applicationId: number;
  readonly productName: string;
  readonly profileName: string;
  readonly firstServiceDay: string;
  readonly lastServiceDay: string;
  readonly blocked: boolean;
}

/** Ce qu'un agent trouve en ouvrant un client. */
export interface DeskState {
  /** Dossier ouvert, au guichet ou en ligne. */
  readonly application: SubscriptionApplication | null;
  readonly passes: readonly DeskPass[];
  /** La photo d'un titre précédent peut servir encore. */
  readonly previousPhoto: boolean;
  readonly minor: boolean;
  readonly catalog: OnlineShop['catalog'] | null;
}

export interface DeskChoice {
  readonly requestId: string;
  readonly productCode: string;
  readonly profileCode: string;
  readonly firstServiceDay: string;
  readonly guardianName: string | null;
  readonly consent: boolean;
  readonly proofId: number | null;
}

/** Vente demandée : ce que l'agent et le client ont sous les yeux. Le serveur la refuse si quelque chose a changé. */
export interface PassOrder {
  readonly applicationId: number;
  readonly expectedAmountMillimes: number;
  readonly productCode: string;
  readonly firstServiceDay: string;
  readonly photoId: number;
  readonly method: PaymentMethod | null;
}

/** Titre vendu à ce guichet. */
export interface PassSale {
  readonly passId: number;
  readonly applicationId: number;
  readonly amountMillimes: number;
  readonly method: PaymentMethod | null;
  readonly firstServiceDay: string;
  readonly lastServiceDay: string;
}
