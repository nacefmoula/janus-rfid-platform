export interface ApiHealth {
  status: string;
  service: string;
}

/** Synthèse du tableau de bord (lot 7.3b : plus aucun montant ni conflit de validation en ligne). */
export interface PrometheusMetricsSummary {
  totalValidations: number;
  acceptedValidations: number;
  rejectedValidations: number;
  activeCardsCount?: number;
  revokedCardsCount?: number;
  totalCardsCount?: number;
  scrapedAt: Date;
}
