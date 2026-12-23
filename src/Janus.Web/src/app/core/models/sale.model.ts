/** Vente reçue d'un guichet (lot 7.2a), administrateur seulement. Un client n'est cité que par son identifiant. */
export interface Sale {
  id: number;
  counterCode: string;
  saleNumber: number;
  type: string;
  serviceDay: string;
  soldAt: string;
  cardUid: string;
  profileCode: string | null;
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

export interface SaleSummary {
  from: string;
  to: string;
  types: { type: string; count: number; amountMillimes: number }[];
  totalCount: number;
  totalAmountMillimes: number;
  days: { serviceDay: string; count: number; amountMillimes: number }[];
  counters: { counterCode: string; count: number; amountMillimes: number }[];
}

/** Anomalie d'une vente : la vente compte, et ce qui n'allait pas reste écrit. */
export interface SaleAnomaly {
  id: number;
  counterCode: string;
  type: string;
  saleId: number | null;
  saleNumber: number | null;
  cardUid: string | null;
  detail: string | null;
  detectedAt: string;
}

export interface SaleAnomalyPage {
  items: SaleAnomaly[];
  nextAfterId: number | null;
}
