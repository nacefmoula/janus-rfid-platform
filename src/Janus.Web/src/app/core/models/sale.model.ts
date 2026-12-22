/** Vente reçue d'un guichet (lot 7.2a), administrateur seulement. Un client n'est cité que par son identifiant. */
export interface Sale {
  id: number;
  counterCode: string;
  saleNumber: number;
  type: string;
  serviceDay: string;
  cardUid: string;
  productCode: string | null;
  firstServiceDay: string | null;
  lastServiceDay: string | null;
  /** Carte perdue ou volée que cette vente remplace. */
  replacedCardUid: string | null;
  amountMillimes: number;
  /** `RECORDED`, ou `ANOMALY` : la vente compte, avec au moins une anomalie. */
  result: string;
}

/** Page de ventes, de la plus récente à la plus ancienne. */
export interface SalePage {
  items: Sale[];
  /** Valeur de `afterId` pour la suite ; nul à la dernière page. */
  nextAfterId: number | null;
}
