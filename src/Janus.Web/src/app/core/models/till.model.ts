import type { TillClosing } from './accounting.model';

export type PaymentMethod = 'CASH' | 'CARD';

/** Caisse d'un guichet vue par son agent. Elle ne dit jamais combien le serveur attend avant la fermeture. */
export interface TillState {
  readonly counterCode: string;
  readonly counterLabel: string;
  readonly open: boolean;
  readonly serviceDay: string | null;
  readonly openedAt: string | null;
  readonly openedBy: string | null;
  readonly floatMillimes: number | null;
  readonly salesSinceOpening: number;
  readonly lastClosing: TillClosing | null;
}

/** Billets et pièces tunisiens, en millimes, du plus grand au plus petit. */
export const NOTES = [50_000, 20_000, 10_000, 5_000] as const;
export const COINS = [2_000, 1_000, 500, 200, 100, 50, 20, 10, 5] as const;
