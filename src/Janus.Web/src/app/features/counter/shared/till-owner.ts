import type { Signal } from '@angular/core';

/** Page qui tient une caisse : le guichet des titres, ou celui des cartes. */
export abstract class TillOwner {
  /** Code du guichet ; vide tant qu'il n'est pas connu. */
  abstract readonly counterCode: Signal<string>;
  /** Ventes faites ici et pas encore envoyées : la caisse ne se clôture pas avant. */
  abstract readonly waiting: Signal<number>;
}
